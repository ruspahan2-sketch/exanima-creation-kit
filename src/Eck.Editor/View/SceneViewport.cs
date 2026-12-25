using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Editor.Render;
using Silk.NET.OpenGL;

namespace Eck.Editor.View;

/// <summary>A side to look at the scene from (Blender's numpad views, in the game's axes: Y is up).</summary>
public enum ViewSide
{
    /// <summary>From +Z, looking along −Z.</summary>
    Front,
    Back,
    /// <summary>From +X, looking along −X.</summary>
    Right,
    Left,
    Top,
    Bottom,
}

/// <summary>
/// The 3D view. Two cameras: the character camera (the game's view from above, the default) and a free view that is
/// driven the way Blender's viewport is:
/// middle button — turn about the view centre, Shift + middle — move, Ctrl + middle — closer/further, the wheel —
/// closer/further (Ctrl/Shift + wheel — move sideways/up); numpad: 0 and 1 — character camera, 3/7 (with Ctrl: the
/// other side) — side and top views, 2 4 6 8 — turn by 15°, 9 — the opposite side, 5 — perspective/parallel,
/// "." — the selected object, + − — closer/further; Home — the whole scene; Shift + ` — walk (W A S D, the mouse looks).
/// The right button + W A S D flies as before.
/// </summary>
public sealed class SceneViewport : OpenGlControlBase, ICustomHitTest
{
    /// <summary>Flight and walk: radians per pixel.</summary>
    private const float LookSpeed = 0.0032f;
    /// <summary>Turning with the middle button: 0.4° per pixel, Blender's default.</summary>
    private const float OrbitSpeed = 0.4f * MathF.PI / 180f;
    /// <summary>Numpad 2 4 6 8 turn by this much (Blender: 15°).</summary>
    public const float StepAngle = 15f * MathF.PI / 180f;
    /// <summary>Ctrl + numpad / Ctrl, Shift + wheel move the view by this many pixels (Blender: 32).</summary>
    private const float PanStepPixels = 32f;
    /// <summary>One wheel click or numpad + − changes the distance to the view centre by this factor (Blender: 1.2).</summary>
    private const float ZoomStep = 1.2f;
    public const float MinDistance = 15f, MaxDistance = 60000f;
    private const float TransitionSeconds = 0.35f;

    private enum Drag { None, Fly, Orbit, Pan, Zoom, Dolly }

    private readonly HashSet<Key> _keys = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private GL? _gl;
    private GlDevice? _device;
    private Renderer? _renderer;
    private double _lastTime;
    private Drag _drag;
    private MouseButton _dragButton;
    private bool _leftDown, _centrePick, _walking, _walkWasFree, _autoParallel;
    private Camera? _walkStart;
    private ViewSide? _side;
    private Point _pressPoint, _lastPoint;
    private PixelPoint _pressScreen;
    private Vector3 _orbitPivot;
    private float _panDepth;
    private Camera? _transitionFrom;
    private double _transitionStart;
    private Action<(int Width, int Height, byte[] Rgba)?>? _capture;
    private IPointer? _captured;
    private double _fpsTime;
    private int _fpsFrames;
    private readonly Queue<Action<GlDevice>> _glWork = new();
    private int _forgotAt = -1;

    public SceneViewport()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>
    /// False in self-tests: the view then never hides or moves the system cursor (a flight keeps the hidden pointer in
    /// place with it otherwise).
    /// </summary>
    public static bool SystemCursor { get; set; } = true;

    public RenderWorld World { get; set; } = new();
    /// <summary>The camera the view is heading for (see <see cref="ViewCamera"/> for the one on screen).</summary>
    public Camera Camera { get; private set; } = new();
    /// <summary>The camera of the frame on screen (in the middle of a glide — between two views).</summary>
    public Camera ViewCamera => CurrentCamera();
    public CharacterCamera CharacterView { get; } = new();
    /// <summary>Where the character stands and its yaw; null — no character in the scene.</summary>
    public Func<(Vector3 Feet, float Yaw)?>? Character { get; set; }
    /// <summary>Box of the selected object (numpad "."); null — nothing selected.</summary>
    public Func<(Vector3 Min, Vector3 Max)?>? SelectionBounds { get; set; }
    /// <summary>Box of everything shown (Home).</summary>
    public Func<(Vector3 Min, Vector3 Max)?>? SceneBounds { get; set; }
    public bool FreeCamera { get; private set; }
    /// <summary>The walk (Shift + `) is on: the mouse looks, W A S D move.</summary>
    public bool Walking => _walking;
    /// <summary>The named side the free view looks from; null — any other angle.</summary>
    public ViewSide? Side => FreeCamera ? _side : null;
    public float FlySpeed { get; set; } = 450f;
    /// <summary>Turn about the point under the pointer instead of the view centre (Blender: Auto Depth).</summary>
    public bool OrbitAroundCursor { get; set; }
    /// <summary>The wheel zooms towards the pointer instead of the view centre (Blender: Zoom to Mouse Position).</summary>
    public bool ZoomToCursor { get; set; }
    /// <summary>Alt + left button works as the middle button (Blender: Emulate 3 Button Mouse).</summary>
    public bool EmulateMiddleButton { get; set; }
    /// <summary>
    /// The left button turns the view (with Shift — moves it, with Ctrl — zooms), as model viewers do; nothing is
    /// picked then. For the resource preview.
    /// </summary>
    public bool LeftButtonTurns { get; set; }
    /// <summary>
    /// The GPU keeps only the models of the current world: for a view that shows one model after another (the
    /// resource preview).
    /// </summary>
    public bool ForgetUnusedModels { get; set; }
    public GlDevice? Device => _device;
    public Renderer? Renderer => _renderer;
    public double Fps { get; private set; }

    /// <summary>What the view shows, for its caption: "Камера персонажа", "Сверху · ортография"…</summary>
    public string ViewTitle
    {
        get
        {
            if (_walking)
                return "Прогулка: мышь — взгляд, W A S D — идти, левая кнопка — остаться, правая — вернуться";
            if (!FreeCamera)
                return "Камера персонажа (как в игре)";
            string side = _side switch
            {
                ViewSide.Front => "Спереди",
                ViewSide.Back => "Сзади",
                ViewSide.Right => "Справа",
                ViewSide.Left => "Слева",
                ViewSide.Top => "Сверху",
                ViewSide.Bottom => "Снизу",
                _ => "Свободный вид",
            };
            return side + (Camera.Orthographic ? " · ортография" : " · перспектива");
        }
    }

    /// <summary>The GL context is ready (raised on the UI thread): models can be loaded now, the device says what it can take.</summary>
    public event Action<GlDevice>? Ready;
    /// <summary>Left click without dragging: the item under the pointer (null — empty space) and the point hit.</summary>
    public event Action<RenderItem?, Vector3?, KeyModifiers>? Picked;
    /// <summary>The kind of view changed (character or free camera, side, projection, walk): <see cref="ViewTitle"/> is new.</summary>
    public event Action? CameraModeChanged;
    /// <summary>After every frame (UI overlays follow the camera).</summary>
    public event Action? Rendered;
    /// <summary>The 3D view cannot draw (OpenGL did not start or a frame failed); raised on the UI thread with the reason.</summary>
    public event Action<string>? Failed;
    /// <summary>Why the view does not draw; null while it works.</summary>
    public string? Failure { get; private set; }
    /// <summary>
    /// The view's OpenGL objects are about to go (the window closes, the view leaves it). Raised with the context
    /// current: whoever made GL objects through <see cref="RunOnGl"/> frees them now. The argument is false when the
    /// context is already lost — then the objects are just forgotten.
    /// </summary>
    public event Action<bool>? GlReleasing;

    public void Redraw() => RequestNextFrameRendering();

    // ---------------------------------------------------------------- edit tools

    private ViewTool? _tool;

    /// <summary>The edit that follows the pointer now (moving, turning an object); null — none.</summary>
    public ViewTool? Tool => _tool;
    /// <summary>Where the pointer was last seen over the view; null — not yet.</summary>
    public Point? PointerAt { get; private set; }
    /// <summary>
    /// A left-button drag began at this point (the pointer went 4 px): the tool to run it — moving the object under
    /// the pointer — or null to leave it a plain click.
    /// </summary>
    public Func<Point, ViewTool?>? LeftDrag { get; set; }
    /// <summary>
    /// A left press on a handle of the transform gizmo: the tool to run from there (it starts at once and ends when the
    /// button is let go); null — not on a handle, the press is a click or a drag as usual.
    /// </summary>
    public Func<Point, ViewTool?>? HandlePress { get; set; }
    /// <summary>
    /// A left click (not a drag) at this point: true — taken by something drawn over the scene (a light's mark), the
    /// models under it are not picked.
    /// </summary>
    public Func<Point, KeyModifiers, bool>? PickOverlay { get; set; }
    /// <summary>A tool started or ended.</summary>
    public event Action? ToolChanged;

    private ViewBrush? _brush;

    /// <summary>
    /// The left button paints with this brush while it is set (the walls and floor brush) instead of picking and
    /// dragging objects; null — the usual left button. A stroke in progress is cancelled when the brush changes.
    /// </summary>
    public ViewBrush? Brush
    {
        get => _brush;
        set
        {
            if (ReferenceEquals(_brush, value))
                return;
            if (_brush != null)
            {
                EndStroke(false);
                _brush.Leave();
            }
            _brush = value;
            if (value != null)
            {
                EndTool(false);
                value.View = this;
            }
            Redraw();
        }
    }

    /// <summary>Ends the brush's stroke (if one runs): <paramref name="keep"/> — as letting the button go, else cancelled.</summary>
    public void EndStroke(bool keep)
    {
        if (_brush is not { Stroking: true } brush)
            return;
        brush.Stroking = false;
        var pointer = _captured;
        _captured = null;
        if (pointer?.Captured == this)
            pointer.Capture(null);
        brush.Release(keep);
        Redraw();
    }

    /// <summary>Starts an edit that follows the pointer (any other one ends as cancelled first).</summary>
    public void StartTool(ViewTool tool)
    {
        EndTool(false);
        if (_walking)
            StopWalk();
        if (_drag != Drag.None)
            StopDrag();
        tool.View = this;
        _tool = tool;
        ToolChanged?.Invoke();
        Redraw();
    }

    /// <summary>Ends the running tool: <paramref name="keep"/> — confirmed, else cancelled.</summary>
    public void EndTool(bool keep)
    {
        var tool = _tool;
        if (tool == null)
            return;
        _tool = null;
        tool.End(keep);
        ToolChanged?.Invoke();
        Redraw();
    }

    /// <summary>A key for the running tool (the window sends its keys here too): Esc cancels, Enter or Space confirm.</summary>
    public bool ToolKey(KeyEventArgs e)
    {
        if (_tool is not { } tool)
            return false;
        if (e.Key == Key.Escape)
        {
            EndTool(false);
            return true;
        }
        if (e.Key is Key.Enter or Key.Space)
        {
            EndTool(true);
            return true;
        }
        if (!tool.KeyDown(e))
            return false;
        Redraw();
        return true;
    }

    /// <summary>The ray under a point of the view.</summary>
    public (Vector3 Origin, Vector3 Direction) RayAt(Point p) =>
        CurrentCamera().Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height);

    /// <summary>Where the ray under a point of the view meets a plane (through <paramref name="point"/>); null — it does not, in front.</summary>
    public Vector3? PlaneAt(Point p, Vector3 point, Vector3 normal)
    {
        var (o, d) = RayAt(p);
        float dn = Vector3.Dot(d, normal);
        if (MathF.Abs(dn) < 1e-4f)
            return null;
        float t = Vector3.Dot(point - o, normal) / dn;
        return t <= 0 ? null : o + d * t;
    }

    /// <summary>A point of the world on the view (device-independent pixels); null — behind the camera.</summary>
    public Point? ToScreen(Vector3 world) =>
        CurrentCamera().Project(world, (float)Bounds.Width, (float)Bounds.Height) is { } v ? new Point(v.X, v.Y) : null;

    /// <summary>How many centimetres one pixel of the view is at a point of the world.</summary>
    public float WorldPerPixel(Vector3 at)
    {
        var cam = CurrentCamera();
        float h = (float)Math.Max(1, Bounds.Height);
        if (cam.Orthographic)
            return cam.HeightAtPivot / h;
        float depth = MathF.Max(cam.Near, Vector3.Dot(at - cam.Position, cam.Forward));
        return 2f * depth * MathF.Tan(cam.FovDegrees * MathF.PI / 360f) / h;
    }

    /// <summary>
    /// Runs work in this view's OpenGL context before its next frame (thumbnails are drawn there). Work that does not
    /// fit in a frame's share waits for the next one. Nothing runs while the view cannot draw (see <see cref="Failure"/>).
    /// </summary>
    public void RunOnGl(Action<GlDevice> work)
    {
        lock (_glWork)
            _glWork.Enqueue(work);
        Dispatcher.UIThread.Post(Redraw);
    }

    private bool GlWorkPending
    {
        get
        {
            lock (_glWork)
                return _glWork.Count > 0;
        }
    }

    private void RunGlWork()
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < 25)
        {
            Action<GlDevice>? work;
            lock (_glWork)
            {
                if (!_glWork.TryDequeue(out work))
                    return;
            }
            try
            {
                work(_device!);
            }
            catch (Exception ex)
            {
                Log.Warn("render", "Фоновая работа OpenGL не выполнена: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// The whole view takes the mouse. The OpenGL picture is drawn by a composition visual of its own, which the
    /// window's hit test does not see: without this the clicks and the wheel went to the panel under the view.
    /// </summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    // ---------------------------------------------------------------- views

    /// <summary>Back to the character camera (numpad 0 or 1), with a short glide.</summary>
    public void ToCharacterCamera(bool animate = true)
    {
        if (Character?.Invoke() is not { } c)
            return;
        StopWalk();
        if (Bounds.Width > 0 && Bounds.Height > 0)
            CharacterView.Aspect = (float)(Bounds.Width / Bounds.Height);
        var target = CharacterView.For(c.Feet, c.Yaw);
        if (animate && Camera != null)
        {
            _transitionFrom = CurrentCamera().Clone();
            _transitionStart = _clock.Elapsed.TotalSeconds;
        }
        else
        {
            _transitionFrom = null;
        }
        Camera = target;
        _side = null;
        _autoParallel = false;
        FreeCamera = false;
        CameraModeChanged?.Invoke();
        Redraw();
    }

    /// <summary>Free camera at a given pose (e.g. looking at the whole scene).</summary>
    /// <summary>The free camera's vertical field of view, degrees (Вид → Угол обзора); null — the one it came with.</summary>
    public float? FreeFov { get; private set; }

    /// <summary>
    /// A new field of view for the free camera: it takes it at once, as Blender's view does with a new focal length
    /// (the view centre stays, so a wider angle shows more round it).
    /// </summary>
    public void SetFreeFov(float? degrees)
    {
        FreeFov = degrees is { } d ? Math.Clamp(d, MinFov, MaxFov) : null;
        if (FreeCamera && FreeFov is { } fov && Camera != null)
        {
            if (_transitionFrom != null)
            {
                Camera = CurrentCamera().Clone();
                _transitionFrom = null;
            }
            Camera.FovDegrees = fov;
        }
        Redraw();
    }

    public const float MinFov = 20f, MaxFov = 110f;

    /// <summary>
    /// The free camera takes <see cref="FreeFov"/>: from the character camera (the game's narrow angle) the distance
    /// to the view centre changes so the centre keeps its size on screen — the view does not jump.
    /// </summary>
    private void ApplyFreeFov(Camera camera)
    {
        if (FreeFov is not { } fov || MathF.Abs(camera.FovDegrees - fov) < 0.01f)
            return;
        var pivot = camera.Pivot;
        float k = MathF.Tan(camera.FovDegrees * MathF.PI / 360f) / MathF.Tan(fov * MathF.PI / 360f);
        camera.FovDegrees = fov;
        camera.Distance = Math.Clamp(camera.Distance * k, MinDistance, MaxDistance);
        camera.LookAtPivot(pivot);
    }

    public void SetFreeCamera(Camera camera, bool animate = true)
    {
        ApplyFreeFov(camera);
        if (animate)
        {
            _transitionFrom = CurrentCamera().Clone();
            _transitionStart = _clock.Elapsed.TotalSeconds;
        }
        else
        {
            _transitionFrom = null;
        }
        Camera = camera;
        FreeView(camera);
        FreeCamera = true;
        CameraModeChanged?.Invoke();
        Redraw();
    }

    /// <summary>
    /// A free camera made from the character camera loses the game's clip planes (near 100, far 12 500): they would
    /// cut what it flies up to and a whole level seen from afar.
    /// </summary>
    private static void FreeView(Camera camera)
    {
        if (camera.Far > CharacterCamera.GameFar && camera.Near < CharacterCamera.GameNear)
            return;
        var free = new Camera();
        camera.Near = Math.Min(camera.Near, free.Near);
        camera.Far = Math.Max(camera.Far, free.Far);
    }

    /// <summary>
    /// Frames a box with the free camera. The whole scene is shown from above when the view was level
    /// (<paramref name="keepAngle"/> false); a selected object keeps the angle, as in Blender.
    /// </summary>
    public void Frame(Vector3 min, Vector3 max, bool keepAngle = false, bool animate = true)
    {
        var centre = (min + max) * 0.5f;
        float radius = Math.Max(MinFrameRadius, (max - min).Length() * 0.5f);
        var cam = CurrentCamera().Clone();
        if (FreeFov is { } fov)
            cam.FovDegrees = fov;
        if (!keepAngle && !cam.Orthographic && Side == null && cam.Pitch > -0.3f)
            cam.Pitch = -0.6f;
        cam.Distance = Math.Clamp(radius / MathF.Tan(cam.FovDegrees * MathF.PI / 360f) * 1.05f, MinDistance, MaxDistance);
        cam.LookAtPivot(centre);
        if (!FreeCamera)
            _side = null;
        SetFreeCamera(cam, animate);
    }

    /// <summary>The least size <see cref="Frame"/> fits (game units): the scene views keep 30, the preview shows a ring closer.</summary>
    public float MinFrameRadius { get; set; } = 30f;

    /// <summary>The whole scene (Home).</summary>
    public void FrameScene()
    {
        if (SceneBounds?.Invoke() is { } box)
            Frame(box.Min, box.Max);
    }

    /// <summary>The selected object (numpad "."); with nothing selected — the whole scene.</summary>
    public void FrameSelection()
    {
        if (SelectionBounds?.Invoke() is { } box)
            Frame(box.Min, box.Max, keepAngle: true);
        else
            FrameScene();
    }

    /// <summary>
    /// Looks at the view centre from a side (numpad 1 3 7 in Blender). A perspective view becomes parallel for it and
    /// goes back to perspective when it is turned away by hand (Blender's "Auto Perspective").
    /// </summary>
    public void LookFrom(ViewSide side, bool animate = true)
    {
        StopWalk();
        var cam = CurrentCamera().Clone();
        var pivot = cam.Pivot;
        (cam.Yaw, cam.Pitch) = side switch
        {
            ViewSide.Front => (0f, 0f),
            ViewSide.Back => (MathF.PI, 0f),
            ViewSide.Right => (-MathF.PI / 2, 0f),
            ViewSide.Left => (MathF.PI / 2, 0f),
            ViewSide.Top => (0f, -Camera.MaxPitch),
            _ => (0f, Camera.MaxPitch),
        };
        if (!cam.Orthographic)
        {
            cam.Orthographic = true;
            _autoParallel = true;
        }
        cam.LookAtPivot(pivot);
        _side = side;
        SetFreeCamera(cam, animate);
    }

    /// <summary>The other side of the view centre (numpad 9): a named side gives its opposite, any other view turns half round.</summary>
    public void LookFromOpposite()
    {
        if (Side is { } side)
        {
            LookFrom(side switch
            {
                ViewSide.Front => ViewSide.Back,
                ViewSide.Back => ViewSide.Front,
                ViewSide.Right => ViewSide.Left,
                ViewSide.Left => ViewSide.Right,
                ViewSide.Top => ViewSide.Bottom,
                _ => ViewSide.Top,
            });
            return;
        }
        StopWalk();
        var cam = CurrentCamera().Clone();
        var pivot = cam.Pivot;
        cam.Yaw += MathF.PI;
        cam.LookAtPivot(pivot);
        SetFreeCamera(cam);
    }

    /// <summary>Perspective or parallel view (numpad 5).</summary>
    public void ToggleOrthographic()
    {
        StopWalk();
        BecomeFree();
        Camera.Orthographic = !Camera.Orthographic;
        _autoParallel = false;
        CameraModeChanged?.Invoke();
        Redraw();
    }

    /// <summary>
    /// Turns the view about its centre by steps of 15° (numpad 4 6 — <paramref name="right"/> −1 +1, 8 2 —
    /// <paramref name="up"/> +1 −1): the camera goes to that side of the centre.
    /// </summary>
    public void OrbitStep(int right, int up)
    {
        StopWalk();
        BecomeFree();
        LeaveSide();
        Orbit(-right * StepAngle, -up * StepAngle, Camera.Pivot);
        Redraw();
    }

    /// <summary>Moves the view sideways or up by a step (Ctrl + numpad 4 6 8 2, Ctrl / Shift + wheel).</summary>
    public void PanStep(float right, float up)
    {
        StopWalk();
        BecomeFree();
        Pan(-right * PanStepPixels, up * PanStepPixels, Camera.Distance);
        Redraw();
    }

    /// <summary>
    /// Closer (positive) or further by wheel clicks. The character camera changes its distance to the character as in
    /// the game; the free view moves about its centre, or towards the point <paramref name="at"/> of the view.
    /// </summary>
    public void ZoomSteps(float steps, Point? at = null)
    {
        if (!FreeCamera && Character?.Invoke() is { } c)
        {
            CharacterView.Step(steps);
            Camera = CharacterView.For(c.Feet, c.Yaw);
            _transitionFrom = null;
        }
        else
        {
            BecomeFree();
            Vector3? target = null;
            if (at is { } p)
                target = PickAt(p)?.Point ?? PointOnPivotPlane(p);
            Zoom(MathF.Pow(1f / ZoomStep, steps), target);
        }
        Redraw();
    }

    /// <summary>Puts the view centre on a point: the view turns and zooms about it from now on.</summary>
    public void CentreOn(Vector3 point)
    {
        var cam = CurrentCamera().Clone();
        cam.LookAtPivot(point);
        SetFreeCamera(cam);
    }

    /// <summary>
    /// Walk (Blender's Shift + `): the mouse looks around without a button, W A S D and the arrows move, Q / E go down
    /// and up, Shift is faster, the wheel sets the speed. Left button, Enter or Space keep the new view; right button
    /// or Esc go back to where the walk began.
    /// </summary>
    public void StartWalk()
    {
        if (_walking)
            return;
        StopDrag();
        _walkStart = CurrentCamera().Clone();
        _walkWasFree = FreeCamera;
        BecomeFree();
        LeaveSide();
        Camera.Orthographic = false;
        _autoParallel = false;
        _walking = true;
        Focus();
        _pressPoint = _lastPoint = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (SystemCursor)
        {
            _pressScreen = this.PointToScreen(_pressPoint);
            Cursor = new Cursor(StandardCursorType.None);
            if (OperatingSystem.IsWindows())
                SetCursorPos(_pressScreen.X, _pressScreen.Y);
        }
        _lastTime = _clock.Elapsed.TotalSeconds;
        CameraModeChanged?.Invoke();
        Redraw();
    }

    /// <summary>Ends the walk; <paramref name="keep"/> false returns to the view it began from.</summary>
    public void StopWalk(bool keep = true)
    {
        if (!_walking)
            return;
        _walking = false;
        _keys.Clear();
        Cursor = Cursor.Default;
        var start = _walkStart;
        _walkStart = null;
        if (!keep && start != null)
        {
            if (_walkWasFree)
                SetFreeCamera(start);
            else
                ToCharacterCamera();
            return;
        }
        CameraModeChanged?.Invoke();
        Redraw();
    }

    /// <summary>Asks for a picture of the next frame (RGBA, rows top-down); null when the view cannot draw. Several may ask for the same frame.</summary>
    public void CaptureNextFrame(Action<(int Width, int Height, byte[] Rgba)?> done)
    {
        _capture += done;
        Redraw();
    }

    private Camera CurrentCamera()
    {
        if (_transitionFrom == null)
            return Camera;
        float t = (float)((_clock.Elapsed.TotalSeconds - _transitionStart) / TransitionSeconds);
        if (t >= 1f)
        {
            _transitionFrom = null;
            return Camera;
        }
        t = t * t * (3f - 2f * t);
        return Eck.Editor.Render.Camera.Lerp(_transitionFrom, Camera, t);
    }

    // ---------------------------------------------------------------- camera moves

    /// <summary>The character camera becomes a free one in the same place (its view centre is the character).</summary>
    private void BecomeFree()
    {
        if (FreeCamera)
        {
            // a glide in progress ends where it is: the hand takes over
            if (_transitionFrom != null)
            {
                Camera = CurrentCamera().Clone();
                _transitionFrom = null;
            }
            return;
        }
        Camera = CurrentCamera().Clone();
        FreeView(Camera);
        ApplyFreeFov(Camera);
        _transitionFrom = null;
        _side = null;
        FreeCamera = true;
        CameraModeChanged?.Invoke();
    }

    /// <summary>The view is turned away from a named side: it loses the name and the parallel view that came with it.</summary>
    private void LeaveSide()
    {
        if (_side == null && !_autoParallel)
            return;
        _side = null;
        if (_autoParallel)
        {
            Camera.Orthographic = false;
            _autoParallel = false;
        }
        CameraModeChanged?.Invoke();
    }

    /// <summary>Turns the camera by the angles about a point: the point stays where it is on screen.</summary>
    private void Orbit(float yaw, float pitch, Vector3 pivot)
    {
        var cam = Camera;
        var offset = cam.Position - pivot;
        float r = Vector3.Dot(offset, cam.Right), u = Vector3.Dot(offset, cam.Up), f = Vector3.Dot(offset, cam.Forward);
        cam.Yaw += yaw;
        cam.Pitch = Math.Clamp(cam.Pitch + pitch, -Camera.MaxPitch, Camera.MaxPitch);
        cam.Position = pivot + cam.Right * r + cam.Up * u + cam.Forward * f;
    }

    /// <summary>Moves the camera so that the scene at <paramref name="depth"/> follows the pointer by the pixels given.</summary>
    private void Pan(float dx, float dy, float depth)
    {
        var cam = Camera;
        float height = cam.Orthographic ? cam.HeightAtPivot : 2f * Math.Max(cam.Near, depth) * MathF.Tan(cam.FovDegrees * MathF.PI / 360f);
        float unitsPerPixel = height / (float)Math.Max(1, Bounds.Height);
        cam.Position += (-cam.Right * dx + cam.Up * dy) * unitsPerPixel;
    }

    /// <summary>
    /// Changes the distance to the view centre by a factor (below 1 — closer). With a <paramref name="target"/> the
    /// camera goes towards that point and it stays under the pointer.
    /// </summary>
    private void Zoom(float factor, Vector3? target)
    {
        var cam = Camera;
        float dist = cam.Distance;
        float newDist = Math.Clamp(dist * factor, MinDistance, MaxDistance);
        if (cam.Orthographic)
        {
            // a parallel view only changes its size
            float f = newDist / dist;
            var pivot = cam.Pivot;
            if (target is { } t)
            {
                var onPlane = t - cam.Forward * Vector3.Dot(t - pivot, cam.Forward);
                pivot += (onPlane - pivot) * (1f - f);
            }
            cam.Distance = newDist;
            cam.LookAtPivot(pivot);
            return;
        }
        if (target is { } towards)
        {
            cam.Position += (towards - cam.Position) * (1f - factor);
            cam.Distance = newDist;
            return;
        }
        if (factor < 1f)
        {
            // closer never stalls at the view centre: the camera keeps a least step and pushes the centre ahead of it
            float step = Math.Max(dist, 120f) * (1f - factor);
            cam.Position += cam.Forward * step;
            cam.Distance = Math.Max(dist - step, MinDistance);
        }
        else
        {
            cam.Position -= cam.Forward * (newDist - dist);
            cam.Distance = newDist;
        }
    }

    /// <summary>The point of the plane through the view centre (facing the camera) under a point of the view.</summary>
    private Vector3 PointOnPivotPlane(Point p)
    {
        var cam = CurrentCamera();
        var (o, d) = cam.Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height);
        float along = Vector3.Dot(d, cam.Forward);
        if (MathF.Abs(along) < 1e-4f)
            return cam.Pivot;
        return o + d * (Vector3.Dot(cam.Pivot - o, cam.Forward) / along);
    }

    // drags from the navigation buttons over the view (pixels of pointer travel)

    /// <summary>Turns the view about its centre as the middle button does.</summary>
    public void OrbitPixels(double dx, double dy)
    {
        StopWalk();
        BecomeFree();
        LeaveSide();
        Orbit((float)dx * OrbitSpeed, -(float)dy * OrbitSpeed, Camera.Pivot);
        Redraw();
    }

    /// <summary>Moves the view as Shift + middle button does.</summary>
    public void PanPixels(double dx, double dy)
    {
        StopWalk();
        BecomeFree();
        Pan((float)dx, (float)dy, Camera.Distance);
        Redraw();
    }

    /// <summary>Closer (pointer up) or further as Ctrl + middle button does.</summary>
    public void ZoomPixels(double dy)
    {
        StopWalk();
        if (!FreeCamera && Character?.Invoke() is not null)
        {
            ZoomSteps(-(float)dy / 20f);
            return;
        }
        BecomeFree();
        Zoom(MathF.Exp((float)dy * 0.006f), null);
        Redraw();
    }

    // ---------------------------------------------------------------- OpenGL

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _gl = GL.GetApi(gl.GetProcAddress);
            _device = new GlDevice(_gl, GlVersion.Type == GlProfileType.OpenGLES);
            _renderer = new Renderer(_device);
            Log.Info("render", "3D-вид: " + _device.Describe());
            var device = _device;
            Dispatcher.UIThread.Post(() => Ready?.Invoke(device));
        }
        catch (Exception ex)
        {
            Log.Error("render", "3D-вид не запустился", ex);
            _renderer = null;
            Fail("3D-вид не запустился: " + ex.Message);
        }
    }

    private void Fail(string why)
    {
        Failure = why;
        Dispatcher.UIThread.Post(() => Failed?.Invoke(why));
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        try { GlReleasing?.Invoke(true); }
        catch (Exception ex) { Log.Warn("render", "Объекты OpenGL не освобождены: " + ex.Message); }
        _renderer?.Dispose();
        _renderer = null;
        _forgotAt = -1;
    }

    protected override void OnOpenGlLost()
    {
        try { GlReleasing?.Invoke(false); }
        catch (Exception ex) { Log.Warn("render", ex.Message); }
        _renderer = null;
        _forgotAt = -1;
        Log.Warn("render", "Контекст OpenGL потерян");
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_renderer == null)
        {
            _capture?.Invoke(null);
            _capture = null;
            return;
        }
        RunGlWork();
        if (ForgetUnusedModels && World.Version != _forgotAt)
        {
            _forgotAt = World.Version;
            _renderer.ForgetModels(World.Items.Select(i => i.Model));
        }
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastTime, 0, 0.1);
        _lastTime = now;
        bool moving = Move(dt);
        double scale = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int w = Math.Max(1, (int)(Bounds.Width * scale));
        int h = Math.Max(1, (int)(Bounds.Height * scale));
        // the game's field of view follows the view's shape
        if (!FreeCamera && Camera != null && _transitionFrom == null)
        {
            CharacterView.Aspect = w / (float)h;
            Camera.FovDegrees = CharacterView.FovDegrees;
        }
        var cam = CurrentCamera();
        // the character camera cuts the walls between it and the character, like the game
        World.CutPoint = !FreeCamera && Character?.Invoke() is { } who ? who.Feet : null;
        // and takes the roof from over the character; the free camera from over what it is turned round, when it is close to it
        World.FadeRoofs(World.CutPoint ?? (FreeCamera && !cam.Orthographic && cam.Distance < NearRoof ? cam.Pivot : null));
        // seen from far above a fog as thick as the game's would hide the whole level
        World.FogAtLeast = FreeCamera ? Renderer.Focus(cam).Distance * 0.025f : 0;
        World.OpenView = FreeCamera;
        try
        {
            _renderer.Render(World, cam, fb, w, h);
        }
        catch (Exception ex)
        {
            Log.Error("render", "Ошибка отрисовки", ex);
            // still inside the GL context here: free what the renderer holds
            try { _renderer.Dispose(); }
            catch (Exception dispose) { Log.Warn("render", "Отрисовщик не освободился: " + dispose.Message); }
            _renderer = null;
            Fail("Ошибка отрисовки: " + ex.Message);
            return;
        }
        if (_capture != null)
        {
            var done = _capture;
            _capture = null;
            var shot = _renderer.Capture();
            Dispatcher.UIThread.Post(() => done(shot));
        }
        _fpsFrames++;
        if (now - _fpsTime >= 1.0)
        {
            Fps = _fpsFrames / (now - _fpsTime);
            _fpsFrames = 0;
            _fpsTime = now;
        }
        Dispatcher.UIThread.Post(() => Rendered?.Invoke());
        if (moving || _transitionFrom != null || _renderer.PendingUploads > 0 || _drag == Drag.Fly || _walking || GlWorkPending)
            RequestNextFrameRendering();
        // flames and water move by themselves: keep drawing while there are any. Behind another program they may stand: the card is that one's
        else if (_renderer.Animated)
        {
            int rest = Rest?.Invoke() ?? 0;
            if (rest <= 0)
                RequestNextFrameRendering();
            else if (!_resting)
            {
                _resting = true;
                Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(() =>
                {
                    _resting = false;
                    Redraw();
                }, TimeSpan.FromMilliseconds(rest)));
            }
        }
    }

    private bool _resting;

    /// <summary>How long, ms, the view may wait before it draws flames and water again when nothing else has changed; 0 or null — not at all.</summary>
    public Func<int>? Rest { get; set; }

    /// <summary>Closer than this the free camera looks into a house, farther away at its roof, cm.</summary>
    private const float NearRoof = 1900;

    private bool Held(Key a, Key b) => _keys.Contains(a) || _keys.Contains(b);

    /// <summary>Flight (right button held) or walk for this frame; true while the camera moves.</summary>
    private bool Move(float dt)
    {
        if (_drag != Drag.Fly && !_walking)
            return false;
        var dir = Vector3.Zero;
        var cam = Camera;
        if (Held(Key.W, Key.Up)) dir += cam.Forward;
        if (Held(Key.S, Key.Down)) dir -= cam.Forward;
        if (Held(Key.D, Key.Right)) dir += cam.Right;
        if (Held(Key.A, Key.Left)) dir -= cam.Right;
        if (_keys.Contains(Key.E)) dir += Vector3.UnitY;
        if (_keys.Contains(Key.Q)) dir -= Vector3.UnitY;
        if (dir == Vector3.Zero)
            return false;
        float speed = FlySpeed * (Held(Key.LeftShift, Key.RightShift) ? 3.5f : 1f);
        cam.Position += Vector3.Normalize(dir) * speed * dt;
        return true;
    }

    // ---------------------------------------------------------------- input

    /// <summary>Ends any drag (flight, turn, move, zoom, click): the pointer is let go, the cursor and held keys are reset.</summary>
    private void StopDrag()
    {
        bool wasFlying = _drag == Drag.Fly;
        _drag = Drag.None;
        _leftDown = _centrePick = false;
        if (!_walking)
        {
            _keys.Clear();
            if (wasFlying)
                Cursor = Cursor.Default;
        }
        var pointer = _captured;
        _captured = null;
        if (pointer?.Captured == this)
            pointer.Capture(null);
    }

    private void Capture(IPointer pointer)
    {
        _captured = pointer;
        pointer.Capture(this);
    }

    /// <summary>
    /// Alt was part of a mouse action in the view: its release must not open the window's menu. The window's
    /// access-key handler skips the Alt release once any other key went down meanwhile — it gets a key that means nothing.
    /// </summary>
    private void SwallowAlt() =>
        RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.None, Source = this });

    private void StartDrag(Drag kind, Point at, IPointer pointer, MouseButton button)
    {
        BecomeFree();
        _drag = kind;
        _dragButton = button;
        _centrePick = false;
        var hit = OrbitAroundCursor ? PickAt(at) : null;
        _orbitPivot = hit?.Point ?? Camera.Pivot;
        _panDepth = hit != null ? Vector3.Dot(hit.Value.Point - Camera.Position, Camera.Forward) : Camera.Distance;
        if (kind == Drag.Orbit)
            LeaveSide();
        Capture(pointer);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        var props = point.Properties;
        if (_walking)
        {
            // Blender's walk: the left button keeps the new view, the right one goes back
            StopWalk(keep: !props.IsRightButtonPressed);
            e.Handled = true;
            return;
        }
        if (_tool != null && !props.IsMiddleButtonPressed)
        {
            // Blender's modal tools: the left button confirms, the right one cancels; the middle one still turns the view
            if (_tool is PointTool)
                _tool.PointerMoved(point.Position, e.KeyModifiers);
            EndTool(keep: props.IsLeftButtonPressed);
            e.Handled = true;
            return;
        }
        if (_drag != Drag.None || _centrePick)
            return;
        _pressPoint = _lastPoint = point.Position;
        var mods = e.KeyModifiers;
        bool alt = mods.HasFlag(KeyModifiers.Alt), shift = mods.HasFlag(KeyModifiers.Shift), ctrl = mods.HasFlag(KeyModifiers.Control);
        bool emulated = props.IsLeftButtonPressed && (LeftButtonTurns || EmulateMiddleButton && alt);
        if (props.IsRightButtonPressed)
        {
            BecomeFree();
            LeaveSide();
            Camera.Orthographic = false;
            _drag = Drag.Fly;
            _dragButton = MouseButton.Right;
            if (SystemCursor)
            {
                _pressScreen = this.PointToScreen(point.Position);
                Cursor = new Cursor(StandardCursorType.None);
            }
            Capture(e.Pointer);
            _lastTime = _clock.Elapsed.TotalSeconds;
            Redraw();
            e.Handled = true;
        }
        else if (props.IsMiddleButtonPressed || emulated)
        {
            if (alt)
                SwallowAlt();
            if (alt && !emulated && !shift && !ctrl)
            {
                // Alt + middle click puts the view centre under the pointer (a drag turns the view as usual)
                _centrePick = true;
                _dragButton = MouseButton.Middle;
                Capture(e.Pointer);
            }
            else
            {
                var kind = shift && ctrl ? Drag.Dolly : shift ? Drag.Pan : ctrl ? Drag.Zoom : Drag.Orbit;
                StartDrag(kind, point.Position, e.Pointer, emulated ? MouseButton.Left : MouseButton.Middle);
                Redraw();
            }
            e.Handled = true;
        }
        else if (props.IsLeftButtonPressed)
        {
            if (_brush != null && !alt)
            {
                _brush.Stroking = true;
                Capture(e.Pointer);
                _brush.Press(point.Position, mods);
                Redraw();
                e.Handled = true;
                return;
            }
            if (!alt && HandlePress?.Invoke(point.Position) is { } handleTool)
            {
                StartTool(handleTool);
                Redraw();
                e.Handled = true;
                return;
            }
            _leftDown = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var d = p - _lastPoint;
        _lastPoint = p;
        PointerAt = p;
        if (_tool != null && _drag == Drag.None && !_centrePick)
        {
            _tool.PointerMoved(p, e.KeyModifiers);
            Redraw();
            return;
        }
        if (_brush != null && _drag == Drag.None && !_centrePick && !_walking)
        {
            if (_brush.Stroking)
                _brush.Stroke(p, e.KeyModifiers);
            else
                _brush.Hover(p, e.KeyModifiers);
            Redraw();
            return;
        }
        if (_leftDown && _tool == null && LeftDrag != null && (Math.Abs(p.X - _pressPoint.X) >= 4 || Math.Abs(p.Y - _pressPoint.Y) >= 4))
        {
            // a drag with the left button: the object under the pointer goes with it (or nothing happens)
            _leftDown = false;
            if (LeftDrag(_pressPoint) is { } tool)
            {
                StartTool(tool);
                tool.PointerMoved(p, e.KeyModifiers);
                Redraw();
            }
            return;
        }
        if (_walking || _drag == Drag.Fly)
        {
            Camera.Yaw += (float)d.X * LookSpeed;
            Camera.Pitch = Math.Clamp(Camera.Pitch - (float)d.Y * LookSpeed, -1.55f, 1.55f);
            // keep the hidden pointer where it was, so it never stops at the screen edge
            if (SystemCursor && OperatingSystem.IsWindows() && (d.X != 0 || d.Y != 0))
            {
                SetCursorPos(_pressScreen.X, _pressScreen.Y);
                _lastPoint = _pressPoint;
            }
            Redraw();
            return;
        }
        if (_centrePick && (Math.Abs(p.X - _pressPoint.X) >= 4 || Math.Abs(p.Y - _pressPoint.Y) >= 4) && _captured != null)
            StartDrag(Drag.Orbit, _pressPoint, _captured, MouseButton.Middle);
        switch (_drag)
        {
            case Drag.Orbit:
                Orbit((float)d.X * OrbitSpeed, -(float)d.Y * OrbitSpeed, _orbitPivot);
                break;
            case Drag.Pan:
                Pan((float)d.X, (float)d.Y, _panDepth);
                break;
            case Drag.Zoom:
                // pointer up — closer, as in Blender
                Zoom(MathF.Exp((float)d.Y * 0.006f), null);
                break;
            case Drag.Dolly:
                Camera.Position -= Camera.Forward * (float)d.Y * Math.Max(1f, Camera.Distance * 0.004f);
                break;
            default:
                return;
        }
        Redraw();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var p = e.GetPosition(this);
        if (_brush is { Stroking: true } && e.InitialPressMouseButton == MouseButton.Left)
        {
            EndStroke(keep: true);
        }
        else if (_tool is { ConfirmOnRelease: true } && e.InitialPressMouseButton == MouseButton.Left)
        {
            EndTool(keep: true);
        }
        else if (_drag != Drag.None && e.InitialPressMouseButton == _dragButton)
        {
            StopDrag();
        }
        else if (_centrePick && e.InitialPressMouseButton == MouseButton.Middle)
        {
            StopDrag();
            CentreOn(PickAt(p)?.Point ?? PointOnPivotPlane(p));
        }
        else if (_leftDown && e.InitialPressMouseButton == MouseButton.Left)
        {
            _leftDown = false;
            if (Math.Abs(p.X - _pressPoint.X) < 4 && Math.Abs(p.Y - _pressPoint.Y) < 4)
            {
                if (PickOverlay?.Invoke(p, e.KeyModifiers) == true)
                    return;
                var hit = Meant != null ? Meant(p) : PickAt(p);
                Picked?.Invoke(hit?.Item, hit?.Point, e.KeyModifiers);
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // Shift turns the wheel sideways on some systems
        float steps = (float)(e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X);
        var mods = e.KeyModifiers;
        if (_tool?.Wheel(steps, mods) == true)
        {
            Redraw();
            e.Handled = true;
            return;
        }
        if (_drag == Drag.Fly || _walking)
            FlySpeed = Math.Clamp(FlySpeed * MathF.Pow(1.25f, steps), 50f, 5000f);
        else if (mods.HasFlag(KeyModifiers.Control))
            PanStep(steps, 0);
        else if (mods.HasFlag(KeyModifiers.Shift))
            PanStep(0, steps);
        else
            ZoomSteps(steps, ZoomToCursor ? e.GetPosition(this) : null);
        Redraw();
        e.Handled = true;
    }

    /// <summary>The key as a place on the keyboard: the numpad works with NumLock off and in any layout.</summary>
    private static PhysicalKey Place(KeyEventArgs e) => e.PhysicalKey != PhysicalKey.None
        ? e.PhysicalKey
        : e.Key switch
        {
            Key.NumPad0 => PhysicalKey.NumPad0,
            Key.NumPad1 => PhysicalKey.NumPad1,
            Key.NumPad2 => PhysicalKey.NumPad2,
            Key.NumPad3 => PhysicalKey.NumPad3,
            Key.NumPad4 => PhysicalKey.NumPad4,
            Key.NumPad5 => PhysicalKey.NumPad5,
            Key.NumPad6 => PhysicalKey.NumPad6,
            Key.NumPad7 => PhysicalKey.NumPad7,
            Key.NumPad8 => PhysicalKey.NumPad8,
            Key.NumPad9 => PhysicalKey.NumPad9,
            Key.Add => PhysicalKey.NumPadAdd,
            Key.Subtract => PhysicalKey.NumPadSubtract,
            Key.Decimal => PhysicalKey.NumPadDecimal,
            Key.Home => PhysicalKey.Home,
            Key.OemTilde => PhysicalKey.Backquote,
            _ => PhysicalKey.None,
        };

    /// <summary>
    /// The view's navigation keys (Blender's): the numpad, Home, Shift + `. True when the key was one of them. The
    /// window sends its keys here too, so they work wherever the keyboard focus is.
    /// </summary>
    public bool NavigationKey(KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return false;
        switch (Place(e))
        {
            case PhysicalKey.NumPad0:
            case PhysicalKey.NumPad1 when !ctrl:
                // a flight in progress ends: the mouse and W A S D must not steer the character camera
                StopDrag();
                ToCharacterCamera();
                return true;
            case PhysicalKey.NumPad1:
                LookFrom(ViewSide.Back);
                return true;
            case PhysicalKey.NumPad3:
                LookFrom(ctrl ? ViewSide.Left : ViewSide.Right);
                return true;
            case PhysicalKey.NumPad7:
                LookFrom(ctrl ? ViewSide.Bottom : ViewSide.Top);
                return true;
            case PhysicalKey.NumPad9:
                LookFromOpposite();
                return true;
            case PhysicalKey.NumPad5:
                ToggleOrthographic();
                return true;
            case PhysicalKey.NumPad4:
                if (ctrl) PanStep(-1, 0); else OrbitStep(-1, 0);
                return true;
            case PhysicalKey.NumPad6:
                if (ctrl) PanStep(1, 0); else OrbitStep(1, 0);
                return true;
            case PhysicalKey.NumPad8:
                if (ctrl) PanStep(0, 1); else OrbitStep(0, 1);
                return true;
            case PhysicalKey.NumPad2:
                if (ctrl) PanStep(0, -1); else OrbitStep(0, -1);
                return true;
            case PhysicalKey.NumPadAdd:
                ZoomSteps(1);
                return true;
            case PhysicalKey.NumPadSubtract:
                ZoomSteps(-1);
                return true;
            case PhysicalKey.NumPadDecimal:
                FrameSelection();
                return true;
            case PhysicalKey.Home when !ctrl && !shift:
                FrameScene();
                return true;
            case PhysicalKey.Backquote when shift && !ctrl:
                StartWalk();
                return true;
            default:
                return false;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        if (_walking)
        {
            if (e.Key == Key.Escape)
                StopWalk(keep: false);
            else if (e.Key is Key.Enter or Key.Space)
                StopWalk();
            else
                _keys.Add(e.Key);
            Redraw();
            e.Handled = true;
            return;
        }
        if (_drag == Drag.Fly)
        {
            if (Place(e) is PhysicalKey.NumPad0 or PhysicalKey.NumPad1)
            {
                NavigationKey(e);
            }
            else
            {
                _keys.Add(e.Key);
                Redraw();
            }
            e.Handled = true;
            return;
        }
        if (_tool != null && ToolKey(e))
        {
            e.Handled = true;
            return;
        }
        if (_brush is { Stroking: true } && e.Key == Key.Escape)
        {
            EndStroke(false);
            e.Handled = true;
            return;
        }
        if (e.Key != Key.None && NavigationKey(e))
            e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        _keys.Remove(e.Key);
        ToolModifiers(e.KeyModifiers);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        StopWalk();
        StopDrag();
        // the keyboard went elsewhere (a list, another window): a running edit is cancelled, nothing changes unseen
        EndTool(false);
        EndStroke(false);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_brush is { Stroking: false })
        {
            _brush.Leave();
            Redraw();
        }
    }

    /// <summary>The pointer was taken away (Alt+Tab, a dialog): without this the view would keep flying with the cursor hidden.</summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        // a drag of an object lost the pointer (Alt+Tab): it goes back; so does a stroke of the brush
        if (_tool is { ConfirmOnRelease: true })
            EndTool(false);
        if (_brush is { Stroking: true } && e.Pointer == _captured)
            EndStroke(false);
        if (e.Pointer == _captured)
        {
            _captured = null;
            StopDrag();
        }
    }

    /// <summary>Ctrl went down or up while a tool runs: its steps follow at once.</summary>
    public void ToolModifiers(KeyModifiers mods)
    {
        switch (_tool)
        {
            case MoveTool move:
                move.ModifiersChanged(mods);
                Redraw();
                break;
            case RotateTool turn:
                turn.ModifiersChanged(mods);
                Redraw();
                break;
            case ScaleTool scale:
                scale.ModifiersChanged(mods);
                Redraw();
                break;
        }
    }

    /// <summary>What a click means, when it is not simply what is under the pointer: a thin thing a few pixels aside.</summary>
    public Func<Point, (RenderItem Item, float Distance, Vector3 Point)?>? Meant { get; set; }

    public (RenderItem Item, float Distance, Vector3 Point)? PickAt(Point p)
    {
        var (o, d) = CurrentCamera().Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height);
        return World.Pick(o, d);
    }

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
}
