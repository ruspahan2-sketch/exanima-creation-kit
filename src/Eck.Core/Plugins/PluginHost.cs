using System.Reflection;
using System.Runtime.Loader;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Mods;

namespace Eck.Core.Plugins;

public enum PluginStatus
{
    /// <summary>Found, not loaded yet (only while the kit loads the plugins).</summary>
    Pending,
    /// <summary>Loaded and registered.</summary>
    Loaded,
    /// <summary>Not loaded: the manifest, the kit's version or a required plugin does not fit (see the reason).</summary>
    Skipped,
    /// <summary>Loading or registering threw (see the reason).</summary>
    Failed,
    /// <summary>Turned off by the user (the folder's name starts with «_» or plugins are off).</summary>
    Off,
}

/// <summary>One plugin folder as the kit found it.</summary>
public sealed class PluginState
{
    public required string Folder { get; init; }
    public PluginManifest? Manifest { get; init; }
    public PluginStatus Status { get; internal set; }
    public string Reason { get; internal set; } = "";
    /// <summary>What it registered, for the list («2 инструмента, 1 вид ресурсов»).</summary>
    public string Contributes { get; internal set; } = "";
    public string Title => Manifest?.Title ?? Path.GetFileName(Folder);
}

/// <summary>A registered item with the plugin it came from.</summary>
public sealed record Contribution<T>(PluginState Plugin, T Item);

/// <summary>
/// Finds, checks and loads the plugins of a folder (spec §15): every sub-folder with a <c>plugin.json</c>. A folder
/// whose name starts with «_» is off. A plugin is skipped when its manifest is wrong, written for another API, needs
/// another kit version, or needs a plugin that is missing, too old, skipped or failed; plugins that need each other
/// in a ring are skipped. The rest load in the order of their requirements, each in its own
/// <see cref="AssemblyLoadContext"/> (the kit's own assemblies — Eck.Core, Avalonia — are shared). What a plugin
/// registers counts only when its <see cref="IEckPlugin.Register"/> returns without throwing.
/// </summary>
public sealed class PluginHost
{
    public string Folder { get; }
    public List<PluginState> Plugins { get; } = new();
    public List<Contribution<PluginAssetKind>> AssetKinds { get; } = new();
    public List<Contribution<PluginExporter>> Exporters { get; } = new();
    public List<Contribution<PluginImporter>> Importers { get; } = new();
    public List<Contribution<PluginTool>> Tools { get; } = new();
    public List<Contribution<PluginEditor>> Editors { get; } = new();
    /// <summary>Block types for «Собрать скрипт из блоков» (API 3); <see cref="ScriptBlockType.Source"/> names the plugin.</summary>
    public List<Contribution<ScriptBlockType>> ScriptBlocks { get; } = new();

    private PluginHost(string folder) => Folder = folder;

    /// <summary>A host with nothing loaded (plugins off).</summary>
    public static PluginHost Empty(string folder) => new(folder);

    public int Loaded => Plugins.Count(p => p.Status == PluginStatus.Loaded);

    /// <summary>Reads and loads the plugins of <paramref name="folder"/> (created when missing is not its job).</summary>
    public static PluginHost Load(string folder, string kitVersion, bool enabled = true)
    {
        var host = new PluginHost(folder);
        if (!Directory.Exists(folder))
            return host;
        var found = new List<PluginState>();
        foreach (var dir in Directory.GetDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(dir, PluginManifest.FileName);
            if (!File.Exists(file))
                continue;
            PluginManifest? manifest = null;
            string reason = "";
            try
            {
                manifest = PluginManifest.Parse(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                reason = $"plugin.json не читается: {ex.Message}";
            }
            var state = new PluginState { Folder = dir, Manifest = manifest };
            if (manifest == null)
                Skip(state, reason);
            else if (!enabled)
                Set(state, PluginStatus.Off, "плагины выключены");
            else if (Path.GetFileName(dir).StartsWith('_'))
                Set(state, PluginStatus.Off, "папка начинается с «_» — плагин выключен");
            else if (manifest.Problems(kitVersion) is { Count: > 0 } problems)
                Skip(state, string.Join("; ", problems));
            else if (!File.Exists(Path.Combine(dir, manifest.Assembly)))
                Skip(state, $"нет файла {manifest.Assembly}");
            found.Add(state);
        }
        host.Plugins.AddRange(found);
        foreach (var state in Arrange(found))
            host.LoadOne(state);
        foreach (var p in host.Plugins.Where(p => p.Status is PluginStatus.Skipped or PluginStatus.Failed))
            Log.Warn("plugins", $"{p.Title}: {p.Reason}");
        return host;
    }

    /// <summary>
    /// The plugins still waiting (status Loaded is set later) in the order they load: required ones first. Same ids,
    /// missing, too old or not loading requirements and rings skip the plugins that need them.
    /// </summary>
    private static List<PluginState> Arrange(List<PluginState> all)
    {
        var waiting = all.Where(p => p.Status == PluginStatus.Pending).ToList();
        foreach (var group in waiting.GroupBy(p => p.Manifest!.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            foreach (var p in group)
                Skip(p, $"id «{group.Key}» есть ещё в папке {string.Join(", ", group.Where(x => x != p).Select(x => Path.GetFileName(x.Folder)))} — оставьте одну");
        }
        var order = new List<PluginState>();
        var pending = waiting.Where(p => p.Status == PluginStatus.Pending).ToList();
        // requirements that cannot be met skip the plugin (and, in turn, those that need it)
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in pending.Where(p => p.Status == PluginStatus.Pending))
            {
                foreach (var r in p.Manifest!.Requires)
                {
                    var other = all.FirstOrDefault(x => string.Equals(x.Manifest?.Id, r.Id, StringComparison.OrdinalIgnoreCase));
                    string? why = other == null ? $"нужен плагин «{r.Id}» — его нет"
                        : other.Status != PluginStatus.Pending ? $"нужен плагин «{other.Title}», а он не загружается"
                        : !string.IsNullOrWhiteSpace(r.Version) && ModOrder.CompareVersions(other.Manifest!.Version, r.Version) < 0
                            ? $"нужен плагин «{r.Id}» версии {r.Version} или новее (есть {other.Manifest.Version})"
                            : null;
                    if (why != null)
                    {
                        Skip(p, why);
                        changed = true;
                        break;
                    }
                }
            }
        }
        // Kahn's sort, folder order among the ready ones
        var left = pending.Where(p => p.Status == PluginStatus.Pending).ToList();
        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(p => p.Manifest!.Requires.All(r => order.Any(o => string.Equals(o.Manifest!.Id, r.Id, StringComparison.OrdinalIgnoreCase))));
            if (next == null)
            {
                foreach (var p in left)
                    Skip(p, "плагины требуют друг друга по кругу: " + string.Join(", ", left.Select(x => x.Manifest!.Id)));
                break;
            }
            order.Add(next);
            left.Remove(next);
        }
        return order;
    }

    private void LoadOne(PluginState state)
    {
        var manifest = state.Manifest!;
        // a requirement that failed while loading (after the order was made) skips this one too
        foreach (var r in manifest.Requires)
        {
            if (Plugins.FirstOrDefault(p => string.Equals(p.Manifest?.Id, r.Id, StringComparison.OrdinalIgnoreCase)) is { Status: not PluginStatus.Loaded } other)
            {
                Skip(state, $"нужен плагин «{other.Title}», а он не загрузился");
                return;
            }
        }
        var registry = new Registry(manifest, state.Folder);
        try
        {
            var path = Path.GetFullPath(Path.Combine(state.Folder, manifest.Assembly));
            var context = new PluginLoadContext(manifest.Id, path);
            var assembly = context.LoadFromAssemblyPath(path);
            var types = assembly.GetExportedTypes()
                .Where(t => typeof(IEckPlugin).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) != null)
                .ToList();
            if (types.Count == 0)
            {
                Fail(state, $"в {manifest.Assembly} нет открытого класса с IEckPlugin и конструктором без параметров");
                return;
            }
            foreach (var type in types)
                ((IEckPlugin)Activator.CreateInstance(type)!).Register(registry);
        }
        catch (Exception ex)
        {
            var inner = ex is TargetInvocationException { InnerException: { } i } ? i : ex;
            Fail(state, $"{inner.GetType().Name}: {inner.Message}");
            return;
        }
        AssetKinds.AddRange(registry.AssetKinds.Select(x => new Contribution<PluginAssetKind>(state, x)));
        Exporters.AddRange(registry.Exporters.Select(x => new Contribution<PluginExporter>(state, x)));
        Importers.AddRange(registry.Importers.Select(x => new Contribution<PluginImporter>(state, x)));
        Tools.AddRange(registry.Tools.Select(x => new Contribution<PluginTool>(state, x)));
        Editors.AddRange(registry.Editors.Select(x => new Contribution<PluginEditor>(state, x)));
        ScriptBlocks.AddRange(registry.ScriptBlocks.Select(x => new Contribution<ScriptBlockType>(state, x with { Id = $"{state.Manifest?.Id}:{x.Id}", Source = state.Title })));
        state.Status = PluginStatus.Loaded;
        state.Reason = "";
        state.Contributes = registry.Describe();
        Log.Info("plugins", $"{state.Title}: загружен ({state.Contributes})");
    }

    private static void Skip(PluginState s, string reason) => Set(s, PluginStatus.Skipped, reason);
    private static void Fail(PluginState s, string reason) => Set(s, PluginStatus.Failed, reason);

    private static void Set(PluginState s, PluginStatus status, string reason)
    {
        s.Status = status;
        s.Reason = reason;
    }

    /// <summary>
    /// A plugin's own load context: its own dependencies from its folder; what the kit has loaded already (Eck.Core,
    /// Avalonia, the runtime) is shared, so the plugin's types meet the kit's.
    /// </summary>
    private sealed class PluginLoadContext(string name, string path) : AssemblyLoadContext("plugin:" + name)
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (Default.Assemblies.Any(a => string.Equals(a.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase)))
                return null;
            var file = _resolver.ResolveAssemblyToPath(assemblyName);
            return file != null ? LoadFromAssemblyPath(file) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var file = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return file != null ? LoadUnmanagedDllFromPath(file) : IntPtr.Zero;
        }
    }

    private sealed class Registry(PluginManifest manifest, string folder) : IPluginRegistry
    {
        public PluginManifest Manifest { get; } = manifest;
        public string Folder { get; } = folder;
        public List<PluginAssetKind> AssetKinds { get; } = new();
        public List<PluginExporter> Exporters { get; } = new();
        public List<PluginImporter> Importers { get; } = new();
        public List<PluginTool> Tools { get; } = new();
        public List<PluginEditor> Editors { get; } = new();
        public List<ScriptBlockType> ScriptBlocks { get; } = new();

        public void AddAssetKind(PluginAssetKind kind) => AssetKinds.Add(Check(kind, kind.Title, kind.Extensions.Count > 0 && kind.Describe != null));
        public void AddExporter(PluginExporter exporter) => Exporters.Add(Check(exporter, exporter.Title, exporter.Export != null && exporter.Accepts != null));
        public void AddImporter(PluginImporter importer) => Importers.Add(Check(importer, importer.Title, importer.Import != null && importer.Extensions.Count > 0));
        public void AddTool(PluginTool tool) => Tools.Add(Check(tool, tool.Title, tool.Run != null));
        public void AddEditor(PluginEditor editor) => Editors.Add(Check(editor, editor.Title, editor.Create != null));

        public void AddScriptBlock(ScriptBlockType block)
        {
            Check(block, block.Title, block.Build != null && !string.IsNullOrWhiteSpace(block.Id) && block.Params != null);
            if (ScriptBlocks.Any(b => b.Id == block.Id))
                throw new ArgumentException($"Блок скрипта «{block.Id}» уже добавлен этим плагином");
            var names = block.Params!.Select(p => p.Name).ToList();
            if (names.Distinct().Count() != names.Count)
                throw new ArgumentException($"Блок скрипта «{block.Id}»: у параметров одинаковые имена");
            ScriptBlocks.Add(block);
        }

        private static T Check<T>(T item, string title, bool complete)
        {
            if (string.IsNullOrWhiteSpace(title) || !complete)
                throw new ArgumentException($"{typeof(T).Name}: нужно название и все функции");
            return item;
        }

        public string Describe()
        {
            var parts = new List<string>();
            void Add(int n, string what)
            {
                if (n > 0)
                    parts.Add($"{what}: {n}");
            }
            Add(AssetKinds.Count, "виды ресурсов");
            Add(Exporters.Count, "экспорт");
            Add(Importers.Count, "импорт");
            Add(Tools.Count, "инструменты");
            Add(Editors.Count, "окна");
            Add(ScriptBlocks.Count, "блоки скрипта");
            return parts.Count == 0 ? "ничего не добавил" : string.Join(", ", parts);
        }
    }
}
