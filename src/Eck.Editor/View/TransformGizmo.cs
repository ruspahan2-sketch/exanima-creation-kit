using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Eck.Editor.View;

/// <summary>A part of the transform gizmo.</summary>
public enum GizmoHandle
{
    None,
    MoveX,
    MoveY,
    MoveZ,
    /// <summary>The square in the middle: over the floor, as a drag of the object itself.</summary>
    MoveFree,
    /// <summary>The red ring: a turn about the X axis (a tilt).</summary>
    TurnX,
    /// <summary>The green ring: a turn about the vertical.</summary>
    TurnY,
    /// <summary>The blue ring: a turn about the Z axis (a tilt).</summary>
    TurnZ,
    /// <summary>The white circle round it all: the size (away from the middle — bigger, towards it — smaller).</summary>
    Scale,
}

/// <summary>What the gizmo stands at: the chosen object's point and whether it may be tilted (a creature only turns about the vertical).</summary>
/// <param name="Turn">rings at all (false — a light: it shines the same whichever way it is turned)</param>
/// <param name="Scale">the white circle of the size (placements and objects; not creatures and lights)</param>
public readonly record struct GizmoTarget(Vector3 Pivot, bool Tilt, bool Turn = true, bool Scale = false);

/// <summary>
/// Blender's transform gizmo over the 3D view, at the chosen object's point: arrows along the level's axes X (red),
/// Y (green, up) and Z (blue) move it along that axis, the square in the middle moves it over the floor, the rings
/// of the same colours turn it about those axes (red and blue — a tilt, not for creatures), the white circle round
/// them all changes its size (Blender's S). The gizmo only draws (it
/// takes no input): on a left press the view asks <see cref="HandleAt"/> and runs the tool the window gives for that
/// handle (the same tools as G and R, with undo). Sizes are in pixels of the view, whatever the distance.
/// </summary>
public sealed class TransformGizmo : Control
{
    public const double ArrowLength = 85, Gap = 16, Head = 13, HeadHalf = 6, RingRadius = 112, ScaleRadius = 136, Square = 7, PickDistance = 7;
    private const int RingSegments = 72;
    /// <summary>A point of the back half of a ring is taken only this many pixels nearer than one of the front.</summary>
    private const double BackPenalty = 3;

    private static readonly Color[] AxisColours =
    {
        Color.FromRgb(0xF0, 0x4A, 0x5C),
        Color.FromRgb(0x86, 0xD0, 0x20),
        Color.FromRgb(0x3C, 0x94, 0xF4),
    };
    private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(0x90, 0x00, 0x00, 0x00));
    private static readonly Vector3[] Axes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    /// <summary>Two directions across each axis: the plane of its ring.</summary>
    private static readonly (Vector3 U, Vector3 V)[] RingPlanes =
    {
        (Vector3.UnitY, Vector3.UnitZ),
        (Vector3.UnitX, Vector3.UnitZ),
        (Vector3.UnitX, Vector3.UnitY),
    };

    private readonly SceneViewport _view;
    private GizmoHandle _hover, _active;
    private Point? _pointer;

    public TransformGizmo(SceneViewport view)
    {
        _view = view;
        IsHitTestVisible = false;
        ClipToBounds = true;
        view.Rendered += InvalidateVisual;
        view.AddHandler(PointerMovedEvent, (_, e) => SetPointer(e.GetPosition(view)), handledEventsToo: true);
        view.AddHandler(PointerExitedEvent, (_, _) => SetPointer(null), handledEventsToo: true);
    }

    /// <summary>Where the gizmo stands; null — nothing chosen that can be moved, no gizmo.</summary>
    public Func<GizmoTarget?>? Target { get; set; }

    /// <summary>The handle whose tool runs now: drawn lit until the tool ends.</summary>
    public GizmoHandle Active
    {
        get => _active;
        set
        {
            _active = value;
            InvalidateVisual();
        }
    }

    /// <summary>The handle under the pointer (lit, with a caption).</summary>
    public GizmoHandle Hover => _hover;

    private Rect? _box;

    /// <summary>The frame of a box selection being drawn (pixels of the view); null — none.</summary>
    public Rect? Box
    {
        get => _box;
        set
        {
            _box = value;
            InvalidateVisual();
        }
    }

    /// <summary>One ring on the view: its points and which of them are on the camera's side of the object.</summary>
    public sealed record Ring(IReadOnlyList<Point> Points, IReadOnlyList<bool> Front);

    /// <summary>
    /// Where the gizmo is now on the view: its middle, the arrow tips (null — that axis looks at the camera), the
    /// rings about X, Y, Z (null — seen edge-on, or no tilt for this object) and whether the circle of the size is there
    /// (<see cref="ScaleRadius"/> pixels round the middle).
    /// </summary>
    public sealed record Shape(Point Centre, Point?[] Tips, Ring?[] Rings, bool Scale = false);

    /// <summary>The axis of a move or turn handle (0 X, 1 Y, 2 Z); −1 for the others.</summary>
    public static int AxisOf(GizmoHandle handle) => handle switch
    {
        GizmoHandle.MoveX or GizmoHandle.TurnX => 0,
        GizmoHandle.MoveY or GizmoHandle.TurnY => 1,
        GizmoHandle.MoveZ or GizmoHandle.TurnZ => 2,
        _ => -1,
    };

    public static bool IsTurn(GizmoHandle handle) => handle is GizmoHandle.TurnX or GizmoHandle.TurnY or GizmoHandle.TurnZ;

    /// <summary>The gizmo as it is drawn now; null — hidden (nothing chosen, behind the camera).</summary>
    public Shape? Layout()
    {
        if (!IsVisible || Target?.Invoke() is not { } target || _view.ToScreen(target.Pivot) is not { } c)
            return null;
        var pivot = target.Pivot;
        float k = _view.WorldPerPixel(pivot);
        var tips = new Point?[3];
        for (int i = 0; i < 3; i++)
        {
            if (_view.ToScreen(pivot + Axes[i] * (float)(ArrowLength * k)) is { } t && Distance(c, t) >= Gap + 8)
                tips[i] = t;
        }
        var rings = new Ring?[3];
        var camera = _view.ViewCamera;
        for (int axis = 0; axis < 3; axis++)
        {
            if (!target.Turn || (axis != 1 && !target.Tilt))
                continue;
            var (u, v) = RingPlanes[axis];
            var points = new List<Point>(RingSegments);
            var front = new List<bool>(RingSegments);
            double near = double.MaxValue, far = 0;
            for (int i = 0; i < RingSegments; i++)
            {
                double a = 2 * Math.PI * i / RingSegments;
                var offset = (u * (float)Math.Cos(a) + v * (float)Math.Sin(a)) * (float)(RingRadius * k);
                if (_view.ToScreen(pivot + offset) is not { } s)
                {
                    points.Clear();
                    break;
                }
                points.Add(s);
                // the camera's side: nearer to the camera than the object's point is
                front.Add(Vector3.Dot(offset, camera.Forward) <= 0);
                near = Math.Min(near, Distance(c, s));
                far = Math.Max(far, Distance(c, s));
            }
            // a ring seen edge-on is a line: going round it would mean nothing
            if (points.Count > 0 && near >= 0.2 * far)
                rings[axis] = new Ring(points, front);
        }
        return new Shape(c, tips, rings, target.Scale);
    }

    /// <summary>The handle at a point of the view (pixels), the nearest within <see cref="PickDistance"/>.</summary>
    public GizmoHandle HandleAt(Point p)
    {
        if (Layout() is not { } s)
            return GizmoHandle.None;
        if (Math.Abs(p.X - s.Centre.X) <= Square + 3 && Math.Abs(p.Y - s.Centre.Y) <= Square + 3)
            return GizmoHandle.MoveFree;
        var best = GizmoHandle.None;
        double bestDistance = PickDistance;
        for (int i = 0; i < 3; i++)
        {
            if (s.Tips[i] is not { } tip)
                continue;
            var (from, to) = Shaft(s.Centre, tip);
            double d = SegmentDistance(p, from, to + Direction(s.Centre, tip) * Head);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = GizmoHandle.MoveX + i;
            }
        }
        for (int axis = 0; axis < 3; axis++)
        {
            if (s.Rings[axis] is not { } ring)
                continue;
            var pts = ring.Points;
            for (int i = 0; i < pts.Count; i++)
            {
                int j = (i + 1) % pts.Count;
                double d = SegmentDistance(p, pts[i], pts[j]) + (ring.Front[i] || ring.Front[j] ? 0 : BackPenalty);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = GizmoHandle.TurnX + axis;
                }
            }
        }
        if (s.Scale && Math.Abs(Distance(p, s.Centre) - ScaleRadius) < bestDistance)
            best = GizmoHandle.Scale;
        return best;
    }

    /// <summary>Where a handle can be taken (the self-test, the hints): the middle of an arrow, the square, a front point of a ring.</summary>
    public Point? GripOf(GizmoHandle handle)
    {
        if (Layout() is not { } s)
            return null;
        switch (handle)
        {
            case GizmoHandle.MoveFree:
                return s.Centre;
            case GizmoHandle.MoveX or GizmoHandle.MoveY or GizmoHandle.MoveZ when s.Tips[AxisOf(handle)] is { } tip:
                var (a, b) = Shaft(s.Centre, tip);
                return new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            case GizmoHandle.TurnX or GizmoHandle.TurnY or GizmoHandle.TurnZ when s.Rings[AxisOf(handle)] is { } ring:
                // a front point of the ring the farthest from the other rings and arrows: where it is taken alone
                Point? best = null;
                double bestClear = -1;
                for (int i = 0; i < ring.Points.Count; i++)
                {
                    if (!ring.Front[i])
                        continue;
                    var q = ring.Points[i];
                    double clear = double.MaxValue;
                    for (int other = 0; other < 3; other++)
                    {
                        if (other != AxisOf(handle) && s.Rings[other] is { } o)
                            clear = Math.Min(clear, o.Points.Min(x => Distance(x, q)));
                        if (s.Tips[other] is { } t)
                            clear = Math.Min(clear, SegmentDistance(q, s.Centre, t));
                    }
                    if (clear > bestClear)
                    {
                        bestClear = clear;
                        best = q;
                    }
                }
                return best;
            case GizmoHandle.Scale when s.Scale:
                // the point of the circle the farthest from the arrows and the rings
                Point? far = null;
                double farClear = -1;
                for (int i = 0; i < 48; i++)
                {
                    double angle = 2 * Math.PI * i / 48;
                    var q = new Point(s.Centre.X + ScaleRadius * Math.Cos(angle), s.Centre.Y + ScaleRadius * Math.Sin(angle));
                    double clear = double.MaxValue;
                    for (int other = 0; other < 3; other++)
                    {
                        if (s.Rings[other] is { } o)
                            clear = Math.Min(clear, o.Points.Min(x => Distance(x, q)));
                        if (s.Tips[other] is { } t)
                            clear = Math.Min(clear, SegmentDistance(q, s.Centre, t));
                    }
                    if (clear > farClear)
                    {
                        farClear = clear;
                        far = q;
                    }
                }
                return far;
            default:
                return null;
        }
    }

    public static string Caption(GizmoHandle handle) => handle switch
    {
        GizmoHandle.MoveX => "X — двигать по оси X",
        GizmoHandle.MoveY => "Y — двигать вверх и вниз",
        GizmoHandle.MoveZ => "Z — двигать по оси Z",
        GizmoHandle.MoveFree => "двигать по полу",
        GizmoHandle.TurnX => "наклонить: поворот вокруг оси X",
        GizmoHandle.TurnY => "повернуть вокруг вертикали",
        GizmoHandle.TurnZ => "наклонить: поворот вокруг оси Z",
        GizmoHandle.Scale => "масштаб: от середины — больше, к середине — меньше",
        _ => "",
    };

    private void SetPointer(Point? p)
    {
        _pointer = p;
        var hover = p is { } at && _view.Tool == null ? HandleAt(at) : GizmoHandle.None;
        if (hover != _hover)
        {
            _hover = hover;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        if (_box is { } frame)
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), new Pen(Shade, 3), frame);
            context.DrawRectangle(null, new Pen(Brushes.White, 1.2, new DashStyle([4, 3], 0)), frame);
        }
        if (Layout() is not { } s)
            return;
        var lit = _view.Tool != null ? _active : _hover;

        // the circle of the size, under everything
        if (s.Scale)
        {
            bool on = lit == GizmoHandle.Scale;
            context.DrawEllipse(null, new Pen(Shade, on ? 5.5 : 4), s.Centre, ScaleRadius, ScaleRadius);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(on ? (byte)0xFF : (byte)0xB0, 0xFF, 0xFF, 0xFF)), on ? 3 : 1.6),
                                s.Centre, ScaleRadius, ScaleRadius);
        }

        // the rings first (under the arrows): the back halves faint, the front ones solid
        for (int axis = 0; axis < 3; axis++)
        {
            if (s.Rings[axis] is not { } ring)
                continue;
            bool on = lit == GizmoHandle.TurnX + axis;
            var colour = on ? Lighter(AxisColours[axis]) : AxisColours[axis];
            var back = new SolidColorBrush(Color.FromArgb(0x70, colour.R, colour.G, colour.B));
            var solid = new SolidColorBrush(colour);
            var pts = ring.Points;
            for (int pass = 0; pass < 2; pass++)
            {
                bool frontPass = pass == 1;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    bool open = false;
                    for (int i = 0; i <= pts.Count; i++)
                    {
                        int k = i % pts.Count, prev = (i + pts.Count - 1) % pts.Count;
                        bool segment = i > 0 && (ring.Front[k] || ring.Front[prev]) == frontPass;
                        if (segment)
                        {
                            if (!open)
                            {
                                g.BeginFigure(pts[prev], false);
                                open = true;
                            }
                            g.LineTo(pts[k]);
                        }
                        else if (open)
                        {
                            g.EndFigure(false);
                            open = false;
                        }
                    }
                    if (open)
                        g.EndFigure(false);
                }
                if (frontPass)
                {
                    context.DrawGeometry(null, new Pen(Shade, on ? 6.5 : 5, lineCap: PenLineCap.Round), geometry);
                    context.DrawGeometry(null, new Pen(solid, on ? 4 : 2.4, lineCap: PenLineCap.Round), geometry);
                }
                else
                {
                    context.DrawGeometry(null, new Pen(back, on ? 2.5 : 1.4), geometry);
                }
            }
        }

        // the arrows
        for (int i = 0; i < 3; i++)
        {
            if (s.Tips[i] is not { } tip)
                continue;
            bool on = lit == GizmoHandle.MoveX + i;
            var colour = on ? Lighter(AxisColours[i]) : AxisColours[i];
            var (from, to) = Shaft(s.Centre, tip);
            var dir = Direction(s.Centre, tip);
            var side = new Point(-dir.Y, dir.X);
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(to + dir * Head, true);
                g.LineTo(to + side * HeadHalf);
                g.LineTo(to - side * HeadHalf);
                g.EndFigure(true);
            }
            context.DrawLine(new Pen(Shade, on ? 7 : 5.5, lineCap: PenLineCap.Round), from, to);
            context.DrawGeometry(null, new Pen(Shade, 2.5), head);
            context.DrawLine(new Pen(new SolidColorBrush(colour), on ? 4.5 : 3, lineCap: PenLineCap.Round), from, to);
            context.DrawGeometry(new SolidColorBrush(colour), null, head);
        }

        // the square in the middle
        bool free = lit == GizmoHandle.MoveFree;
        var box = new Rect(s.Centre.X - Square, s.Centre.Y - Square, 2 * Square, 2 * Square);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(free ? (byte)0xE0 : (byte)0x50, 0xFF, 0xFF, 0xFF)),
                              new Pen(Shade, 1.5), box);
        context.DrawRectangle(null, new Pen(Brushes.White, free ? 2 : 1.3), box.Deflate(1));

        // what the handle under the pointer does
        if (_view.Tool == null && _hover != GizmoHandle.None && _pointer is { } p)
        {
            var text = new FormattedText(Tongue.T(Caption(_hover)), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
            var at = new Point(p.X + 16, p.Y + 18);
            context.DrawRectangle(Shade, null, new Rect(at.X - 5, at.Y - 2, text.Width + 10, text.Height + 4), 4, 4);
            context.DrawText(text, at);
        }
    }

    private static (Point From, Point To) Shaft(Point centre, Point tip)
    {
        var dir = Direction(centre, tip);
        return (centre + dir * Gap, tip);
    }

    private static Point Direction(Point from, Point to)
    {
        double len = Distance(from, to);
        return len < 1e-6 ? new Point(1, 0) : new Point((to.X - from.X) / len, (to.Y - from.Y) / len);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double SegmentDistance(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Distance(p, new Point(a.X + t * dx, a.Y + t * dy));
    }

    private static Color Lighter(Color c) =>
        Color.FromRgb((byte)(c.R + (255 - c.R) * 0.45), (byte)(c.G + (255 - c.G) * 0.45), (byte)(c.B + (255 - c.B) * 0.45));
}
