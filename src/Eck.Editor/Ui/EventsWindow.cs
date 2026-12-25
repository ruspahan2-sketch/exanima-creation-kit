using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «События уровня» (ТЗ §11): every event the open level holds and what follows it — triggers (exits, arrivals,
/// checkpoints, scripts, memories), the signals of levers, buttons and plates, the keys of doors. A row's click chooses
/// its object in the level (its properties edit it); the buttons add triggers. The colour square is the trigger
/// frame's colour in the view. «Граф» (0.9.33) shows the same events as boxes and arrows (<see cref="EventGraphView"/>).
/// </summary>
public sealed class EventsWindow : Window
{
    private readonly Func<IReadOnlyList<LevelEvent>> _events;
    private readonly Action<object> _select;
    private readonly Action<TriggerKind, bool> _add;
    private readonly StackPanel _rows = new() { Spacing = 1 };
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly ComboBox _filter;
    private readonly List<string> _rowTexts = new();
    private readonly List<LevelEvent> _shown = new();
    private readonly EventGraphView _graph = new();
    private readonly Control _table;
    private readonly ToggleButton _tableButton, _graphButton;
    private static readonly IBrush Hover = new SolidColorBrush(Color.FromArgb(0x40, 0xE8, 0xA8, 0x4A));
    private static readonly LevelEventKind?[] Filters =
    [
        null, LevelEventKind.Exit, LevelEventKind.Arrival, LevelEventKind.Checkpoint, LevelEventKind.Script, LevelEventKind.Memory,
        LevelEventKind.Alarm, LevelEventKind.Signal, LevelEventKind.Key,
    ];

    public EventsWindow(Func<IReadOnlyList<LevelEvent>> events, Action<object> select, Action<TriggerKind, bool> add, Action own)
    {
        _events = events;
        _select = select;
        _add = add;
        Title = "События уровня";
        Width = 1100;
        Height = 760;
        MinWidth = 760;
        MinHeight = 420;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var intro = Ui.Text("Что в уровне случается и что за этим следует — так, как это записано в файлах уровня: триггеры (невидимые " +
                            "объёмы), сигналы рычагов, кнопок и плит, ключи дверей; «Граф» — то же схемой. Щёлкните строку или коробку — объект " +
                            "выберется в уровне, его свойства справа в редакторе. Скрипты пишет игра своим языком; редактор их не выполняет.", 12, Ui.Dim);
        intro.TextWrapping = TextWrapping.Wrap;

        _filter = new ComboBox
        {
            ItemsSource = Filters.Select(f => f == null ? "Все события" : LevelEvents.KindText(f.Value)).ToList(),
            SelectedIndex = 0,
            MinWidth = 180,
            Margin = new Thickness(0, 0, 12, 0),
        };
        _filter.SelectionChanged += (_, _) => Refresh();
        _tableButton = Ui.Toggle("Таблица");
        _tableButton.IsChecked = true;
        _graphButton = Ui.Toggle("Граф");
        _graphButton.Margin = new Thickness(0, 0, 14, 0);
        ToolTip.SetTip(_graphButton, "События как схема: коробки — объекты уровня и то, куда события ведут, стрелки — сигналы, ключи, переходы");
        _tableButton.Click += (_, _) => ShowGraph(false);
        _graphButton.Click += (_, _) => ShowGraph(true);
        _graph.Chosen += node =>
        {
            if (node.Object != null)
                _select(node.Object);
        };
        var adds = Ui.Row(
            Ui.Text("Добавить:", 12),
            Ui.Button("Контрольная точка", () => _add(TriggerKind.Script, true), "Сохраняет игру, когда персонаж входит"),
            Ui.Button("Выход", () => _add(TriggerKind.Exit, false), "Переход в другой уровень"),
            Ui.Button("Прибытие", () => _add(TriggerKind.Arrival, false), "Куда игра ставит пришедшего из другого уровня"),
            Ui.Button("Зона со скриптом", () => _add(TriggerKind.Script, false), "Скрипт игры при входе"),
            Ui.Button("Тревога", () => _add(TriggerKind.Alarm, false), "Игрок входит без пропуска — просыпаются спящие стражи в 8 м"),
            Ui.Button("Свои события…", own, "Когда существо погибло, игрок подошёл, вещь взята, дверь открылась — сделать своё: из блоков"));
        foreach (var c in adds.Children)
            c.Margin = new Thickness(0, 0, 6, 0);
        if (adds.Children[0] is TextBlock label)
            label.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var views = Ui.Row(_tableButton, _graphButton);
        DockPanel.SetDock(views, Dock.Left);
        bar.Children.Add(views);
        DockPanel.SetDock(_filter, Dock.Left);
        bar.Children.Add(_filter);
        bar.Children.Add(adds);
        var head = new Border { Padding = new Thickness(10, 8), Child = Ui.Column(0, intro, bar) };

        var table = new DockPanel();
        var header = RowLine(null, ["Когда", "Что происходит", "Объект"], Ui.Accent, true);
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        table.Children.Add(new ScrollViewer { Content = _rows });
        _table = table;
        _graph.IsVisible = false;

        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = _state };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Padding = new Thickness(6, 4), Child = new Panel { Children = { table, _graph } } });
        Content = root;
        Refresh();
    }

    public IReadOnlyList<string> RowTexts => _rowTexts;
    public EventGraphView GraphView => _graph;
    public bool GraphShown => _graph.IsVisible;

    /// <summary>The graph (true) or the table (false), as the two buttons do.</summary>
    public void ShowGraph(bool graph)
    {
        if (!graph)
            _graphFilter = -1;
        _graph.IsVisible = graph;
        _table.IsVisible = !graph;
        _tableButton.IsChecked = !graph;
        _graphButton.IsChecked = graph;
        if (graph)
            _graph.Focus();
        Refresh();
    }
    public string StateText => _state.Text ?? "";

    /// <summary>Shows only the events of <paramref name="kind"/> (null — all), as the filter does.</summary>
    public void Show(LevelEventKind? kind) => _filter.SelectedIndex = Math.Max(0, Array.IndexOf(Filters, kind));

    /// <summary>Chooses the object of row <paramref name="k"/> in the level, as a click on the row does.</summary>
    public void ChooseRow(int k)
    {
        if (k >= 0 && k < _shown.Count)
            _select(_shown[k].Subject);
    }

    /// <summary>The table again from the level (after an edit).</summary>
    public void Refresh()
    {
        _rows.Children.Clear();
        _rowTexts.Clear();
        _shown.Clear();
        var all = _events();
        var kind = _filter.SelectedIndex > 0 ? Filters[_filter.SelectedIndex] : null;
        foreach (var e in all.Where(e => kind == null || e.Kind == kind).OrderBy(e => e.Kind).ThenBy(e => e.Subject.Index))
        {
            string[] cells = [e.When, e.Then, $"№{e.Subject.Index + 1} {e.Subject.Label}"];
            _rowTexts.Add(string.Join(" | ", cells));
            _shown.Add(e);
            var subject = e.Subject;
            var line = new Border
            {
                Background = Brushes.Transparent,
                Child = RowLine(Colour(e.Kind), cells, null, false),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            line.PointerEntered += (_, _) => line.Background = Hover;
            line.PointerExited += (_, _) => line.Background = Brushes.Transparent;
            line.PointerPressed += (_, _) => _select(subject);
            _rows.Children.Add(line);
        }
        if (_shown.Count == 0)
            _rows.Children.Add(Ui.Text(all.Count == 0
                ? "В открытом уровне событий нет. Добавьте триггер кнопками выше или откройте уровень игры (Файл → Открыть уровень игры)."
                : "Событий этого вида в уровне нет.", 12, Ui.Dim));
        _state.Text = all.Count == 0 ? "Событий нет." :
            "Событий в уровне: " + all.Count + " — " +
            string.Join(", ", all.GroupBy(e => e.Kind).OrderBy(g => g.Key).Select(g => $"{LevelEvents.KindText(g.Key).ToLowerInvariant()} {g.Count()}")) + ".";
        if (_graph.IsVisible)
        {
            var graph = LevelEventGraph.Build(_shown);
            // the whole graph when it is shown first or for another filter; after an edit the view stays
            _graph.Show(graph, fit: _filter.SelectedIndex != _graphFilter);
            _graphFilter = _filter.SelectedIndex;
            _state.Text += $" Граф: коробок {graph.Nodes.Count}, стрелок {graph.Edges.Count}. Слева — что начинает, справа — что следует; " +
                           "пунктир — не объект уровня (другой уровень, сохранение, скрипт). Щелчок по коробке — выбрать объект в уровне; " +
                           "тянуть пустое место — сдвинуть, колесо — ближе и дальше, Home — весь граф.";
        }
    }

    /// <summary>The filter the graph was last shown for (−1 — not shown yet).</summary>
    private int _graphFilter = -1;

    /// <summary>The colour of an event's square: the trigger frame's colour, amber for signals, gold for keys.</summary>
    private static IBrush Colour(LevelEventKind kind)
    {
        var v = kind switch
        {
            LevelEventKind.Exit => LevelView.TriggerColour(TriggerKind.Exit),
            LevelEventKind.Arrival => LevelView.TriggerColour(TriggerKind.Arrival),
            LevelEventKind.Checkpoint or LevelEventKind.Script => LevelView.TriggerColour(TriggerKind.Script),
            LevelEventKind.Memory => LevelView.TriggerColour(TriggerKind.Memory),
            LevelEventKind.Alarm => LevelView.TriggerColour(TriggerKind.Alarm),
            LevelEventKind.Signal => new System.Numerics.Vector4(0.95f, 0.85f, 0.35f, 1f),
            LevelEventKind.Key => new System.Numerics.Vector4(0.85f, 0.7f, 0.45f, 1f),
            _ => LevelView.TriggerColour(TriggerKind.Other),
        };
        return new SolidColorBrush(Color.FromRgb((byte)(v.X * 255), (byte)(v.Y * 255), (byte)(v.Z * 255)));
    }

    /// <summary>Columns: the colour square, when, what follows, the object.</summary>
    private const string Columns = "18,2*,3*,220";

    private static Control RowLine(IBrush? square, IReadOnlyList<string> cells, IBrush? colour, bool bold)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns) };
        if (square != null)
            grid.Children.Add(new Border { Width = 10, Height = 10, Background = square, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
        for (int k = 0; k < cells.Count; k++)
        {
            var t = Ui.Text(cells[k], 12, colour, bold ? FontWeight.SemiBold : FontWeight.Normal);
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Margin = new Thickness(4, 2);
            ToolTip.SetTip(t, bold ? null : cells[k]);
            Grid.SetColumn(t, k + 1);
            grid.Children.Add(t);
        }
        return grid;
    }
}
