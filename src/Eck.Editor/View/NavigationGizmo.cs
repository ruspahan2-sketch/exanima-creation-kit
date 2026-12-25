using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;

namespace Eck.Editor.View;

/// <summary>
/// Blender's navigation buttons in the corner of the 3D view: the ball of axes (drag it — the view turns, click an
/// axis — the view looks from that side, click it again — from the opposite one) and four round buttons under it:
/// closer/further (drag up or down), move (drag), character camera, perspective/parallel view.
/// The axes are the game's: X red, Y green (up), Z blue.
/// </summary>
public sealed class NavigationGizmo : StackPanel
{
    public NavigationGizmo(SceneViewport view)
    {
        Orientation = Orientation.Vertical;
        Spacing = 6;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, 10, 12, 0);
        Ball = new AxisBall(view);
        Children.Add(Ball);
        Children.Add(Zoom = new NavButton(view, NavButtonKind.Zoom));
        Children.Add(Move = new NavButton(view, NavButtonKind.Move));
        Children.Add(CameraButton = new NavButton(view, NavButtonKind.Camera));
        Children.Add(Projection = new NavButton(view, NavButtonKind.Projection));
    }

    public AxisBall Ball { get; }
    public NavButton Zoom { get; }
    public NavButton Move { get; }
    public NavButton CameraButton { get; }
    public NavButton Projection { get; }
}

/// <summary>The ball of axes: shows how the view is turned; drag — turn, click on an axis end — look from that side.</summary>
public sealed class AxisBall : Control, ICustomHitTest
{
    private const double Size = 92, Reach = 33, Plus = 9.5, Minus = 6.5;

    private static readonly (Vector3 Axis, ViewSide Side, string Letter, Color Colour)[] Ends =
    {
        (Vector3.UnitX, ViewSide.Right, "X", Color.FromRgb(0xF0, 0x4A, 0x5C)),
        (Vector3.UnitY, ViewSide.Top, "Y", Color.FromRgb(0x86, 0xD0, 0x20)),
        (Vector3.UnitZ, ViewSide.Front, "Z", Color.FromRgb(0x3C, 0x94, 0xF4)),
        (-Vector3.UnitX, ViewSide.Left, "", Color.FromRgb(0xF0, 0x4A, 0x5C)),
        (-Vector3.UnitY, ViewSide.Bottom, "", Color.FromRgb(0x86, 0xD0, 0x20)),
        (-Vector3.UnitZ, ViewSide.Back, "", Color.FromRgb(0x3C, 0x94, 0xF4)),
    };

    private readonly SceneViewport _view;
    private float _drawnYaw = float.NaN, _drawnPitch = float.NaN;
    private Point _press, _last;
    private bool _down, _dragged;

    public AxisBall(SceneViewport view)
    {
        _view = view;
        Width = Height = Size;
        HorizontalAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(this, "Потяните — вид поворачивается.\nЩелчок по оси — вид с этой стороны (X — справа, Y — сверху, Z — спереди),\nповторный щелчок — с обратной стороны.");
        // the ball follows the camera: redraw when the view has turned
        view.Rendered += () =>
        {
            var cam = view.ViewCamera;
            if (cam.Yaw != _drawnYaw || cam.Pitch != _drawnPitch)
                InvalidateVisual();
        };
    }

    public bool HitTest(Point point) => Distance(point, Centre) <= Size / 2;

    private static Point Centre => new(Size / 2, Size / 2);

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Where the end of an axis is drawn, and how far towards the viewer it is (−1…1).</summary>
    public (Point At, float Depth) Place(Vector3 axis)
    {
        var cam = _view.ViewCamera;
        return (new Point(Size / 2 + Vector3.Dot(axis, cam.Right) * Reach, Size / 2 - Vector3.Dot(axis, cam.Up) * Reach),
            -Vector3.Dot(axis, cam.Forward));
    }

    /// <summary>The point of the control where the end of the axis towards a side is (for tests and hit checks).</summary>
    public Point EndOf(ViewSide side) => Place(Ends.First(e => e.Side == side).Axis).At;

    public override void Render(DrawingContext context)
    {
        var cam = _view.ViewCamera;
        _drawnYaw = cam.Yaw;
        _drawnPitch = cam.Pitch;
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(IsPointerOver ? (byte)0x50 : (byte)0x28, 0xFF, 0xFF, 0xFF)), null, Centre, Size / 2, Size / 2);
        foreach (var (axis, _, letter, colour) in Ends.OrderBy(e => Place(e.Axis).Depth))
        {
            var (at, depth) = Place(axis);
            // ends that point away from the viewer are dimmer
            byte alpha = (byte)(depth < 0 ? 0xA0 : 0xFF);
            var solid = new SolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
            if (letter.Length > 0)
            {
                context.DrawLine(new Pen(solid, 2.2), Centre, at);
                context.DrawEllipse(solid, null, at, Plus, Plus);
                var text = new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 11.5, Brushes.Black);
                context.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
            }
            else
            {
                var faint = new SolidColorBrush(Color.FromArgb((byte)(alpha * 0.45), colour.R, colour.G, colour.B));
                context.DrawEllipse(faint, new Pen(solid, 1.4), at, Minus, Minus);
            }
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _down = true;
        _dragged = false;
        _press = _last = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_down)
            return;
        var p = e.GetPosition(this);
        if (!_dragged && Distance(p, _press) < 3)
            return;
        _dragged = true;
        _view.OrbitPixels(p.X - _last.X, p.Y - _last.Y);
        _last = p;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_down)
            return;
        _down = false;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (_dragged)
            return;
        // the end nearest to the viewer wins where two overlap
        var p = e.GetPosition(this);
        foreach (var (axis, side, letter, _) in Ends.OrderByDescending(x => Place(x.Axis).Depth))
        {
            if (Distance(p, Place(axis).At) > (letter.Length > 0 ? Plus : Minus) + 2)
                continue;
            if (_view.Side == side)
                _view.LookFromOpposite();
            else
                _view.LookFrom(side);
            return;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _down = false;
    }
}

public enum NavButtonKind { Zoom, Move, Camera, Projection }

/// <summary>A round button of the navigation column: two are dragged (closer/further, move), two are clicked.</summary>
public sealed class NavButton : Control, ICustomHitTest
{
    private const double Size = 30;

    private readonly SceneViewport _view;
    private Point _last;
    private bool _down;

    public NavButton(SceneViewport view, NavButtonKind kind)
    {
        _view = view;
        Kind = kind;
        Width = Height = Size;
        HorizontalAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(this, kind switch
        {
            NavButtonKind.Zoom => "Ближе / дальше: зажмите и тяните вверх или вниз\n(колесо мыши, Ctrl + средняя кнопка, Num + и Num −)",
            NavButtonKind.Move => "Сдвинуть вид: зажмите и тяните\n(Shift + средняя кнопка)",
            NavButtonKind.Camera => "Камера персонажа, как в игре — и обратно в свободный вид\n(Num 0 или Num 1)",
            _ => "Перспектива / ортография — вид без перспективы\n(Num 5)",
        });
        // the last two show a state: follow the view
        view.CameraModeChanged += InvalidateVisual;
    }

    public NavButtonKind Kind { get; }

    public bool HitTest(Point point) =>
        (point.X - Size / 2) * (point.X - Size / 2) + (point.Y - Size / 2) * (point.Y - Size / 2) <= Size * Size / 4;

    /// <summary>The button shows its "on" state: the character camera is on, or the view is parallel.</summary>
    private bool On => Kind switch
    {
        NavButtonKind.Camera => !_view.FreeCamera,
        NavButtonKind.Projection => _view.FreeCamera && _view.Camera.Orthographic,
        _ => false,
    };

    public override void Render(DrawingContext context)
    {
        var c = new Point(Size / 2, Size / 2);
        var back = On ? Color.FromArgb(0xE0, 0xE8, 0xA8, 0x4A)
            : IsPointerOver || _down ? Color.FromArgb(0xD0, 0x70, 0x6C, 0x66) : Color.FromArgb(0xB0, 0x3A, 0x38, 0x35);
        context.DrawEllipse(new SolidColorBrush(back), null, c, Size / 2, Size / 2);
        var ink = On ? Brushes.Black : Brushes.White;
        var pen = new Pen(ink, 1.6, lineCap: PenLineCap.Round);
        switch (Kind)
        {
            case NavButtonKind.Zoom:
                // a magnifying glass with a plus
                context.DrawEllipse(null, pen, new Point(13.5, 13.5), 5.5, 5.5);
                context.DrawLine(new Pen(ink, 2.2, lineCap: PenLineCap.Round), new Point(17.6, 17.6), new Point(22, 22));
                context.DrawLine(pen, new Point(11, 13.5), new Point(16, 13.5));
                context.DrawLine(pen, new Point(13.5, 11), new Point(13.5, 16));
                break;
            case NavButtonKind.Move:
                // arrows to four sides
                context.DrawLine(pen, new Point(7, 15), new Point(23, 15));
                context.DrawLine(pen, new Point(15, 7), new Point(15, 23));
                foreach (var (tip, a, b) in new[]
                         {
                             (new Point(7, 15), new Point(10, 12), new Point(10, 18)),
                             (new Point(23, 15), new Point(20, 12), new Point(20, 18)),
                             (new Point(15, 7), new Point(12, 10), new Point(18, 10)),
                             (new Point(15, 23), new Point(12, 20), new Point(18, 20)),
                         })
                {
                    context.DrawLine(pen, tip, a);
                    context.DrawLine(pen, tip, b);
                }
                break;
            case NavButtonKind.Camera:
                // a film camera: the body and the lens hood
                context.DrawRectangle(ink, null, new Rect(7, 11, 11, 9), 1.5, 1.5);
                var hood = new StreamGeometry();
                using (var g = hood.Open())
                {
                    g.BeginFigure(new Point(18, 15.5), true);
                    g.LineTo(new Point(23.5, 11.5));
                    g.LineTo(new Point(23.5, 19.5));
                    g.EndFigure(true);
                }
                context.DrawGeometry(ink, null, hood);
                break;
            default:
                // a grid: square for the parallel view, narrowing upwards for perspective
                double top = _view.FreeCamera && _view.Camera.Orthographic ? 0 : 3.5;
                var tl = new Point(8 + top, 9);
                var tr = new Point(22 - top, 9);
                var bl = new Point(8, 21);
                var br = new Point(22, 21);
                context.DrawLine(pen, tl, tr);
                context.DrawLine(pen, bl, br);
                context.DrawLine(pen, tl, bl);
                context.DrawLine(pen, tr, br);
                context.DrawLine(pen, new Point(15, 9), new Point(15, 21));
                context.DrawLine(pen, new Point((tl.X + bl.X) / 2, 15), new Point((tr.X + br.X) / 2, 15));
                break;
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _down = true;
        _last = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_down)
            return;
        var p = e.GetPosition(this);
        if (Kind == NavButtonKind.Zoom)
            _view.ZoomPixels(p.Y - _last.Y);
        else if (Kind == NavButtonKind.Move)
            _view.PanPixels(p.X - _last.X, p.Y - _last.Y);
        _last = p;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_down)
            return;
        _down = false;
        e.Pointer.Capture(null);
        e.Handled = true;
        InvalidateVisual();
        if (!HitTest(e.GetPosition(this)))
            return;
        if (Kind == NavButtonKind.Camera)
        {
            if (_view.FreeCamera)
                _view.ToCharacterCamera();
            else
                _view.SetFreeCamera(_view.ViewCamera.Clone(), animate: false);
        }
        else if (Kind == NavButtonKind.Projection)
        {
            _view.ToggleOrthographic();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _down = false;
        InvalidateVisual();
    }
}
