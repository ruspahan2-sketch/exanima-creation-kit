using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Eck.Editor.Ui;

/// <summary>
/// The game's look with the game's windows (0.9.9): the 3D view fills the body, and the panels float over it as the
/// windows the game shows over its scene (<see cref="GameWindow"/>, see-through): the scene and resources on the left,
/// properties on the right, the log at the bottom between them. The cross closes a window — the view gets its place —
/// and «Вид → Окна» brings it back; they are pulled by their frames (0.9.56) and the widths are kept in the settings. The view's own overlays (camera line, hints,
/// navigation buttons, brush panel) stay in the free middle. While G / R / S run, the windows let the pointer through.
/// </summary>
public sealed partial class MainWindow
{
    public const string LeftWindow = "left", RightWindow = "right", LogWindow = "log";

    private Grid? _windowLayer;
    private readonly Dictionary<string, GameWindow> _gameWindows = new();
    private readonly Dictionary<string, MenuItem> _windowItems = new();
    private readonly Dictionary<string, Control> _windowSplitters = new();
    private readonly Dictionary<string, double> _windowSizes = new() { [LeftWindow] = 300, [RightWindow] = 320, [LogWindow] = 180 };

    /// <summary>The game's windows of the main window, by <see cref="LeftWindow"/> / <see cref="RightWindow"/> / <see cref="LogWindow"/> (empty when the look is off).</summary>
    public IReadOnlyDictionary<string, GameWindow> GameWindows => _gameWindows;

    /// <summary>Whether «Вид → Окна» shows the window checked (null without the game's windows).</summary>
    public bool? WindowItemChecked(string key) => _windowItems.TryGetValue(key, out var m) ? m.IsChecked : null;

    /// <summary>The layer of the game's windows over the view (null when the look is off).</summary>
    public Grid? WindowLayer => _windowLayer;

    private Control WindowsBody(Panel viewHost, Control middle, Control left, Control right, Control log)
    {
        var stage = new Panel { Background = Brushes.Black };
        stage.Children.Add(viewHost);
        foreach (var (key, size) in _settings.PanelSizes ?? new())
            if (_windowSizes.ContainsKey(key) && size is >= LeastPanel and <= 2000)
                _windowSizes[key] = size;
        var layer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{_windowSizes[LeftWindow]},4,*,4,{_windowSizes[RightWindow]}"),
            RowDefinitions = new RowDefinitions($"*,4,{_windowSizes[LogWindow]}"),
        };
        Grid.SetColumn(middle, 2);
        layer.Children.Add(middle);

        GameWindow Window(string key, string title, Control content, int column, int row, int rowSpan, FrameSides sizes)
        {
            var w = new GameWindow { Docked = true, Sizes = sizes, Title = title, Child = content, [Grid.ColumnProperty] = column, [Grid.RowProperty] = row, [Grid.RowSpanProperty] = rowSpan };
            w.CloseRequested += (_, _) => ShowGameWindow(key, false);
            w.SizePressed += (from, sides, e) => PullPanels(layer, from, key, sides, e);
            _gameWindows[key] = w;
            layer.Children.Add(w);
            return w;
        }
        Window(LeftWindow, "Сцена", left, 0, 0, 3, FrameSides.Right);
        Window(RightWindow, "Свойства", right, 4, 0, 3, FrameSides.Left);
        Window(LogWindow, "Журнал, ошибки, сборка, консоль", log, 2, 2, 1, FrameSides.Top | FrameSides.Left | FrameSides.Right);

        // the edges between the windows size them, as the splitters do without the look (seen through: nothing drawn)
        Control Splitter(string key, int column, int row, int rowSpan)
        {
            var s = new GridSplitter { Background = Brushes.Transparent, [Grid.ColumnProperty] = column, [Grid.RowProperty] = row, [Grid.RowSpanProperty] = rowSpan };
            s.DragCompleted += (_, _) => KeepPanelSizes();
            _windowSplitters[key] = s;
            layer.Children.Add(s);
            return s;
        }
        Splitter(LeftWindow, 1, 0, 3);
        Splitter(RightWindow, 3, 0, 3);
        Splitter(LogWindow, 2, 1, 1);

        // G / R / S follow the pointer anywhere over the view, as in Blender: while one runs, the windows let the
        // pointer through to the view under them
        _view.ToolChanged += () => layer.IsHitTestVisible = _view.Tool == null;
        _windowLayer = layer;
        stage.Children.Add(layer);
        return stage;
    }

    /// <summary>No panel is made narrower (or lower) than this: its lists and fields would not be read.</summary>
    private const double LeastPanel = 120;

    /// <summary>A side of a panel's frame follows the pointer till the button is let go; the log's own sides pull its neighbours.</summary>
    private void PullPanels(Grid layer, GameWindow window, string key, FrameSides sides, PointerPressedEventArgs pressed)
    {
        var start = pressed.GetPosition(layer);
        double left = layer.ColumnDefinitions[0].ActualWidth, right = layer.ColumnDefinitions[4].ActualWidth, low = layer.RowDefinitions[2].ActualHeight;
        bool pullsLeft = key == LeftWindow || key == LogWindow && sides.HasFlag(FrameSides.Left) && left > 0;
        bool pullsRight = key == RightWindow || key == LogWindow && sides.HasFlag(FrameSides.Right) && right > 0;
        bool pullsLog = key == LogWindow && sides.HasFlag(FrameSides.Top);
        window.Pull(sides);
        pressed.Pointer.Capture(layer);
        void Moved(object? sender, PointerEventArgs e)
        {
            var by = e.GetPosition(layer) - start;
            // the view keeps a third of the width and of the height
            if (pullsLeft)
                layer.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(left + by.X, 200, Math.Max(200, layer.Bounds.Width * 0.66 - right)));
            if (pullsRight)
                layer.ColumnDefinitions[4].Width = new GridLength(Math.Clamp(right - by.X, 200, Math.Max(200, layer.Bounds.Width * 0.66 - left)));
            if (pullsLog)
                layer.RowDefinitions[2].Height = new GridLength(Math.Clamp(low - by.Y, LeastPanel, Math.Max(LeastPanel, layer.Bounds.Height * 0.66)));
        }
        void End()
        {
            layer.PointerMoved -= Moved;
            layer.PointerReleased -= Released;
            layer.PointerCaptureLost -= Lost;
            window.Pull(FrameSides.None);
            KeepPanelSizes();
            _view.Redraw();
        }
        void Released(object? sender, PointerReleasedEventArgs e)
        {
            e.Pointer.Capture(null);
        }
        void Lost(object? sender, PointerCaptureLostEventArgs e) => End();
        layer.PointerMoved += Moved;
        layer.PointerReleased += Released;
        layer.PointerCaptureLost += Lost;
    }

    /// <summary>The panels' sizes go into the settings: the next start has them.</summary>
    private void KeepPanelSizes()
    {
        if (_windowLayer is not { } layer)
            return;
        var now = new Dictionary<string, double>
        {
            [LeftWindow] = layer.ColumnDefinitions[0].Width.Value, [RightWindow] = layer.ColumnDefinitions[4].Width.Value, [LogWindow] = layer.RowDefinitions[2].Height.Value,
        };
        foreach (var (key, size) in now)
            if (size >= LeastPanel)
                _windowSizes[key] = Math.Round(size);
        _settings.PanelSizes = new(_windowSizes);
        SaveSettings();
    }

    /// <summary>Shows or closes one of the game's windows; a closed one gives its place to the view.</summary>
    public void ShowGameWindow(string key, bool show)
    {
        if (_windowLayer is not { } layer || !_gameWindows.TryGetValue(key, out var w))
            return;
        if (w.IsVisible == show)
            return;
        if (!show)
        {
            // keep the size it was given, for when it comes back
            _windowSizes[key] = key == LogWindow ? layer.RowDefinitions[2].ActualHeight : w.Bounds.Width;
        }
        double size = show ? Math.Max(_windowSizes[key], 120) : 0;
        switch (key)
        {
            case LeftWindow:
                layer.ColumnDefinitions[0].Width = new GridLength(size);
                layer.ColumnDefinitions[1].Width = new GridLength(show ? 4 : 0);
                break;
            case RightWindow:
                layer.ColumnDefinitions[4].Width = new GridLength(size);
                layer.ColumnDefinitions[3].Width = new GridLength(show ? 4 : 0);
                break;
            case LogWindow:
                layer.RowDefinitions[2].Height = new GridLength(size);
                layer.RowDefinitions[1].Height = new GridLength(show ? 4 : 0);
                break;
        }
        w.IsVisible = show;
        _windowSplitters[key].IsVisible = show;
        if (_windowItems.TryGetValue(key, out var item))
            item.IsChecked = show;
        _view.Redraw();
    }

    /// <summary>«Вид → Окна» (only in the game's look).</summary>
    private Control[] WindowMenuItems()
    {
        if (!GameLook.On)
            return Array.Empty<Control>();
        MenuItem Item(string key, string header)
        {
            var m = Ui.Check(header, true, v => ShowGameWindow(key, v));
            _windowItems[key] = m;
            return m;
        }
        return new Control[]
        {
            Ui.Menu("Окна",
                Item(LeftWindow, "Сцена, библиотека и файлы игры (слева)"),
                Item(RightWindow, "Свойства и просмотр (справа)"),
                Item(LogWindow, "Журнал, ошибки, сборка, консоль (внизу)")),
        };
    }

    /// <summary>The windows' titles follow the left tab.</summary>
    private void WindowTitles(bool assets, bool items)
    {
        if (_gameWindows.TryGetValue(LeftWindow, out var left))
            left.Title = _leftTabs.SelectedItem == _assetsTab ? "Файлы игры" : _leftTabs.SelectedItem == _itemsTab ? "Библиотека" : "Сцена";
        if (_gameWindows.TryGetValue(RightWindow, out var right))
            right.Title = assets ? "Просмотр" : items ? "Из библиотеки" : "Свойства";
    }
}
