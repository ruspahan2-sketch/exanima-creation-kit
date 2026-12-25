using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Characters;

namespace Eck.Editor.Ui;

/// <summary>
/// The game's 256 dyes (<see cref="Dyes"/>): a column — one of 32 hues, a row — one of 8 shades from light to dark. A click
/// takes one; the one under the pointer and the current one are framed.
/// </summary>
public sealed class DyePalette : Control
{
    private const int Hues = 32, Shades = 8;
    private const double Cell = 13;
    private static readonly IBrush[] Brushes = Enumerable.Range(0, Dyes.Count).Select(Brush).ToArray();

    private readonly int _now;
    private int _over = -1;

    public DyePalette(int now)
    {
        _now = now & 0xFF;
        Width = Hues * Cell;
        Height = Shades * Cell;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>A dye was chosen.</summary>
    public event Action<int>? Picked;

    /// <summary>The dye as the user sees it.</summary>
    public static IBrush BrushOf(int number) => Brushes[number & 0xFF];

    private static IBrush Brush(int number)
    {
        var c = Dyes.Colour(number) * 255f;
        return new SolidColorBrush(Color.FromRgb((byte)c.X, (byte)c.Y, (byte)c.Z)).ToImmutable();
    }

    /// <summary>As a click on that dye.</summary>
    public void Pick(int number) => Picked?.Invoke(number & 0xFF);

    private static int At(Point p) =>
        p.X >= 0 && p.Y >= 0 && p.X < Hues * Cell && p.Y < Shades * Cell ? (int)(p.X / Cell) * Shades + (int)(p.Y / Cell) : -1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int over = At(e.GetPosition(this));
        if (over == _over)
            return;
        _over = over;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _over = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (At(e.GetPosition(this)) is >= 0 and var number)
            Pick(number);
        e.Handled = true;
    }

    public override void Render(DrawingContext g)
    {
        for (int n = 0; n < Dyes.Count; n++)
            g.FillRectangle(Brushes[n], Of(n));
        if (_over >= 0)
            g.DrawRectangle(new Pen(Avalonia.Media.Brushes.White, 1), Of(_over).Deflate(0.5));
        g.DrawRectangle(new Pen(Ui.Accent, 2), Of(_now).Deflate(1));
    }

    private static Rect Of(int number) => new(number / Shades * Cell, number % Shades * Cell, Cell, Cell);
}
