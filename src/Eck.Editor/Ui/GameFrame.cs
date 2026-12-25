using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Eck.Editor.Ui;

/// <summary>
/// The outline of the game's buttons and tabs: thin lines with the skin's notched corner at each corner, the inside filled
/// with <see cref="Background"/>. At the size of 1920 × 1080 (0.9.50) it is drawn wholly of the skin's own stroke — corners
/// and stretched straight runs, 30 pixels high at least; a lower button gets the corners of 1280 × 720 (0.9.9; the corner
/// piece stands 3 pixels out of the side line). Without the game's skin — a thin rectangle with cut corners;
/// <see cref="Double"/> adds the second, inner line.
/// </summary>
public sealed class ChamferFrame : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<ChamferFrame, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> BorderBrushProperty = AvaloniaProperty.Register<ChamferFrame, IBrush?>(nameof(BorderBrush));
    public static readonly StyledProperty<bool> DoubleProperty = AvaloniaProperty.Register<ChamferFrame, bool>(nameof(Double));

    static ChamferFrame() => AffectsRender<ChamferFrame>(BackgroundProperty, BorderBrushProperty, DoubleProperty);

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public bool Double { get => GetValue(DoubleProperty); set => SetValue(DoubleProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (GameLook.Skin is { } big && Bounds.Width >= 40 && Bounds.Height >= Least)
        {
            Large(context, big);
            return;
        }
        if (GameLook.SmallSkin is { } skin && Bounds.Width >= 26 && Bounds.Height >= 20)
        {
            Game(context, skin);
            return;
        }
        var r = new Rect(Bounds.Size).Deflate(0.5);
        if (r.Width < 6 || r.Height < 6)
            return;
        context.DrawGeometry(Background, BorderBrush is { } b ? new Pen(b, 1) : null, Shape(r, 4));
        if (Double && BorderBrush is { } inner)
            context.DrawGeometry(null, new Pen(inner, 1) { Brush = inner }, Shape(r.Deflate(3), 2.5));
    }

    /// <summary>The lowest button with the large corners: both ornaments of a side one over the other.</summary>
    public const double Least = 30;

    // the piece is the bottom-left corner, 20 × 20: its lines are centred 1.25 from the left and 18.75 from the top; the first four
    // rows are the bare side line, the last four columns the bare bottom line
    private void Large(DrawingContext dc, GameSkin skin)
    {
        double w = Math.Round(Bounds.Width), h = Math.Round(Bounds.Height);
        if (Background != null)
            dc.FillRectangle(Background, new Rect(1, 1, w - 2, h - 2));
        var colour = (BorderBrush as ISolidColorBrush)?.Color ?? GameLook.Line;
        colour = Color.FromArgb((byte)(colour.A * GameLook.LineAlpha), colour.R, colour.G, colour.B);
        var c = skin.ButtonCorner;
        // two corners of a side meet in the middle of a low button
        double side = Math.Min(c.Height, Math.Floor(h / 2)), left = Math.Min(c.Width, Math.Floor(w / 2));
        foreach (bool mirror in new[] { false, true })
        {
            double x = mirror ? w - left : 0;
            skin.DrawPart(dc, c, colour, new Rect(0, c.Height - side, left, side), new Rect(x, h - side, left, side), mirror);
            skin.DrawPart(dc, c, colour, new Rect(0, c.Height - (h - side), left, h - side), new Rect(x, 0, left, h - side), mirror, flip: true);
            if (h - 2 * side > 1)
                skin.DrawPart(dc, c, colour, new Rect(0, 0, 4, 2), new Rect(mirror ? w - 4 : 0, h - side - (h - 2 * side), 4, h - 2 * side), mirror);
        }
        skin.DrawPart(dc, c, colour, new Rect(c.Width - 3, c.Height - 4, 2, 4), new Rect(left, h - 4, w - 2 * left, 4));
        skin.DrawPart(dc, c, colour, new Rect(c.Width - 3, c.Height - 4, 2, 4), new Rect(left, 0, w - 2 * left, 4), flip: true);
    }

    private void Game(DrawingContext dc, GameSkin skin)
    {
        double w = Math.Round(Bounds.Width), h = Math.Round(Bounds.Height);
        double x0 = 3, x1 = w - 4, y0 = 1, y1 = h - 2;
        if (Background != null)
            dc.FillRectangle(Background, new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
        var colour = (BorderBrush as ISolidColorBrush)?.Color ?? GameLook.Line;
        var pen = new Pen(new SolidColorBrush(colour, GameLook.LineAlpha), 1);
        dc.DrawLine(pen, new Point(x0 + 0.5, y0 + 12), new Point(x0 + 0.5, y1 - 11));
        dc.DrawLine(pen, new Point(x1 + 0.5, y0 + 12), new Point(x1 + 0.5, y1 - 11));
        dc.DrawLine(pen, new Point(x0 + 9, y0 + 0.5), new Point(x1 - 8, y0 + 0.5));
        dc.DrawLine(pen, new Point(x0 + 9, y1 + 0.5), new Point(x1 - 8, y1 + 0.5));
        var c = skin.ButtonCorner;
        skin.Draw(dc, c, colour, x0 - 3, y1 - 11);
        skin.Draw(dc, c, colour, x0 - 3, y0 - 1, flip: true);
        skin.Draw(dc, c, colour, x1 - 8, y1 - 11, mirror: true);
        skin.Draw(dc, c, colour, x1 - 8, y0 - 1, mirror: true, flip: true);
    }

    public static StreamGeometry Shape(Rect r, double cut)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(r.Left + cut, r.Top), true);
        c.LineTo(new Point(r.Right - cut, r.Top));
        c.LineTo(new Point(r.Right, r.Top + cut));
        c.LineTo(new Point(r.Right, r.Bottom - cut));
        c.LineTo(new Point(r.Right - cut, r.Bottom));
        c.LineTo(new Point(r.Left + cut, r.Bottom));
        c.LineTo(new Point(r.Left, r.Bottom - cut));
        c.LineTo(new Point(r.Left, r.Top + cut));
        c.EndFigure(true);
        return g;
    }
}

/// <summary>
/// The game's check mark: the skin's diamond outline, its filled star inside when on (settings window of the game); drawn
/// with lines without the skin.
/// </summary>
public sealed class DiamondMark : Control
{
    public static readonly StyledProperty<bool?> IsCheckedProperty = AvaloniaProperty.Register<DiamondMark, bool?>(nameof(IsChecked));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<DiamondMark, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<DiamondMark, IBrush?>(nameof(Fill));

    static DiamondMark() => AffectsRender<DiamondMark>(IsCheckedProperty, StrokeProperty, FillProperty);

    public DiamondMark()
    {
        Width = Height = GameLook.Skin is { } skin ? skin.Diamond.Height + 1 : 14;
    }

    public bool? IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (GameLook.Skin is { } skin)
        {
            var d = skin.Diamond;
            var stroke = (Stroke as ISolidColorBrush)?.Color ?? GameLook.Line;
            double x = Math.Round((Bounds.Width - d.Width) / 2), y = Math.Round((Bounds.Height - d.Height) / 2);
            skin.Draw(context, d, stroke, x, y);
            if (IsChecked != false)
            {
                var star = skin.Star;
                var fill = (Fill as ISolidColorBrush)?.Color ?? GameLook.Ink;
                if (IsChecked == null)
                    fill = Color.FromArgb(0x80, fill.R, fill.G, fill.B);
                skin.Draw(context, star, fill, Math.Round((Bounds.Width - star.Width) / 2), Math.Round((Bounds.Height - star.Height) / 2));
            }
            return;
        }
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double r = Math.Min(Bounds.Width, Bounds.Height) / 2 - 0.5;
        context.DrawGeometry(null, Stroke is { } s ? new Pen(s, 1) : null, Diamond(c, r));
        if (IsChecked != false && Fill is { } f)
            context.DrawGeometry(f, null, Diamond(c, IsChecked == true ? r - 3 : r - 5));
    }

    private static StreamGeometry Diamond(Point c, double r)
    {
        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(new Point(c.X, c.Y - r), true);
        ctx.LineTo(new Point(c.X + r, c.Y));
        ctx.LineTo(new Point(c.X, c.Y + r));
        ctx.LineTo(new Point(c.X - r, c.Y));
        ctx.EndFigure(true);
        return g;
    }
}

/// <summary>The long hexagon of the game's sliders (settings window); drawn by the size it gets.</summary>
public sealed class SliderBar : Control
{
    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Math.Min(Bounds.Height, 22), y = (Bounds.Height - h) / 2, cut = h / 2 - 1;
        if (w < 3 * h)
            return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(1, y + h / 2), true);
            c.LineTo(new Point(1 + cut, y + 1));
            c.LineTo(new Point(w - 1 - cut, y + 1));
            c.LineTo(new Point(w - 1, y + h / 2));
            c.LineTo(new Point(w - 1 - cut, y + h - 1));
            c.LineTo(new Point(1 + cut, y + h - 1));
            c.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Colors.Black, 0.4), new Pen(new SolidColorBrush(GameLook.Line, GameLook.LineAlpha), 1.3), g);
    }
}

/// <summary>
/// A panel in the game's window frame: two thin lines round it and the curl of the game's skin (guiskin.rfi) at each corner,
/// like the game's settings and manual windows. Without the game's picture the corners are cut instead.
/// </summary>
public sealed class GameFrame : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<GameFrame, IBrush?>(nameof(Background));

    static GameFrame() => AffectsRender<GameFrame>(BackgroundProperty);

    public GameFrame()
    {
        Padding = new Thickness(7);
    }

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        if (Background != null)
            context.FillRectangle(Background, all);
        var outer = all.Deflate(new Thickness(1.5));
        var inner = all.Deflate(new Thickness(4.5));
        if (outer.Width < 40 || outer.Height < 40)
            return;
        var line = new Pen(new SolidColorBrush(GameLook.Line, 0.85), 1);
        var faint = new Pen(new SolidColorBrush(GameLook.Line, 0.45), 1);
        var curl = GameLook.Curl;
        double gap = curl != null ? 24 : 6;
        // straight runs between the corners
        Box(context, outer, gap, line);
        Box(context, inner, gap - 2, faint);
        if (curl == null)
        {
            Corners(context, outer, gap, line);
            return;
        }
        double size = 30;
        var src = new Rect(0, 0, curl.PixelSize.Width, curl.PixelSize.Height);
        // the piece is the top-left corner; the others are its mirror images
        (double X, double Y, double Sx, double Sy)[] at =
        {
            (all.Left, all.Top, 1, 1),
            (all.Right, all.Top, -1, 1),
            (all.Left, all.Bottom, 1, -1),
            (all.Right, all.Bottom, -1, -1),
        };
        foreach (var (x, y, sx, sy) in at)
        {
            using (context.PushTransform(Matrix.CreateScale(sx, sy) * Matrix.CreateTranslation(x, y)))
                context.DrawImage(curl, src, new Rect(0, 0, size, size));
        }
    }

    private static void Box(DrawingContext dc, Rect r, double gap, Pen pen)
    {
        dc.DrawLine(pen, new Point(r.Left + gap, r.Top), new Point(r.Right - gap, r.Top));
        dc.DrawLine(pen, new Point(r.Left + gap, r.Bottom), new Point(r.Right - gap, r.Bottom));
        dc.DrawLine(pen, new Point(r.Left, r.Top + gap), new Point(r.Left, r.Bottom - gap));
        dc.DrawLine(pen, new Point(r.Right, r.Top + gap), new Point(r.Right, r.Bottom - gap));
    }

    private static void Corners(DrawingContext dc, Rect r, double gap, Pen pen)
    {
        dc.DrawLine(pen, new Point(r.Left + gap, r.Top), new Point(r.Left, r.Top + gap));
        dc.DrawLine(pen, new Point(r.Right - gap, r.Top), new Point(r.Right, r.Top + gap));
        dc.DrawLine(pen, new Point(r.Left, r.Bottom - gap), new Point(r.Left + gap, r.Bottom));
        dc.DrawLine(pen, new Point(r.Right, r.Bottom - gap), new Point(r.Right - gap, r.Bottom));
    }
}
