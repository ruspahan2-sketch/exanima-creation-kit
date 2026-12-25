using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Levels;

namespace Eck.Editor.Ui;

/// <summary>
/// The graph of the level's events (ТЗ §11 «визуальный Node Graph», 0.9.33): boxes — the level's triggers, levers,
/// buttons, plates, keys, doors, and what events lead to outside the level; arrows — the events, signed (signal,
/// unlocks, passage, save). What starts is on the left, what follows on the right. Left button on a box — chooses its
/// object in the level; drag the empty place (or with the right or middle button) — move the view; wheel — nearer,
/// further; Home — all of it.
/// </summary>
public sealed class EventGraphView : Control
{
    public const double NodeWidth = 236, NodeHeight = 46, ColumnGap = 120, RowGap = 14;
    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x12, 0x13, 0x16));
    private static readonly IBrush NodeBack = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x25));
    private static readonly IBrush NodeBackOutside = new SolidColorBrush(Color.FromRgb(0x18, 0x19, 0x1C));

    private LevelEventGraph _graph = new();
    private double _scale = 1;
    private Vector _offset;
    private Point _last;
    private bool _panning, _fitted;
    private EventNode? _hover, _selected;

    public EventGraphView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>A box was clicked: its object (null — not an object of the level).</summary>
    public event Action<EventNode>? Chosen;

    public LevelEventGraph Graph => _graph;
    public EventNode? SelectedNode => _selected;
    public double Zoom => _scale;
    /// <summary>What the last drawing held (for checks).</summary>
    public int DrawnNodes { get; private set; }
    public int DrawnEdges { get; private set; }

    /// <summary>A new graph; the view fits it when it is shown the first time (and when <paramref name="fit"/>).</summary>
    public void Show(LevelEventGraph graph, bool fit = false)
    {
        var chosen = _selected?.Object;
        _graph = graph;
        _hover = null;
        _selected = chosen != null ? graph.Nodes.FirstOrDefault(n => ReferenceEquals(n.Object, chosen)) : null;
        if (fit || !_fitted)
            Fit();
        InvalidateVisual();
    }

    /// <summary>The box's frame in graph space.</summary>
    public static Rect Box(EventNode n) => new(n.Column * (NodeWidth + ColumnGap), n.Row * (NodeHeight + RowGap), NodeWidth, NodeHeight);

    /// <summary>Where a point of graph space is on the view.</summary>
    public Point ToScreen(Point g) => new(g.X * _scale + _offset.X, g.Y * _scale + _offset.Y);

    private Point ToGraph(Point s) => new((s.X - _offset.X) / _scale, (s.Y - _offset.Y) / _scale);

    /// <summary>The middle of a box on the view.</summary>
    public Point ScreenOf(EventNode n) => ToScreen(Box(n).Center);

    public EventNode? NodeAt(Point screen)
    {
        var g = ToGraph(screen);
        return _graph.Nodes.LastOrDefault(n => Box(n).Contains(g));
    }

    /// <summary>All of the graph in the view (Home); a big one — at a size the boxes can still be read, from the top.</summary>
    public void Fit()
    {
        var size = Bounds.Size;
        if (size.Width < 10 || size.Height < 10)
            return;
        _fitted = true;
        if (_graph.Nodes.Count == 0)
        {
            _scale = 1;
            _offset = new Vector(20, 20);
            InvalidateVisual();
            return;
        }
        double w = _graph.Columns * (NodeWidth + ColumnGap) - ColumnGap, h = _graph.Rows * (NodeHeight + RowGap) - RowGap;
        _scale = Math.Clamp(Math.Min((size.Width - 40) / w, (size.Height - 40) / h), 0.75, 1.2);
        double x = w * _scale < size.Width ? (size.Width - w * _scale) / 2 : 20;
        double y = h * _scale < size.Height ? (size.Height - h * _scale) / 2 : 20;
        _offset = new Vector(x, y);
        InvalidateVisual();
    }

    /// <summary>Chooses a box as a click does (and brings it into the view).</summary>
    public void Choose(EventNode node)
    {
        _selected = node;
        var s = ScreenOf(node);
        if (s.X < 0 || s.Y < 0 || s.X > Bounds.Width || s.Y > Bounds.Height)
            _offset += new Vector(Bounds.Width / 2 - s.X, Bounds.Height / 2 - s.Y);
        InvalidateVisual();
        Chosen?.Invoke(node);
    }

    public static Color ColourOf(LevelEventKind kind) => Color.Parse(LevelEventGraph.Colour(kind));

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        context.FillRectangle(Back, new Rect(size));
        DrawnNodes = DrawnEdges = 0;
        if (!_fitted)
            Fit();
        if (_graph.Nodes.Count == 0)
        {
            context.DrawText(Text("В открытом уровне событий нет — граф пуст.", Colors.Gray, 14), new Point(20, 20));
            return;
        }
        var view = new Rect(ToGraph(new Point(0, 0)), ToGraph(new Point(size.Width, size.Height))).Inflate(NodeWidth);
        var focus = _hover ?? _selected;
        bool labels = _scale >= 0.6;
        foreach (var e in _graph.Edges)
        {
            var a = Box(_graph.Nodes[e.From]);
            var b = Box(_graph.Nodes[e.To]);
            if (!view.Intersects(a.Union(b)))
                continue;
            bool lit = focus != null && (e.From == focus.Id || e.To == focus.Id);
            var c = ColourOf(e.Kind);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(lit ? (byte)0xFF : focus != null ? (byte)0x50 : (byte)0xB0, c.R, c.G, c.B)), lit ? 2.4 : 1.4);
            var p0 = ToScreen(new Point(a.Right, a.Center.Y));
            var p1 = ToScreen(new Point(b.Left, b.Center.Y));
            double dx = Math.Max(40 * _scale, Math.Abs(p1.X - p0.X) * 0.5);
            var c0 = p0 + new Vector(dx, 0);
            var c1 = p1 - new Vector(dx, 0);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(p0, false);
                g.CubicBezierTo(c0, c1, p1);
                g.EndFigure(false);
            }
            context.DrawGeometry(null, pen, geometry);
            // the arrowhead at the target
            double s = 7 * Math.Max(0.6, _scale);
            context.DrawLine(pen, p1, p1 + new Vector(-s, -s * 0.6));
            context.DrawLine(pen, p1, p1 + new Vector(-s, s * 0.6));
            if (labels && (lit || focus == null))
            {
                // the middle of the curve
                var mid = new Point(0.125 * p0.X + 0.375 * c0.X + 0.375 * c1.X + 0.125 * p1.X, 0.125 * p0.Y + 0.375 * c0.Y + 0.375 * c1.Y + 0.125 * p1.Y);
                var t = Text(e.Text, Color.FromArgb(lit ? (byte)0xFF : (byte)0xC0, c.R, c.G, c.B), 11 * Math.Clamp(_scale, 0.8, 1.2));
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(0xC0, 0x12, 0x13, 0x16)), new Rect(mid.X - t.Width / 2 - 2, mid.Y - t.Height / 2, t.Width + 4, t.Height));
                context.DrawText(t, new Point(mid.X - t.Width / 2, mid.Y - t.Height / 2));
            }
            DrawnEdges++;
        }
        foreach (var n in _graph.Nodes)
        {
            var box = Box(n);
            if (!view.Intersects(box))
                continue;
            var r = new Rect(ToScreen(box.TopLeft), ToScreen(box.BottomRight));
            var c = ColourOf(n.Kind);
            bool chosen = ReferenceEquals(n, _selected), hovered = ReferenceEquals(n, _hover);
            var border = new Pen(new SolidColorBrush(chosen ? Colors.White : Color.FromArgb(hovered ? (byte)0xFF : (byte)0x90, c.R, c.G, c.B)),
                chosen ? 2.2 : hovered ? 1.8 : 1, n.Object == null ? new DashStyle([4, 3], 0) : null);
            context.DrawRectangle(n.Object == null ? NodeBackOutside : NodeBack, border, r, 4 * _scale, 4 * _scale);
            context.FillRectangle(new SolidColorBrush(c), new Rect(r.X, r.Y, Math.Max(3, 5 * _scale), r.Height));
            if (_scale >= 0.35)
            {
                double pad = 10 * _scale, width = r.Width - pad - 6 * _scale;
                var title = Text(n.Title, Colors.Gainsboro, 13 * _scale, width, bold: true);
                context.DrawText(title, new Point(r.X + pad, r.Y + 5 * _scale));
                var role = Text(n.Role, Color.FromRgb(0x96, 0x9C, 0xA6), 11 * _scale, width);
                context.DrawText(role, new Point(r.X + pad, r.Y + 25 * _scale));
            }
            DrawnNodes++;
        }
    }

    private static FormattedText Text(string text, Color colour, double size, double width = 0, bool bold = false)
    {
        var f = new FormattedText(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(GameLook.Font ?? FontFamily.Default, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), Math.Max(4, size), new SolidColorBrush(colour));
        if (width > 0)
        {
            f.MaxTextWidth = width;
            f.MaxLineCount = 1;
            f.Trimming = TextTrimming.CharacterEllipsis;
        }
        return f;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        _last = p;
        var node = props.IsLeftButtonPressed ? NodeAt(p) : null;
        if (node != null)
        {
            Choose(node);
            e.Handled = true;
            return;
        }
        _panning = true;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_panning)
        {
            _offset += p - _last;
            _last = p;
            InvalidateVisual();
            return;
        }
        _last = p;
        var over = NodeAt(p);
        if (!ReferenceEquals(over, _hover))
        {
            _hover = over;
            Cursor = over != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            ToolTip.SetTip(this, over == null ? null : $"{over.Title}\n{over.Role}" + (over.Object != null ? "\nщелчок — выбрать в уровне" : ""));
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _panning = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover != null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        var g = ToGraph(p);
        _scale = Math.Clamp(_scale * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 0.2, 2.5);
        // the point under the cursor stays
        _offset = new Vector(p.X - g.X * _scale, p.Y - g.Y * _scale);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Home)
        {
            Fit();
            e.Handled = true;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted)
            Fit();
    }
}
