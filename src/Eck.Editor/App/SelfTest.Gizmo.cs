using System.Numerics;
using Avalonia;
using Eck.Core.Levels;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The transform gizmo in the start room, by Windows messages to the editor's window: a thing on the floor chosen by a
/// click shows arrows X, Y, Z, the square and the ring; the pointer over an arrow lights it; each arrow dragged moves
/// the thing along its axis only, the square over the floor, the ring turns it, the white circle scales it; Ctrl+Z puts
/// the room back to the byte.
/// </summary>
public sealed partial class SelfTest
{
    private async Task TransformGizmoChecks()
    {
        var view = _window.View;
        var gizmo = _window.Transform;
        var doc = _window.Document;
        if (doc == null || _hwnd == 0)
        {
            Check("гизмо у выбранного", false, "комнаты нет");
            return;
        }
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var before = doc.Write();
        int edits0 = doc.Edits;
        var near = ShownNearStart(_window.World, view, t => t is LevelObject o && !StartRoom.IsTorch(o.Model), minSize: 10).ToList();
        if (near.Count == 0)
        {
            Check("гизмо у выбранного", false, "предметов у начала не видно");
            return;
        }
        var (item, at) = near[0];
        var record = ((LevelObject)item.Tag!).Instance;
        Check("до выбора гизмо нет", gizmo.Layout() == null, "");
        await Mouse(WmMouseMove, view, at);
        await Mouse(WmLeftDown, view, at, MkLeft);
        await Mouse(WmLeftUp, view, at);
        await Frames(2);
        var shape = gizmo.Layout();
        int tips = shape?.Tips.Count(t => t != null) ?? 0;
        string rings = shape == null ? "" : string.Join(", ", shape.Rings.Select((r, i) => $"{"XYZ"[i]}: {(r == null ? "не видно" : $"{r.Points.Count} точек")}"));
        Check("выбранный предмет — стрелки X, Y, Z, квадрат, кольца поворота и круг масштаба", _window.SelectedRecord == record && shape != null && tips == 3 &&
                                                                              shape.Rings[1] != null && shape.Rings[0] != null && shape.Scale,
            shape == null ? "гизмо не видно" : $"середина ({shape.Centre.X:0}, {shape.Centre.Y:0}); стрелок {tips}; кольца {rings}");
        if (shape == null || tips < 3)
            return;

        // the pointer over the X arrow lights it
        // (a posted move makes Windows send «the pointer left» soon after — the real cursor is elsewhere — and the
        // light goes out: the light is checked at once after a move of the view's own pointer event)
        var gripX = gizmo.GripOf(GizmoHandle.MoveX)!.Value;
        await Mouse(WmMouseMove, view, gripX);
        Raise(view, Avalonia.Input.InputElement.PointerMovedEvent, gripX, Avalonia.Input.PointerUpdateKind.Other, Avalonia.Input.KeyModifiers.None);
        var lit = gizmo.Hover;
        await Frames(1);
        Check("указатель над стрелкой X — она подсвечена", lit == GizmoHandle.MoveX,
            $"под указателем: {lit}; указатель в ({gripX.X:0}, {gripX.Y:0}), вид видел его в {view.PointerAt}; " +
            $"там сейчас ручка {gizmo.HandleAt(gripX)}");
        await WindowShot("window_gizmo.png");

        // each arrow dragged 50 px towards its tip: along that axis only
        async Task<Vector3> Drag(GizmoHandle handle, Point direction, double pixels)
        {
            var from = LevelDocument.MatrixOf(record).Translation;
            if (gizmo.GripOf(handle) is not { } grip)
                return Vector3.Zero;
            await Mouse(WmMouseMove, view, grip);
            await Mouse(WmLeftDown, view, grip, MkLeft);
            bool started = view.Tool != null && gizmo.Active == handle;
            for (int i = 1; i <= 5; i++)
                await Mouse(WmMouseMove, view, grip + direction * (pixels * i / 5), MkLeft);
            await Mouse(WmLeftUp, view, grip + direction * pixels);
            await Frames(1);
            return started && view.Tool == null ? LevelDocument.MatrixOf(record).Translation - from : new Vector3(float.NaN);
        }
        Point Along(int axis)
        {
            var s = gizmo.Layout()!;
            var tip = s.Tips[axis]!.Value;
            double len = Math.Sqrt((tip.X - s.Centre.X) * (tip.X - s.Centre.X) + (tip.Y - s.Centre.Y) * (tip.Y - s.Centre.Y));
            return new Point((tip.X - s.Centre.X) / len, (tip.Y - s.Centre.Y) / len);
        }
        string D(Vector3 d) => $"Δ ({d.X:0.#}, {d.Y:0.#}, {d.Z:0.#}) см";

        var dx = await Drag(GizmoHandle.MoveX, Along(0), 50);
        Check("стрелка X тянет только по X (сообщения Windows)", dx.X > 10 && MathF.Abs(dx.Y) < 0.01f && MathF.Abs(dx.Z) < 0.01f && doc.Edits == edits0 + 1,
            $"{D(dx)}; правок {doc.Edits - edits0}");
        var dy = await Drag(GizmoHandle.MoveY, Along(1), 40);
        Check("стрелка Y тянет только вверх (сообщения Windows)", dy.Y > 5 && MathF.Abs(dy.X) < 0.01f && MathF.Abs(dy.Z) < 0.01f && doc.Edits == edits0 + 2,
            $"{D(dy)}; правок {doc.Edits - edits0}");
        var dz = await Drag(GizmoHandle.MoveZ, Along(2), 50);
        Check("стрелка Z тянет только по Z (сообщения Windows)", dz.Z > 10 && MathF.Abs(dz.X) < 0.01f && MathF.Abs(dz.Y) < 0.01f && doc.Edits == edits0 + 3,
            $"{D(dz)}; правок {doc.Edits - edits0}");
        var df = await Drag(GizmoHandle.MoveFree, new Point(0.6, 0.8), 40);
        Check("квадрат в середине тянет по полу (сообщения Windows)", new Vector2(df.X, df.Z).Length() > 10 && MathF.Abs(df.Y) < 0.01f && doc.Edits == edits0 + 4,
            $"{D(df)}; правок {doc.Edits - edits0}");

        // the rings: the pointer goes a quarter round the middle from a point of the ring
        async Task<(bool Started, Matrix4x4 Before, Matrix4x4 After)> Turn(GizmoHandle handle)
        {
            await Frames(1);
            var before = LevelDocument.MatrixOf(record);
            if (gizmo.Layout() is not { } s || gizmo.GripOf(handle) is not { } grip)
                return (false, before, before);
            var c = s.Centre;
            double r = Math.Sqrt((grip.X - c.X) * (grip.X - c.X) + (grip.Y - c.Y) * (grip.Y - c.Y));
            double a0 = Math.Atan2(grip.Y - c.Y, grip.X - c.X);
            await Mouse(WmMouseMove, view, grip);
            await Mouse(WmLeftDown, view, grip, MkLeft);
            bool started = view.Tool is RotateTool && gizmo.Active == handle;
            Point end = grip;
            for (int i = 1; i <= 6; i++)
            {
                double a = a0 + i * 15 * Math.PI / 180;
                end = c + new Point(r * Math.Cos(a), r * Math.Sin(a));
                await Mouse(WmMouseMove, view, end, MkLeft);
            }
            await Mouse(WmLeftUp, view, end);
            await Frames(1);
            return (started && view.Tool == null, before, LevelDocument.MatrixOf(record));
        }
        static double Between(Vector3 a, Vector3 b) => Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / Math.PI;
        static Vector3 Row(Matrix4x4 m, int row) => row == 0 ? new(m.M11, m.M12, m.M13) : row == 1 ? new(m.M21, m.M22, m.M23) : new(m.M31, m.M32, m.M33);

        var (turnedY, y0, y1) = await Turn(GizmoHandle.TurnY);
        double turned = Wrap(RotateTool.YawDegrees(y1) - RotateTool.YawDegrees(y0));
        Check("зелёное кольцо поворачивает вокруг вертикали (сообщения Windows)",
            turnedY && Math.Abs(Math.Abs(turned) - 90) < 10 && Between(Row(y0, 1), Row(y1, 1)) < 0.5 && y0.Translation == y1.Translation && doc.Edits == edits0 + 5,
            $"поворот {turned:F1}° (ждём ±90°), вертикаль предмета ушла на {Between(Row(y0, 1), Row(y1, 1)):F2}°; правок {doc.Edits - edits0}");
        var (tiltedX, x0, x1) = await Turn(GizmoHandle.TurnX);
        // the turn made, in level axes (row vectors: after = before · turn): the level's X stays, its Y goes over by 90°
        static Matrix4x4 Turning(Matrix4x4 m) { m.Translation = Vector3.Zero; return m; }
        var made = Matrix4x4.Invert(Turning(x0), out var undo) ? undo * Turning(x1) : Matrix4x4.Identity;
        double keepX = Between(Vector3.TransformNormal(Vector3.UnitX, made), Vector3.UnitX);
        double tilt = Between(Vector3.TransformNormal(Vector3.UnitY, made), Vector3.UnitY);
        Check("красное кольцо наклоняет вокруг оси X уровня (сообщения Windows)",
            tiltedX && Math.Abs(tilt - 90) < 10 && keepX < 0.5 && x0.Translation == x1.Translation && doc.Edits == edits0 + 6,
            $"наклон {tilt:F1}° (ждём 90°), ось X уровня ушла на {keepX:F2}°; правок {doc.Edits - edits0}");

        // the white circle: dragged outwards by half its radius, the thing grows by half, its point stays
        var scale0 = LevelDocument.MatrixOf(record);
        bool scaled = false;
        Point grown = default;
        if (gizmo.Layout() is { Scale: true } round && gizmo.GripOf(GizmoHandle.Scale) is { } rim)
        {
            var c = round.Centre;
            double r = Math.Sqrt((rim.X - c.X) * (rim.X - c.X) + (rim.Y - c.Y) * (rim.Y - c.Y));
            var outward = new Point((rim.X - c.X) / r, (rim.Y - c.Y) / r);
            await Mouse(WmMouseMove, view, rim);
            await Mouse(WmLeftDown, view, rim, MkLeft);
            bool started = view.Tool is ScaleTool && gizmo.Active == GizmoHandle.Scale;
            grown = rim + outward * (r / 2);
            for (int i = 1; i <= 5; i++)
                await Mouse(WmMouseMove, view, rim + outward * (r / 2 * i / 5), MkLeft);
            await Mouse(WmLeftUp, view, grown);
            await Frames(1);
            scaled = started && view.Tool == null;
        }
        var scale1 = LevelDocument.MatrixOf(record);
        float grew = LevelDocument.ScaleOf(scale1) / LevelDocument.ScaleOf(scale0);
        Check("белый круг — масштаб: наружу на полрадиуса — в 1,5 раза (сообщения Windows)",
            scaled && MathF.Abs(grew - 1.5f) < 0.08f && scale0.Translation == scale1.Translation && doc.Edits == edits0 + 7,
            $"стало ×{grew:0.000} (ждём ×1,5); точка на месте: {scale0.Translation == scale1.Translation}; правок {doc.Edits - edits0}");

        // undo all seven: the room as it was
        while (doc.Edits > edits0 && doc.CanUndo)
            _window.UndoEdit();
        await Frames(1);
        Check("Ctrl+Z: после гизмо комната как была, байт в байт", doc.Write().AsSpan().SequenceEqual(before), $"правок {doc.Edits - edits0}");
        // a picture for the guide: the free camera at an angle, all three rings seen, the pointer on the green one
        if (_window.SelectedRecord == record)
        {
            view.FrameSelection();
            view.OrbitStep(2, 1);
            await Task.Delay(400);
            await Frames(3);
            if (gizmo.GripOf(GizmoHandle.TurnY) is { } over)
                Raise(view, Avalonia.Input.InputElement.PointerMovedEvent, over, Avalonia.Input.PointerUpdateKind.Other, Avalonia.Input.KeyModifiers.None);
            await Frames(2);
            await WindowShot("window_gizmo_free.png");
            view.ToCharacterCamera(animate: false);
        }
        _window.Select(null);
        await Frames(1);
    }
}
