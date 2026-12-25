using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The self-test's input checks. Mouse buttons, moves, the wheel and plain keys go to the window as the Windows
/// messages a real mouse and keyboard produce (posted to the editor's own window: the user's pointer and keyboard
/// are not touched) — so the whole way from the window to the 3D view is checked, not only the view's handlers.
/// Actions with Shift, Ctrl or Alt held are raised as Avalonia events instead: a held key cannot be posted.
/// </summary>
public sealed partial class SelfTest
{
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmMouseMove = 0x0200, WmLeftDown = 0x0201, WmLeftUp = 0x0202,
        WmRightDown = 0x0204, WmRightUp = 0x0205, WmMiddleDown = 0x0207, WmMiddleUp = 0x0208, WmWheel = 0x020A;
    private const int MkLeft = 0x01, MkRight = 0x02, MkMiddle = 0x10;

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref Win32Point point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Win32Rect rect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Win32Point point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>Where the window and the real pointer are on the desktop (the report's note on foreign moves).</summary>
    private string WhereText()
    {
        var hwnd = _window.TryGetPlatformHandle()?.Handle ?? 0;
        if (!OperatingSystem.IsWindows() || hwnd == 0)
            return "";
        GetWindowRect(hwnd, out var r);
        GetCursorPos(out var c);
        return $"окно ({r.Left}, {r.Top})–({r.Right}, {r.Bottom}), курсор ({c.X}, {c.Y})";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Point
    {
        public int X, Y;
    }

    private nint _hwnd;
    private readonly Pointer _pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, true);

    // The self-test's window is off the screen, yet Windows still sends it mouse moves of its own (the real pointer
    // while the window holds the mouse after a posted press; a move made up when windows on the desktop change). They
    // moved what a check was dragging now and then (a gizmo arrow pulled down, a frame cut short). Only the moves the
    // test posted pass; the others are dropped and counted for the report.
    private readonly Dictionary<nint, int> _postedMoves = new();
    private readonly List<string> _droppedMoves = new();
    private int _droppedCount;
    private string _firstDrop = "", _startWhere = "";
    private Win32Properties.CustomWndProcHookCallback? _moveFilter;

    private void FilterForeignMoves()
    {
        if (!OperatingSystem.IsWindows() || _moveFilter != null)
            return;
        _moveFilter = OnWindowMessage;
        Win32Properties.AddWndProcHookCallback(_window, _moveFilter);
        _startWhere = WhereText();
    }

    private nint OnWindowMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmMouseMove)
            return 0;
        if (_postedMoves.TryGetValue(lParam, out int n))
        {
            if (n <= 1)
                _postedMoves.Remove(lParam);
            else
                _postedMoves[lParam] = n - 1;
            return 0;
        }
        _droppedCount++;
        if (_droppedCount == 1)
            _firstDrop = $"; первое — после {_checks.Count} проверок (последняя: «{(_checks.Count > 0 ? _checks[^1].Name : "")}»), {WhereText()}";
        if (_droppedMoves.Count < 12)
            _droppedMoves.Add($"({(short)(lParam & 0xFFFF)}, {(short)((lParam >> 16) & 0xFFFF)})");
        handled = true;
        return 0;
    }

    /// <summary>What the filter of foreign moves dropped (for the report).</summary>
    private string ForeignMovesText() =>
        _moveFilter == null ? "фильтр не стоит (не Windows)" :
        (_droppedCount == 0 ? "не было" : $"отброшено {_droppedCount}: {string.Join(" ", _droppedMoves)}{(_droppedCount > _droppedMoves.Count ? " …" : "")}") +
        $"; в начале: {_startWhere}{_firstDrop}; в конце: {WhereText()}";

    /// <summary>Client pixels of the window under a point of a control.</summary>
    private (int X, int Y) Pixels(Visual visual, Point p)
    {
        var at = visual.TranslatePoint(p, _window) ?? default;
        double scale = _window.RenderScaling;
        return ((int)Math.Round(at.X * scale), (int)Math.Round(at.Y * scale));
    }

    private static nint Pack(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    /// <summary>Posts a mouse message at a point of a control and lets the window work it off.</summary>
    private async Task Mouse(uint message, Visual visual, Point p, int held = 0)
    {
        var (x, y) = Pixels(visual, p);
        if (message == WmMouseMove)
            _postedMoves[Pack(x, y)] = _postedMoves.GetValueOrDefault(Pack(x, y)) + 1;
        PostMessageW(_hwnd, message, held, Pack(x, y));
        await Task.Delay(25);
    }

    private async Task Wheel(Visual visual, Point p, int clicks)
    {
        var (x, y) = Pixels(visual, p);
        var screen = new Win32Point { X = x, Y = y };
        ClientToScreen(_hwnd, ref screen);
        PostMessageW(_hwnd, WmWheel, (nint)((clicks * 120) << 16), Pack(screen.X, screen.Y));
        await Task.Delay(40);
    }

    /// <summary>A key by its virtual code and scan code (the place on the keyboard), down and up.</summary>
    private async Task KeyPress(int virtualKey, int scanCode, bool up = true)
    {
        PostMessageW(_hwnd, WmKeyDown, virtualKey, 1 | (scanCode << 16));
        await Task.Delay(40);
        if (!up)
            return;
        PostMessageW(_hwnd, WmKeyUp, virtualKey, (nint)(1 | (scanCode << 16) | (1 << 30) | (1L << 31)));
        await Task.Delay(25);
    }

    // Avalonia events for what cannot be posted (Shift, Ctrl, Alt held)

    private void Raise(SceneViewport view, Avalonia.Interactivity.RoutedEvent what, Point p, PointerUpdateKind kind, KeyModifiers mods,
        MouseButton button = MouseButton.None)
    {
        var held = kind switch
        {
            PointerUpdateKind.MiddleButtonPressed => RawInputModifiers.MiddleMouseButton,
            PointerUpdateKind.LeftButtonPressed => RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.RightButtonPressed => RawInputModifiers.RightMouseButton,
            _ => button switch
            {
                MouseButton.Middle when what == InputElement.PointerMovedEvent => RawInputModifiers.MiddleMouseButton,
                MouseButton.Left when what == InputElement.PointerMovedEvent => RawInputModifiers.LeftMouseButton,
                _ => RawInputModifiers.None,
            },
        };
        var props = new PointerPointProperties(held, kind);
        var root = view.TranslatePoint(p, _window) ?? default;
        if (what == InputElement.PointerPressedEvent)
            view.RaiseEvent(new PointerPressedEventArgs(view, _pointer, _window, root, 0, props, mods));
        else if (what == InputElement.PointerReleasedEvent)
            view.RaiseEvent(new PointerReleasedEventArgs(view, _pointer, _window, root, 0, props, mods, button));
        else
            view.RaiseEvent(new PointerEventArgs(what, view, _pointer, _window, root, 0, props, mods));
    }

    /// <summary>
    /// The pointer moves the view gets while it is alive, with the pointer that made each (the self-test's own raised
    /// events have <see cref="_pointer"/>; posted messages and the real mouse — the window's mouse). For the checks that
    /// failed now and then: it shows what came in besides the test's own moves.
    /// </summary>
    private sealed class MoveLog : IDisposable
    {
        private readonly SceneViewport _view;
        private readonly Pointer _own;

        public MoveLog(SceneViewport view, Pointer own)
        {
            _view = view;
            _own = own;
            view.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        /// <summary>Moves not raised by the self-test itself: "(x, y)" in the view's pixels.</summary>
        public List<string> Foreign { get; } = new();

        /// <summary>All moves: "(x, y)", the foreign ones marked with «*».</summary>
        public List<string> All { get; } = new();

        private void OnMove(object? sender, PointerEventArgs e)
        {
            var p = e.GetPosition(_view);
            bool own = ReferenceEquals(e.Pointer, _own);
            All.Add($"{(own ? "" : "*")}({p.X:0}, {p.Y:0})");
            if (!own)
                Foreign.Add($"({p.X:0}, {p.Y:0})");
        }

        public void Dispose() => _view.RemoveHandler(InputElement.PointerMovedEvent, OnMove);
    }

    /// <summary>A middle-button drag with keys held, as Avalonia events.</summary>
    private void MiddleDrag(SceneViewport view, Point from, Point to, KeyModifiers mods)
    {
        Raise(view, InputElement.PointerPressedEvent, from, PointerUpdateKind.MiddleButtonPressed, mods);
        for (int i = 1; i <= 6; i++)
            Raise(view, InputElement.PointerMovedEvent, from + (to - from) * (i / 6.0), PointerUpdateKind.Other, mods, MouseButton.Middle);
        Raise(view, InputElement.PointerReleasedEvent, to, PointerUpdateKind.MiddleButtonReleased, mods, MouseButton.Middle);
    }

    private static void Press(SceneViewport view, PhysicalKey place, Key key, KeyModifiers mods = KeyModifiers.None) =>
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = place, KeyModifiers = mods, Source = view });

    private static float Turn(float a, float b)
    {
        float d = b - a;
        while (d > MathF.PI) d -= 2 * MathF.PI;
        while (d < -MathF.PI) d += 2 * MathF.PI;
        return d;
    }

    private static string Deg(float radians) => $"{radians * 180 / MathF.PI:F1}°";

    /// <summary>The navigation of the 3D view: the mouse, the numpad, the walk, the navigation buttons.</summary>
    private async Task NavigationChecks(SceneViewport view)
    {
        var size = view.Bounds.Size;
        var centre = new Point(size.Width / 2, size.Height / 2);
        _hwnd = OperatingSystem.IsWindows() ? _window.TryGetPlatformHandle()?.Handle ?? 0 : 0;

        // the mouse reaches the 3D view (the window's hit test finds it, not the panel under it)
        var middle = view.TranslatePoint(centre, _window) ?? default;
        var under = _window.InputHitTest(middle);
        Check("мышь попадает в 3D-вид", under == view, $"под точкой ({middle.X:F0}, {middle.Y:F0}): {under?.GetType().Name ?? "ничего"}");
        if (_hwnd == 0)
        {
            Note("настоящий ввод", "у окна нет дескриптора Windows — проверки сообщениями мыши пропущены");
        }
        else
        {
            await RealMouseChecks(view, centre);
        }
        await ModifierChecks(view, centre);
        await NumpadChecks(view, centre);
        await WalkChecks(view, centre);
        await GizmoChecks(view);
        view.ToCharacterCamera(animate: false);
        await Frames(2);
    }

    private async Task RealMouseChecks(SceneViewport view, Point centre)
    {
        // the wheel in the character camera: closer, as in the game
        view.ToCharacterCamera(animate: false);
        float zoom = view.CharacterView.Zoom;
        await Mouse(WmMouseMove, view, centre);
        await Wheel(view, centre, 2);
        Check("колесо: камера персонажа ближе (сообщения Windows)", view.CharacterView.Zoom < zoom - 1 && !view.FreeCamera,
            $"зум игры {zoom:F0} → {view.CharacterView.Zoom:F0} (угол обзора {view.CharacterView.FovDegrees:F1}°)");
        view.CharacterView.Zoom = zoom;
        view.ToCharacterCamera(animate: false);

        // middle button: the view turns about the character (its view centre), 0.4° per pixel
        var chest = view.Camera.Pivot;
        float yaw = view.Camera.Yaw, pitch = view.Camera.Pitch;
        await Mouse(WmMiddleDown, view, centre, MkMiddle);
        for (int i = 1; i <= 8; i++)
            await Mouse(WmMouseMove, view, centre + new Point(i * 10, i * 4), MkMiddle);
        await Mouse(WmMiddleUp, view, centre + new Point(80, 32));
        // (the tilt is checked with Avalonia events below: when a window that is not under the real pointer takes the
        // mouse, Windows adds a move from wherever the real pointer is, and the tilt, unlike the turn, has stops)
        float turned = Turn(yaw, view.Camera.Yaw);
        Check("средняя кнопка вращает вид вокруг персонажа (сообщения Windows)",
            view.FreeCamera && MathF.Abs(turned - 80 * 0.4f * MathF.PI / 180) < 0.03f && Vector3.Distance(view.Camera.Pivot, chest) < 1f,
            $"поворот {Deg(turned)} (ждём 32°), центр вида ушёл на {Vector3.Distance(view.Camera.Pivot, chest):F1}");

        // the wheel in the free view: closer to the view centre, which stays
        float far = view.Camera.Distance;
        await Wheel(view, centre, 1);
        Check("колесо: свободный вид ближе к центру (сообщения Windows)",
            MathF.Abs(view.Camera.Distance - far / 1.2f) < 1f && Vector3.Distance(view.Camera.Pivot, chest) < 1f,
            $"до центра {far:F0} → {view.Camera.Distance:F0} (ждём {far / 1.2f:F0})");

        // right button + W: the flight goes forward
        var start = view.Camera.Position;
        var ahead = view.Camera.Forward;
        await Mouse(WmRightDown, view, centre, MkRight);
        await KeyPress(0x57, 0x11, up: false);
        await Frames(12);
        await KeyPress(0x57, 0x11);
        await Mouse(WmRightUp, view, centre);
        float flown = Vector3.Dot(view.Camera.Position - start, ahead);
        Check("правая кнопка + W: облёт вперёд (сообщения Windows)", flown > 5f, $"пролетели {flown:F0} вперёд");

        // left click picks what is under the pointer
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var onBody = centre + new Point(6, 4);
        await Mouse(WmMouseMove, view, onBody);
        await Mouse(WmLeftDown, view, onBody, MkLeft);
        await Mouse(WmLeftUp, view, onBody);
        Check("щелчок левой кнопкой выбирает персонажа (сообщения Windows)", _window.Selected?.Layer == "character",
            _window.Selected == null ? "ничего не выбрано" : $"выбрано: {_window.Selected.Layer} {_window.Selected.Model.Path.Name}");

        // numpad 7 with NumLock off arrives as Home with the numpad's scan code: still the top view
        view.Focus();
        await KeyPress(0x24, 0x47);
        await Task.Delay(500);
        Check("Num 7 при выключенном NumLock — вид сверху (сообщения Windows)",
            view.Side == ViewSide.Top && view.Camera.Orthographic && MathF.Abs(view.Camera.Pitch + MathF.PI / 2) < 1e-3f,
            $"вид: {view.ViewTitle}, наклон {Deg(view.Camera.Pitch)}");
    }

    private async Task ModifierChecks(SceneViewport view, Point centre)
    {
        // middle button alone: 0.4° per pixel both ways, about the view centre
        view.ToCharacterCamera(animate: false);
        var pivot = view.Camera.Pivot;
        float yaw = view.Camera.Yaw, pitch = view.Camera.Pitch;
        MiddleDrag(view, centre, centre + new Point(80, 32), KeyModifiers.None);
        float turned = Turn(yaw, view.Camera.Yaw), tilted = view.Camera.Pitch - pitch;
        Check("средняя кнопка: 0,4° на пиксель, вправо — поворот, вниз — вид сверху",
            MathF.Abs(turned - 80 * 0.4f * MathF.PI / 180) < 1e-3f && MathF.Abs(tilted + 32 * 0.4f * MathF.PI / 180) < 1e-3f
            && Vector3.Distance(view.Camera.Pivot, pivot) < 0.5f,
            $"поворот {Deg(turned)} (ждём 32°), наклон {Deg(tilted)} (ждём −12,8°), центр вида ушёл на {Vector3.Distance(view.Camera.Pivot, pivot):F2}");

        // Shift + middle: the view moves, the angle stays
        view.ToCharacterCamera(animate: false);
        pivot = view.Camera.Pivot;
        yaw = view.Camera.Yaw;
        MiddleDrag(view, centre, centre + new Point(60, 0), KeyModifiers.Shift);
        var moved = view.Camera.Pivot - pivot;
        Check("Shift + средняя кнопка сдвигает вид", view.FreeCamera && MathF.Abs(Turn(yaw, view.Camera.Yaw)) < 1e-4f
                                                    && Vector3.Dot(moved, view.Camera.Right) < -5f,
            $"центр вида сдвинулся на {moved.Length():F0}, вправо {Vector3.Dot(moved, view.Camera.Right):F0} (сцена едет за мышью)");

        // Ctrl + middle, pointer up: closer
        float distance = view.Camera.Distance;
        MiddleDrag(view, centre, centre + new Point(0, -60), KeyModifiers.Control);
        Check("Ctrl + средняя кнопка вверх — ближе", view.Camera.Distance < distance * 0.8f, $"до центра {distance:F0} → {view.Camera.Distance:F0}");

        // Ctrl + wheel: sideways
        var before = view.Camera.Position;
        view.RaiseEvent(new PointerWheelEventArgs(view, _pointer, _window, view.TranslatePoint(centre, _window) ?? default, 0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.Control, new Avalonia.Vector(0, 1)));
        float side = Vector3.Dot(view.Camera.Position - before, view.Camera.Right);
        Check("Ctrl + колесо сдвигает вид вбок", side > 1f, $"вправо на {side:F1}");

        // Alt + middle click: the view centre goes under the pointer, and letting Alt go does not open the menu
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var menu = _window.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();
        var target = centre + new Point(140, 60);
        var point = view.PickAt(target)?.Point;
        view.Focus();
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.LeftAlt, KeyModifiers = KeyModifiers.Alt, Source = view });
        Raise(view, InputElement.PointerPressedEvent, target, PointerUpdateKind.MiddleButtonPressed, KeyModifiers.Alt);
        Raise(view, InputElement.PointerReleasedEvent, target, PointerUpdateKind.MiddleButtonReleased, KeyModifiers.Alt, MouseButton.Middle);
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.LeftAlt, Source = view });
        await Task.Delay(100);
        Check("Alt + щелчок средней: центр вида — под указателем, меню не открывается",
            point != null && Vector3.Distance(view.Camera.Pivot, point.Value) < 1f && menu is { IsOpen: false },
            $"центр вида в {Vector3.Distance(view.Camera.Pivot, point ?? default):F1} от точки под указателем; меню {(menu?.IsOpen == true ? "открылось" : "закрыто")}");
        await Task.Delay(450);
    }

    private async Task NumpadChecks(SceneViewport view, Point centre)
    {
        view.ToCharacterCamera(animate: false);
        var chest = view.Camera.Pivot;
        view.Focus();

        Press(view, PhysicalKey.NumPad3, Key.NumPad3);
        await Task.Delay(500);
        var right = view.Camera.Forward;
        Check("Num 3 — вид справа, без перспективы, вокруг того же центра",
            view.Side == ViewSide.Right && view.Camera.Orthographic && Vector3.Distance(right, -Vector3.UnitX) < 1e-3f
            && Vector3.Distance(view.Camera.Pivot, chest) < 1f,
            $"{view.ViewTitle}; смотрит по ({right.X:F2}, {right.Y:F2}, {right.Z:F2}); центр вида ушёл на {Vector3.Distance(view.Camera.Pivot, chest):F1}");
        await Shot("view_right.png");

        Press(view, PhysicalKey.NumPad9, Key.NumPad9);
        await Task.Delay(500);
        Check("Num 9 — с обратной стороны (слева)", view.Side == ViewSide.Left && Vector3.Distance(view.Camera.Forward, Vector3.UnitX) < 1e-3f, view.ViewTitle);

        Press(view, PhysicalKey.NumPad7, Key.NumPad7, KeyModifiers.Control);
        await Task.Delay(500);
        Check("Ctrl + Num 7 — вид снизу", view.Side == ViewSide.Bottom && Vector3.Distance(view.Camera.Forward, Vector3.UnitY) < 1e-3f, view.ViewTitle);

        Press(view, PhysicalKey.NumPad7, Key.NumPad7);
        await Task.Delay(500);
        var top = await Shot("view_top.png");
        double lit = top is { } t ? Mean(t.Item3, t.Item1, 0, 0, t.Item1, t.Item2) : 0;
        Check("Num 7 — вид сверху: комната видна целиком в ортографии", view.Side == ViewSide.Top && view.Camera.Orthographic && lit > 4,
            $"{view.ViewTitle}; средняя яркость кадра {lit:F1}");

        // six steps of 15° to the left from the front: the left view's angle; the turn ends the parallel view
        view.LookFrom(ViewSide.Front);
        await Task.Delay(500);
        for (int i = 0; i < 6; i++)
            Press(view, PhysicalKey.NumPad4, Key.NumPad4);
        Check("Num 4 шесть раз от вида спереди — взгляд слева, снова перспектива",
            Vector3.Distance(view.Camera.Forward, Vector3.UnitX) < 1e-3f && !view.Camera.Orthographic && view.Side == null
            && Vector3.Distance(view.Camera.Pivot, chest) < 1f,
            $"{view.ViewTitle}; смотрит по ({view.Camera.Forward.X:F2}, {view.Camera.Forward.Y:F2}, {view.Camera.Forward.Z:F2})");

        Press(view, PhysicalKey.NumPad5, Key.NumPad5);
        bool parallel = view.Camera.Orthographic;
        Press(view, PhysicalKey.NumPad5, Key.NumPad5);
        Check("Num 5 переключает перспективу и ортографию", parallel && !view.Camera.Orthographic, view.ViewTitle);

        float distance = view.Camera.Distance;
        Press(view, PhysicalKey.NumPadAdd, Key.Add);
        Check("Num + — ближе", MathF.Abs(view.Camera.Distance - distance / 1.2f) < 1f, $"{distance:F0} → {view.Camera.Distance:F0}");

        // numpad "." frames the selected object (the opponent), Home — the whole scene
        var opponent = _window.World.Items.FirstOrDefault(i => i.Layer == StartRoom.OpponentLayer);
        if (opponent != null)
        {
            _window.Select(opponent);
            Press(view, PhysicalKey.NumPadDecimal, Key.Decimal);
            await Task.Delay(500);
            var box = view.SelectionBounds?.Invoke();
            var mid = box is { } b ? (b.Min + b.Max) / 2 : default;
            Check("Num . — к выбранному объекту", box != null && Vector3.Distance(view.Camera.Pivot, mid) < 1f,
                $"центр вида в {Vector3.Distance(view.Camera.Pivot, mid):F1} от середины противника, до него {view.Camera.Distance:F0}");
            _window.Select(null);
        }
        Press(view, PhysicalKey.Home, Key.Home);
        await Task.Delay(500);
        var all = view.SceneBounds?.Invoke();
        Check("Home — вся сцена", all is { } s && Vector3.Distance(view.Camera.Pivot, (s.Min + s.Max) / 2) < 1f, $"до центра сцены {view.Camera.Distance:F0}");

        Press(view, PhysicalKey.NumPad0, Key.NumPad0);
        await Task.Delay(500);
        Check("Num 0 — камера персонажа", !view.FreeCamera, view.ViewTitle);
    }

    private async Task WalkChecks(SceneViewport view, Point centre)
    {
        view.ToCharacterCamera(animate: false);
        view.Focus();
        Press(view, PhysicalKey.Backquote, Key.OemTilde, KeyModifiers.Shift);
        bool walking = view.Walking;
        float yaw = view.Camera.Yaw;
        var start = view.Camera.Position;
        // the mouse looks without a button; W walks
        Raise(view, InputElement.PointerMovedEvent, centre, PointerUpdateKind.Other, KeyModifiers.None);
        Raise(view, InputElement.PointerMovedEvent, centre + new Point(50, 0), PointerUpdateKind.Other, KeyModifiers.None);
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.W, Source = view });
        await Frames(12);
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.W, Source = view });
        float looked = Turn(yaw, view.Camera.Yaw);
        float walked = Vector3.Distance(view.Camera.Position, start);
        // Esc: back to where the walk began — the character camera
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = view });
        await Task.Delay(500);
        Check("прогулка (Shift + `): мышь — взгляд, W — идти, Esc — вернуться",
            walking && looked > 0.1f && walked > 5f && !view.Walking && !view.FreeCamera,
            $"включилась: {(walking ? "да" : "нет")}, взгляд повернулся на {Deg(looked)}, прошли {walked:F0}, после Esc: {view.ViewTitle}");
    }

    private async Task GizmoChecks(SceneViewport view)
    {
        var gizmo = _window.Gizmo;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        // the buttons take the mouse themselves (they lie over the view)
        var ball = gizmo.Ball;
        var end = ball.EndOf(ViewSide.Top);
        var at = ball.TranslatePoint(end, _window) ?? default;
        var hit = _window.InputHitTest(at);
        if (_hwnd != 0)
        {
            await Mouse(WmMouseMove, ball, end);
            await Mouse(WmLeftDown, ball, end, MkLeft);
            await Mouse(WmLeftUp, ball, end);
        }
        else
        {
            view.LookFrom(ViewSide.Top);
        }
        await Task.Delay(500);
        Check("шар осей: щелчок по Y — вид сверху", hit == ball && view.Side == ViewSide.Top,
            $"под указателем {hit?.GetType().Name ?? "ничего"}; {view.ViewTitle}");

        // the camera button: back to the character camera
        var button = gizmo.CameraButton;
        var mid = new Point(button.Bounds.Width / 2, button.Bounds.Height / 2);
        if (_hwnd != 0)
        {
            await Mouse(WmMouseMove, button, mid);
            await Mouse(WmLeftDown, button, mid, MkLeft);
            await Mouse(WmLeftUp, button, mid);
        }
        else
        {
            view.ToCharacterCamera();
        }
        await Task.Delay(500);
        Check("кнопка «камера»: снова камера персонажа", !view.FreeCamera, view.ViewTitle);
    }

    /// <summary>
    /// The characters are drawn as the game draws them (0.9.12): the game's continuous skin (humanmorph.rfc) bent into
    /// the game's own stance (humanoid.rsq, Idle) — the hands hang by the hips, about 30 cm to each side (the file's
    /// A-pose reached 62), the body 175–180 cm tall — and painted as the game paints it: the player fresh, the
    /// opponent (Zombie01) rotting. Close pictures of both go into the folder.
    /// </summary>
    private async Task PoseChecks(SceneViewport view)
    {
        var world = _window.World;
        float exposure = world.Exposure;
        var indirect = world.IndirectBase;
        foreach (var (layer, who, file) in new[]
                 {
                     ("character", "персонаж", "closeup_player.png"),
                     (StartRoom.OpponentLayer, "противник", "closeup_opponent.png"),
                 })
        {
            var parts = world.Items.Where(i => i.Layer == layer && i.Model.Path.Entry.Equals("humanmorph.rfc", StringComparison.OrdinalIgnoreCase)).ToList();
            if (parts.Count == 0)
            {
                Check($"{who}: кожа тела из humanmorph.rfc", false, "в сцене её нет");
                continue;
            }
            var boxes = parts.Select(i => i.WorldBounds).ToList();
            var min = boxes.Aggregate(new Vector3(float.MaxValue), (a, b) => Vector3.Min(a, b.Min));
            var max = boxes.Aggregate(new Vector3(float.MinValue), (a, b) => Vector3.Max(a, b.Max));
            var feet = new Vector3((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
            // in the body's own frame (before its place in the room): half the arm span and the height
            var local = parts.Select(i => i.LocalBounds).ToList();
            float centreX = local.Average(b => (b.Min.X + b.Max.X) / 2);
            float reach = local.Max(b => Math.Max(centreX - b.Min.X, b.Max.X - centreX));
            float tall = local.Max(b => b.Max.Y) - local.Min(b => b.Min.Y);
            Check($"{who} стоит в стойке игры (движение Idle из humanoid.rsq)",
                reach is > 20 and < 45 && tall is > 165 and < 190 && parts[0].Model.Key.Contains("|pose:idle", StringComparison.Ordinal),
                $"руки в стороны на {reach:F0} см от середины (А-поза файла — около 62), рост {tall:F0} см; модель {parts[0].Model.Key}");
            var skin = parts.Select(i => i.MaterialOverride).FirstOrDefault(m => m != null);
            bool rotting = skin?.Source.Contains("разложение", StringComparison.Ordinal) == true;
            Check($"{who}: кожа раскрашена как в игре" + (layer == "character" ? " (свежая)" : " (гниющая: зомби)"),
                skin?.Albedo != null && parts.All(i => i.MaterialOverride == skin) && rotting == (layer != "character"),
                skin == null ? "кожа не раскрашена" : $"{skin.Source}; текстура {skin.Albedo?.Width}×{skin.Albedo?.Height}");

            // a close picture from the front, a little from above, with more light so the pose reads
            var facing = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, parts[0].World) with { Y = 0 });
            var cam = new Camera { FovDegrees = 40, Distance = 330 };
            cam.Position = feet + new Vector3(0, 120, 0) + facing * 300 + new Vector3(0, 60, 0);
            cam.LookAt(feet + new Vector3(0, 95, 0));
            cam.Distance = Vector3.Distance(cam.Position, feet + new Vector3(0, 95, 0));
            world.Exposure = exposure * 1.6f;
            world.IndirectBase = indirect + new Vector3(0.25f);
            view.SetFreeCamera(cam, animate: false);
            await Shot(file);
            // nothing stands between this camera and the body: the ray to the hips hits the body itself
            var hips = cam.Project(feet + new Vector3(0, 98, 0), (float)view.Bounds.Width, (float)view.Bounds.Height);
            var seen = hips is { } at ? world.PickTriangle(cam.Ray(at.X, at.Y, (float)view.Bounds.Width, (float)view.Bounds.Height).Origin,
                cam.Ray(at.X, at.Y, (float)view.Bounds.Width, (float)view.Bounds.Height).Direction) : null;
            string what = seen is { } hit
                ? $"{hit.Item.Layer} {hit.Item.Model.Path.Entry}/{(hit.Item.Part >= 0 ? hit.Item.Model.Parts[hit.Item.Part].Name : "-")} " +
                  $"материал {hit.Item.Model.MaterialOfTriangle(hit.Triangle)?.Name} в ({hit.Point.X:F0}, {hit.Point.Y:F0}, {hit.Point.Z:F0})"
                : "ничего";
            Check($"{who}: таз виден целиком, ничто его не заслоняет", seen?.Item.Layer == layer, what);
        }
        world.Exposure = exposure;
        world.IndirectBase = indirect;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
    }
}
