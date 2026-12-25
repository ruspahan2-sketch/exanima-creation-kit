using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Plugins;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// Plugins of the editor (spec §15, 0.9.13): loaded from <c>userdata/plugins</c> when the editor starts; menu «Плагины»
/// with the list (what loads, what each adds, why the others do not), the plugins' tools, windows and importers; their
/// resource kinds and exporters live in the resource preview.
/// </summary>
public sealed partial class MainWindow
{
    private PluginHost _plugins = PluginHost.Empty("");

    public PluginHost Plugins => _plugins;
    public static string PluginsFolder => Path.Combine(AppPaths.DataDir, "plugins");

    /// <summary>Text the plugins showed last (the self-test reads it): title, text.</summary>
    public (string Title, string Text)? LastPluginText { get; private set; }

    private void LoadPlugins()
    {
        try
        {
            Directory.CreateDirectory(PluginsFolder);
            var readme = Path.Combine(PluginsFolder, "ПРОЧТИ.txt");
            if (!File.Exists(readme))
                File.WriteAllText(readme, PluginReadme, new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("plugins", $"Папка плагинов {PluginsFolder}: {ex.Message}");
        }
        _plugins = PluginHost.Load(PluginsFolder, KitInfo.Version, _settings.PluginsEnabled);
        _preview.Plugins = _plugins;
        _preview.PluginContextFor = PluginContextFor;
        if (_plugins.Plugins.Count > 0)
            Log.Info("plugins", $"Плагинов: {_plugins.Plugins.Count}, загружено {_plugins.Loaded} ({PluginsFolder})");
    }

    private const string PluginReadme =
        "Плагины Exanima Creation Kit\r\n\r\n" +
        "Каждый плагин — своя папка здесь: plugin.json и сборка .NET 8 (.dll). Редактор загружает их при запуске;\r\n" +
        "список, причины, по которым плагин не загрузился, и его команды — в меню «Плагины».\r\n" +
        "Папка, имя которой начинается с «_», выключена. Ставьте только плагины, которым доверяете: это программы.\r\n" +
        "Как написать свой — sdk\\ПРОЧТИ.txt рядом с редактором и пример sdk\\HelloPlugin.\r\n";

    private void SetStatus(string text) => _status.Text = text;

    private PluginContext PluginContextFor(PluginState plugin) => new()
    {
        Game = _game,
        ProjectFolder = _project?.Directory,
        PluginFolder = plugin.Folder,
        Log = line => Log.Info("plugin:" + (plugin.Manifest?.Id ?? "?"), line),
        ShowText = (title, text) => Dispatcher.UIThread.Post(() => ShowPluginText(title, text)),
        Level = _doc is { } doc ? PluginLevelFor(plugin, doc) : null,
    };

    /// <summary>
    /// The open level for a plugin (API 2): its edits run on the editor's thread as one edit of the document named
    /// «плагин: текст» (one Ctrl+Z); a level closed while the plugin works is not changed.
    /// </summary>
    private PluginLevel PluginLevelFor(PluginState plugin, LevelDocument doc) => new(doc, SelectedRecords,
        onThread: action =>
        {
            if (Dispatcher.UIThread.CheckAccess())
                action();
            else
                Dispatcher.UIThread.Invoke(action);
        },
        batch: (text, body) =>
        {
            if (!ReferenceEquals(doc, _doc))
                throw new InvalidOperationException("Уровень закрыли, пока плагин работал, — его правка не сделана.");
            _view.EndTool(true);
            ManyEdits(doc, $"{plugin.Title}: {text}", body);
            Log.Info("plugin:" + (plugin.Manifest?.Id ?? "?"), $"правка уровня {doc.Source}: {text}");
        },
        names: NameOfRecord,
        select: records =>
        {
            if (ReferenceEquals(doc, _doc))
                SetSelection(records.Select(r => EntryOfRecord(r) ?? r).ToList());
        });

    private MenuItem PluginsMenu()
    {
        var items = new List<Control>
        {
            Ui.Item("Плагины…", () => ShowPluginsWindow()),
            Ui.Item("Открыть папку плагинов", () => OpenFolder(PluginsFolder)),
        };
        if (_plugins.Tools.Count + _plugins.Editors.Count + _plugins.Importers.Count > 0)
            items.Add(new Separator());
        foreach (var c in _plugins.Tools)
        {
            var item = Ui.Item(c.Item.Title, () => _ = RunPluginTool(c));
            if (c.Item.Description != null)
                ToolTip.SetTip(item, $"{c.Item.Description} (плагин «{c.Plugin.Title}»)");
            items.Add(item);
        }
        foreach (var c in _plugins.Editors)
        {
            var item = Ui.Item(c.Item.Title + "…", () => OpenPluginEditor(c));
            if (c.Item.Description != null)
                ToolTip.SetTip(item, $"{c.Item.Description} (плагин «{c.Plugin.Title}»)");
            items.Add(item);
        }
        foreach (var c in _plugins.Importers)
            items.Add(Ui.Item("Импорт: " + c.Item.Title + "…", () => _ = RunPluginImport(c)));
        return Ui.Menu("Плагины", items.ToArray());
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("plugins", $"Папка {folder} не открылась: {ex.Message}");
        }
    }

    /// <summary>A plugin's tool: its code runs off the UI thread; what it throws goes into the log and a message.</summary>
    public async Task<bool> RunPluginTool(Contribution<PluginTool> tool)
    {
        var context = PluginContextFor(tool.Plugin);
        SetStatus($"Плагин «{tool.Plugin.Title}»: {tool.Item.Title}…");
        try
        {
            await Task.Run(() => tool.Item.Run(context));
            SetStatus($"Плагин «{tool.Plugin.Title}»: «{tool.Item.Title}» выполнен");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("plugins", $"{tool.Plugin.Title}, «{tool.Item.Title}»", ex);
            SetStatus($"Плагин «{tool.Plugin.Title}» упал: {ex.Message}");
            ShowPluginText($"Ошибка плагина «{tool.Plugin.Title}»", $"«{tool.Item.Title}»: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>A plugin's window: its content in a window of the editor.</summary>
    public Window? OpenPluginEditor(Contribution<PluginEditor> editor, bool show = true)
    {
        object content;
        try
        {
            content = editor.Item.Create(PluginContextFor(editor.Plugin));
        }
        catch (Exception ex)
        {
            Log.Error("plugins", $"{editor.Plugin.Title}, окно «{editor.Item.Title}»", ex);
            ShowPluginText($"Ошибка плагина «{editor.Plugin.Title}»", $"Окно «{editor.Item.Title}» не построилось: {ex.Message}");
            return null;
        }
        var body = content as Control ?? Ui.Text($"Плагин вернул не элемент окна ({content?.GetType().Name ?? "null"}).", 13, Ui.Bad);
        var w = new Window
        {
            Title = $"{editor.Item.Title} — плагин «{editor.Plugin.Title}»",
            Width = 640,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
            Content = new Border { Padding = new Thickness(12), Child = body },
        };
        if (show)
            Ui.Quiet(w).Show(this);
        return w;
    }

    /// <summary>An importer: the outside file and where to save are asked (or given: the self-test).</summary>
    public async Task<string?> RunPluginImport(Contribution<PluginImporter> importer, string? from = null, string? to = null)
    {
        var storage = StorageProvider;
        if (from == null)
        {
            var patterns = importer.Item.Extensions.Contains("*") ? new[] { "*" } : importer.Item.Extensions.Select(e => "*" + e).ToArray();
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Tongue.T($"Импорт: {importer.Item.Title}"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(Tongue.T(importer.Item.Title)) { Patterns = patterns }],
            });
            from = files.FirstOrDefault()?.TryGetLocalPath();
            if (from == null)
                return null;
        }
        PluginImportResult made;
        try
        {
            var context = PluginContextFor(importer.Plugin);
            made = await Task.Run(() => importer.Item.Import(context, from));
        }
        catch (Exception ex)
        {
            Log.Error("plugins", $"{importer.Plugin.Title}, импорт «{importer.Item.Title}»", ex);
            ShowPluginText($"Ошибка плагина «{importer.Plugin.Title}»", $"Импорт «{importer.Item.Title}» не удался: {ex.Message}");
            return null;
        }
        if (to == null)
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Tongue.T($"Куда сохранить: {importer.Item.Title}"),
                SuggestedFileName = Path.GetFileName(made.FileName),
                DefaultExtension = Path.GetExtension(made.FileName).TrimStart('.'),
            });
            to = file?.TryGetLocalPath();
            if (to == null)
                return null;
        }
        await File.WriteAllBytesAsync(to, made.Data);
        SetStatus($"Импорт «{importer.Item.Title}»: {to} ({made.Data.Length:N0} байт){(made.Note != null ? " — " + made.Note : "")}");
        Log.Info("plugins", $"{importer.Plugin.Title}, импорт «{importer.Item.Title}»: {from} → {to}");
        return to;
    }

    private void ShowPluginText(string title, string text)
    {
        LastPluginText = (title, text);
        if (Program.SelfTestDir != null)
            return;
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas, Courier New, monospace"), FontSize = 12,
        };
        var w = new Window
        {
            Title = title,
            Width = 820,
            Height = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
            Content = new Border { Padding = new Thickness(10), Child = box },
        };
        Ui.Quiet(w).Show(this);
    }

    /// <summary>«Плагины…»: every plugin folder with its state, what it adds or why it did not load.</summary>
    public Window ShowPluginsWindow(bool show = true)
    {
        var list = new StackPanel { Spacing = 10 };
        list.Children.Add(Ui.Text($"Папка: {PluginsFolder}. API плагинов {PluginApi.Version}, комплект {KitInfo.Version}. " +
                                  "Плагины загружаются при запуске редактора: после изменений перезапустите его.", 12, Ui.Dim));
        if (_plugins.Plugins.Count == 0)
            list.Children.Add(Ui.Text("Плагинов нет. Пример — sdk\\HelloPlugin рядом с редактором: скопируйте его папку plugin в папку плагинов " +
                                      "под именем hello и перезапустите редактор.", 13));
        foreach (var p in _plugins.Plugins)
        {
            var (state, colour) = p.Status switch
            {
                PluginStatus.Loaded => ("загружен", Ui.Accent),
                PluginStatus.Skipped => ("не загружен", Ui.Bad),
                PluginStatus.Failed => ("ошибка", Ui.Bad),
                PluginStatus.Off => ("выключен", Ui.Dim),
                _ => ("?", Ui.Dim),
            };
            var m = p.Manifest;
            var lines = new List<Control>
            {
                Ui.Text($"{p.Title} — {state}", 14, colour, FontWeight.SemiBold),
            };
            if (m?.Description is { Length: > 0 } d)
                lines.Add(Ui.Text(d, 12));
            lines.Add(Ui.Text(p.Status == PluginStatus.Loaded ? "Добавляет: " + p.Contributes : p.Reason, 12, p.Status == PluginStatus.Loaded ? Ui.Dim : colour));
            var facts = new List<string> { $"папка {Path.GetFileName(p.Folder)}" };
            if (m != null)
            {
                facts.Add($"id {m.Id}");
                if (m.Author is { Length: > 0 } a)
                    facts.Add($"автор {a}");
                facts.Add($"API {m.Api}");
                if (m.Kit != null)
                    facts.Add($"комплект от {m.Kit}" + (m.KitMax != null ? $" до {m.KitMax}" : ""));
                if (m.Requires.Count > 0)
                    facts.Add("требует " + string.Join(", ", m.Requires.Select(r => r.Id + (r.Version != null ? " " + r.Version : ""))));
            }
            lines.Add(Ui.Text(string.Join(" · ", facts), 11, Ui.Dim));
            foreach (var t in lines.OfType<TextBlock>())
                t.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(new Border
            {
                Padding = new Thickness(10, 6),
                BorderBrush = Ui.Dim,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = Ui.Column(3, lines.ToArray()),
            });
        }
        var enabled = new CheckBox { Content = "Загружать плагины при запуске", IsChecked = _settings.PluginsEnabled };
        enabled.IsCheckedChanged += (_, _) =>
        {
            _settings.PluginsEnabled = enabled.IsChecked == true;
            SaveSettings();
        };
        ToolTip.SetTip(enabled, "Снимите, если плагин мешает работе: со следующего запуска редактор не загрузит ни одного");
        var w = new Window
        {
            Title = "Плагины",
            Width = 720,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        var buttons = Ui.Row(Ui.Button("Открыть папку плагинов", () => OpenFolder(PluginsFolder)), Ui.Button("Закрыть", () => w.Close()));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var dock = new DockPanel { Margin = new Thickness(14) };
        var bottom = Ui.Column(8, enabled, buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = list });
        w.Content = dock;
        if (show)
            Ui.Quiet(w).ShowDialog(this);
        return w;
    }
}
