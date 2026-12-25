using System.Numerics;
using Eck.Core.Levels;
using Avalonia;
using Avalonia.Input;

namespace Eck.Editor.View;

/// <summary>
/// An edit that follows the pointer in the 3D view until it is confirmed or cancelled (Blender's modal tools: G, R).
/// The view sends it the pointer and the keys; the left button, Enter or Space confirm, the right button or Esc cancel;
/// a tool started by dragging with the left button is confirmed by letting the button go.
/// </summary>
public abstract class ViewTool
{
    public SceneViewport View { get; internal set; } = null!;
    /// <summary>Started by a left-button drag: letting the button go confirms.</summary>
    public bool ConfirmOnRelease { get; init; }
    /// <summary>What the tool does now and which keys it takes (shown over the view).</summary>
    public abstract string Text { get; }
    /// <summary>Raised after every change of the tool's state (the window shows <see cref="Text"/>).</summary>
    public event Action? Updated;

    protected void RaiseUpdated() => Updated?.Invoke();

    protected internal abstract void PointerMoved(Point p, KeyModifiers mods);
    /// <summary>A key while the tool runs; true when the tool took it.</summary>
    protected internal virtual bool KeyDown(KeyEventArgs e) => false;
    /// <summary>The wheel while the tool runs; true when the tool took it (else the camera does).</summary>
    protected internal virtual bool Wheel(float steps, KeyModifiers mods) => false;
    /// <summary>The tool ends: <paramref name="keep"/> — confirmed, else cancelled. Called once.</summary>
    protected internal abstract void End(bool keep);
}

/// <summary>The next click in the view says what is meant; nothing changes in the level meanwhile. The right button or Esc gives up.</summary>
/// <param name="text">What to click at.</param>
/// <param name="done">Where it was clicked, null — given up.</param>
public sealed class PointTool(string text, Action<Point?> done) : ViewTool
{
    private Point? _at;
    private bool _ended;

    public override string Text => text + " · правая кнопка или Esc — отмена";

    protected internal override void PointerMoved(Point p, KeyModifiers mods) => _at = p;

    protected internal override void End(bool keep)
    {
        if (_ended)
            return;
        _ended = true;
        done(keep ? _at : null);
    }
}

/// <summary>
/// Moves an object with the pointer: in the horizontal plane through it; X or Z — only along that axis, Y — only up
/// and down (a vertical plane facing the camera); Ctrl — in steps of <see cref="Step"/> cm.
/// </summary>
public sealed class MoveTool : ViewTool
{
    private readonly Matrix4x4 _start;
    private readonly Action<Matrix4x4> _preview;
    private readonly Action<Matrix4x4?> _done;
    private Point? _from;
    private Point _last;
    private KeyModifiers _mods;
    private char _axis;
    private bool _ended;

    /// <param name="start">The object's matrix (row vectors, level space).</param>
    /// <param name="from">Where the pointer is when the tool starts; null — where it is first seen.</param>
    /// <param name="preview">Puts the object at a matrix while the tool runs.</param>
    /// <param name="done">The final matrix, or null when cancelled.</param>
    public MoveTool(Matrix4x4 start, Point? from, Action<Matrix4x4> preview, Action<Matrix4x4?> done)
    {
        _start = start;
        _from = from;
        _preview = preview;
        _done = done;
        Current = start;
    }

    public float Step { get; init; } = 10f;
    /// <summary>Ctrl puts the object onto the grid's nodes (multiples of <see cref="Step"/>), not steps from where it was.</summary>
    public bool ToGrid { get; init; }
    public Matrix4x4 Current { get; private set; }
    public Vector3 Offset => Current.Translation - _start.Translation;
    /// <summary>'\0' — free in the horizontal plane; 'X', 'Y' (height) or 'Z' — along that axis only (X, Y, Z toggle it).</summary>
    public char Axis { get => _axis; init => _axis = value; }
    /// <summary>
    /// Along an axis the object follows the point of the axis nearest to the pointer's ray (an arrow of the gizmo
    /// taken), not the floor under the pointer.
    /// </summary>
    public bool AlongLine { get; init; }
    /// <summary>How high the ground lies at a place (0.9.70): what stands on it goes up the hills and down into the hollows with it.</summary>
    public Func<Vector3, float>? Ground { get; init; }

    public override string Text
    {
        get
        {
            var d = Offset;
            var axis = _axis switch { 'X' => "только по X", 'Z' => "только по Z", 'Y' => "только по высоте", _ => "по полу" };
            return $"Двигать {axis}: Δ x {d.X:0}, y {d.Y:0}, z {d.Z:0} см. X / Z — по оси, Y — по высоте, Ctrl — {(ToGrid ? "к сетке" : "шаг")} {Step:0} см · " +
                   "левая кнопка или Enter — готово, правая или Esc — отмена";
        }
    }

    protected internal override void PointerMoved(Point p, KeyModifiers mods)
    {
        _last = p;
        _mods = mods;
        _from ??= p;
        var delta = Delta(_from.Value, p);
        if (mods.HasFlag(KeyModifiers.Control) && Step > 0)
            delta = Snap(_start.Translation, delta, Step, ToGrid, _axis);
        if (_axis == '\0' && Ground is { } ground && ground(_start.Translation) is var under && _start.Translation.Y - under is > -40 and < 130)
            delta.Y += ground(_start.Translation + delta) - under;
        var m = _start;
        m.Translation = _start.Translation + delta;
        Current = m;
        _preview(m);
        RaiseUpdated();
    }

    /// <summary>
    /// The move with Ctrl: steps of <paramref name="step"/> from where the object was, or (<paramref name="toGrid"/>)
    /// the axes this move changes landing on multiples of the step — the grid's nodes.
    /// </summary>
    public static Vector3 Snap(Vector3 start, Vector3 delta, float step, bool toGrid, char axis)
    {
        if (!toGrid)
            return new Vector3(MathF.Round(delta.X / step), MathF.Round(delta.Y / step), MathF.Round(delta.Z / step)) * step;
        var t = start + delta;
        float S(float v) => MathF.Round(v / step) * step;
        t = axis switch
        {
            'X' => t with { X = S(t.X) },
            'Y' => t with { Y = S(t.Y) },
            'Z' => t with { Z = S(t.Z) },
            _ => t with { X = S(t.X), Z = S(t.Z) },
        };
        return t - start;
    }

    protected internal override bool KeyDown(KeyEventArgs e)
    {
        char axis = e.Key switch { Key.X => 'X', Key.Y => 'Y', Key.Z => 'Z', _ => '\0' };
        if (axis != '\0')
        {
            _axis = _axis == axis ? '\0' : axis;
        }
        else if (e.Key is not (Key.LeftCtrl or Key.RightCtrl))
        {
            return false;
        }
        if (_from != null)
            PointerMoved(_last, e.KeyModifiers);
        else
            RaiseUpdated();
        return true;
    }

    /// <summary>Ctrl let go: the steps end at once.</summary>
    internal void ModifiersChanged(KeyModifiers mods)
    {
        if (_from != null && mods != _mods)
            PointerMoved(_last, mods);
    }

    protected internal override void End(bool keep)
    {
        if (_ended)
            return;
        _ended = true;
        _done(keep ? Current : null);
    }

    private Vector3 Delta(Point from, Point to)
    {
        var pivot = _start.Translation;
        var cam = View.ViewCamera;
        Vector3 d;
        if (AlongLine && _axis != '\0')
            return LineDelta(from, to, pivot, _axis switch { 'X' => Vector3.UnitX, 'Y' => Vector3.UnitY, _ => Vector3.UnitZ });
        if (_axis == 'Y')
        {
            // a vertical plane through the object that faces the camera
            var n = new Vector3(cam.Forward.X, 0, cam.Forward.Z);
            d = n.LengthSquared() > 1e-4f && Hit(from, to, pivot, Vector3.Normalize(n)) is { } h ? h : ScreenDelta(from, to, pivot);
            return new Vector3(0, d.Y, 0);
        }
        d = Hit(from, to, pivot, Vector3.UnitY) is { } hd ? hd : ScreenDelta(from, to, pivot);
        return _axis switch
        {
            'X' => new Vector3(d.X, 0, 0),
            'Z' => new Vector3(0, 0, d.Z),
            _ => new Vector3(d.X, 0, d.Z),
        };
    }

    /// <summary>The move along a line through the object between its points nearest to the two pointer rays.</summary>
    private Vector3 LineDelta(Point from, Point to, Vector3 pivot, Vector3 axis)
    {
        if (LineParameter(from, pivot, axis) is { } a && LineParameter(to, pivot, axis) is { } b)
        {
            float s = b - a;
            float limit = 40f * MathF.Max(1f, View.WorldPerPixel(pivot) * (float)Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)));
            if (MathF.Abs(s) <= limit)
                return axis * s;
        }
        // the line seen end-on: the pointer's screen move taken along it
        return axis * Vector3.Dot(ScreenDelta(from, to, pivot), axis);
    }

    /// <summary>Where on the line point + s·axis the pointer's ray passes nearest (s); null — the ray runs along the line.</summary>
    private float? LineParameter(Point p, Vector3 point, Vector3 axis)
    {
        var (o, d) = View.RayAt(p);
        float b = Vector3.Dot(axis, d), c = Vector3.Dot(d, d);
        float denominator = c - b * b;
        if (denominator < 1e-3f * c)
            return null;
        var w = point - o;
        return (b * Vector3.Dot(d, w) - c * Vector3.Dot(axis, w)) / denominator;
    }

    /// <summary>The move between the points where the two pointer rays meet a plane; null when the plane is seen edge-on.</summary>
    private Vector3? Hit(Point from, Point to, Vector3 point, Vector3 normal)
    {
        var a = View.PlaneAt(from, point, normal);
        var b = View.PlaneAt(to, point, normal);
        if (a == null || b == null)
            return null;
        var d = b.Value - a.Value;
        // a ray almost along the plane throws the point far away: limit one step to what the screen move means
        float limit = 40f * MathF.Max(1f, View.WorldPerPixel(point) * (float)Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)));
        return d.Length() > limit ? null : d;
    }

    /// <summary>The pointer's move on the screen as a move in the world at the object's depth (camera right and up).</summary>
    private Vector3 ScreenDelta(Point from, Point to, Vector3 at)
    {
        var cam = View.ViewCamera;
        float k = View.WorldPerPixel(at);
        return (cam.Right * (float)(to.X - from.X) - cam.Up * (float)(to.Y - from.Y)) * k;
    }
}

/// <summary>
/// Turns an object about an axis through it (the vertical unless <see cref="TurnAxis"/> says otherwise — a ring of the
/// gizmo) with the pointer going round it on the screen; Ctrl — by 15°.
/// </summary>
public sealed class RotateTool : ViewTool
{
    private readonly Matrix4x4 _start;
    private readonly Action<Matrix4x4> _preview;
    private readonly Action<Matrix4x4?> _done;
    private Point? _from;
    private Point _last;
    private KeyModifiers _mods;
    private float _sign = 1, _total, _previousAngle;
    private bool _signKnown, _started, _ended;

    public RotateTool(Matrix4x4 start, Point? from, Action<Matrix4x4> preview, Action<Matrix4x4?> done)
    {
        _start = start;
        _from = from;
        _preview = preview;
        _done = done;
        Current = start;
    }

    public const float StepDegrees = 15f;
    public Matrix4x4 Current { get; private set; }
    /// <summary>The level axis the object turns about (unit X, Y or Z).</summary>
    public Vector3 TurnAxis { get; init; } = Vector3.UnitY;
    /// <summary>The turn so far, degrees, as <see cref="Matrix4x4.CreateRotationY(float)"/> turns.</summary>
    public float Degrees { get; private set; }

    public override string Text =>
        $"{(TurnAxis == Vector3.UnitX ? "Наклонить вокруг X" : TurnAxis == Vector3.UnitZ ? "Наклонить вокруг Z" : "Повернуть")}: {Degrees:0}°. " +
        $"Ведите указатель вокруг объекта, Ctrl — шаг {StepDegrees:0}° · левая кнопка или Enter — готово, правая или Esc — отмена";

    protected internal override void PointerMoved(Point p, KeyModifiers mods)
    {
        _last = p;
        _mods = mods;
        var pivot = _start.Translation;
        var centre = View.ToScreen(pivot) ?? new Point(View.Bounds.Width / 2, View.Bounds.Height / 2);
        if (!_signKnown)
        {
            _sign = TurnSign(pivot, centre);
            _signKnown = true;
        }
        float angle = (float)Math.Atan2(p.Y - centre.Y, p.X - centre.X);
        if (!_started)
        {
            _started = true;
            _from ??= p;
            _previousAngle = (float)Math.Atan2(_from.Value.Y - centre.Y, _from.Value.X - centre.X);
        }
        // the angle goes round as far as the pointer does (more than a full turn too)
        float step = angle - _previousAngle;
        if (step > MathF.PI) step -= 2 * MathF.PI;
        if (step < -MathF.PI) step += 2 * MathF.PI;
        _total += step;
        _previousAngle = angle;
        // the pointer too close to the centre spins wildly: no turn from there
        if (Math.Abs(p.X - centre.X) + Math.Abs(p.Y - centre.Y) < 6)
            _total -= step;
        Apply(mods);
    }

    private void Apply(KeyModifiers mods)
    {
        float a = _sign * _total;
        float deg = a * 180f / MathF.PI;
        if (mods.HasFlag(KeyModifiers.Control))
            deg = MathF.Round(deg / StepDegrees) * StepDegrees;
        Degrees = deg;
        Current = TurnedAbout(_start, TurnAxis, deg * MathF.PI / 180f);
        _preview(Current);
        RaiseUpdated();
    }

    /// <summary>A matrix turned about the vertical through its own point (row vectors: object → world).</summary>
    public static Matrix4x4 TurnedBy(Matrix4x4 m, float radians) => TurnedAbout(m, Vector3.UnitY, radians);

    /// <summary>A matrix turned about a level axis through its own point.</summary>
    public static Matrix4x4 TurnedAbout(Matrix4x4 m, Vector3 axis, float radians)
    {
        var pivot = m.Translation;
        var turned = m * Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromAxisAngle(axis, radians) * Matrix4x4.CreateTranslation(pivot);
        // exactly the point it had (the sum above leaves a rounding error of the float)
        turned.Translation = pivot;
        return turned;
    }

    /// <summary>The turn about the vertical (degrees) of a matrix: the angle of its X axis seen from above.</summary>
    public static float YawDegrees(Matrix4x4 m) => MathF.Atan2(-m.M13, m.M11) * 180f / MathF.PI;

    protected internal override bool KeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftCtrl or Key.RightCtrl))
            return false;
        if (_started)
            Apply(e.KeyModifiers);
        return true;
    }

    internal void ModifiersChanged(KeyModifiers mods)
    {
        if (_started && mods != _mods)
        {
            _mods = mods;
            Apply(mods);
        }
    }

    protected internal override void End(bool keep)
    {
        if (_ended)
            return;
        _ended = true;
        _done(keep ? Current : null);
    }

    /// <summary>
    /// Which way the object turns when the pointer goes round it on the screen: the screen turn of a point beside it
    /// under a small positive turn in the world (from below the view sees it mirrored).
    /// </summary>
    private float TurnSign(Vector3 pivot, Point centre)
    {
        float r = MathF.Max(20f, View.WorldPerPixel(pivot) * 40f);
        var across = TurnAxis == Vector3.UnitY ? new[] { Vector3.UnitX, Vector3.UnitZ }
            : TurnAxis == Vector3.UnitX ? new[] { Vector3.UnitY, Vector3.UnitZ }
            : new[] { Vector3.UnitX, Vector3.UnitY };
        foreach (var axis in across)
        {
            var q = pivot + axis * r;
            var q2 = pivot + Vector3.Transform(axis * r, Matrix4x4.CreateFromAxisAngle(TurnAxis, 0.2f));
            if (View.ToScreen(q) is not { } a || View.ToScreen(q2) is not { } b)
                continue;
            if (Math.Abs(a.X - centre.X) + Math.Abs(a.Y - centre.Y) < 3 || Math.Abs(b.X - centre.X) + Math.Abs(b.Y - centre.Y) < 3)
                continue;
            double d = Math.Atan2(b.Y - centre.Y, b.X - centre.X) - Math.Atan2(a.Y - centre.Y, a.X - centre.X);
            if (d > Math.PI) d -= 2 * Math.PI;
            if (d < -Math.PI) d += 2 * Math.PI;
            if (Math.Abs(d) > 1e-3)
                return d > 0 ? 1 : -1;
        }
        return 1;
    }
}

/// <summary>
/// Makes an object bigger or smaller about its own point (Blender's S): the pointer going away from the object on the
/// screen makes it bigger, towards it — smaller, in the ratio of the distances; Ctrl — in steps of
/// <see cref="StepPercent"/> %. The size is kept within the limits of <see cref="LevelDocument.Scaled"/>.
/// </summary>
public sealed class ScaleTool : ViewTool
{
    private readonly Matrix4x4 _start;
    private readonly float _startScale;
    private readonly Vector3 _startAxes;
    private readonly Action<Matrix4x4> _preview;
    private readonly Action<Matrix4x4?> _done;
    private Point? _from;
    private char _axis;
    private double _startDistance;
    private KeyModifiers _mods;
    private bool _started, _ended;
    private Point _last;

    public ScaleTool(Matrix4x4 start, Point? from, Action<Matrix4x4> preview, Action<Matrix4x4?> done)
    {
        _start = start;
        _startScale = LevelDocument.ScaleOf(start);
        _startAxes = LevelDocument.AxisScales(start);
        _from = from;
        _preview = preview;
        _done = done;
        Current = start;
        Scale = _startScale;
    }

    public const float StepPercent = 10f;
    /// <summary>The pointer nearer to the object than this (pixels) when the tool starts: the distance is taken as this.</summary>
    public const double LeastDistance = 30;
    public Matrix4x4 Current { get; private set; }
    /// <summary>The size now against the model's own (1 — as made); along <see cref="Axis"/> when one is chosen.</summary>
    public float Scale { get; private set; }
    /// <summary>X, Y, Z (the keys) — along that axis of the object only; one object only (a group grows evenly).</summary>
    public bool AxisAllowed { get; init; } = true;
    /// <summary>'\0' — evenly; 'X', 'Y' or 'Z' — along the object's own axis.</summary>
    public char Axis => _axis;

    public override string Text => _axis == '\0'
        ? $"Масштаб: {Scale * 100:0} % (было {_startScale * 100:0} %). Ведите указатель от объекта — больше, к объекту — меньше; " +
          $"Ctrl — шаг {StepPercent:0} %{(AxisAllowed ? "; X / Y / Z — только вдоль своей оси объекта" : "")} · левая кнопка или Enter — готово, правая или Esc — отмена"
        : $"Масштаб вдоль оси {_axis} объекта: {Scale * 100:0} % (было {AxisStart * 100:0} %); другие оси не меняются. " +
          $"Ctrl — шаг {StepPercent:0} %; {_axis} ещё раз — равномерно · левая кнопка или Enter — готово, правая или Esc — отмена";

    private int AxisIndex => _axis switch { 'X' => 0, 'Y' => 1, 'Z' => 2, _ => -1 };
    private float AxisStart => AxisIndex switch { 0 => _startAxes.X, 1 => _startAxes.Y, 2 => _startAxes.Z, _ => _startScale };

    protected internal override void PointerMoved(Point p, KeyModifiers mods)
    {
        _last = p;
        _mods = mods;
        var centre = View.ToScreen(_start.Translation) ?? new Point(View.Bounds.Width / 2, View.Bounds.Height / 2);
        if (!_started)
        {
            _started = true;
            _from ??= p;
            _startDistance = Math.Max(LeastDistance, Distance(_from.Value, centre));
        }
        Apply(Distance(p, centre), mods);
    }

    private void Apply(double distance, KeyModifiers mods)
    {
        float s = AxisStart * (float)(distance / _startDistance);
        if (mods.HasFlag(KeyModifiers.Control))
            s = MathF.Max(StepPercent, MathF.Round(s * 100f / StepPercent) * StepPercent) / 100f;
        s = Math.Clamp(s, LevelDocument.MinScale, LevelDocument.MaxScale);
        Scale = s;
        Current = AxisIndex >= 0 ? LevelDocument.ScaledAlong(_start, AxisIndex, s) : LevelDocument.Scaled(_start, s);
        _preview(Current);
        RaiseUpdated();
    }

    internal void ModifiersChanged(KeyModifiers mods)
    {
        if (!_started || mods == _mods)
            return;
        _mods = mods;
        var centre = View.ToScreen(_start.Translation) ?? new Point(View.Bounds.Width / 2, View.Bounds.Height / 2);
        Apply(Distance(_last, centre), mods);
    }

    protected internal override bool KeyDown(KeyEventArgs e)
    {
        char axis = e.Key switch { Key.X => 'X', Key.Y => 'Y', Key.Z => 'Z', _ => '\0' };
        if (axis != '\0')
        {
            if (!AxisAllowed)
                return true;
            SetAxis(_axis == axis ? '\0' : axis);
            return true;
        }
        if (e.Key is not (Key.LeftCtrl or Key.RightCtrl))
            return false;
        ModifiersChanged(e.KeyModifiers);
        return true;
    }

    /// <summary>Along one axis of the object ('X', 'Y', 'Z') or evenly ('\0'); the size so far starts again from where it was.</summary>
    public void SetAxis(char axis)
    {
        if (!AxisAllowed && axis != '\0')
            return;
        _axis = axis;
        if (_started)
        {
            var centre = View.ToScreen(_start.Translation) ?? new Point(View.Bounds.Width / 2, View.Bounds.Height / 2);
            Apply(Distance(_last, centre), _mods);
        }
        else
        {
            Scale = AxisStart;
            RaiseUpdated();
        }
    }

    protected internal override void End(bool keep)
    {
        if (_ended)
            return;
        _ended = true;
        _done(keep ? Current : null);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>
/// A frame drawn with the left button from an empty place (Blender's box select): when the button is let go, what is
/// inside gets chosen; Shift — added to what is chosen already. The window draws the frame (<c>show</c>) and chooses.
/// </summary>
public sealed class BoxSelectTool : ViewTool
{
    private readonly Point _from;
    private readonly Action<Rect?> _show;
    private readonly Action<Rect?, KeyModifiers> _done;
    private KeyModifiers _mods;
    private bool _ended;

    /// <param name="from">Where the button went down.</param>
    /// <param name="show">Shows the frame (null — hides it).</param>
    /// <param name="done">The frame and the keys held when it was let go; null — cancelled.</param>
    public BoxSelectTool(Point from, Action<Rect?> show, Action<Rect?, KeyModifiers> done)
    {
        _from = from;
        _show = show;
        _done = done;
        Box = new Rect(from, from);
    }

    /// <summary>The frame on the view (pixels).</summary>
    public Rect Box { get; private set; }
    public bool Adding => _mods.HasFlag(KeyModifiers.Shift);

    public override string Text =>
        "Рамка: отпустите кнопку — выбрать всё, что внутри" + (Adding ? " (добавить к выбранным)" : " · Shift — добавить к выбранным") +
        " · правая кнопка или Esc — отмена";

    protected internal override void PointerMoved(Point p, KeyModifiers mods)
    {
        _mods = mods;
        Box = new Rect(new Point(Math.Min(_from.X, p.X), Math.Min(_from.Y, p.Y)), new Point(Math.Max(_from.X, p.X), Math.Max(_from.Y, p.Y)));
        _show(Box);
        RaiseUpdated();
    }

    protected internal override bool KeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.LeftShift or Key.RightShift))
            return false;
        _mods = e.KeyModifiers | KeyModifiers.Shift;
        RaiseUpdated();
        return true;
    }

    protected internal override void End(bool keep)
    {
        if (_ended)
            return;
        _ended = true;
        _show(null);
        _done(keep ? Box : null, _mods);
    }
}
