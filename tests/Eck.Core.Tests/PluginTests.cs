using System.Text;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Plugins;

namespace Eck.Core.Tests;

/// <summary>The plugin system (spec §15): manifests, compatibility, requirements and order, loading the example plugin.</summary>
public sealed class PluginTests : IDisposable
{
    private const string Kit = "0.9.13";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "eck_plugins_" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
            // a loaded plugin's file may stay locked until the test process ends
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The example plugin as built for the tests (samples/HelloPlugin).</summary>
    private static string SampleDll()
    {
        var root = AppContext.BaseDirectory;
        for (var d = new DirectoryInfo(root); d != null; d = d.Parent)
        {
            var sample = Path.Combine(d.FullName, "samples", "HelloPlugin", "bin");
            if (!Directory.Exists(sample))
                continue;
            var dll = Directory.GetFiles(sample, "HelloPlugin.dll", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (dll != null)
                return dll;
        }
        throw new FileNotFoundException("samples/HelloPlugin не собран");
    }

    /// <summary>A plugin folder with the example's assembly and the given manifest.</summary>
    private void Plugin(string folder, string id, string version = "1.0.0", string kit = Kit, int api = PluginApi.Version,
        PluginRequirement[]? requires = null, byte[]? assembly = null)
    {
        var dir = Path.Combine(_dir, folder);
        Directory.CreateDirectory(dir);
        if (assembly != null)
            File.WriteAllBytes(Path.Combine(dir, "HelloPlugin.dll"), assembly);
        else
            File.Copy(SampleDll(), Path.Combine(dir, "HelloPlugin.dll"), true);
        var manifest = new PluginManifest
        {
            Id = id, Name = id, Version = version, Api = api, Kit = kit, Assembly = "HelloPlugin.dll",
            Requires = requires?.ToList() ?? [],
        };
        File.WriteAllText(Path.Combine(dir, PluginManifest.FileName), manifest.ToJson());
    }

    private PluginState Of(PluginHost host, string folder) => host.Plugins.Single(p => Path.GetFileName(p.Folder) == folder);

    [Fact]
    public void Manifest_problems_name_what_is_wrong()
    {
        var ok = new PluginManifest { Id = "hello", Name = "Привет", Version = "1.0", Api = 1, Kit = "0.9.13", Assembly = "Hello.dll" };
        Assert.Empty(ok.Problems(Kit));
        Assert.Contains((ok with { Id = "Hello World" }).Problems(Kit), p => p.Contains("id"));
        Assert.Empty((ok with { Api = 2 }).Problems(Kit));
        Assert.Empty((ok with { Api = 3 }).Problems(Kit));
        Assert.Contains((ok with { Api = 4 }).Problems(Kit), p => p.Contains("обновите комплект"));
        Assert.Contains((ok with { Api = 0 }).Problems(Kit), p => p.Contains("новая версия плагина"));
        Assert.Contains((ok with { Kit = "0.10" }).Problems(Kit), p => p.Contains("0.10 или новее"));
        Assert.Contains((ok with { KitMax = "0.9.12" }).Problems(Kit), p => p.Contains("до 0.9.12"));
        Assert.Contains((ok with { Assembly = "..\\x.dll" }).Problems(Kit), p => p.Contains("сборка"));
        Assert.Contains((ok with { Requires = [new("hello")] }).Problems(Kit), p => p.Contains("сам себя"));
        // json both ways, comments and any case allowed
        var read = PluginManifest.Parse("{ // a comment\n \"ID\": \"hello\", \"version\": \"1.0\", \"api\": 1, \"assembly\": \"Hello.dll\", " +
                                        "\"requires\": [ { \"id\": \"other\", \"version\": \"2\" } ], }");
        Assert.Equal("hello", read.Id);
        Assert.Equal("2", read.Requires.Single().Version);
        Assert.Equal(ok, PluginManifest.Parse(ok.ToJson()) with { Requires = ok.Requires });
    }

    [Fact]
    public void The_example_plugin_loads_and_everything_it_adds_works()
    {
        Plugin("hello", "hello");
        var host = PluginHost.Load(_dir, Kit);
        var state = Of(host, "hello");
        Assert.True(state.Status == PluginStatus.Loaded, state.Reason);
        Assert.Equal("виды ресурсов: 1, экспорт: 1, импорт: 1, инструменты: 2, окна: 1, блоки скрипта: 1", state.Contributes);

        // the resource kind describes bytes
        var kind = host.AssetKinds.Single().Item;
        Assert.True(kind.Matches("narrator.rcd"));
        Assert.Contains("Narrator", kind.Describe(Encoding.ASCII.GetBytes("\u0001\u0002Narrator\0Here lies")));
        // the exporter takes anything; the importer converts an outside file
        Assert.True(host.Exporters.Single().Item.Accepts(new AssetPath("Resource.rpk", "x.rfc"), AssetKind.Model));
        var outside = Path.Combine(_dir, "data.bin");
        File.WriteAllBytes(outside, [0x41, 0x42, 0x43]);
        var context = new PluginContext { PluginFolder = state.Folder };
        var made = host.Importers.Single().Item.Import(context, outside);
        Assert.Equal("data.bin.hex.txt", made.FileName);
        Assert.Contains("41 42 43", Encoding.UTF8.GetString(made.Data));
        // the tool runs without a game and says so
        string? shown = null;
        host.Tools.Single(t => t.Item.Title == "Сводка пакетов игры").Item.Run(new PluginContext { PluginFolder = state.Folder, ShowText = (_, text) => shown = text });
        Assert.Equal("Игра не открыта.", shown);
        // the level tool (API 2) without a level says what it needs
        host.Tools.Single(t => t.Item.Title == "Выровнять выбранные по высоте").Item
            .Run(new PluginContext { PluginFolder = state.Folder, ShowText = (_, text) => shown = text });
        Assert.StartsWith("Откройте уровень для правки", shown);
        // the editor is there (its window needs the editor; built in the editor's self-test)
        Assert.Equal("Заметки", host.Editors.Single().Item.Title);
        // (API 3) the script block: named after the plugin, builds its statement, and takes it back from a script
        var block = host.ScriptBlocks.Single().Item;
        Assert.Equal("hello:concern", block.Id);
        Assert.Equal(state.Title, block.Source);
        var built = ScriptBlocks.Build([new ScriptBlock(block)]);
        Assert.Equal("Actor.AddConcern(10);", built.Script);
        Assert.Empty(built.Problems);
        var split = ScriptBlocks.Split("CheckpointSave(1); Actor.AddConcern(25);", [block]);
        Assert.Equal(["checkpoint", "hello:concern"], split.Select(b => b.Type.Id));
        Assert.Equal("25", split[1].Values["amount"]);
    }

    [Fact]
    public void Requirements_order_the_plugins_and_skip_what_cannot_load()
    {
        Plugin("a_needs_z", "needs-z", requires: [new("zed", "1.0")]);
        Plugin("z_zed", "zed", version: "1.2");
        Plugin("b_needs_new", "needs-new", requires: [new("zed", "2.0")]);
        Plugin("c_needs_missing", "needs-missing", requires: [new("nobody")]);
        Plugin("d_chain", "chain", requires: [new("needs-missing")]);
        Plugin("e_ring1", "ring1", requires: [new("ring2")]);
        Plugin("f_ring2", "ring2", requires: [new("ring1")]);
        Plugin("g_dup", "dup");
        Plugin("h_dup", "dup");
        Plugin("_off", "off");
        Plugin("i_old_api", "old-api", api: 0);
        Plugin("j_new_kit", "new-kit", kit: "1.0");
        Plugin("k_broken", "broken", assembly: Encoding.ASCII.GetBytes("not an assembly"));
        Plugin("l_needs_broken", "needs-broken", requires: [new("broken")]);

        var host = PluginHost.Load(_dir, Kit);
        string Show() => string.Join("\n", host.Plugins.Select(p => $"{Path.GetFileName(p.Folder)}: {p.Status} {p.Reason}"));
        Assert.True(Of(host, "z_zed").Status == PluginStatus.Loaded, Show());
        Assert.True(Of(host, "a_needs_z").Status == PluginStatus.Loaded, Show());
        Assert.Contains("версии 2.0 или новее (есть 1.2)", Of(host, "b_needs_new").Reason);
        Assert.Contains("«nobody» — его нет", Of(host, "c_needs_missing").Reason);
        Assert.Equal(PluginStatus.Skipped, Of(host, "d_chain").Status);
        Assert.Contains("по кругу", Of(host, "e_ring1").Reason);
        Assert.Contains("по кругу", Of(host, "f_ring2").Reason);
        Assert.Contains("оставьте одну", Of(host, "g_dup").Reason);
        Assert.Contains("оставьте одну", Of(host, "h_dup").Reason);
        Assert.Equal(PluginStatus.Off, Of(host, "_off").Status);
        Assert.Contains("новая версия плагина", Of(host, "i_old_api").Reason);
        Assert.Contains("1.0 или новее", Of(host, "j_new_kit").Reason);
        Assert.Equal(PluginStatus.Failed, Of(host, "k_broken").Status);
        Assert.Equal(PluginStatus.Skipped, Of(host, "l_needs_broken").Status);
        Assert.Equal(2, host.Loaded);
        // the required plugin loaded first: its tool comes first
        Assert.Equal(["zed", "needs-z"], host.Tools.Select(t => t.Plugin.Manifest!.Id).Distinct().ToArray());
        // plugins off: found, none loaded
        var off = PluginHost.Load(_dir, Kit, enabled: false);
        Assert.All(off.Plugins.Where(p => p.Manifest != null), p => Assert.Equal(PluginStatus.Off, p.Status));
        Assert.Empty(off.Tools);
    }
}
