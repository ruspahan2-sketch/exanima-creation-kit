using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Mods;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>A wish about the game that the project remembers: bars of health, the Russian words…</summary>
/// <param name="Key">For the self-test.</param>
/// <param name="On">As it is now; null — it does not apply to this project and is not shown.</param>
public sealed record BuildWish(string Key, string Text, string Tip, Func<bool?> On, Action<bool> Set);

/// <summary>What <see cref="GameBuildWindow"/> needs of the main window.</summary>
/// <param name="Contents">What the project holds, a line for each thing; by whether the game begins in its first level.</param>
/// <param name="Problem">Why it cannot stand in this folder, and the game that is there already.</param>
/// <param name="Build">The whole way: the unsaved edits, the check of the project, the build. A word about how far it is; null — it is done.</param>
public sealed record GameBuildLinks(EckProject Project, string Game, IReadOnlyList<BuildWish> Wishes, Func<bool, IReadOnlyList<string>> Contents, Func<string, string> DefaultFolder, Func<string, (string? Problem, ModCopyInfo? There)> Problem,
    Func<GameBuildWish, IProgress<string>, Task<(GameBuildResult? Result, string? Problem)>> Build, Action<string> Said);

/// <summary>
/// «Сборка игры» (0.9.78, the user's point 84): all that is in the project, and other mods beside it, become a game of its own — a copy of the user's, with a menu and saves of its own — in one go. The game in Steam is not
/// touched.
/// </summary>
public sealed class GameBuildWindow : Window
{
    private readonly GameBuildLinks _links;
    private readonly TextBox _name, _folder;
    private readonly CheckBox _start;
    private readonly List<(string Feature, CheckBox Box)> _kit = [];
    private readonly StackPanel _contents = new() { Spacing = 2 }, _mods = new() { Spacing = 4 }, _built = new() { Spacing = 6 };
    private readonly TextBlock _where = Ui.Text("", 12, Ui.Dim), _state = Ui.Text("", 13);
    private readonly ProgressBar _going = new() { IsIndeterminate = true, IsVisible = false, Height = 6 };
    private readonly Button _build, _play, _open, _shortcut, _file, _add;
    private readonly List<string> _others;
    /// <summary>The folder the window itself has put there: it goes with the name till somebody writes another.</summary>
    private string? _proposed;
    private bool _busy;
    private GameBuildResult? _last;

    public GameBuildWindow(GameBuildLinks links)
    {
        _links = links;
        var wish = links.Project.GameBuild;
        Title = "Сборка игры";
        Width = 780;
        Height = 700;
        MinWidth = 620;
        MinHeight = 480;

        _name = new TextBox { Text = wish?.Name is { Length: > 0 } n ? n : links.Project.Name, MaxLength = 60, Tag = "build-name" };
        ToolTip.SetTip(_name, "Так мод назовётся в меню «Моды» игры, так же — и папка");
        _proposed = wish?.Folder is { Length: > 0 } ? null : links.DefaultFolder(_name.Text!);
        _folder = new TextBox { Text = _proposed ?? wish!.Folder, Tag = "build-folder" };
        _start = new CheckBox { Content = Ui.Text("Новая игра начинается в начальном уровне проекта", 13), IsChecked = wish?.StartLevel ?? true, Tag = "build-start" };
        ToolTip.SetTip(_start, "На острове или в стартовой комнате — смотря с чего начинается проект. Без галочки — как в самой игре, с её первого уровня, exanima01, и с вашими правками в нём");
        _others = [.. (wish?.Mods ?? []).Where(File.Exists)];
        foreach (var feature in KitMods.All)
        {
            var box = new CheckBox { Content = Ui.Text(KitMods.Manifest(feature).Name, 13), IsChecked = wish == null || wish.Kit.Contains(feature) || !wish.KitKnown.Contains(feature), Tag = "build-kit-" + feature };
            ToolTip.SetTip(box, KitMods.About(feature) + ". Это отдельный мод: в игре он включается и выключается сам по себе");
            _kit.Add((feature, box));
        }
        var wishes = new StackPanel { Spacing = 2 };
        foreach (var w in links.Wishes)
        {
            if (w.On() is not { } on)
                continue;
            var box = new CheckBox { Content = Ui.Text(w.Text, 13), IsChecked = on, Tag = "build-wish-" + w.Key };
            ToolTip.SetTip(box, w.Tip);
            box.IsCheckedChanged += (_, _) => w.Set(box.IsChecked == true);
            wishes.Children.Add(box);
        }
        _add = Ui.Button("Добавить мод…", () => _ = AddMods(), "Файл .eckmod — чужой мод или другой ваш: встанет в ту же игру");
        _add.HorizontalAlignment = HorizontalAlignment.Left;
        var browse = Ui.Button("Обзор…", () => _ = Browse());

        _build = Ui.Button("Собрать и установить", () => _ = Build());
        _build.FontWeight = FontWeight.Bold;
        _build.Tag = "build-go";
        _play = Ui.Button("▶ Играть", () => Play(FolderNow), "Главное меню собранной игры: новая история, сетевая игра, моды");
        _open = Ui.Button("Папка игры", () => OpenFolder(FolderNow));
        _shortcut = Ui.Button("Ярлык на рабочий стол", Shortcut);
        _file = Ui.Button("Файл мода для друзей", () => OpenFolder(_last?.Mod is { } m ? Path.GetDirectoryName(m.File)! : _links.Project.BuildDirectory), "Небольшой файл .eckmod без файлов игры: друг ставит его «Установщиком модов Exanima» и играет вместе с вами");

        _name.TextChanged += (_, _) =>
        {
            // (the words of a box are told of later than they are changed: what stands in the other one now is asked, not remembered)
            if (_proposed != null && _folder.Text == _proposed && !string.IsNullOrWhiteSpace(_name.Text))
                _folder.Text = _proposed = _links.DefaultFolder(_name.Text!);
            Refresh();
        };
        _folder.TextChanged += (_, _) => Refresh();
        _start.IsCheckedChanged += (_, _) => Refresh();

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 6, ColumnSpacing = 6 };
        void At(Control c, int row, int column, int span = 1)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            Grid.SetColumnSpan(c, span);
            c.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(c);
        }
        At(Ui.Text("Название", 13), 0, 0);
        At(_name, 0, 1, 2);
        At(Ui.Text("Куда", 13), 1, 0);
        At(_folder, 1, 1);
        At(browse, 1, 2);

        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        buttons.Children.AddRange([_build, _play, _open, _shortcut, _file]);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new Border
            {
                Padding = new Thickness(18, 14),
                Child = Ui.Column(12,
                    Ui.Text("Сборка игры", 18, Ui.Accent, FontWeight.SemiBold),
                    Ui.Text("Всё, что вы добавили, встаёт в готовую игру: её копия собирается рядом из вашей, со своим меню и своими сохранениями. Игра в Steam не меняется.", 13),
                    head,
                    _where,
                    Ui.Title("Что войдёт"),
                    _contents,
                    Ui.Column(2, _start, wishes),
                    Ui.Title("Моды вместе с ним"),
                    Ui.Column(2, _kit.Select(k => (Control)k.Box).ToArray()),
                    _mods,
                    _add,
                    _state,
                    _going,
                    buttons,
                    _built),
            },
        };
        ShowMods();
        Refresh();
        ShowBuilt();
    }

    // ---------------------------------------------------------------- for the self-test

    public string StateText => _state.Text ?? "";
    public string WhereText => _where.Text ?? "";
    public IReadOnlyList<string> ContentLines => _contents.Children.OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
    public TextBox NameBox => _name;
    public TextBox FolderBox => _folder;
    public CheckBox StartBox => _start;
    public bool CanBuild => _build.IsEnabled;
    public GameBuildResult? Last => _last;
    public string? AddMod(string path) => Add(path);

    private string FolderNow => (_folder.Text ?? "").Trim();

    /// <summary>What the project holds now, and what stands in the folder.</summary>
    public void Refresh()
    {
        _contents.Children.Clear();
        foreach (var line in _links.Contents(_start.IsChecked == true))
            _contents.Children.Add(Ui.Text(line, 13, Ui.Good));
        var (problem, there) = _links.Problem(FolderNow);
        bool named = !string.IsNullOrWhiteSpace(_name.Text);
        _where.Text = !named ? "Назовите игру." : problem ?? (there != null
            ? $"Здесь уже есть сборка от {there.InstalledUtc.ToLocalTime():dd.MM.yyyy HH:mm}: она обновится, сохранения останутся."
            : "Папка новая. Пакеты игры подключаются ссылками: на диске игры сборка занимает около гигабайта, на другом — около девяти.");
        _where.Foreground = !named || problem != null ? Ui.Bad : Ui.Dim;
        _build.IsEnabled = !_busy && named && problem == null;
        _build.Content = there != null ? "Обновить сборку" : "Собрать и установить";
        _play.IsVisible = _open.IsVisible = _shortcut.IsVisible = there != null && !_busy;
        _file.IsVisible = !_busy && (_last?.Mod != null);
    }

    private void Say(string text, IBrush? colour = null)
    {
        _state.Text = text;
        _state.Foreground = colour ?? Ui.Fore;
    }

    // ---------------------------------------------------------------- other mods

    private void ShowMods()
    {
        _mods.Children.Clear();
        foreach (var path in _others.ToList())
        {
            string title;
            try
            {
                title = ModPackage.Open(path).Title;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                title = $"{Path.GetFileName(path)}: {ex.Message}";
            }
            var line = Ui.Text("• " + title, 13);
            line.VerticalAlignment = VerticalAlignment.Center;
            _mods.Children.Add(Ui.Row(line, Ui.Button("Убрать", () =>
            {
                _others.Remove(path);
                ShowMods();
            }, "Из этой сборки; сам файл останется")));
        }
    }

    private string? Add(string path)
    {
        try
        {
            var m = ModPackage.Open(path).Manifest;
            if (string.Equals(m.Id, _links.Project.Id, StringComparison.OrdinalIgnoreCase))
                return $"{m.Title} — мод этого же проекта: он и так войдёт.";
            if (m.Feature is { } feature && _kit.FirstOrDefault(k => k.Feature == feature).Box is { } box)
            {
                box.IsChecked = true;
                return null;
            }
            if (!_others.Contains(path, StringComparer.OrdinalIgnoreCase))
                _others.Add(path);
            ShowMods();
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return $"Файл {Path.GetFileName(path)} не открыт как мод: {ex.Message}";
        }
    }

    private async Task AddMods()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Мод, который встанет вместе с вашим"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Мод Exanima")) { Patterns = ["*" + ModManifest.Extension] }],
        });
        foreach (var f in picked)
            if (f.TryGetLocalPath() is { } path && Add(path) is { } error)
                Say(error, Ui.Bad);
    }

    private async Task Browse()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Tongue.T("Папка, в которую встанет игра") });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path)
            return;
        _proposed = null;
        // (a folder with somebody's files: the game gets one of its own inside)
        var (problem, _) = _links.Problem(path);
        _folder.Text = problem == null ? path : Path.Combine(path, Path.GetFileName(_links.DefaultFolder(string.IsNullOrWhiteSpace(_name.Text) ? "Exanima" : _name.Text!)));
    }

    // ---------------------------------------------------------------- the build

    public GameBuildWish WishNow() => new()
    {
        Name = (_name.Text ?? "").Trim(), Folder = FolderNow, StartLevel = _start.IsChecked == true, Kit = _kit.Where(k => k.Box.IsChecked == true).Select(k => k.Feature).ToList(), KitKnown = [.. KitMods.All], Mods = [.. _others],
    };

    public async Task Build()
    {
        if (_busy)
            return;
        _busy = true;
        _going.IsVisible = true;
        Refresh();
        Say("Собираю…");
        try
        {
            var (result, problem) = await _links.Build(WishNow(), new Progress<string>(t =>
            {
                if (_busy)
                    Say(t);
            }));
            if (result == null)
            {
                Say("Не собрано: " + problem, Ui.Bad);
                return;
            }
            _last = result;
            var notes = result.Notes.ToList();
            Say((result.Anew ? $"Сборка обновлена за {result.Took.TotalSeconds:0} с, сохранения на месте: {result.Game.Directory}" : $"Игра собрана за {result.Took.TotalSeconds:0} с: {result.Game.Directory}") + (notes.Count > 0 ? "\nЗамечания: " + string.Join("; ", notes) : ""), Ui.Good);
        }
        finally
        {
            _busy = false;
            _going.IsVisible = false;
            Refresh();
            ShowBuilt();
        }
    }

    // ---------------------------------------------------------------- what is there already

    /// <summary>The games that have been built on this computer: those of the usual folder and this project's.</summary>
    private void ShowBuilt()
    {
        _built.Children.Clear();
        var dirs = new List<string>();
        try
        {
            if (Path.GetDirectoryName(_links.DefaultFolder("Exanima")) is { } home && Directory.Exists(home))
                dirs.AddRange(Directory.EnumerateDirectories(home));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Eck.Core.Diagnostics.Log.Warn("mod", "Папка собранных игр не читается: " + ex.Message);
        }
        if (_links.Project.GameBuild?.Folder is { Length: > 0 } mine)
            dirs.Add(mine);
        var there = dirs.Distinct(StringComparer.OrdinalIgnoreCase).Select(d => (Dir: d, Info: ModInstaller.ReadCopy(d))).Where(d => d.Info != null && File.Exists(Path.Combine(d.Dir, Core.Game.GameInstall.ExeName)))
            .OrderByDescending(d => d.Info!.InstalledUtc).ToList();
        if (there.Count == 0)
            return;
        _built.Children.Add(Ui.Title("Собранные игры"));
        foreach (var (dir, info) in there)
        {
            var what = Ui.Text($"{Path.GetFileName(dir)} — {(info!.Mods.Count > 0 ? string.Join(", ", info.Mods.Select(m => m.Name)) : "без модов")}, {info.InstalledUtc.ToLocalTime():dd.MM HH:mm}", 13);
            what.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            var buttons = Ui.Row(Ui.Button("Играть", () => Play(dir)), Ui.Button("Папка", () => OpenFolder(dir)), Ui.Button("Удалить…", () => _ = Remove(dir)));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(what);
            _built.Children.Add(row);
        }
    }

    private void Play(string dir)
    {
        try
        {
            using var p = ModInstaller.Launch(dir);
            Say($"Запущена: {dir}");
            _links.Said($"Собранная игра запущена: {dir}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            Say("Игра не запустилась: " + ex.Message, Ui.Bad);
        }
    }

    private async void OpenFolder(string dir)
    {
        if (Directory.Exists(dir))
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
    }

    private void Shortcut()
    {
        try
        {
            var name = string.Join(' ', $"Exanima — {_name.Text?.Trim()}".Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
            Shortcuts.Write(path, Path.Combine(FolderNow, Core.Game.GameInstall.ExeName), FolderNow);
            Say($"Ярлык на рабочем столе: {name}", Ui.Good);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Say("Ярлык не сделан: " + ex.Message, Ui.Bad);
        }
    }

    private async Task Remove(string dir)
    {
        var saves = new CheckBox { Content = Ui.Text("Удалить и сохранения", 13) };
        var ask = new Window { Title = "Удалить собранную игру", Width = 480, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        bool yes = false;
        ask.Content = new Border
        {
            Padding = new Thickness(18, 14),
            Child = Ui.Column(10, Ui.Text($"Удалить «{Path.GetFileName(dir)}»?", 14), Ui.Text("Проект и игра в Steam останутся. Собрать заново можно в любой момент.", 13, Ui.Dim), saves,
                Ui.Row(Ui.Button("Удалить", () =>
                {
                    yes = true;
                    ask.Close();
                }), Ui.Button("Отмена", ask.Close))),
        };
        await Ui.Quiet(ask).ShowDialog(this);
        if (!yes)
            return;
        try
        {
            bool all = saves.IsChecked == true;
            Say(await Task.Run(() => ModInstaller.Remove(dir, keepSaves: !all)));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Say(Eck.Core.IO.SafeFiles.Explain(ex), Ui.Bad);
        }
        Refresh();
        ShowBuilt();
    }
}

/// <summary>A shortcut of Windows to a program.</summary>
internal static class Shortcuts
{
    public static void Write(string path, string program, string folder)
    {
        var kind = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("в этой Windows нет службы ярлыков");
        dynamic shell = Activator.CreateInstance(kind)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = program;
        link.WorkingDirectory = folder;
        link.IconLocation = program + ",0";
        link.Save();
    }
}
