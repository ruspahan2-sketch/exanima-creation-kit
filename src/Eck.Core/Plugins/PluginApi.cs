using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Core.Plugins;

/// <summary>
/// The kit's plugin API (spec §15). A plugin is a folder in the kit's <c>plugins</c> folder with a manifest
/// <c>plugin.json</c> (<see cref="PluginManifest"/>) and a .NET 8 assembly that references <c>Eck.Core.dll</c> and has a
/// public class implementing <see cref="IEckPlugin"/>. The kit checks the manifest (API version, kit version,
/// required plugins), loads the plugins in the order of their requirements, each in its own load context, and calls
/// <see cref="IEckPlugin.Register"/> once; what the plugin registers shows up in the editor (menu «Плагины», the
/// resource preview) and in the CLI (<c>eck plugins</c>).
/// <para>Version 1 offers: resource kinds, exporters, importers (converters), tools, editor windows. Version 2 (0.9.29)
/// adds <see cref="PluginContext.Level"/>: the level being edited — read it, know what is chosen, change it as one
/// edit of the editor (one Ctrl+Z). Version 3 (0.9.35) adds <see cref="IPluginRegistry.AddScriptBlock"/>: new types
/// of blocks for «Собрать скрипт из блоков» (a trigger's script built from blocks) — the plugin's own node types,
/// without changing the editor. Object components come later.</para>
/// </summary>
public static class PluginApi
{
    /// <summary>The API version this kit offers (<c>"api": 3</c> in a manifest).</summary>
    public const int Version = 3;
    /// <summary>The oldest API version the kit still serves: a plugin written for API 1 loads as it is.</summary>
    public const int MinVersion = 1;
}

/// <summary>A plugin's entry point: a public class with a parameterless constructor.</summary>
public interface IEckPlugin
{
    /// <summary>Called once after loading: register what the plugin adds. Throwing here skips the whole plugin.</summary>
    void Register(IPluginRegistry registry);
}

/// <summary>What a plugin can add to the kit.</summary>
public interface IPluginRegistry
{
    /// <summary>The plugin's own manifest and folder.</summary>
    PluginManifest Manifest { get; }
    string Folder { get; }

    /// <summary>A kind of game resource by file extension: the resource preview shows its description.</summary>
    void AddAssetKind(PluginAssetKind kind);
    /// <summary>Another way to save a game resource (the preview gets a button «Экспорт: …»).</summary>
    void AddExporter(PluginExporter exporter);
    /// <summary>A converter from an outside file into a file the game or the kit reads (menu «Плагины → Импорт: …»).</summary>
    void AddImporter(PluginImporter importer);
    /// <summary>A command (menu «Плагины → …»; the CLI runs it with <c>eck plugin-run</c>).</summary>
    void AddTool(PluginTool tool);
    /// <summary>A window of the editor (menu «Плагины → …»): the plugin builds its content (an Avalonia control).</summary>
    void AddEditor(PluginEditor editor);
    /// <summary>
    /// (API 3) A type of block for «Собрать скрипт из блоков»: its parameters, how it becomes script text and,
    /// optionally, how to recognise it in an existing script. <see cref="ScriptBlockType.Id"/> must be unique within
    /// the plugin; the kit names the plugin as the block's source.
    /// </summary>
    void AddScriptBlock(ScriptBlockType block);
}

/// <summary>
/// What the kit gives a plugin's code when it runs: the open game (may be null), the open project's folder (may be
/// null), the plugin's folder, the log and a way to show text to the user.
/// </summary>
public sealed class PluginContext
{
    public GameData? Game { get; init; }
    public string? ProjectFolder { get; init; }
    public required string PluginFolder { get; init; }
    /// <summary>A line into the kit's log (the editor's «Журнал», the CLI's output).</summary>
    public Action<string> Log { get; init; } = _ => { };
    /// <summary>Shows a text to the user (a window in the editor, the output in the CLI): title, text.</summary>
    public Action<string, string> ShowText { get; init; } = (_, _) => { };
    /// <summary>
    /// The level being edited (API 2): in the editor — the open start room or game level, in the CLI — the one named
    /// by <c>--level</c>; null — none.
    /// </summary>
    public PluginLevel? Level { get; init; }
}

/// <summary>
/// The level a plugin may change (API 2). Read <see cref="Document"/> freely; change it only inside
/// <see cref="Edit"/>: the changes become one edit of the editor (one Ctrl+Z, its text in «Правка»), the 3D view, the
/// list and the properties follow them; if the plugin's code throws, what it changed is taken back and the level is as
/// before. In the editor <see cref="Edit"/> runs on the editor's thread (a tool's code itself runs off it).
/// </summary>
public sealed class PluginLevel
{
    private readonly Action<Action> _onThread;
    private readonly Action<string, Action> _batch;
    private readonly Func<object, string?>? _names;
    private readonly Action<IReadOnlyList<object>>? _select;

    /// <param name="selection">The chosen records when the plugin was started (the active one last).</param>
    /// <param name="onThread">Runs an action where the document may be changed (the editor's thread); default — here.</param>
    /// <param name="batch">Makes the changes of an action one edit with a text; default — <see cref="LevelDocument.Batch"/>.</param>
    /// <param name="names">What the host calls a record; default — its kind and name in the file.</param>
    /// <param name="select">Chooses records in the host (the editor); default — nothing.</param>
    public PluginLevel(LevelDocument document, IReadOnlyList<object>? selection = null, Action<Action>? onThread = null,
        Action<string, Action>? batch = null, Func<object, string?>? names = null, Action<IReadOnlyList<object>>? select = null)
    {
        Document = document;
        Selection = selection ?? [];
        _onThread = onThread ?? (a => a());
        _batch = batch ?? document.Batch;
        _names = names;
        _select = select;
    }

    public LevelDocument Document { get; }
    /// <summary>The game's level this is («Resource.rpk/exanima01.rfc»).</summary>
    public AssetPath Source => Document.Source;
    /// <summary>The records chosen when the plugin was started, the active one last (empty — none).</summary>
    public IReadOnlyList<object> Selection { get; }

    /// <summary>All the records a plugin may move or remove: placements, object instances, creatures, lights.</summary>
    public IEnumerable<object> Records =>
        Document.Placements.Cast<object>().Concat(Document.Instances).Concat(Document.Creatures).Concat(Document.Lights);

    /// <summary>A record's name for the user (as the editor's list calls it).</summary>
    public string NameOf(object record) => _names?.Invoke(record) ?? record switch
    {
        RfcPlacement p => $"обстановка {p.Name.Text}",
        RfcObjectInstance i => $"объект №{Document.IndexOf(i)}",
        RfcCreature c => $"существо №{Document.IndexOf(c)}",
        RfcNode n => $"свет {n.Name.Text}",
        _ => record.ToString() ?? "?",
    };

    /// <summary>
    /// Changes the level as one edit named <paramref name="text"/>. True — something changed. If
    /// <paramref name="change"/> throws, its changes are taken back and the exception goes on to the caller.
    /// </summary>
    public bool Edit(string text, Action<LevelDocument> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var name = string.IsNullOrWhiteSpace(text) ? "Правка плагина" : text.Trim();
        bool changed = false;
        _onThread(() =>
        {
            int version = Document.Version;
            try
            {
                _batch(name, () => change(Document));
            }
            catch
            {
                if (Document.Version != version && Document.CanUndo)
                    Document.Undo();
                throw;
            }
            changed = Document.Version != version;
        });
        return changed;
    }

    /// <summary>Chooses these records in the editor (in the CLI — nothing).</summary>
    public void Select(IEnumerable<object> records)
    {
        var list = records.Where(Document.Contains).ToList();
        _onThread(() => _select?.Invoke(list));
    }
}

/// <summary>A resource kind: entries whose name ends with one of <paramref name="Extensions"/> (".pwr").</summary>
/// <param name="Describe">The resource's bytes → a text for the preview (it should not throw on odd data; if it
/// does, the preview says so).</param>
public sealed record PluginAssetKind(string Title, IReadOnlyList<string> Extensions, Func<byte[], string> Describe)
{
    public bool Matches(string entry) => Extensions.Any(e => entry.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Saves a game resource in another form.</summary>
/// <param name="FileExtension">The extension of the file it writes (".txt").</param>
/// <param name="Accepts">Which resources it can save (path, the kit's idea of its kind).</param>
/// <param name="Export">The resource → the file's bytes.</param>
public sealed record PluginExporter(string Title, string FileExtension, Func<AssetPath, AssetKind, bool> Accepts,
    Func<PluginContext, AssetPath, byte[]> Export);

/// <summary>Converts an outside file (<paramref name="Extensions"/>) into another file.</summary>
/// <param name="Import">The context and the outside file's path → the result to save.</param>
public sealed record PluginImporter(string Title, IReadOnlyList<string> Extensions, Func<PluginContext, string, PluginImportResult> Import);

/// <summary>What an importer made: a file name (suggested), its bytes and a note for the user.</summary>
public sealed record PluginImportResult(string FileName, byte[] Data, string? Note = null);

/// <summary>A command.</summary>
public sealed record PluginTool(string Title, Action<PluginContext> Run, string? Description = null);

/// <summary>A window: <paramref name="Create"/> returns its content (an Avalonia <c>Control</c> in the editor).</summary>
public sealed record PluginEditor(string Title, Func<PluginContext, object> Create, string? Description = null);
