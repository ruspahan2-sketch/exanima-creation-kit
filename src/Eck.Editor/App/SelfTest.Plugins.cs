using System.Numerics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Levels;
using Eck.Core.Plugins;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Plugins (spec §15, 0.9.13): the example plugin is put into the self-test's plugin folder before the editor starts
/// (<see cref="SeedPlugins"/>); the checks run each thing it adds the way a user would reach it.
/// </summary>
public sealed partial class SelfTest
{
    /// <summary>
    /// Copies the example plugin (dist: sdk\HelloPlugin\plugin; sources: samples\HelloPlugin\bin) into
    /// <c>userdata\plugins\hello</c> of a self-test run, plus a plugin that needs a missing one (it must not load).
    /// </summary>
    public static void SeedPlugins(string dataDir)
    {
        var from = new[]
            {
                Path.Combine(AppPaths.ExeDir, "sdk", "HelloPlugin", "plugin"),
                AppPaths.RepositoryRoot() is { } repo ? Path.Combine(repo, "samples", "HelloPlugin", "bin", "Release", "net8.0") : "",
                AppPaths.RepositoryRoot() is { } repo2 ? Path.Combine(repo2, "samples", "HelloPlugin", "bin", "Debug", "net8.0") : "",
            }
            .FirstOrDefault(d => d.Length > 0 && File.Exists(Path.Combine(d, "HelloPlugin.dll")) && File.Exists(Path.Combine(d, PluginManifest.FileName)));
        if (from == null)
            return;
        var to = Path.Combine(dataDir, "plugins", "hello");
        Directory.CreateDirectory(to);
        foreach (var name in new[] { "HelloPlugin.dll", PluginManifest.FileName })
            File.Copy(Path.Combine(from, name), Path.Combine(to, name), true);
        var needy = Path.Combine(dataDir, "plugins", "needs-missing");
        Directory.CreateDirectory(needy);
        File.Copy(Path.Combine(from, "HelloPlugin.dll"), Path.Combine(needy, "HelloPlugin.dll"), true);
        var manifest = PluginManifest.Parse(File.ReadAllText(Path.Combine(from, PluginManifest.FileName))) with
        {
            Id = "needs-missing", Name = "Требует отсутствующий", Requires = [new PluginRequirement("nobody", "1.0")],
        };
        File.WriteAllText(Path.Combine(needy, PluginManifest.FileName), manifest.ToJson());
    }

    private async Task PluginChecks()
    {
        var host = _window.Plugins;
        var hello = host.Plugins.FirstOrDefault(p => p.Manifest?.Id == "hello");
        var needy = host.Plugins.FirstOrDefault(p => p.Manifest?.Id == "needs-missing");
        if (hello == null)
        {
            Check("плагины: пример загружен из папки плагинов", false, $"примера нет в {MainWindow.PluginsFolder} (сборка без sdk?)");
            return;
        }
        var menu = _window.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(m => m.Header as string == "Плагины");
        var headers = menu?.Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToList() ?? [];
        Check("плагины: пример загружен, в меню «Плагины» его инструмент, окно и импорт; плагин без нужного — не загружен",
            hello.Status == PluginStatus.Loaded && headers.Contains("Сводка пакетов игры") && headers.Contains("Заметки…") &&
            headers.Any(h => h.StartsWith("Импорт: ")) && needy is { Status: PluginStatus.Skipped } && needy.Reason.Contains("nobody"),
            $"{hello.Title}: {hello.Status}, {hello.Contributes}; меню: {string.Join(", ", headers)}; " +
            $"второй: {needy?.Status} — {needy?.Reason}");

        // the tool: runs off the UI thread with the open game
        var tool = host.Tools.FirstOrDefault(t => t.Item.Title == "Сводка пакетов игры");
        bool ran = tool != null && await _window.RunPluginTool(tool);
        var shown = _window.LastPluginText;
        Check("плагины: инструмент выполняется с открытой игрой", ran && shown?.Title == "Сводка пакетов игры" && shown.Value.Text.Contains("Resource.rpk"),
            shown == null ? "ничего не показал" : $"«{shown.Value.Title}»: {shown.Value.Text.Split('\n').FirstOrDefault()}");

        // the window: built from the plugin's control
        var editor = host.Editors.FirstOrDefault();
        var window = editor != null ? _window.OpenPluginEditor(editor, show: false) : null;
        bool built = window?.Content is Avalonia.Controls.Border { Child: TextBox };
        Check("плагины: окно плагина строится (его элемент — в окне редактора)", built, window?.Title ?? "окна нет");

        // the importer: an outside file → the plugin's file
        var importer = host.Importers.FirstOrDefault();
        var outside = Path.Combine(_dir, "plugin_import.bin");
        File.WriteAllBytes(outside, [0x45, 0x43, 0x4B]);
        var saved = importer != null ? await _window.RunPluginImport(importer, outside, Path.Combine(_dir, "plugin_import.txt")) : null;
        var importedText = saved != null && File.Exists(saved) ? File.ReadAllText(saved) : "";
        Check("плагины: импорт через плагин сохраняет его файл", importedText.Contains("45 43 4b"), saved ?? "не сохранён");

        // the resource preview: the plugin's resource kind and its export button
        _window.ShowAssets();
        var rcd = await Preview(null, null, "narrator");
        await Until(() => _window.Preview.InfoLines.Any(l => l.Contains("— плагин")), 10);
        var lines = _window.Preview.InfoLines.ToList();
        var button = _window.Preview.PluginButtons.FirstOrDefault(b => (b.Content as string)?.StartsWith("Экспорт: Байты в HEX") == true);
        Check("плагины: просмотр ресурса — описание плагина и кнопка его экспорта",
            rcd != null && lines.Any(l => l.StartsWith("Реплики (.rcd) — плагин")) && lines.Any(l => l.Contains("Narrator")) && button != null,
            $"{rcd?.Path}: {string.Join(" | ", lines.Where(l => l.Contains("плагин") || l.Contains("Narrator")).Take(3))}; кнопок плагинов {_window.Preview.PluginButtons.Count()}");
        var exporter = host.Exporters.FirstOrDefault();
        var exported = exporter != null && rcd != null
            ? await _window.Preview.PluginExportAsync(exporter.Plugin, exporter.Item, Path.Combine(_dir, "plugin_export.txt"))
            : null;
        var exportedText = exported != null && File.Exists(exported) ? File.ReadAllText(exported) : "";
        Check("плагины: экспорт через плагин пишет файл", exportedText.StartsWith("Resource.rpk/narrator.rcd") && exportedText.Contains("4e 61 72 72"),
            exported ?? "не сохранён");

        // the list window
        var list = _window.ShowPluginsWindow(show: false);
        var texts = list.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Check("плагины: окно «Плагины» — оба, с состоянием и причиной", texts.Any(t => t.Contains("Пример плагина 1.2.0 — загружен")) &&
                                                                       texts.Any(t => t.Contains("нужен плагин «nobody»")),
            string.Join(" | ", texts.Where(t => t.Contains(" — ")).Take(4)));
    }

    /// <summary>
    /// API 2 (0.9.29): the example plugin's «Выровнять выбранные по высоте» in the start room — a thing lifted by 40 cm
    /// goes back to the height of the last chosen as one edit named after the plugin; Ctrl+Z returns it.
    /// </summary>
    private async Task PluginLevelChecks()
    {
        var tool = _window.Plugins.Tools.FirstOrDefault(t => t.Item.Title == "Выровнять выбранные по высоте");
        if (tool == null || !_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("плагины (API 2): правка открытого уровня", false, tool == null ? "инструмента примера нет" : "стартовая комната не открыта");
            return;
        }
        var things = _window.LevelRows.Keys.OfType<LevelObject>()
            .Where(o => doc.Contains(o.Instance) && o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true).Take(2).ToList();
        if (things.Count < 2)
        {
            Check("плагины (API 2): правка открытого уровня", false, "в комнате меньше двух вещей");
            return;
        }
        var a = things[0].Instance;
        var b = things[1].Instance;
        float y0 = LevelDocument.MatrixOf(a).Translation.Y, target = LevelDocument.MatrixOf(b).Translation.Y;
        var lifted = LevelDocument.MatrixOf(a);
        lifted.Translation += new Vector3(0, 40, 0);
        doc.Move(a, lifted, "самопроверка: поднять");
        int edits = doc.Edits;
        _window.SetSelection([things[0], things[1]]);
        await Frames(1);
        // the model in the view: moves the way the record does
        var item = _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, things[0]));
        float itemLifted = item?.World.Translation.Y ?? float.NaN;
        bool ran = await _window.RunPluginTool(tool);
        await Frames(1);
        float after = LevelDocument.MatrixOf(a).Translation.Y;
        string undo = doc.UndoText ?? "";
        int edits1 = doc.Edits;
        float itemAfter = _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, things[0]))?.World.Translation.Y ?? float.NaN;
        bool drawn = Math.Abs(itemAfter - itemLifted) > 1e-3f && Math.Sign(itemAfter - itemLifted) == Math.Sign(target - (y0 + 40));
        _window.UndoEdit();
        float back = LevelDocument.MatrixOf(a).Translation.Y;
        _window.UndoEdit();
        float start = LevelDocument.MatrixOf(a).Translation.Y;
        _window.Select(null);
        Check("плагины (API 2): инструмент правит открытый уровень — одна правка с именем плагина, вид следует, Ctrl + Z возвращает",
            ran && Math.Abs(after - target) < 0.01f && edits1 == edits + 1 && undo.StartsWith("Пример плагина") && undo.EndsWith("выровнять по высоте") &&
            drawn && Math.Abs(back - (y0 + 40)) < 0.01f && Math.Abs(start - y0) < 0.01f,
            $"высота {y0:0.#} → поднята {y0 + 40:0.#} → плагин {after:0.#} (образец {target:0.#}); в «Правка»: «{undo}»; модель в виде на месте: {drawn}; " +
            $"Ctrl + Z — {back:0.#}, ещё раз — {start:0.#}");
    }
}
