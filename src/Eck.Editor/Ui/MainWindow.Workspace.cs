using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The interface of a project (user's point 29, 0.9.58): the windows and their sizes, the tabs, the ticks of «Вид», the snap, the angles, the camera of each
/// level and the level that was open are kept in the project itself (<see cref="Workspace"/>, workspace.json) — by themselves, a few seconds after a change
/// and when the project is left. A project opened looks as it was left; one that remembers nothing takes what is on the screen.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A tick of the menus that the project remembers: its item, what it does.</summary>
    private readonly Dictionary<string, (MenuItem Item, Action<bool> Set)> _ticks = new();
    private readonly Dictionary<string, Window> _placed = new();
    private Workspace _workspace = new();
    private DispatcherTimer? _workspaceTimer;
    private bool _workspaceBusy;
    // whose level is in the view: a project just opened does not take the camera of the one before it
    private EckProject? _viewOf;
    private bool _opensFirst;

    /// <summary>The project's interface is kept (the self-test turns it on for its own check).</summary>
    public bool KeepsWorkspace { get; set; } = Program.SelfTestDir == null;

    /// <summary>A tick of «Вид» that the project remembers under this name.</summary>
    private MenuItem Tick(string key, string header, bool value, Action<bool> set) => Remembered(key, Ui.Check(header, value, set), set);

    private MenuItem Remembered(string key, MenuItem item, Action<bool> set)
    {
        _ticks[key] = (item, set);
        return item;
    }

    private void SetTick(string key, bool on)
    {
        if (!_ticks.TryGetValue(key, out var t) || t.Item.IsChecked == on)
            return;
        t.Item.IsChecked = on;
        t.Set(on);
    }

    /// <summary>From the constructor, when everything stands: the last project's interface is taken, changes are looked for from now on.</summary>
    private void StartWorkspace()
    {
        GameLook.Dressing = PlaceWindow;
        Closing += (_, _) => KeepWorkspace();
        if (_project != null)
            TakeWorkspace();
        _workspaceTimer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => KeepWorkspace());
        if (Program.SelfTestDir == null)
            _workspaceTimer.Start();
    }

    /// <summary>The open project's interface, if it remembers one.</summary>
    private void TakeWorkspace()
    {
        if (!KeepsWorkspace || _project is not { } project)
            return;
        if (Workspace.Load(project) is not { } w)
        {
            // a new project looks as the editor does now, the level in the view included
            _workspace = new Workspace();
            _viewOf = project;
            return;
        }
        _workspace = w;
        _workspaceBusy = true;
        try
        {
            foreach (var (key, on) in w.Ticks)
                SetTick(key, on);
            if (w.Numbers.TryGetValue("fov", out var fov) && _fovSlider != null)
                _fovSlider.Value = fov;
            if (w.Ticks.TryGetValue("fovAsGame", out bool asGame) && _fovGameCheck != null)
                _fovGameCheck.IsChecked = asGame;
            if (w.Numbers.TryGetValue("snap", out var step))
                SetSnap((float)step, w.Ticks.TryGetValue("snapToGrid", out bool toGrid) ? toGrid : null);
            TakePanels(w);
            if (w.Chosen.GetValueOrDefault("library") is { } section)
                _palette.Open(section);
            TakeLeftTab();
            if (w.Chosen.GetValueOrDefault("bottom") is { } bottom && int.TryParse(bottom, out int tab) && tab >= 0 && tab < _bottomTabs.Items.Count)
                _bottomTabs.SelectedIndex = tab;
            _collapsed.Clear();
            _collapsed.UnionWith(w.Folded);
            ApplySceneFilter();
        }
        finally
        {
            _workspaceBusy = false;
        }
        _status.Text = "";
        Log.Info("project", $"Интерфейс проекта «{project.Name}» — как его оставили ({Workspace.FileName})");
    }

    private void TakeLeftTab()
    {
        if (_workspace.Chosen.GetValueOrDefault("left") is { } left)
            _leftTabs.SelectedItem = left == "files" ? _assetsTab : left == "library" ? _itemsTab : _sceneTab;
    }

    /// <summary>The first save of a level made (or found) a project for it: what is on the screen is its interface.</summary>
    private void AdoptWorkspace()
    {
        if (!KeepsWorkspace || _project is not { } project)
            return;
        _workspace = Workspace.Load(project) ?? new Workspace();
        _viewOf = project;
    }

    private void TakePanels(Workspace w)
    {
        if (_windowLayer is not { } layer)
            return;
        foreach (var key in _gameWindows.Keys.ToList())
        {
            if (w.Panels.TryGetValue(key, out var size) && size is >= LeastPanel and <= 2000)
            {
                _windowSizes[key] = size;
                if (_gameWindows[key].IsVisible)
                    SetPanel(layer, key, size);
            }
            ShowGameWindow(key, !w.Closed.Contains(key));
        }
    }

    private static void SetPanel(Grid layer, string key, double size)
    {
        if (key == LogWindow)
            layer.RowDefinitions[2].Height = new GridLength(size);
        else
            layer.ColumnDefinitions[key == LeftWindow ? 0 : 4].Width = new GridLength(size);
    }

    /// <summary>What the editor looks like now goes into the project, if something changed since; also when a level or a project is left.</summary>
    public void KeepWorkspace()
    {
        if (!KeepsWorkspace || _workspaceBusy || _project is not { } project)
            return;
        var w = _workspace;
        foreach (var (key, t) in _ticks)
            w.Ticks[key] = t.Item.IsChecked;
        w.Ticks["fovAsGame"] = _settings.CharacterFovAsGame;
        w.Ticks["snapToGrid"] = _settings.SnapToGrid;
        w.Numbers["fov"] = Math.Round(_settings.ViewFov);
        w.Numbers["snap"] = _settings.SnapStep;
        if (_gameWindows.Count > 0)
        {
            w.Panels = new(_windowSizes);
            w.Closed = _gameWindows.Where(g => !g.Value.IsVisible).Select(g => g.Key).ToList();
        }
        w.Chosen["left"] = LeftTab;
        w.Chosen["bottom"] = _bottomTabs.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        w.Chosen["library"] = _palette.Section.Title;
        w.Folded = _collapsed.Order(StringComparer.Ordinal).ToList();
        foreach (var (key, window) in _placed)
            RememberPlace(key, window);
        KeepView();
        w.Save(project);
    }

    /// <summary>The tab of the left panel: «scene», «library» or «files».</summary>
    public string LeftTab => _leftTabs.SelectedItem == _assetsTab ? "files" : _leftTabs.SelectedItem == _itemsTab ? "library" : "scene";

    // ---------------------------------------------------------------- the level and its camera

    private static string LevelKey(LevelView.Level level) => level.Path.ToString();

    /// <summary>The camera of the open level, as it stands.</summary>
    private void KeepView()
    {
        // while a level is being read there is nothing to remember; the kit's test level is made anew each time
        if (_level is not { Facility: null } level || !ReferenceEquals(_viewOf, _project) || _view.Walking || _view.Tool != null)
            return;
        var key = _workspace.Level = LevelKey(level);
        var c = _view.Camera;
        float R(float v) => float.IsFinite(v) ? MathF.Round(v, 3) : 0;
        _workspace.Views[key] = _view.FreeCamera
            ? new WorkspaceView { Free = true, Eye = [R(c.Position.X), R(c.Position.Y), R(c.Position.Z)], Yaw = R(c.Yaw), Pitch = R(c.Pitch), Distance = R(c.Distance), Parallel = c.Orthographic, Zoom = R(_view.CharacterView.Zoom) }
            : new WorkspaceView { Zoom = R(_view.CharacterView.Zoom) };
    }

    /// <summary>The level was opened: its camera stands where the project left it.</summary>
    private void TakeView(LevelView.Level level)
    {
        _viewOf = _project;
        // an opened level shows the scene's list; the project that opens with it shows the tab it was left at
        if (_opensFirst)
            TakeLeftTab();
        _opensFirst = false;
        if (!KeepsWorkspace || _project == null || !_workspace.Views.TryGetValue(LevelKey(level), out var v))
            return;
        if (v.Zoom is >= CharacterCamera.MinZoom and <= CharacterCamera.MaxZoom)
            _view.CharacterView.Zoom = v.Zoom;
        if (!v.Free || v.Eye.Length != 3)
        {
            if (_characterPoint != null)
                _view.ToCharacterCamera(animate: false);
            return;
        }
        _view.SetFreeCamera(new Camera
        {
            Position = new Vector3(v.Eye[0], v.Eye[1], v.Eye[2]), Yaw = v.Yaw, Pitch = v.Pitch, Distance = Math.Max(v.Distance, 1), Orthographic = v.Parallel, FovDegrees = _settings.ViewFov,
        }, animate: false);
    }

    /// <summary>The self-test begins in the small room, but for its part about the island (<c>ECK_SELFTEST_ISLAND=1</c>).</summary>
    private static bool SelfTestIsland => Environment.GetEnvironmentVariable("ECK_SELFTEST_ISLAND") == "1";

    /// <summary>The scene the editor opens with: the level that was open in the project, else the level the project begins with.</summary>
    private void OpenFirst()
    {
        _opensFirst = KeepsWorkspace && _project != null;
        AssetPath path = default;
        bool left = KeepsWorkspace && _project != null && _workspace.Level is { Length: > 0 } last && AssetPath.TryParse(last, out path);
        if (left && !StartRoomLevel.IsProjectSource(path) && _game?.FindEntry(path) != null)
            OpenLevelNow(path);
        else if (left && StartLevels.IsRoom(path) || Program.SelfTestDir != null && !SelfTestIsland)
            NewStartRoom();
        else if (left && StartLevels.IsIsland(path))
            OpenIsland();
        else
            OpenStartLevel();
    }

    // ---------------------------------------------------------------- the other windows

    /// <summary>A window of the editor is about to be shown: it takes the place and the size it had in this project.</summary>
    private void PlaceWindow(Window window)
    {
        var key = window.GetType().Name;
        // questions and one-off dialogs come up in the middle, as before
        if (!KeepsWorkspace || window is MainWindow || key == nameof(Window) || !window.CanResize || window.SizeToContent != SizeToContent.Manual)
            return;
        if (_workspace.Windows.TryGetValue(key, out var p) && p.Length == 4 && p[2] >= 200 && p[3] >= 120)
        {
            window.Width = Math.Max(window.MinWidth, p[2]);
            window.Height = Math.Max(window.MinHeight, p[3]);
            var at = new PixelPoint((int)p[0], (int)p[1]);
            // not where a screen was that is gone now: its title line must be within reach
            if (Screens.All.Any(s => s.WorkingArea.Contains(at + new PixelPoint(60, 12))))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Position = at;
            }
        }
        _placed[key] = window;
        window.Closing += (_, _) =>
        {
            RememberPlace(key, window);
            if (_placed.TryGetValue(key, out var now) && ReferenceEquals(now, window))
                _placed.Remove(key);
        };
    }

    private void RememberPlace(string key, Window window)
    {
        if (window is { IsVisible: true, WindowState: WindowState.Normal } && window.ClientSize is { Width: >= 200, Height: >= 120 } size)
            _workspace.Windows[key] = [window.Position.X, window.Position.Y, Math.Round(size.Width), Math.Round(size.Height)];
    }

    /// <summary>The self-test: the project's interface as it is remembered now.</summary>
    public Workspace WorkspaceNow => _workspace;
}
