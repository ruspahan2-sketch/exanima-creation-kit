using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace Eck.Editor.Ui;

/// <summary>The sides of a window that can be pulled.</summary>
[Flags]
public enum FrameSides
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    All = Left | Top | Right | Bottom,
}

/// <summary>
/// A window of the game (0.9.9): what the game shows over the scene — its inventory, manual, settings and error
/// boxes. A dark see-through back (the game darkens the scene to a third: black at two thirds, measured on its windows),
/// the frame of the game's skin (<see cref="GameSkin"/>: corner groups, the double top line with the title set into
/// it, single lines on the sides and the bottom) and the close cross in the top-right corner. Positions are those of
/// the game's settings window, told as at 1280 × 720 (<c>work/ingame/ui01/f_settings.png</c>: the corner group stands 5
/// pixels out of the frame lines, the top line starts 12 pixels in, the cross 10 pixels in from the right line) and
/// drawn half as big again, as the game does at 1920 × 1080 (<see cref="GameSkin.Unit"/>).
/// Without the skin the frame is drawn with plain lines.
/// <para>
/// Since 0.9.56 a window is pulled by its frame: the line itself and what is within seven pixels of it (<see cref="Sizes"/>); the pointer shows
/// which way, the line lights up. The straight lines are one whole pixel and reach the curls of the corners.
/// </para>
/// </summary>
public sealed class GameWindow : Decorator, ICustomHitTest
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<GameWindow, string?>(nameof(Title));
    public static readonly StyledProperty<bool> CanCloseProperty = AvaloniaProperty.Register<GameWindow, bool>(nameof(CanClose), true);
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<GameWindow, IBrush?>(nameof(Background));
    public static readonly StyledProperty<FrameSides> SizesProperty = AvaloniaProperty.Register<GameWindow, FrameSides>(nameof(Sizes));

    private static double Unit => GameLook.Skin?.Unit ?? 1;
    private static double At(double v) => Math.Round(v * Unit);

    /// <summary>The frame lines: left and right from the edges, the top (upper of the two lines), the bottom.</summary>
    public static double Side => At(5);
    public static double Top => At(7);

    private bool _overClose;
    private FrameSides _over, _pulled;

    static GameWindow() => AffectsRender<GameWindow>(TitleProperty, CanCloseProperty, BackgroundProperty);

    public GameWindow()
    {
        Padding = new Thickness(Side + 7, Top + At(13), Side + 7, Side + 7);
        Background = new SolidColorBrush(GameLook.WindowBack);
        ClipToBounds = false;
    }

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public bool CanClose { get => GetValue(CanCloseProperty); set => SetValue(CanCloseProperty, value); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    /// <summary>The sides that size the window it stands for (<see cref="SizePressed"/>).</summary>
    public FrameSides Sizes { get => GetValue(SizesProperty); set => SetValue(SizesProperty, value); }

    /// <summary>The window stays in its place (a panel of the main window): the title line pulls the top side too.</summary>
    public bool Docked { get; init; }

    /// <summary>The cross was pressed.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The title line was pressed outside the cross (a dialog moves its window by it).</summary>
    public event EventHandler<PointerPressedEventArgs>? TitlePressed;

    /// <summary>The title line was pressed twice (a dialog takes the whole screen and gives it back).</summary>
    public event EventHandler? TitleDoublePressed;

    /// <summary>A side or a corner of the frame was pressed (one of <see cref="Sizes"/>).</summary>
    public event Action<GameWindow, FrameSides, PointerPressedEventArgs>? SizePressed;

    /// <summary>A side is being pulled: it stays lit till the button is let go.</summary>
    public void Pull(FrameSides sides)
    {
        _pulled = sides;
        InvalidateVisual();
    }

    private Rect CloseBox => new(Bounds.Width - Side - At(12), 0, At(16), At(17));

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    /// <summary>What a press at a point pulls: a side by its line, two at once near a corner; the title line moves the window, only what is above it sizes.</summary>
    public FrameSides SidesAt(Point p)
    {
        if (Sizes == FrameSides.None || !new Rect(Bounds.Size).Contains(p) || CanClose && CloseBox.Contains(p))
            return FrameSides.None;
        double w = Bounds.Width, h = Bounds.Height, near = Side + 7, corner = At(16);
        var at = FrameSides.None;
        if (p.X < near)
            at |= FrameSides.Left;
        if (p.X >= w - near)
            at |= FrameSides.Right;
        if (p.Y < (Docked ? Top + At(8) : Top - 3))
            at |= FrameSides.Top;
        if (p.Y >= h - near)
            at |= FrameSides.Bottom;
        if (at == FrameSides.None)
            return at;
        // a side pressed near its end is the corner
        if ((at & (FrameSides.Left | FrameSides.Right)) != 0)
            at |= p.Y < corner ? FrameSides.Top : p.Y >= h - corner ? FrameSides.Bottom : FrameSides.None;
        if ((at & (FrameSides.Top | FrameSides.Bottom)) != 0)
            at |= p.X < corner ? FrameSides.Left : p.X >= w - corner ? FrameSides.Right : FrameSides.None;
        return at & Sizes;
    }

    private static readonly Dictionary<StandardCursorType, Cursor> Cursors = new();

    private static Cursor? CursorOf(FrameSides sides)
    {
        StandardCursorType? type = sides switch
        {
            FrameSides.Left or FrameSides.Right => StandardCursorType.SizeWestEast,
            FrameSides.Top or FrameSides.Bottom => StandardCursorType.SizeNorthSouth,
            FrameSides.Left | FrameSides.Top => StandardCursorType.TopLeftCorner,
            FrameSides.Right | FrameSides.Top => StandardCursorType.TopRightCorner,
            FrameSides.Left | FrameSides.Bottom => StandardCursorType.BottomLeftCorner,
            FrameSides.Right | FrameSides.Bottom => StandardCursorType.BottomRightCorner,
            _ => null,
        };
        if (type is not { } t)
            return null;
        return Cursors.TryGetValue(t, out var c) ? c : Cursors[t] = new Cursor(t);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        Hover(CanClose && CloseBox.Contains(at), SidesAt(at));
    }

    private void Hover(bool close, FrameSides sides)
    {
        if (close == _overClose && sides == _over)
            return;
        if (sides != _over)
            Cursor = CursorOf(sides);
        _overClose = close;
        _over = sides;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(false, FrameSides.None);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var p = e.GetPosition(this);
        if (CanClose && CloseBox.Contains(p))
        {
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (SidesAt(p) is not FrameSides.None and var sides)
        {
            e.Handled = true;
            SizePressed?.Invoke(this, sides, e);
        }
        else if (p.Y < Top + At(8))
        {
            if (e.ClickCount == 2)
                TitleDoublePressed?.Invoke(this, EventArgs.Empty);
            else
                TitlePressed?.Invoke(this, e);
        }
    }

    public override void Render(DrawingContext dc)
    {
        double w = Math.Round(Bounds.Width), h = Math.Round(Bounds.Height);
        if (w < 60 || h < 50)
            return;
        double left = Side, right = w - Side, top = Top, bottom = h - Side;
        if (Background != null)
            dc.FillRectangle(Background, new Rect(left, top, right - left, bottom - top));

        var line = Color.FromArgb((byte)(255 * GameLook.LineAlpha), GameLook.Line.R, GameLook.Line.G, GameLook.Line.B);
        var skin = GameLook.Skin;
        var plain = new Pen(new SolidColorBrush(line), 1);
        var lit = _pulled != FrameSides.None ? _pulled : _over;

        // the title, set into the top line
        FormattedText? title = null;
        double titleLeft = w / 2, titleRight = w / 2;
        if (!string.IsNullOrEmpty(Title))
        {
            title = new FormattedText(Tongue.T(Title), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(GameLook.Font ?? FontFamily.Default), GameLook.TextSize, new SolidColorBrush(GameLook.Title));
            titleLeft = Math.Round((w - title.Width) / 2);
            titleRight = titleLeft + Math.Ceiling(title.Width);
            dc.DrawText(title, new Point(titleLeft, Math.Round(top + At(2) - title.Height / 2)));
        }

        if (skin == null)
        {
            // plain lines: double on top with a gap for the title, single elsewhere
            Hline(dc, plain, left, title != null ? titleLeft - 6 : right, top);
            Hline(dc, plain, left, title != null ? titleLeft - 6 : right, top + 4);
            if (title != null)
            {
                Hline(dc, plain, titleRight + 6, right, top);
                Hline(dc, plain, titleRight + 6, right, top + 4);
            }
            Hline(dc, plain, left, right, bottom);
            Vline(dc, plain, left, top, bottom);
            Vline(dc, plain, right, top, bottom);
            Lit(dc, lit, left, top, right, bottom, 0);
        }
        else
        {
            var c = skin.Corner;
            // corners: the bottom-left group as it is in the skin, flipped up for the top, mirrored for the right; the
            // top-right one has the cross where the shield is
            double outside = At(5), up = At(20);
            skin.Draw(dc, c, line, left - outside, top + up - c.Height + 1, flip: true);
            skin.Draw(dc, CanClose ? skin.CornerNoShield : c, line, right + outside + 1 - c.Width, top + up - c.Height + 1, mirror: true, flip: true);
            skin.Draw(dc, c, line, left - outside, bottom - up);
            skin.Draw(dc, c, line, right + outside + 1 - c.Width, bottom - up, mirror: true);
            if (CanClose)
                skin.Draw(dc, _overClose ? skin.CloseBold : skin.Close, _overClose ? GameLook.Hot : GameLook.Line, right - At(10), top - At(4));

            // the top: the edge piece flipped up — its cap at the corner, the straight run stretched, the flare at the title
            var e = skin.Edge;
            int cap = (int)At(14), flare = (int)At(78);
            double y = top - At(2), from = left + At(12), to = right - At(12);
            // the upper of the two lines goes on to the curl of the corner (the piece begins after it)
            double upper = y + e.Height - e.Levels[^1] - 0.5;
            Hline(dc, plain, left + Curl, from + cap - 4, upper);
            Hline(dc, plain, to - cap + 4, right - Curl, upper);
            if (title != null)
            {
                double l = titleLeft - At(6), r = titleRight + At(6);
                skin.DrawSlice(dc, e, line, 0, cap, from, y, cap, flip: true);
                skin.DrawSlice(dc, e, line, cap, flare, from + cap, y, l - (e.Width - flare) - (from + cap), flip: true);
                skin.DrawSlice(dc, e, line, flare, e.Width, l - (e.Width - flare), y, e.Width - flare, flip: true);
                skin.DrawSlice(dc, e, line, 0, cap, to - cap, y, cap, mirror: true, flip: true);
                skin.DrawSlice(dc, e, line, cap, flare, r + (e.Width - flare), y, to - cap - (r + (e.Width - flare)), mirror: true, flip: true);
                skin.DrawSlice(dc, e, line, flare, e.Width, r, y, e.Width - flare, mirror: true, flip: true);
            }
            else
            {
                skin.DrawSlice(dc, e, line, 0, cap, from, y, cap, flip: true);
                skin.DrawSlice(dc, e, line, cap, flare, from + cap, y, to - cap - (from + cap), flip: true);
                skin.DrawSlice(dc, e, line, 0, cap, to - cap, y, cap, mirror: true, flip: true);
            }
            // single lines from curl to curl
            Vline(dc, plain, left, top + Curl, bottom - Curl + 1);
            Vline(dc, plain, right, top + Curl, bottom - Curl + 1);
            Hline(dc, plain, left + Curl, right - Curl + 1, bottom);
            Lit(dc, lit, left, top, right, bottom, Curl);
        }
    }

    /// <summary>How far from the corner of the frame's lines the curls end.</summary>
    private static double Curl => At(17);

    /// <summary>The sides under the pointer, or pulled now: lit, a pixel thicker.</summary>
    private static void Lit(DrawingContext dc, FrameSides sides, double left, double top, double right, double bottom, double curl)
    {
        if (sides == FrameSides.None)
            return;
        var brush = new SolidColorBrush(GameLook.Hot);
        void Bar(double x, double y, double w, double h) => dc.FillRectangle(brush, new Rect(x, y, Math.Max(0, w), Math.Max(0, h)));
        if (sides.HasFlag(FrameSides.Left))
            Bar(left, top + curl, 2, bottom - top - 2 * curl);
        if (sides.HasFlag(FrameSides.Right))
            Bar(right - 1, top + curl, 2, bottom - top - 2 * curl);
        if (sides.HasFlag(FrameSides.Top))
            Bar(left + curl, top, right - left - 2 * curl, 2);
        if (sides.HasFlag(FrameSides.Bottom))
            Bar(left + curl, bottom - 1, right - left - 2 * curl, 2);
    }

    private static void Hline(DrawingContext dc, Pen pen, double x0, double x1, double y)
    {
        if (x1 > x0)
            dc.DrawLine(pen, new Point(x0, y + 0.5), new Point(x1, y + 0.5));
    }

    private static void Vline(DrawingContext dc, Pen pen, double x, double y0, double y1)
    {
        if (y1 > y0)
            dc.DrawLine(pen, new Point(x + 0.5, y0), new Point(x + 0.5, y1));
    }
}
