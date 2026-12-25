using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Coop;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Совместная игра»: the co-op mod UEMM — what is in place and what is missing, a link to its official page, its
/// launcher, and how to host and join. The kit does not carry the mod (its licence asks for that): it finds the
/// user's copy, checks it against the game and starts its launcher. Nothing is written into the game folder.
/// </summary>
public sealed class CoopWindow : Window
{
    private readonly GameInstall? _game;
    private readonly KitSettings _settings;
    private readonly Action _saveSettings;
    private readonly StackPanel _checks = new() { Spacing = 8 };
    private readonly TextBlock _summary = Ui.Text("", 14, Brushes.White, FontWeight.SemiBold);
    private readonly Button _start, _saves;
    private int _refreshes;

    public CoopWindow(GameInstall? game, KitSettings settings, Action saveSettings)
    {
        _game = game;
        _settings = settings;
        _saveSettings = saveSettings;
        Title = "Совместная игра";
        Width = 760;
        Height = 820;
        MinWidth = 560;
        MinHeight = 480;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _start = Ui.Button("Открыть лаунчер совместной игры", StartLauncher,
            "Лаунчер мода: вкладка Steam → Host (создать игру) или Join (подключиться)");
        _start.FontWeight = FontWeight.Bold;
        _saves = Ui.Button("Папка сохранений мода", OpenSaves, CoopMod.DataDirectory);

        var intro = Ui.Text(
            $"Вся кампания Exanima вдвоём, втроём или вчетвером: это даёт мод {CoopMod.Title}, его автор {CoopMod.Author}. " +
            "Игроки соединяются через Steam. Набор не включает мод в себя, так просит лицензия автора. " +
            "Набор находит ваш мод, проверяет, подходит ли он к игре, и запускает его. Файлы игры набор не меняет.", 13);

        var how = Ui.Column(6,
            Ui.Title("Как играть вместе"),
            Step("1", $"У всех игроков одна и та же версия игры ({CoopMod.GameVersion}) и одна и та же сборка мода."),
            Step("2", "Хозяин: лаунчер → вкладка Steam → имя → Host → сколько игроков и кто может войти → Start hosting."),
            Step("3", "В игре F1 — список игроков: пригласите друзей или скопируйте код для входа. " +
                      "Затем BEGIN (новая игра) или CONTINUE (продолжить совместное сохранение)."),
            Step("4", "Друзья: принять приглашение Steam, или «Join Game» в списке друзей Steam, " +
                      "или в лаунчере: Steam → Join → вставить код → Connect."),
            Step("5", "Пока хозяин не начал, у друзей надпись WAITING FOR THE HOST. Потом CREATE " +
                      "(новый персонаж, только в новой игре) или POSSESS (взять свободного персонажа отряда)."),
            Ui.Text("Ограничения мода (по его описанию): только через Steam; если закрыть игру у хозяина, сеанс закончится; " +
                    "арены в совместной игре нет; мод в ранней версии, возможны ошибки. Сохранения совместной игры остаются у хозяина.",
                12, Ui.Dim));

        var lan = Ui.Text(
            "ExanimaLAN (Nexus, мод 28): это только дуэли вдвоём на арене по локальной сети, и только для версии игры 0.9.5.0. " +
            $"С вашей версией игры он не работает и может привести к вылету, поэтому набор использует для совместной игры {CoopMod.Title}.",
            12, Ui.Dim);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[]
                 {
                     _start,
                     Ui.Button("Указать лаунчер…", PickLauncher, $"Файл «{CoopMod.LauncherName}» из папки, куда распакован мод"),
                     Ui.Button("Проверить снова", Refresh),
                     Ui.Button("Страница мода (скачать)", () => OpenUrl(CoopMod.ReleasesUrl), CoopMod.ReleasesUrl),
                     _saves,
                 })
        {
            b.Margin = new Thickness(0, 0, 6, 6);
            buttons.Children.Add(b);
        }

        Content = new ScrollViewer
        {
            Content = new Border
            {
                Padding = new Thickness(18, 14),
                Child = Ui.Column(14,
                    Ui.Text("Совместная игра", 18, Ui.Accent, FontWeight.SemiBold),
                    intro,
                    Ui.Title("Проверка"),
                    _checks,
                    _summary,
                    buttons,
                    how,
                    lan,
                    Ui.Button("Закрыть", Close)),
            },
        };
        Refresh();
    }

    /// <summary>The last check (for the self-test).</summary>
    public CoopStatus? Status { get; private set; }

    /// <summary>The check in progress (the self-test waits for it); it never fails, problems are shown in the window.</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    private static Control Step(string number, string text)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
        var n = Ui.Text(number + ".", 13, Ui.Accent, FontWeight.SemiBold);
        var t = Ui.Text(text, 13);
        Grid.SetColumn(t, 1);
        grid.Children.Add(n);
        grid.Children.Add(t);
        return grid;
    }

    /// <summary>Checks again. The search for the launcher and the hashing of the mod's files run off the UI thread.</summary>
    public void Refresh() => Checking = RefreshAsync();

    private async Task RefreshAsync()
    {
        int mine = ++_refreshes;
        _checks.Children.Clear();
        if (_game == null)
        {
            Status = null;
            _checks.Children.Add(Line(CoopLevel.Problem, "Игра", "Exanima не найдена: без неё нечего проверять."));
            _summary.Text = "Сначала нужна игра.";
            _start.IsEnabled = false;
            return;
        }
        _summary.Text = "Проверяю…";
        _summary.Foreground = Ui.Dim;
        _start.IsEnabled = false;
        var game = _game;
        var saved = _settings.CoopLauncher;
        string? launcher;
        CoopStatus status;
        try
        {
            (launcher, status) = await Task.Run(() =>
            {
                var found = saved is { Length: > 0 } && File.Exists(saved) ? saved : CoopMod.FindLauncher();
                return (found, CoopMod.Inspect(game, found));
            });
        }
        catch (Exception ex)
        {
            if (mine != _refreshes)
                return;
            // whatever went wrong, the window stays and says so: the check must not take the editor down
            Log.Error("coop", "Проверка совместной игры не удалась", ex);
            Status = null;
            _summary.Text = "Проверка не удалась: " + ex.Message;
            _summary.Foreground = Ui.Bad;
            return;
        }
        // a newer check was started meanwhile: its result wins
        if (mine != _refreshes)
            return;
        if (launcher != null && launcher != _settings.CoopLauncher)
        {
            _settings.CoopLauncher = launcher;
            _saveSettings();
        }
        Status = status;
        foreach (var c in status.Checks)
            _checks.Children.Add(Line(c.Level, c.Title, c.Details));
        _start.IsEnabled = status.LauncherPath != null;
        _saves.IsEnabled = Directory.Exists(CoopMod.DataDirectory);
        if (status.Ready)
        {
            _summary.Text = status.SteamRunning
                ? "Всё готово. Нажмите «Открыть лаунчер совместной игры», дальше — шаги ниже."
                : "Мод готов. Запустите Steam, затем откройте лаунчер совместной игры.";
            _summary.Foreground = Ui.Good;
        }
        else
        {
            _summary.Text = status.State switch
            {
                CoopInstallState.NotInstalled => "Мод ещё не установлен: «Страница мода (скачать)» → распаковать → «Exanima Co-op.exe» → Install.",
                CoopInstallState.OtherLoader or CoopInstallState.Partial => "Сначала исправьте строку с ошибкой выше.",
                _ when !status.GameSupported => "Версия игры не та, для которой сделан мод.",
                _ when status.LauncherPath == null => "Укажите лаунчер мода («Указать лаунчер…»).",
                _ => "Проверьте строки выше: игра с этой сборкой мода может работать иначе.",
            };
            _summary.Foreground = status.State is CoopInstallState.OtherLoader or CoopInstallState.Partial || !status.GameSupported
                ? Ui.Bad
                : Ui.Accent;
        }
        Log.Info("coop", $"Проверка совместной игры: мод {status.State}, версия {status.InstalledVersion ?? "-"}, " +
                         $"лаунчер {status.LauncherPath ?? "не найден"}, Steam {(status.SteamRunning ? "запущен" : "не запущен")}");
    }

    private static Control Line(CoopLevel level, string title, string details)
    {
        var (mark, color) = level switch
        {
            CoopLevel.Ok => ("✓", Ui.Good),
            CoopLevel.Info => ("•", Ui.Dim),
            CoopLevel.Warning => ("!", Ui.Accent),
            _ => ("✗", Ui.Bad),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
        var m = Ui.Text(mark, 15, color, FontWeight.Bold);
        var body = Ui.Column(1, Ui.Text(title, 13, color, FontWeight.SemiBold), Ui.Text(details, 12));
        Grid.SetColumn(body, 1);
        grid.Children.Add(m);
        grid.Children.Add(body);
        return grid;
    }

    private void StartLauncher()
    {
        if (Status?.LauncherPath is not { } path)
            return;
        try
        {
            using var p = CoopMod.StartLauncher(path);
            Log.Info("coop", $"Запущен лаунчер совместной игры: {path} (PID {p.Id})");
            _summary.Text = "Лаунчер мода открыт. Дальше — шаги ниже: Host у хозяина, Join у друзей.";
            _summary.Foreground = Ui.Good;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Error("coop", "Лаунчер мода не запустился", ex);
            _summary.Text = "Лаунчер не запустился: " + ex.Message;
            _summary.Foreground = Ui.Bad;
        }
    }

    private async void PickLauncher()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T($"Где лежит «{CoopMod.LauncherName}»?"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Лаунчер мода")) { Patterns = [CoopMod.LauncherName, "*.exe"] }],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null)
            return;
        _settings.CoopLauncher = path;
        _saveSettings();
        Refresh();
    }

    private async void OpenUrl(string url)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            Log.Warn("coop", $"Не удалось открыть {url}: {ex.Message}");
        }
    }

    private async void OpenSaves()
    {
        if (Directory.Exists(CoopMod.DataDirectory))
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(CoopMod.DataDirectory));
    }
}
