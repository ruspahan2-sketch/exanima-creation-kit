using System.Text;
using Avalonia.Controls;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Plugins;

namespace HelloPlugin;

/// <summary>
/// An example plugin: one of each thing the plugin API offers (1: resource kind, exporter, importer, tool, window;
/// 2: a tool that changes the level being edited; 3: a block type for «Собрать скрипт из блоков»). The kit finds this
/// class by <see cref="IEckPlugin"/> and calls
/// <see cref="Register"/> once.
/// </summary>
public sealed class Plugin : IEckPlugin
{
    public void Register(IPluginRegistry registry)
    {
        // 1. a resource kind: the game's dialogue file narrator.rcd — its readable strings in the preview
        registry.AddAssetKind(new PluginAssetKind("Реплики (.rcd)", [".rcd"], Strings));

        // 2. an exporter: any resource as a hex dump
        registry.AddExporter(new PluginExporter("Байты в HEX (.txt)", ".txt", (_, _) => true,
            (context, path) => Encoding.UTF8.GetBytes(Hex(context.Game!.Read(path), path.ToString()))));

        // 3. an importer (converter): an outside file into a hex dump next to it
        registry.AddImporter(new PluginImporter("Любой файл → HEX (.txt)", ["*"],
            (_, file) => new PluginImportResult(Path.GetFileName(file) + ".hex.txt",
                Encoding.UTF8.GetBytes(Hex(File.ReadAllBytes(file), Path.GetFileName(file))), "Первые 64 КБ файла в шестнадцатеричном виде.")));

        // 4. a tool: how many resources of each kind each package of the game holds
        registry.AddTool(new PluginTool("Сводка пакетов игры", context =>
        {
            if (context.Game is not { } game)
            {
                context.ShowText("Сводка пакетов игры", "Игра не открыта.");
                return;
            }
            var text = new StringBuilder();
            foreach (var package in game.PackageNames)
            {
                var archive = game.Package(package);
                var kinds = archive.Entries.GroupBy(e => Path.GetExtension(e.Name).ToLowerInvariant())
                    .OrderByDescending(g => g.Count()).Select(g => $"{(g.Key.Length > 0 ? g.Key : "без расширения")} {g.Count()}");
                text.AppendLine($"{package}: {archive.Entries.Count} — {string.Join(", ", kinds.Take(6))}");
            }
            context.Log($"сводка: {game.PackageNames.Count} пакетов");
            context.ShowText("Сводка пакетов игры", text.ToString());
        }, "Сколько ресурсов каждого вида в каждом пакете игры"));

        // 5. an editor window: notes kept in the plugin's folder
        registry.AddEditor(new PluginEditor("Заметки", context =>
        {
            var file = Path.Combine(context.PluginFolder, "notes.txt");
            var box = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                MinHeight = 200,
                MinWidth = 360,
                Text = File.Exists(file) ? File.ReadAllText(file) : "",
                PlaceholderText = "Заметки сохраняются сами (notes.txt в папке плагина)",
            };
            box.TextChanged += (_, _) => File.WriteAllText(file, box.Text ?? "");
            return box;
        }, "Окно с заметками, которые плагин хранит у себя"));

        // 6. (API 2) the level being edited: the chosen objects at the height of the last chosen, as one edit (Ctrl+Z)
        registry.AddTool(new PluginTool(AlignTitle, AlignHeights,
            "Ставит выбранные объекты уровня на высоту последнего выбранного; одна правка — Ctrl + Z возвращает"));

        // 7. (API 3) a block type for a trigger's script: a statement the kit's own blocks do not know, with a parser so
        // an existing script with it opens as this block
        registry.AddScriptBlock(new ScriptBlockType("concern", "Встревожить актёра",
            [new ScriptParam("amount", "Насколько", ScriptParamKind.Number, "10", Help: "целое число")],
            values => $"Actor.AddConcern({values["amount"]});",
            "Actor.AddConcern(n) — метод игры (имя есть в игре); что именно он меняет, не проверено. Пример блока из плагина.",
            Parse: statement => Concern.Match(statement) is { Success: true } m
                ? new Dictionary<string, string> { ["amount"] = m.Groups[1].Value }
                : null));
    }

    private static readonly System.Text.RegularExpressions.Regex Concern = new(@"^Actor\.AddConcern\((-?\d+)\);$");

    private const string AlignTitle = "Выровнять выбранные по высоте";

    private static void AlignHeights(PluginContext context)
    {
        if (context.Level is not { } level)
        {
            context.ShowText(AlignTitle, "Откройте уровень для правки: стартовую комнату или уровень игры (в командной строке — --level).");
            return;
        }
        if (level.Selection.Count < 2)
        {
            context.ShowText(AlignTitle, "Выберите хотя бы два объекта (Shift + щелчок или рамка): последний выбранный — образец высоты.");
            return;
        }
        int moved = 0;
        float height = 0;
        // the level is read and changed inside Edit: on the editor's thread, as one edit
        level.Edit("выровнять по высоте", doc =>
        {
            height = LevelDocument.MatrixOf(level.Selection[^1]).Translation.Y;
            foreach (var record in level.Selection.Take(level.Selection.Count - 1).Where(doc.Contains))
            {
                var m = LevelDocument.MatrixOf(record);
                if (Math.Abs(m.Translation.Y - height) < 0.01f)
                    continue;
                m.Translation = m.Translation with { Y = height };
                doc.Move(record, m);
                moved++;
            }
        });
        context.Log(moved == 0 ? "все выбранные уже на одной высоте" : $"на высоту {height:0} см поставлено: {moved}");
    }

    /// <summary>Runs of 4+ readable characters (ASCII) of a file.</summary>
    private static string Strings(byte[] data)
    {
        var list = new List<string>();
        var run = new StringBuilder();
        foreach (byte b in data.Append((byte)0))
        {
            if (b is >= 32 and < 127)
            {
                run.Append((char)b);
                continue;
            }
            if (run.Length >= 4)
                list.Add(run.ToString());
            run.Clear();
        }
        return $"{data.Length} байт, строк {list.Count}:\n" + string.Join("\n", list.Take(200));
    }

    private static string Hex(byte[] data, string title)
    {
        var text = new StringBuilder($"{title}: {data.Length} байт\n");
        int n = Math.Min(data.Length, 65536);
        for (int i = 0; i < n; i += 16)
        {
            var row = data.AsSpan(i, Math.Min(16, n - i));
            text.Append($"{i:x8}  ");
            foreach (var b in row)
                text.Append($"{b:x2} ");
            text.Append(' ', (16 - row.Length) * 3).Append(' ');
            foreach (var b in row)
                text.Append(b is >= 32 and < 127 ? (char)b : '.');
            text.Append('\n');
        }
        return text.ToString();
    }
}
