using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Export;

namespace Eck.Editor.Ui;

/// <summary>
/// The bottom window (ТЗ §4.1 «Нижняя панель»): «Журнал» (what the editor did), «Ошибки» (the last project check and the
/// journal's warnings and errors, 0.9.25), «Сборка» (the state of building the test copy and mods, 0.9.25) and
/// «Консоль» (the kit's commands typed in the editor, 0.9.24).
/// </summary>
public sealed partial class MainWindow
{
    private readonly TabControl _bottomTabs = new();
    private ConsolePanel? _console;
    private ProblemsPanel? _problems;
    private BuildPanel? _builds;
    private TabItem? _consoleTab, _problemsTab, _buildTab;
    private readonly TextBlock _problemsHeader = TabHeader("Ошибки");
    private readonly TextBlock _buildHeader = TabHeader("Сборка");

    /// <summary>The console of the bottom window (null until the window is built).</summary>
    public ConsolePanel? ConsoleView => _console;

    /// <summary>«Ошибки» of the bottom window.</summary>
    public ProblemsPanel? ProblemsView => _problems;

    /// <summary>«Сборка» of the bottom window.</summary>
    public BuildPanel? BuildView => _builds;

    private Control BottomPanel()
    {
        _console = new ConsolePanel(ConsolePlaces, () => _game?.Install.Directory);
        _console.Finished += (_, _) => ConsoleFinished();
        _problems = new ProblemsPanel(async () =>
        {
            await CheckProject("проверка из вкладки «Ошибки»");
            _status.Text = "Проверка проекта: " + _problems!.CheckSummary;
        }, () => _ = ShowProjectCheck(), () => CheckGameResources());
        _problems.CountChanged += n => _problemsHeader.Text = n > 0 ? $"Ошибки ({n})" : "Ошибки";
        _problemsHeader.Text = _problems.Count > 0 ? $"Ошибки ({_problems.Count})" : "Ошибки";
        _builds = new BuildPanel();
        _builds.Changed += running => _buildHeader.Text = running ? "Сборка…" : "Сборка";
        _bottomTabs.Background = Ui.PanelBack;
        _bottomTabs.Padding = new Thickness(0);
        _bottomTabs.Items.Add(new TabItem { Header = TabHeader("Журнал"), Content = new LogPanel() });
        _bottomTabs.Items.Add(_problemsTab = new TabItem { Header = _problemsHeader, Content = _problems });
        _bottomTabs.Items.Add(_buildTab = new TabItem { Header = _buildHeader, Content = _builds });
        _bottomTabs.Items.Add(_consoleTab = new TabItem { Header = TabHeader("Консоль"), Content = _console });
        return _bottomTabs;
    }

    private void ShowBottomTab(TabItem? tab)
    {
        if (GameLook.On)
            ShowGameWindow(LogWindow, true);
        if (tab != null)
            _bottomTabs.SelectedItem = tab;
    }

    /// <summary>The editor's paths for the console's places ({проект}, {игра}, {копия}).</summary>
    private IReadOnlyDictionary<string, string?> ConsolePlaces() => new Dictionary<string, string?>
    {
        ["{проект}"] = _project?.Directory,
        ["{игра}"] = _game?.Install.Directory,
        ["{копия}"] = _settings.PlaytestFolder,
    };

    /// <summary>«Вид → Консоль»: the bottom window with the console, the cursor in its line.</summary>
    public void ShowConsole()
    {
        ShowBottomTab(_consoleTab);
        Dispatcher.UIThread.Post(() => _console?.Input.Focus());
    }

    /// <summary>«Вид → Ошибки»: the bottom window with the problems.</summary>
    public void ShowProblems() => ShowBottomTab(_problemsTab);

    /// <summary>«Вид → Состояние сборки»: the bottom window with the builds.</summary>
    public void ShowBuilds() => ShowBottomTab(_buildTab);

    private Task<GameValidator.Report?>? _resourceCheck;

    /// <summary>
    /// «Игра → Проверить ресурсы игры» (ТЗ §12.1): every package of the game read through in the background (the game's
    /// files are only read); the result — in «Ошибки» below. A second call while it runs waits for the same check.
    /// </summary>
    public Task<GameValidator.Report?> CheckGameResources()
    {
        if (_resourceCheck is { IsCompleted: false } running)
            return running;
        ShowProblems();
        if (_game is not { } game)
        {
            _problems?.ShowResources(null, 0, "игра не найдена — проверять нечего («Игра → Папка игры…»)");
            return Task.FromResult<GameValidator.Report?>(null);
        }
        return _resourceCheck = Run();

        async Task<GameValidator.Report?> Run()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _problems?.ShowResourceProgress("…");
            _status.Text = "Проверка ресурсов игры: читаются все пакеты (игра не меняется)…";
            var progress = new Progress<string>(p => _problems?.ShowResourceProgress(p));
            try
            {
                var r = await Task.Run(() => GameValidator.Run(game, roundTrip: false, progress));
                _problems?.ShowResources(r, watch.Elapsed.TotalSeconds, "");
                _status.Text = "Ресурсы игры: " + r.Summary + ". Подробности — во вкладке «Ошибки».";
                if (r.Failures > 0)
                    Log.Warn("game", $"Проверка ресурсов игры: {r.Summary}");
                else
                    Log.Info("game", $"Проверка ресурсов игры: {r.Summary} ({watch.Elapsed.TotalSeconds:0.0} с)");
                return r;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _problems?.ShowResources(null, 0, "проверка ресурсов прервана: " + ex.Message);
                Log.Error("game", "Проверка ресурсов игры прервана", ex);
                return null;
            }
        }
    }

    /// <summary>A build begins (the test copy, a mod): «Сборка» shows it.</summary>
    private BuildPanel.Run? BuildStarted(string what) => _builds?.Start(what);

    /// <summary>A build ended: its result into «Сборка».</summary>
    private void BuildFinished(BuildPanel.Run? run, bool ok, string summary, IEnumerable<string>? lines = null, string? folder = null)
    {
        if (run != null)
            _builds?.Finish(run, ok, summary, lines, folder);
    }

    /// <summary>A command may have changed the project's files: the item changes are read again.</summary>
    private void ConsoleFinished()
    {
        if (_project == null)
            return;
        _itemEdits = null;
        FollowOwnItems();
        if (_itemEntries != null)
        {
            RefreshPalette(items: true);
            if (_itemShown != 0)
                ShowItem(_itemShown);
        }
    }
}
