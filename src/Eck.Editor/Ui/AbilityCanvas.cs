using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Abilities;

namespace Eck.Editor.Ui;

/// <summary>
/// The blocks of an ability or of an event of a level as boxes on a sheet (0.9.52, ТЗ §8.3): the course goes from the mark of the beginning — for
/// an event it is a box that says what is waited for — down the arrows; a question has two ways out, green and red. Left button chooses a box and drags it; pulled from the dot under a box, an arrow is led to
/// another one — or to the empty place, where a list of blocks comes; a double click on the empty place — a new block there. The middle
/// button or the empty place moves the sheet, the wheel — nearer, further, Home — all of it, Delete — the chosen one goes.
/// </summary>
public sealed class AbilityCanvas : Control
{
    public const double BoxWidth = 216, BoxHeight = 66;
    private const double Dot = 6;
    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x12, 0x13, 0x16)), BoxBack = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x25));

    public static readonly Color AskColour = Color.Parse("#D9A05B"), ActColour = Color.Parse("#7FA8D9"), FlowColour = Color.Parse("#8E8A9E"), YesColour = Color.Parse("#8DB27A"), NoColour = Color.Parse("#C4675C");

    private const double HeadHeight = 46, HeadGap = 30;
    private BlockScript? _script;
    private int _chosen, _hover;
    private (int Node, bool Second)? _pull;
    private Point _pullTo, _last, _pressed;
    private double _scale = 1;
    private Vector _offset = new(20, 20);
    private bool _panning, _dragging, _moved, _fitted, _overHead;

    public AbilityCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>What is written when nothing is open, and when it has no blocks yet.</summary>
    public string NothingText { get; init; } = "";
    public string EmptyText { get; init; } = "";
    /// <summary>The beginning is a box with words (what an event waits for), not a dot.</summary>
    public bool HeadBox { get; init; }
    /// <summary>The box of the beginning was pressed.</summary>
    public event Action? HeadChosen;

    public event Action<int>? Chosen;
    public event Action<int>? Moved;
    /// <summary>A new block is asked for at a place of the sheet.</summary>
    public event Action<Point>? NewAt;
    public event Action<int>? DeleteAsked;
    /// <summary>A way out was led to a block (0 — let go over the empty place, at <c>Point</c> of the sheet).</summary>
    public event Action<int, bool, int, Point>? Linked;

    public int ChosenNode => _chosen;
    public int DrawnBoxes { get; private set; }
    public int DrawnArrows { get; private set; }

    public void Show(BlockScript? script, int chosen, bool fit = false)
    {
        _script = script;
        _chosen = chosen;
        _hover = 0;
        _pull = null;
        if (fit)
            Fit();
        InvalidateVisual();
    }

    public static Color ColourOf(AbilityNode n) => AbilityBlocks.Find(n.Kind)?.Group switch
    {
        AbilityGroup.Ask => AskColour,
        AbilityGroup.Act => ActColour,
        _ => FlowColour,
    };

    /// <summary>Moves the sheet as little as is needed for a block to be seen whole.</summary>
    public void Reveal(int node)
    {
        if (_script?.Node(node) is not { } n || !_fitted || Bounds.Width < 10)
            return;
        var r = new Rect(ToScreen(Box(n).TopLeft), ToScreen(Box(n).BottomRight)).Inflate(new Thickness(16, 16, 16, 34));
        double dx = r.Left < 0 ? -r.Left : Math.Min(0, Bounds.Width - r.Right), dy = r.Top < 0 ? -r.Top : Math.Min(0, Bounds.Height - r.Bottom);
        if (dx == 0 && dy == 0)
            return;
        _offset += new Vector(dx, dy);
        InvalidateVisual();
    }

    private static Rect Box(AbilityNode n) => new(n.X, n.Y, BoxWidth, BoxHeight);
    private Rect? Head() => !HeadBox || _script is not { } s ? null
        : s.Node(s.Start) is { } first ? new Rect(first.X, first.Y - HeadGap - HeadHeight, BoxWidth, HeadHeight) : new Rect(40, 40, BoxWidth, HeadHeight);
    private Point ToScreen(Point g) => new(g.X * _scale + _offset.X, g.Y * _scale + _offset.Y);
    private Point ToSheet(Point s) => new((s.X - _offset.X) / _scale, (s.Y - _offset.Y) / _scale);
    public Point ScreenOf(int node) => ToScreen(Box(_script!.Node(node)!).Center);
    /// <summary>The middle of the box of the beginning (for checks with a real mouse).</summary>
    public Point? ScreenOfHead => Head() is { } h ? ToScreen(h.Center) : null;
    /// <summary>Where the way out of a block begins on the screen (for checks with a real mouse).</summary>
    public Point ScreenOfWay(int node, bool second) => ToScreen(Way(_script!.Node(node)!, second));

    private static Point Way(AbilityNode n, bool second)
    {
        var b = Box(n);
        bool two = AbilityBlocks.Find(n.Kind)?.Ways != null;
        return new Point(b.X + (two ? second ? BoxWidth * 0.78 : BoxWidth * 0.22 : BoxWidth / 2), b.Bottom);
    }

    private int At(Point screen)
    {
        var p = ToSheet(screen);
        return _script?.Nodes.LastOrDefault(n => Box(n).Contains(p))?.Id ?? 0;
    }

    private (int, bool)? WayAt(Point screen)
    {
        if (_script == null)
            return null;
        double reach = Math.Max(9, 11 * _scale);
        foreach (var n in _script.Nodes)
            foreach (bool second in AbilityBlocks.Find(n.Kind)?.Ways != null ? [false, true] : new[] { false })
                if (((Vector)(ToScreen(Way(n, second)) - screen)).Length < reach)
                    return (n.Id, second);
        return null;
    }

    public void Fit()
    {
        if (Bounds.Width < 10 || _script is not { } a || a.Nodes.Count == 0 && !HeadBox)
        {
            _fitted = false;
            return;
        }
        _fitted = true;
        var boxes = a.Nodes.Select(Box);
        if (Head() is { } head)
            boxes = boxes.Append(head);
        var all = boxes.Aggregate((x, y) => x.Union(y)).Inflate(new Thickness(20, HeadBox ? 20 : 50, 20, 40));
        _scale = Math.Clamp(Math.Min(Bounds.Width / all.Width, Bounds.Height / all.Height), 0.4, 1.1);
        _offset = new Vector((Bounds.Width - all.Width * _scale) / 2 - all.X * _scale, Math.Max(0, (Bounds.Height - all.Height * _scale) / 2) - all.Y * _scale);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Back, new Rect(Bounds.Size));
        DrawnBoxes = DrawnArrows = 0;
        if (_script is not { } a)
        {
            context.DrawText(Words(NothingText, Colors.Gray, 14), new Point(20, 20));
            return;
        }
        if (a.Nodes.Count == 0 && !HeadBox)
        {
            context.DrawText(Words(EmptyText, Colors.Gray, 14), new Point(20, 20));
            return;
        }
        if (!_fitted)
            Fit();
        if (Head() is { } head)
        {
            var h = new Rect(ToScreen(head.TopLeft), ToScreen(head.BottomRight));
            bool here = _overHead || _chosen == 0;
            context.DrawRectangle(BoxBack, new Pen(new SolidColorBrush(here ? YesColour : Color.FromArgb(0xA0, YesColour.R, YesColour.G, YesColour.B)), here ? 2 : 1.2), h, 12 * _scale, 12 * _scale);
            context.DrawText(Words(a.Beginning, Colors.Gainsboro, 12.5 * _scale, h.Width - 20 * _scale, 2), new Point(h.X + 10 * _scale, h.Y + 6 * _scale));
            if (a.Node(a.Start) is { } to)
                Lead(context, new Point(head.Center.X, head.Bottom), to, YesColour, here);
            else
                context.DrawText(Words(EmptyText, Colors.Gray, 13), new Point(h.X, h.Bottom + 16));
        }
        var numbers = AbilityEdits.Numbers(a);
        foreach (var n in a.Nodes)
        {
            bool two = AbilityBlocks.Find(n.Kind)?.Ways != null;
            bool lit = n.Id == _chosen;
            if (a.Node(n.Next) is { } next)
                Arrow(context, Way(n, false), next, two ? YesColour : FlowColour, lit || next.Id == _chosen, n);
            if (two && a.Node(n.Other) is { } other)
                Arrow(context, Way(n, true), other, NoColour, lit || other.Id == _chosen, n);
        }
        if (!HeadBox && a.Node(a.Start) is { } first)
        {
            var top = ToScreen(new Point(first.X + BoxWidth / 2, first.Y));
            double s = 7 * Math.Max(0.7, _scale);
            var from = new Point(top.X, top.Y - 26 * _scale);
            context.DrawLine(new Pen(new SolidColorBrush(YesColour), 2), from, top);
            context.DrawEllipse(new SolidColorBrush(YesColour), null, from, s, s);
            context.DrawText(Words(a.Beginning, YesColour, 12 * _scale), new Point(from.X + s + 4, from.Y - 8 * _scale));
        }
        foreach (var n in a.Nodes)
        {
            var box = Box(n);
            var r = new Rect(ToScreen(box.TopLeft), ToScreen(box.BottomRight));
            var block = AbilityBlocks.Find(n.Kind);
            var c = ColourOf(n);
            bool chosen = n.Id == _chosen;
            context.DrawRectangle(BoxBack, new Pen(new SolidColorBrush(chosen ? Colors.White : Color.FromArgb(n.Id == _hover ? (byte)0xFF : (byte)0x90, c.R, c.G, c.B)), chosen ? 2.2 : 1.2), r, 4 * _scale, 4 * _scale);
            context.FillRectangle(new SolidColorBrush(c), new Rect(r.X, r.Y, Math.Max(3, 5 * _scale), r.Height));
            double pad = 12 * _scale, width = r.Width - pad - 6 * _scale;
            string title = (numbers.TryGetValue(n.Id, out int number) ? $"{number}. " : "") + (block?.Title ?? n.Kind);
            context.DrawText(Words(title, number > 0 ? Colors.Gainsboro : Colors.Gray, 14 * _scale, width), new Point(r.X + pad, r.Y + 4 * _scale));
            context.DrawText(Words(AbilityBlocks.Say(n, a.Self), Color.FromRgb(0x9C, 0xA2, 0xAC), 11.5 * _scale, width, 2), new Point(r.X + pad, r.Y + 24 * _scale));
            if (block?.Ways is { } ways)
            {
                WayDot(context, Way(n, false), YesColour, ways.Yes, n.Next != 0);
                WayDot(context, Way(n, true), NoColour, ways.No, n.Other != 0);
            }
            else
                WayDot(context, Way(n, false), FlowColour, "", n.Next != 0);
            DrawnBoxes++;
        }
        if (_pull is { } pull && a.Node(pull.Node) is { } source)
        {
            var c = AbilityBlocks.Find(source.Kind)?.Ways == null ? FlowColour : pull.Second ? NoColour : YesColour;
            context.DrawLine(new Pen(new SolidColorBrush(c), 2, new DashStyle([4, 3], 0)), ToScreen(Way(source, pull.Second)), _pullTo);
        }
    }

    private void WayDot(DrawingContext context, Point at, Color c, string word, bool used)
    {
        var p = ToScreen(at);
        double r = Dot * Math.Max(0.7, _scale);
        context.DrawEllipse(used ? new SolidColorBrush(c) : BoxBack, new Pen(new SolidColorBrush(c), 1.6), p, r, r);
        if (word.Length > 0 && _scale > 0.55)
            context.DrawText(Words(word, c, 11 * _scale), new Point(p.X + r + 3, p.Y + 1));
    }

    private void Arrow(DrawingContext context, Point from, AbilityNode to, Color c, bool lit, AbilityNode source)
    {
        var b = Box(to);
        var end = new Point(b.Center.X, b.Top);
        var s0 = ToScreen(from);
        var s1 = ToScreen(end);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(lit ? (byte)0xFF : (byte)0xA0, c.R, c.G, c.B)), lit ? 2.2 : 1.5);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(s0, false);
            if (end.Y > from.Y + 10)
            {
                double reach = Math.Max(16 * _scale, (s1.Y - s0.Y) * 0.45);
                g.CubicBezierTo(s0 + new Vector(0, reach), s1 - new Vector(0, reach), s1);
            }
            else
            {
                // back up: round the side of both boxes, the nearer one
                bool right = from.X >= Box(source).Center.X;
                double side = (right ? Math.Max(Box(source).Right, b.Right) + 34 : Math.Min(Box(source).Left, b.Left) - 34) * _scale + _offset.X;
                double down = 26 * _scale;
                g.CubicBezierTo(s0 + new Vector(0, down), new Point(side, s0.Y + down), new Point(side, (s0.Y + s1.Y) / 2));
                g.CubicBezierTo(new Point(side, s1.Y - down), s1 - new Vector(0, down), s1);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
        double s = 7 * Math.Max(0.6, _scale);
        context.DrawLine(pen, s1, s1 + new Vector(-s * 0.6, -s));
        context.DrawLine(pen, s1, s1 + new Vector(s * 0.6, -s));
        DrawnArrows++;
    }

    /// <summary>The short way from the box of the beginning to the first block.</summary>
    private void Lead(DrawingContext context, Point from, AbilityNode to, Color c, bool lit)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(lit ? (byte)0xFF : (byte)0xA0, c.R, c.G, c.B)), lit ? 2.2 : 1.5);
        Point s0 = ToScreen(from), s1 = ToScreen(new Point(Box(to).Center.X, Box(to).Top));
        double s = 7 * Math.Max(0.6, _scale);
        context.DrawLine(pen, s0, s1);
        context.DrawLine(pen, s1, s1 + new Vector(-s * 0.6, -s));
        context.DrawLine(pen, s1, s1 + new Vector(s * 0.6, -s));
    }

    private bool OnHead(Point screen) => Head() is { } h && h.Contains(ToSheet(screen));

    private static FormattedText Words(string text, Color colour, double size, double width = 0, int lines = 1)
    {
        var f = new FormattedText(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(GameLook.Font ?? FontFamily.Default), Math.Max(4, size), new SolidColorBrush(colour));
        if (width > 0)
        {
            f.MaxTextWidth = width;
            f.MaxLineCount = lines;
            f.Trimming = TextTrimming.CharacterEllipsis;
        }
        return f;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var button = e.GetCurrentPoint(this).Properties;
        _last = _pressed = p;
        e.Pointer.Capture(this);
        e.Handled = true;
        if (button.IsLeftButtonPressed && WayAt(p) is { } way)
        {
            _pull = way;
            _pullTo = p;
            InvalidateVisual();
            return;
        }
        int at = button.IsLeftButtonPressed ? At(p) : 0;
        if (at != 0)
        {
            _dragging = true;
            _moved = false;
            if (at != _chosen)
            {
                _chosen = at;
                InvalidateVisual();
                Chosen?.Invoke(at);
            }
            return;
        }
        if (button.IsLeftButtonPressed && OnHead(p))
        {
            HeadChosen?.Invoke();
            return;
        }
        if (button.IsLeftButtonPressed && e.ClickCount == 2 && _script != null)
        {
            var g = ToSheet(p);
            NewAt?.Invoke(new Point(g.X - BoxWidth / 2, g.Y - BoxHeight / 2));
            return;
        }
        _panning = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_pull != null)
        {
            _pullTo = p;
            _hover = At(p);
            InvalidateVisual();
            return;
        }
        if (_dragging && _script?.Node(_chosen) is { } n)
        {
            if (!_moved && ((Vector)(p - _pressed)).Length < 4)
                return;
            _moved = true;
            n.X += (float)((p.X - _last.X) / _scale);
            n.Y += (float)((p.Y - _last.Y) / _scale);
            _last = p;
            InvalidateVisual();
            return;
        }
        if (_panning)
        {
            _offset += p - _last;
            _last = p;
            InvalidateVisual();
            return;
        }
        int over = At(p);
        bool way = WayAt(p) != null, head = over == 0 && OnHead(p);
        Cursor = way ? new Cursor(StandardCursorType.Cross) : over != 0 || head ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        if (over != _hover || head != _overHead)
        {
            (_hover, _overHead) = (over, head);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var p = e.GetPosition(this);
        bool moved = _dragging && _moved;
        var pull = _pull;
        _dragging = _panning = _moved = false;
        _pull = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (pull is { } way)
        {
            // only pressed, not pulled: the dot's own block is chosen
            if (((Vector)(p - _pressed)).Length < 6)
            {
                _chosen = way.Node;
                Chosen?.Invoke(way.Node);
                return;
            }
            var g = ToSheet(p);
            Linked?.Invoke(way.Node, way.Second, At(p), new Point(g.X - BoxWidth / 2, g.Y));
            return;
        }
        if (moved && _script?.Node(_chosen) is { } n)
        {
            // whole numbers: the file stays easy to read
            (n.X, n.Y) = (MathF.Round(n.X), MathF.Round(n.Y));
            Moved?.Invoke(_chosen);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        var g = ToSheet(p);
        _scale = Math.Clamp(_scale * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 0.3, 2);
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
        else if (e.Key == Key.Delete && _chosen != 0)
        {
            DeleteAsked?.Invoke(_chosen);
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
