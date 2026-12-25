using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Talk;

namespace Eck.Editor.Ui;

/// <summary>
/// The topics of a talk as boxes and arrows (0.9.50): an arrow — the talk goes on with that topic; a dashed one — a line calls for
/// it, to be spoken of later. Left button chooses a box and drags it (its place is kept in the talk); dragging the empty place or
/// the middle button moves the view; the wheel — nearer, further; a double click on the empty place asks for a new topic; Home —
/// all of it; Delete — the chosen one goes.
/// </summary>
public sealed class TalkCanvas : Control
{
    public const double BoxWidth = 210, BoxHeight = 62;
    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x12, 0x13, 0x16));
    private static readonly IBrush BoxBack = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x25));

    public static readonly Color CreatureColour = Color.Parse("#7FA8D9"), PlayerColour = Color.Parse("#8DB27A"), EventColour = Color.Parse("#D9A05B"), GoesOnColour = Color.Parse("#8E8A9E");

    private OwnTalk? _talk;
    private int _chosen = -1, _hover = -1;
    private double _scale = 1;
    private Vector _offset = new(20, 20);
    private Point _last, _pressed;
    private bool _panning, _dragging, _moved, _fitted;

    public TalkCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public event Action<int>? Chosen;
    /// <summary>A box was dragged to another place.</summary>
    public event Action<int>? Moved;
    /// <summary>A new topic is asked for at a place of the talk's plane.</summary>
    public event Action<Point>? NewAt;
    public event Action<int>? DeleteAsked;

    public int ChosenTopic => _chosen;
    public double Zoom => _scale;
    /// <summary>What the last drawing held (for checks).</summary>
    public int DrawnBoxes { get; private set; }
    public int DrawnArrows { get; private set; }

    public void Show(OwnTalk? talk, int chosen, bool fit = false)
    {
        _talk = talk;
        _chosen = chosen;
        _hover = -1;
        if (fit)
            Fit();
        InvalidateVisual();
    }

    public static Color ColourOf(OwnTalk talk, int topic)
    {
        var t = talk.Topics[topic];
        if (t.Kind == TalkTopicKind.Event || t.Kind == TalkTopicKind.CreatureStarts && TalkEvents.Find(t.Name) != null)
            return EventColour;
        if (t.Kind == TalkTopicKind.CreatureStarts || t.Name == talk.Greeting)
            return CreatureColour;
        return talk.Topics.Any(o => o.LinkedTopics.Contains(topic)) ? GoesOnColour : PlayerColour;
    }

    /// <summary>How the topic comes up, in a few words.</summary>
    public static string RoleOf(OwnTalk talk, int topic)
    {
        var t = talk.Topics[topic];
        if (t.Kind == TalkTopicKind.Event)
            return TalkEvents.Find(t.Name)?.Title ?? "событие игры";
        if (t.Name == talk.Greeting)
            return "при встрече";
        if (t.Kind == TalkTopicKind.CreatureStarts)
            return TalkEvents.Find(t.Name)?.Title ?? (t.Calls > 0 ? "начинает он, когда позовут" : "начинает он сам");
        return talk.Topics.Any(o => o.LinkedTopics.Contains(topic)) ? "продолжение" : t.Calls > 0 ? "ждёт вызова" : "начинает игрок";
    }

    private static Rect Box(TalkTopic t) => new(t.X, t.Y, BoxWidth, BoxHeight);
    public Point ToScreen(Point g) => new(g.X * _scale + _offset.X, g.Y * _scale + _offset.Y);
    private Point ToTalk(Point s) => new((s.X - _offset.X) / _scale, (s.Y - _offset.Y) / _scale);
    public Point ScreenOf(int topic) => ToScreen(Box(_talk!.Topics[topic]).Center);

    private int At(Point screen)
    {
        if (_talk == null)
            return -1;
        var p = ToTalk(screen);
        return _talk.Topics.FindLastIndex(t => Box(t).Contains(p));
    }

    public void Fit()
    {
        if (Bounds.Width < 10 || _talk is not { Topics.Count: > 0 } talk)
        {
            _fitted = false;
            return;
        }
        _fitted = true;
        var all = talk.Topics.Select(Box).Aggregate((a, b) => a.Union(b));
        _scale = Math.Clamp(Math.Min((Bounds.Width - 40) / all.Width, (Bounds.Height - 40) / all.Height), 0.4, 1.15);
        double Middle(double have, double size, double from) => size * _scale < have - 40 ? (have - size * _scale) / 2 - from * _scale : 20 - from * _scale;
        _offset = new Vector(Middle(Bounds.Width, all.Width, all.X), Middle(Bounds.Height, all.Height, all.Y));
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Back, new Rect(Bounds.Size));
        DrawnBoxes = DrawnArrows = 0;
        if (_talk is not { } talk)
        {
            context.DrawText(Words("Разговоров в проекте ещё нет — «＋ Новый разговор».", Colors.Gray, 14), new Point(20, 20));
            return;
        }
        if (!_fitted)
            Fit();
        for (int i = 0; i < talk.Topics.Count; i++)
        {
            foreach (int to in talk.Topics[i].LinkedTopics.Where(k => k >= 0 && k < talk.Topics.Count).Distinct())
                Arrow(context, talk.Topics[i], talk.Topics[to], GoesOnColour, false, i == _chosen || to == _chosen);
            var calls = talk.Topics[i].AllLines().Select(l => l.Do).Where(d => d.Contains("ActivateTopic", StringComparison.Ordinal)).ToList();
            for (int to = 0; to < talk.Topics.Count; to++)
                if (to != i && calls.Any(c => c.Contains($"({talk.Topics[to].Name}", StringComparison.Ordinal) || c.Contains($", {talk.Topics[to].Name}", StringComparison.Ordinal)))
                    Arrow(context, talk.Topics[i], talk.Topics[to], EventColour, true, i == _chosen || to == _chosen);
        }
        for (int i = 0; i < talk.Topics.Count; i++)
        {
            var t = talk.Topics[i];
            var box = Box(t);
            var r = new Rect(ToScreen(box.TopLeft), ToScreen(box.BottomRight));
            var c = ColourOf(talk, i);
            var pen = new Pen(new SolidColorBrush(i == _chosen ? Colors.White : Color.FromArgb(i == _hover ? (byte)0xFF : (byte)0x90, c.R, c.G, c.B)), i == _chosen ? 2.2 : 1.2);
            context.DrawRectangle(BoxBack, pen, r, 4 * _scale, 4 * _scale);
            context.FillRectangle(new SolidColorBrush(c), new Rect(r.X, r.Y, Math.Max(3, 5 * _scale), r.Height));
            double pad = 12 * _scale, width = r.Width - pad - 6 * _scale;
            context.DrawText(Words(TalkEvents.Find(t.Name)?.Title ?? t.Name, Colors.Gainsboro, 14 * _scale, width), new Point(r.X + pad, r.Y + 4 * _scale));
            context.DrawText(Words(RoleOf(talk, i), c, 11.5 * _scale, width), new Point(r.X + pad, r.Y + 23 * _scale));
            var first = t.Kind == TalkTopicKind.Event ? TalkScripts.Say(TalkScripts.Actions, t.Lines.FirstOrDefault()?.Do ?? "") : t.Lines.FirstOrDefault()?.Texts.FirstOrDefault()?.Text ?? "";
            context.DrawText(Words(first.Replace("\r\n", " ").Replace('\n', ' '), Color.FromRgb(0x96, 0x9C, 0xA6), 11.5 * _scale, width), new Point(r.X + pad, r.Y + 41 * _scale));
            DrawnBoxes++;
        }
    }

    private void Arrow(DrawingContext context, TalkTopic from, TalkTopic to, Color c, bool dashed, bool lit)
    {
        var a = Box(from);
        var b = Box(to);
        // from the side that looks at the other
        bool right = b.Center.X > a.Center.X + BoxWidth * 0.6, left = b.Center.X < a.Center.X - BoxWidth * 0.6, down = b.Center.Y > a.Center.Y;
        var (p0, v0) = right ? (new Point(a.Right, a.Center.Y), new Vector(1, 0)) : left ? (new Point(a.Left, a.Center.Y), new Vector(-1, 0))
            : down ? (new Point(a.Center.X, a.Bottom), new Vector(0, 1)) : (new Point(a.Center.X, a.Top), new Vector(0, -1));
        var (p1, v1) = right ? (new Point(b.Left, b.Center.Y), new Vector(1, 0)) : left ? (new Point(b.Right, b.Center.Y), new Vector(-1, 0))
            : down ? (new Point(b.Center.X, b.Top), new Vector(0, 1)) : (new Point(b.Center.X, b.Bottom), new Vector(0, -1));
        var s0 = ToScreen(p0);
        var s1 = ToScreen(p1);
        double reach = Math.Max(24 * _scale, ((Vector)(s1 - s0)).Length * 0.4);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(lit ? (byte)0xFF : (byte)0xA0, c.R, c.G, c.B)), lit ? 2.2 : 1.4, dashed ? new DashStyle([4, 3], 0) : null);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(s0, false);
            g.CubicBezierTo(s0 + v0 * reach, s1 - v1 * reach, s1);
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
        double s = 7 * Math.Max(0.6, _scale);
        var side = new Vector(-v1.Y, v1.X);
        var solid = new Pen(pen.Brush, pen.Thickness);
        context.DrawLine(solid, s1, s1 - v1 * s + side * (s * 0.6));
        context.DrawLine(solid, s1, s1 - v1 * s - side * (s * 0.6));
        DrawnArrows++;
    }

    private static FormattedText Words(string text, Color colour, double size, double width = 0)
    {
        var f = new FormattedText(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(GameLook.Font ?? FontFamily.Default), Math.Max(4, size), new SolidColorBrush(colour));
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
        var button = e.GetCurrentPoint(this).Properties;
        _last = _pressed = p;
        int at = button.IsLeftButtonPressed ? At(p) : -1;
        e.Pointer.Capture(this);
        e.Handled = true;
        if (at >= 0)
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
        if (button.IsLeftButtonPressed && e.ClickCount == 2 && _talk != null)
        {
            var g = ToTalk(p);
            NewAt?.Invoke(new Point(g.X - BoxWidth / 2, g.Y - BoxHeight / 2));
            return;
        }
        _panning = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_dragging && _talk != null && _chosen >= 0 && _chosen < _talk.Topics.Count)
        {
            if (!_moved && ((Vector)(p - _pressed)).Length < 4)
                return;
            _moved = true;
            var t = _talk.Topics[_chosen];
            t.X += (float)((p.X - _last.X) / _scale);
            t.Y += (float)((p.Y - _last.Y) / _scale);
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
        if (over != _hover)
        {
            _hover = over;
            Cursor = over >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        bool moved = _dragging && _moved;
        _dragging = _panning = _moved = false;
        e.Pointer.Capture(null);
        if (moved && _talk != null)
        {
            // whole numbers: the file stays easy to read
            var t = _talk.Topics[_chosen];
            (t.X, t.Y) = (MathF.Round(t.X), MathF.Round(t.Y));
            Moved?.Invoke(_chosen);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        var g = ToTalk(p);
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
        else if (e.Key == Key.Delete && _chosen >= 0)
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
