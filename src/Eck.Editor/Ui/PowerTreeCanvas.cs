using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Eck.Core.Powers;

namespace Eck.Editor.Ui;

/// <summary>
/// A power tree drawn the way the game's thaumaturgy screen draws it (research pwr): nodes at their file positions
/// (y down, the tree grows up), prerequisite links as Hermite curves with the file's tangent angles (FUN_1001d8c50:
/// direction of an angle θ = (sin 2πθ, cos 2πθ), the curve leaves the circles' edges), icons from the domain's atlas
/// (cell = power number − 1, 512-pixel cells, FUN_1001d3e30), variant nodes half size. Marks the editor adds: the
/// ring's colour = binding, a badge = the Insight technique, a dashed ring = never offered (Revelation), × = the exe
/// has no such power. Left drag moves a node (Shift — with all that grows from it), a dot at either end of a line moves that
/// end round its circle or over to another node, right or middle drag pans, the wheel zooms, Home fits.
/// </summary>
public sealed class PowerTreeCanvas : Control
{
    public const float Radius = 15f, VariantRadius = 9f;

    private PowerTree? _tree;
    private PowerNode? _selected;
    private Bitmap? _atlas;
    private int _atlasColumns = 1, _atlasRows = 1;
    private double _scale = 2;
    private Vector _pan; // world point at the centre
    private Point _last, _pressAt;
    private bool _panning, _moved;
    private PowerNode? _pressed;
    /// <summary>What moves with the pressed node and where each of them stood; the lines that were straight stay so.</summary>
    private readonly Dictionary<PowerNode, (float X, float Y)> _from = new();
    private readonly List<(PowerNode Node, PowerLink Link)> _straight = new();
    /// <summary>The tree before the drag, as a file: what the undo goes back to.</summary>
    private byte[] _before = [];
    private LineEnd? _end, _hover;
    private float _endTurn;
    private PowerNode? _over;
    private string? _overWhy;

    /// <summary>One end of a line: whose requirement it is and at which of the two nodes (<paramref name="AtNeeded"/> — at the one that is needed).</summary>
    public readonly record struct LineEnd(PowerNode Node, PowerLink Link, bool AtNeeded)
    {
        /// <summary>The node this end is at.</summary>
        public PowerNode Holder => AtNeeded ? Link.Target! : Node;
        public float Turn
        {
            get => AtNeeded ? Link.CurveB : Link.CurveA;
            set
            {
                if (AtNeeded)
                    Link.CurveB = value;
                else
                    Link.CurveA = value;
            }
        }
    }

    /// <summary>A node was chosen (null — none).</summary>
    public event Action<PowerNode?>? Selected;
    /// <summary>The mouse has changed the tree: what was done, and the tree before it as a file.</summary>
    public event Action<string, byte[]>? Edited;
    /// <summary>Something that cannot be done was asked for: why.</summary>
    public event Action<string>? Refused;
    /// <summary>In link mode: the node clicked.</summary>
    public event Action<PowerNode>? Picked;

    /// <summary>Waiting for a click on a node to pick it (adding a prerequisite).</summary>
    public bool PickMode { get; set; }
    /// <summary>Nodes with a problem the game would choke on (red ring).</summary>
    public HashSet<PowerNode> Bad { get; } = new();

    public PowerTreeCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public PowerTree? Tree
    {
        get => _tree;
        set
        {
            _tree = value;
            if (_selected != null && value?.Nodes.Contains(_selected) != true)
                _selected = null;
            _hover = _end = null;
            _pressed = null;
            InvalidateVisual();
        }
    }

    public PowerNode? SelectedNode
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    /// <summary>The domain's icon atlas (as decoded) and its grid (columns, rows of the original texture's 512-px cells).</summary>
    /// <summary>Abilities of the project's own among the nodes (tree and number of the key): the kit's module does them.</summary>
    public HashSet<uint> Own { get; } = [];

    public void SetAtlas(Bitmap? atlas, int columns, int rows)
    {
        _atlas = atlas;
        _atlasColumns = Math.Max(1, columns);
        _atlasRows = Math.Max(1, rows);
        InvalidateVisual();
    }

    public double Zoom => _scale;

    /// <summary>The whole tree in view.</summary>
    public void Fit()
    {
        if (_tree is not { Nodes.Count: > 0 } t || Bounds.Width < 10 || Bounds.Height < 10)
            return;
        float minX = t.Nodes.Min(n => n.X), maxX = t.Nodes.Max(n => n.X);
        float minY = t.Nodes.Min(n => n.Y), maxY = t.Nodes.Max(n => n.Y);
        double w = maxX - minX + 4 * Radius + 60, h = maxY - minY + 4 * Radius + 50;
        // the legend takes the bottom: the tree goes above it
        double legend = LegendHeight + 16, room = Math.Max(100, Bounds.Height - legend);
        _scale = Math.Clamp(Math.Min(Bounds.Width / w, room / h), 0.5, 8);
        _pan = new Vector((minX + maxX) / 2.0, (minY + maxY) / 2.0 + 6 + legend / (2 * _scale));
        InvalidateVisual();
    }

    /// <summary>A free spot near <paramref name="from"/> (above it, as the trees grow up).</summary>
    public (float X, float Y) FreeSpot(PowerNode? from)
    {
        float x = from?.X ?? (float)_pan.X, y = (from?.Y ?? (float)_pan.Y) - 40;
        for (int i = 0; i < 40 && _tree != null && _tree.Nodes.Any(n => Math.Abs(n.X - x) < 2 * Radius && Math.Abs(n.Y - y) < 2 * Radius); i++)
            x += i % 2 == 0 ? 2.2f * Radius * (i + 1) : -2.2f * Radius * (i + 1);
        return (x, y);
    }

    private Point ToScreen(double x, double y) =>
        new(Bounds.Width / 2 + (x - _pan.X) * _scale, Bounds.Height / 2 + (y - _pan.Y) * _scale);

    private (double X, double Y) ToWorld(Point p) =>
        (_pan.X + (p.X - Bounds.Width / 2) / _scale, _pan.Y + (p.Y - Bounds.Height / 2) / _scale);

    private static float RadiusOf(PowerNode n) => n.Key.Variant != 0 ? VariantRadius : Radius;

    /// <summary>The node under a screen point, the topmost (last drawn) first.</summary>
    public PowerNode? NodeAt(Point p)
    {
        if (_tree == null)
            return null;
        var (x, y) = ToWorld(p);
        for (int i = _tree.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _tree.Nodes[i];
            double r = RadiusOf(n) + 3 / _scale;
            if ((n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y) <= r * r)
                return n;
        }
        return null;
    }

    /// <summary>Screen position of a node's centre (for checks).</summary>
    public Point ScreenOf(PowerNode n) => ToScreen(n.X, n.Y);

    /// <summary>Where the dot of an end of a line is on the screen: at the edge of its circle.</summary>
    public Point ScreenOf(LineEnd end)
    {
        var c = ToScreen(end.Holder.X, end.Holder.Y);
        double a = end.Turn * 2 * Math.PI, r = RadiusOf(end.Holder) * _scale + 2;
        return new Point(c.X + Math.Sin(a) * r, c.Y + Math.Cos(a) * r);
    }

    private IEnumerable<LineEnd> Ends() =>
        _tree is not { } tree ? [] : tree.Nodes.SelectMany(n => n.Links.Where(l => l.Target != null && tree.Nodes.Contains(l.Target)).SelectMany(l => new LineEnd[] { new(n, l, false), new(n, l, true) }));

    /// <summary>The end of a line under a screen point: the nearest; of those at one place — of the chosen node.</summary>
    public LineEnd? EndAt(Point p)
    {
        LineEnd? found = null;
        double best = double.MaxValue;
        foreach (var e in Ends())
        {
            var at = ScreenOf(e);
            // (on a small circle the dot must not take all of it)
            double reach = Math.Clamp(RadiusOf(e.Holder) * _scale * 0.4, 4, 9), d = Math.Sqrt((at.X - p.X) * (at.X - p.X) + (at.Y - p.Y) * (at.Y - p.Y));
            if (d > reach)
                continue;
            if (_selected != null && (e.Node == _selected || e.Link.Target == _selected))
                d -= 3;
            if (d < best)
            {
                best = d;
                found = e;
            }
        }
        return found;
    }

    // ---------------------------------------------------------------- drawing

    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x16));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x18, 0xA0, 0xB0, 0xD0)), 1);
    private static readonly IPen LinkPen = new Pen(new SolidColorBrush(Color.FromRgb(0x8C, 0x9C, 0xC8)), 2);
    private static readonly IPen LinkSelPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF0, 0xC0, 0x60)), 3);
    private static readonly IPen BadPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF0, 0x50, 0x40)), 3);
    private static readonly IPen GoodPen = new Pen(new SolidColorBrush(Color.FromRgb(0x70, 0xD0, 0x80)), 3);
    private static readonly IBrush DotBrush = new SolidColorBrush(Color.FromRgb(0xA8, 0xB8, 0xE0));
    private static readonly IBrush DotSelBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xC0, 0x60));

    /// <summary>Ring colours by binding: instant, sustained, continuous.</summary>
    public static readonly Color[] BindingColors =
    [
        Color.FromRgb(0xD8, 0xDC, 0xE8),
        Color.FromRgb(0x6C, 0xC8, 0xF0),
        Color.FromRgb(0xC0, 0x80, 0xF8),
    ];

    private static readonly string[] TechniqueMarks = ["", "1", "2", "3", "4", "5", "6", "7"];

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        context.FillRectangle(Back, new Rect(size));
        // faint grid every 25 units (the game's positions are in these units)
        double step = 25 * _scale;
        if (step > 8)
        {
            var (wx, wy) = ToWorld(new Point(0, 0));
            double x0 = ToScreen(Math.Floor(wx / 25) * 25, 0).X, y0 = ToScreen(0, Math.Floor(wy / 25) * 25).Y;
            for (double x = x0; x < size.Width; x += step)
                context.DrawLine(GridPen, new Point(x, 0), new Point(x, size.Height));
            for (double y = y0; y < size.Height; y += step)
                context.DrawLine(GridPen, new Point(0, y), new Point(size.Width, y));
        }
        if (_tree is not { } tree)
        {
            DrawLegend(context, size);
            return;
        }
        var hot = _end ?? _hover;
        foreach (var n in tree.Nodes)
        foreach (var l in n.Links)
        {
            // (a line that is held over another node is drawn where it would go)
            if (l.Target is { } t && tree.Nodes.Contains(t) && !(_over != null && _end?.Link == l))
                DrawLink(context, n, t, l, n == _selected || t == _selected || hot?.Link == l ? LinkSelPen : LinkPen);
        }
        if (_end is { } held && _over is { } over)
        {
            var (a, b) = held.AtNeeded ? (held.Node, over) : (over, held.Link.Target!);
            var would = new PowerLink { Target = b };
            PowerTree.Straighten(a, would);
            if (a != b)
                DrawLink(context, a, b, would, _overWhy == null ? GoodPen : BadPen);
        }
        foreach (var n in tree.Nodes)
            DrawNode(context, tree, n);
        if (_over is { } there)
            context.DrawEllipse(null, _overWhy == null ? GoodPen : BadPen, ToScreen(there.X, there.Y), RadiusOf(there) * _scale + 5, RadiusOf(there) * _scale + 5);
        if (IsEnabledForEdit && !PickMode && !(_over != null))
            foreach (var e in Ends())
            {
                bool lit = hot is { } h && h.Link == e.Link, own = lit && hot!.Value.AtNeeded == e.AtNeeded;
                double r = Math.Clamp(RadiusOf(e.Holder) * _scale * 0.16, 2.5, 5);
                context.DrawEllipse(lit || e.Node == _selected || e.Link.Target == _selected ? DotSelBrush : DotBrush, null, ScreenOf(e), own ? r + 3 : r, own ? r + 3 : r);
            }
        DrawLegend(context, size);
    }

    private void DrawLink(DrawingContext context, PowerNode from, PowerNode to, PowerLink link, IPen pen)
    {
        double a = link.CurveA * 2 * Math.PI, b = link.CurveB * 2 * Math.PI;
        var da = new Vector(Math.Sin(a), Math.Cos(a));
        var db = new Vector(Math.Sin(b), Math.Cos(b));
        var p0 = new Vector(from.X, from.Y) + da * RadiusOf(from);
        var p1 = new Vector(to.X, to.Y) + db * RadiusOf(to);
        double len = Math.Max(10, (p1 - p0).Length);
        var t0 = da * len;
        var t1 = -db * len;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            const int steps = 24;
            for (int i = 0; i <= steps; i++)
            {
                double s = i / (double)steps, s2 = s * s, s3 = s2 * s;
                var p = p0 * (2 * s3 - 3 * s2 + 1) + t0 * (s3 - 2 * s2 + s) + p1 * (-2 * s3 + 3 * s2) + t1 * (s3 - s2);
                var sp = ToScreen(p.X, p.Y);
                if (i == 0)
                    g.BeginFigure(sp, false);
                else
                    g.LineTo(sp);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geo);
    }

    private void DrawNode(DrawingContext context, PowerTree tree, PowerNode n)
    {
        var c = ToScreen(n.X, n.Y);
        double r = RadiusOf(n) * _scale;
        var key = n.Key;
        bool castable = PowerCatalog.Find(key) != null || Own.Contains(key.Value & 0xFFFF);
        // the icon, clipped to the circle; a dark disc when the atlas has no such cell
        context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x2C)), null, c, r, r);
        int cell = key.Number - 1;
        if (_atlas != null && cell >= 0 && cell < _atlasColumns * _atlasRows)
        {
            double cw = _atlas.Size.Width / _atlasColumns, ch = _atlas.Size.Height / _atlasRows;
            var src = new Rect(cell % _atlasColumns * cw, cell / _atlasColumns * ch, cw, ch);
            using (context.PushGeometryClip(new EllipseGeometry(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r))))
                context.DrawImage(_atlas, src, new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
        }
        if (key.Hidden)
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), null, c, r, r);
        var ringColor = BindingColors[Math.Clamp((int)key.Binding, 0, 2)];
        var ring = new Pen(new SolidColorBrush(ringColor), Math.Max(1.5, r * 0.14), key.Hidden ? new DashStyle([2, 1.5], 0) : null);
        context.DrawEllipse(null, ring, c, r, r);
        if (Bad.Contains(n))
            context.DrawEllipse(null, BadPen, c, r + 3, r + 3);
        if (n == _selected)
            context.DrawEllipse(null, new Pen(Ui.Accent, 2.5), c, r + 5, r + 5);
        // technique badge (top right) and the "cannot be cast" mark (bottom right)
        double br = Math.Max(6, r * 0.32);
        if (key.Technique > 0)
        {
            var at = new Point(c.X + r * 0.75, c.Y - r * 0.75);
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x4A)), null, at, br, br);
            var mark = Text(key.Technique < TechniqueMarks.Length ? TechniqueMarks[key.Technique] : "?", br * 1.4, Brushes.Black, FontWeight.Bold);
            context.DrawText(mark, new Point(at.X - mark.Width / 2, at.Y - mark.Height / 2));
        }
        if (!castable)
        {
            var at = new Point(c.X + r * 0.75, c.Y + r * 0.75);
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xC0, 0x40, 0x38)), null, at, br, br);
            var mark = Text("×", br * 1.6, Brushes.White, FontWeight.Bold);
            context.DrawText(mark, new Point(at.X - mark.Width / 2, at.Y - mark.Height / 2));
        }
        // the name under the node
        var name = tree.NameOf(n);
        if (name.Length > 0 && _scale > 0.9)
        {
            var label = Text(name, 12, castable ? Brushes.Gainsboro : new SolidColorBrush(Color.FromRgb(0x9A, 0x96, 0x90)));
            var pos = new Point(c.X - label.Width / 2, c.Y + r + 4);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x90, 0x0E, 0x10, 0x16)), null, new Rect(pos.X - 2, pos.Y, label.Width + 4, label.Height));
            context.DrawText(label, pos);
        }
    }

    private static FormattedText Text(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(Tongue.T(s), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(GameLook.Font ?? FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private const int LegendLines = 6, LegendStep = 17;
    private static double LegendHeight => LegendLines * LegendStep + 10;

    /// <summary>What the marks mean, down on the left; what the mouse does, down on the right.</summary>
    private void DrawLegend(DrawingContext context, Size size)
    {
        var marks = new (Color? Ring, string Text)[]
        {
            (BindingColors[0], "кольцо: мгновенная"),
            (BindingColors[1], "кольцо: удерживаемая"),
            (BindingColors[2], "кольцо: длительная (нужна «Непрерывность»)"),
            (null, "1–7 на значке: нужная техника Прозрения"),
            (null, "пунктир: дерево не предлагает (Откровение)"),
            (null, "×: игра не умеет применять эту силу"),
        };
        var hands = PickMode ? ["ЩЁЛКНИТЕ узел, который нужен выбранному"] : !IsEnabledForEdit ? ["ПКМ: сдвиг · колесо: масштаб · Home: всё дерево"] : new[]
        {
            "Тяните УЗЕЛ: он переезжает. С Shift — со всей своей веткой",
            "Тяните ТОЧКУ на конце линии: линия выйдет из круга с другой стороны",
            "Точку на другой узел: линия пойдёт к нему",
            "Двойной щелчок по точке: линия ровная",
            "Ctrl: ровными шагами · Ctrl+Z: отменить",
            "ПКМ: сдвиг · колесо: масштаб · Home: всё дерево",
        };
        double left = 0;
        left = Lines(marks, 10, false);
        Lines(hands.Select(h => ((Color?)null, h)).ToArray(), Math.Max(left + 20, size.Width - 10), true);

        double Lines((Color? Ring, string Text)[] lines, double x, bool fromRight)
        {
            var texts = lines.Select(l => (l.Ring, Text: Text(l.Text, 12, PickMode && fromRight ? Ui.Accent : Brushes.Gainsboro))).ToList();
            double wide = texts.Max(t => t.Text.Width + (t.Ring != null ? 18 : 0)), y = size.Height - 10 - lines.Length * LegendStep;
            if (fromRight)
                x = Math.Max(left + 20, x - wide);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xB0, 0x0A, 0x0B, 0x10)), null, new Rect(x - 6, y - 6, wide + 12, lines.Length * LegendStep + 10));
            foreach (var (ring, text) in texts)
            {
                if (ring is { } col)
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(col), 2.5), new Point(x + 6, y + 8), 5.5, 5.5);
                context.DrawText(text, new Point(x + (ring != null ? 18 : 0), y));
                y += LegendStep;
            }
            return x + wide;
        }
    }

    // ---------------------------------------------------------------- input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        _last = p;
        if (props.IsRightButtonPressed || props.IsMiddleButtonPressed)
        {
            _panning = true;
            e.Pointer.Capture(this);
            return;
        }
        if (!props.IsLeftButtonPressed)
            return;
        var node = NodeAt(p);
        if (PickMode)
        {
            if (node != null)
                Picked?.Invoke(node);
            return;
        }
        if (_tree is { } tree && IsEnabledForEdit && EndAt(p) is { } end)
        {
            _before = tree.Write();
            if (e.ClickCount == 2)
            {
                if (!PowerTree.IsStraight(end.Node, end.Link))
                {
                    PowerTree.Straighten(end.Node, end.Link);
                    Edited?.Invoke($"Линия «{tree.NameOf(end.Node)}» — «{tree.NameOf(end.Link.Target!)}» выпрямлена", _before);
                }
                InvalidateVisual();
                return;
            }
            _end = end;
            _endTurn = end.Turn;
            _pressAt = p;
            _moved = false;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }
        _selected = node;
        Selected?.Invoke(node);
        InvalidateVisual();
        if (node != null && _tree is { } whole)
        {
            _pressed = node;
            _pressAt = p;
            _moved = false;
            _before = IsEnabledForEdit ? whole.Write() : [];
            _from.Clear();
            foreach (var n in e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? whole.Branch(node) : [node])
                _from[n] = (n.X, n.Y);
            _straight.Clear();
            _straight.AddRange(whole.Nodes.SelectMany(n => n.Links.Where(l => l.Target != null && _from.ContainsKey(n) != _from.ContainsKey(l.Target) && PowerTree.IsStraight(n, l)).Select(l => (n, l))));
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var d = p - _last;
        _last = p;
        if (_panning)
        {
            _pan -= d / _scale;
            InvalidateVisual();
        }
        else if (_end is { } end && _tree is { } tree)
        {
            var total = p - _pressAt;
            if (!_moved && Math.Abs(total.X) + Math.Abs(total.Y) < 4)
                return;
            _moved = true;
            _over = NodeAt(p) is { } n && n != end.Holder ? n : null;
            _overWhy = _over != null ? tree.CannotMoveEnd(end.Node, end.Link, end.AtNeeded, _over) : null;
            if (_over == null)
            {
                var (x, y) = ToWorld(p);
                float turn = PowerTree.Turn((float)(x - end.Holder.X), (float)(y - end.Holder.Y));
                end.Turn = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? MathF.Round(turn * 24) / 24 : turn;
            }
            InvalidateVisual();
        }
        else if (_pressed != null)
        {
            var total = p - _pressAt;
            if (!_moved && Math.Abs(total.X) + Math.Abs(total.Y) < 4)
                return; // a click, not a drag
            if (!IsEnabledForEdit)
            {
                if (!_moved)
                    Refused?.Invoke("Откройте или создайте проект (меню «Файл»): правки дерева сохраняются в проект.");
                _moved = true;
                return;
            }
            _moved = true;
            float dx = (float)(total.X / _scale), dy = (float)(total.Y / _scale);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                var (x0, y0) = _from[_pressed];
                dx = MathF.Round((x0 + dx) / 5) * 5 - x0;
                dy = MathF.Round((y0 + dy) / 5) * 5 - y0;
            }
            foreach (var (n, (x, y)) in _from)
            {
                n.X = x + dx;
                n.Y = y + dy;
            }
            foreach (var (n, l) in _straight)
                PowerTree.Straighten(n, l);
            InvalidateVisual();
        }
        else
        {
            var over = !PickMode && IsEnabledForEdit ? EndAt(p) : null;
            if (over != _hover)
            {
                _hover = over;
                InvalidateVisual();
            }
            Cursor = over != null || NodeAt(p) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover == null)
            return;
        _hover = null;
        InvalidateVisual();
    }

    /// <summary>What the mouse has moved so far goes back (Esc, or the mouse is taken away).</summary>
    private void Cancel()
    {
        if (_end is { } end)
            end.Turn = _endTurn;
        if (_pressed != null && _moved && IsEnabledForEdit)
        {
            foreach (var (n, (x, y)) in _from)
            {
                n.X = x;
                n.Y = y;
            }
            foreach (var (n, l) in _straight)
                PowerTree.Straighten(n, l);
        }
        Stop();
    }

    private void Stop()
    {
        _panning = _moved = false;
        _pressed = _over = null;
        _overWhy = null;
        _end = null;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_end != null || _pressed != null || _panning)
            Cancel();
    }

    /// <summary>Nodes may be dragged (the editor turns it off without a project).</summary>
    public bool IsEnabledForEdit { get; set; } = true;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        string? done = null, why = null;
        if (_tree is { } tree && _moved && IsEnabledForEdit)
        {
            if (_end is { } end)
            {
                string node = tree.NameOf(end.Node), needed = tree.NameOf(end.Link.Target!);
                if (_over is { } over)
                {
                    // (on the way there the line has turned: it goes as it went)
                    end.Turn = _endTurn;
                    why = _overWhy;
                    if (why == null && tree.MoveEnd(end.Node, end.Link, end.AtNeeded, over))
                        done = end.AtNeeded ? $"«{node}» теперь требует «{tree.NameOf(over)}» вместо «{needed}»" : $"«{needed}» теперь нужен узлу «{tree.NameOf(over)}», а не «{node}»";
                }
                else
                {
                    end.Turn = MathF.Round(end.Turn, 4);
                    done = $"Линия «{node}» — «{needed}» повёрнута у круга «{(end.AtNeeded ? needed : node)}»";
                }
            }
            else if (_pressed != null)
            {
                foreach (var n in _from.Keys)
                {
                    // two decimals, as the game's files hold
                    n.X = MathF.Round(n.X, 2);
                    n.Y = MathF.Round(n.Y, 2);
                }
                foreach (var (n, l) in _straight)
                    PowerTree.Straighten(n, l);
                done = _from.Count > 1 ? $"«{tree.NameOf(_pressed)}» передвинут вместе с веткой ({_from.Count})" : $"«{tree.NameOf(_pressed)}» передвинут";
            }
        }
        else if (_end is { } clicked)
        {
            // (the dot is at the edge of the circle: a click there is a click at the node)
            _selected = clicked.Holder;
            Stop();
            Selected?.Invoke(_selected);
        }
        Stop();
        e.Pointer.Capture(null);
        if (done != null)
            Edited?.Invoke(done, _before);
        else if (why != null)
            Refused?.Invoke(why);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        var (wx, wy) = ToWorld(p);
        _scale = Math.Clamp(_scale * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 0.4, 12);
        // keep the point under the cursor in place
        _pan = new Vector(wx - (p.X - Bounds.Width / 2) / _scale, wy - (p.Y - Bounds.Height / 2) / _scale);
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
        else if (e.Key == Key.Escape && (_end != null || _pressed != null))
        {
            Cancel();
            e.Handled = true;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.PreviousSize.Width < 10)
            Fit();
    }
}
