using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// Many things of the start room chosen at once (0.9.6), by the view's own pointer events: a click and Shift + click
/// choose two, Shift + click again takes one out; G, R and S move, turn and grow both about their middle as one edit;
/// Shift+D copies both, Del removes both; a frame drawn from the floor chooses what is inside, an empty frame nothing;
/// undo brings the room back to the byte.
/// </summary>
public sealed partial class SelfTest
{
    private async Task MultiChecks()
    {
        var view = _window.View;
        var world = _window.World;
        var gizmo = _window.Transform;
        if (!_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("выбор нескольких", false, "стартовая комната не открыта");
            return;
        }
        _window.Select(null);
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var bytes = doc.Write();
        int edits = doc.Edits, instances = doc.Instances.Count;

        // two things on the floor far enough apart that a click on one does not take the other's gizmo
        var near = ShownNearStart(world, view, t => t is LevelObject o && o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true, minSize: 10)
            .GroupBy(x => x.Item.Tag).Select(g => g.First()).ToList();
        (RenderItem Item, Point At)? first = null, second = null;
        foreach (var x in near)
        {
            foreach (var y in near)
            {
                double d = Math.Sqrt((x.At.X - y.At.X) * (x.At.X - y.At.X) + (x.At.Y - y.At.Y) * (x.At.Y - y.At.Y));
                if (!ReferenceEquals(x.Item, y.Item) && d is > 160 and < 600)
                {
                    (first, second) = (x, y);
                    break;
                }
            }
            if (first != null)
                break;
        }
        if (first is not { } one || second is not { } two)
        {
            Check("выбор нескольких", false, $"двух предметов врозь у начала не видно ({near.Count})");
            return;
        }
        var a = (LevelObject)one.Item.Tag!;
        var b = (LevelObject)two.Item.Tag!;
        var ra = a.Instance;
        var rb = b.Instance;
        void Click(Point p, KeyModifiers mods)
        {
            Raise(view, InputElement.PointerPressedEvent, p, PointerUpdateKind.LeftButtonPressed, mods);
            Raise(view, InputElement.PointerReleasedEvent, p, PointerUpdateKind.LeftButtonReleased, mods, MouseButton.Left);
        }
        string Header() => _window.PropertyLines.OfType<TextBlock>().FirstOrDefault()?.Text ?? "";

        // 1. a click on one, Shift + click on the other: both chosen, both lit, the gizmo at their middle
        Click(one.At, KeyModifiers.None);
        await Frames(1);
        Click(two.At, KeyModifiers.Shift);
        await Frames(2);
        var middle = (ra.Position + rb.Position) / 2;
        var centre = view.ToScreen(middle) ?? default;
        var shape = gizmo.Layout();
        bool both = _window.ManySelected && _window.SelectedRecords.Count == 2 && ReferenceEquals(_window.SelectedEntry, b) &&
                    _window.GroupEntries.Contains(a) && one.Item.Tint.W == 1 && two.Item.Tint.W == 1;
        bool atMiddle = shape != null && Math.Abs(shape.Centre.X - centre.X) < 1 && Math.Abs(shape.Centre.Y - centre.Y) < 1 && shape.Scale;
        Check("щелчок и Shift + щелчок — выбраны оба, подсвечены, гизмо посередине", both && atMiddle && Header() == "Выбрано: 2 объекта",
            $"«{a.Name}» и «{b.Name}»: выбрано {_window.SelectedRecords.Count}, главный — {(_window.SelectedEntry as LevelObject)?.Name}; " +
            $"подсветка {one.Item.Tint.W}/{two.Item.Tint.W}; гизмо в ({shape?.Centre.X:0}, {shape?.Centre.Y:0}), середина ({centre.X:0}, {centre.Y:0}); «{Header()}»");

        // Shift + click on a chosen one takes it out; again — back in
        // (the gizmo of the two stands between them and goes before the things under it, as in Blender: the click is
        // made at a point of the thing where no handle is)
        Point Free(RenderItem item, Point at)
        {
            for (int r = 0; r <= 24; r += 3)
            {
                for (int k = 0; k < 8; k++)
                {
                    var p = at + new Point(r * Math.Cos(k * Math.PI / 4), r * Math.Sin(k * Math.PI / 4));
                    if (gizmo.HandleAt(p) == GizmoHandle.None && view.PickAt(p)?.Item == item)
                        return p;
                }
            }
            return at;
        }
        var offHandles = Free(one.Item, one.At);
        Click(offHandles, KeyModifiers.Shift);
        await Frames(1);
        bool outOne = !_window.ManySelected && ReferenceEquals(_window.SelectedEntry, b) && one.Item.Tint.W == 0;
        Click(Free(one.Item, one.At), KeyModifiers.Shift);
        await Frames(1);
        Check("Shift + щелчок по выбранному убирает его, ещё раз — возвращает", outOne && _window.ManySelected && ReferenceEquals(_window.SelectedEntry, a),
            $"убран: {outOne} (щелчок в ({offHandles.X:0}, {offHandles.Y:0}), ручка там: {gizmo.HandleAt(offHandles)}); снова выбрано {_window.SelectedRecords.Count}");

        // 2. G: both go by the same step, one edit
        var a0 = LevelDocument.MatrixOf(ra);
        var b0 = LevelDocument.MatrixOf(rb);
        var move = _window.StartMove(centre);
        move?.PointerMoved(centre + new Point(70, 0), KeyModifiers.None);
        view.EndTool(true);
        var da = LevelDocument.MatrixOf(ra).Translation - a0.Translation;
        var db = LevelDocument.MatrixOf(rb).Translation - b0.Translation;
        Check("G — оба едут вместе, одна правка", move != null && da.Length() > 20 && Vector3.Distance(da, db) < 0.05f && doc.Edits == edits + 1 &&
                                                 doc.UndoText == "Передвинуть: 2 объекта",
            $"сдвиг ({da.X:0}, {da.Y:0}, {da.Z:0}) и ({db.X:0}, {db.Y:0}, {db.Z:0}) см; правок {doc.Edits - edits}; «{doc.UndoText}»");

        // 3. R: a quarter turn about their middle — the distance between them stays, each turned with it
        var m1a = LevelDocument.MatrixOf(ra);
        var m1b = LevelDocument.MatrixOf(rb);
        var pivot1 = (m1a.Translation + m1b.Translation) / 2;
        var c1 = view.ToScreen(pivot1) ?? centre;
        var turn = _window.StartRotate(c1 + new Point(90, 0));
        for (int i = 1; i <= 6; i++)
        {
            double angle = i * 15 * Math.PI / 180;
            turn?.PointerMoved(c1 + new Point(90 * Math.Cos(angle), 90 * Math.Sin(angle)), KeyModifiers.None);
        }
        view.EndTool(true);
        var m2a = LevelDocument.MatrixOf(ra);
        var m2b = LevelDocument.MatrixOf(rb);
        static double Yaw(Vector3 v) => Math.Atan2(v.Z, v.X) * 180 / Math.PI;
        double swing = Math.Abs(Wrap(Yaw(m2a.Translation - pivot1) - Yaw(m1a.Translation - pivot1)));
        double own = Math.Abs(Wrap(RotateTool.YawDegrees(m2a) - RotateTool.YawDegrees(m1a)));
        float apart1 = Vector3.Distance(m1a.Translation, m1b.Translation), apart2 = Vector3.Distance(m2a.Translation, m2b.Translation);
        Check("R — оба поворачиваются вокруг середины, расстояние то же", turn != null && Math.Abs(swing - 90) < 5 && Math.Abs(own - 90) < 5 &&
                                                                         Math.Abs(apart1 - apart2) < 0.5f && doc.Edits == edits + 2,
            $"место вокруг середины — на {swing:F1}°, сам предмет — на {own:F1}° (ждём 90°); расстояние {apart1:0.0} → {apart2:0.0} см; правок {doc.Edits - edits}");

        // 4. S: twice — the things and the distance between them
        var c2 = view.ToScreen((m2a.Translation + m2b.Translation) / 2) ?? c1;
        var grow = _window.StartScale(c2 + new Point(80, 0));
        grow?.PointerMoved(c2 + new Point(160, 0), KeyModifiers.None);
        view.EndTool(true);
        var m3a = LevelDocument.MatrixOf(ra);
        var m3b = LevelDocument.MatrixOf(rb);
        float apart3 = Vector3.Distance(m3a.Translation, m3b.Translation);
        float sizeA = LevelDocument.ScaleOf(m3a) / LevelDocument.ScaleOf(m2a), sizeB = LevelDocument.ScaleOf(m3b) / LevelDocument.ScaleOf(m2b);
        Check("S — оба вдвое больше, расстояние между ними тоже", grow != null && MathF.Abs(sizeA - 2) < 0.01f && MathF.Abs(sizeB - 2) < 0.01f &&
                                                                 MathF.Abs(apart3 / apart2 - 2) < 0.01f && doc.Edits == edits + 3,
            $"размер ×{sizeA:0.000} и ×{sizeB:0.000}, расстояние {apart2:0} → {apart3:0} см; правок {doc.Edits - edits}");
        await WindowShot("window_multi.png");

        // 5. Shift+D: copies of both, chosen; Del: both gone — each one edit
        var copy = _window.DuplicateSelected(move: false);
        var copies = _window.SelectedRecords.ToList();
        bool copied = copy != null && copies.Count == 2 && !copies.Contains(ra) && !copies.Contains(rb) && doc.Instances.Count == instances + 2 &&
                      doc.Edits == edits + 4 && doc.UndoText == "Копия: 2 объекта";
        _window.DeleteSelected();
        bool deleted = doc.Instances.Count == instances && copies.All(r => !doc.Contains(r)) && doc.Edits == edits + 5 &&
                       doc.UndoText == "Удалить: 2 объекта" && _window.SelectedRecords.Count == 0;
        Check("Shift+D — копии обоих, Del — удалены оба; по одной правке", copied && deleted,
            $"копии: {copied} ({copies.Count}), удалены: {deleted}; объектов {doc.Instances.Count} (было {instances}); «{doc.UndoText}»");

        // 6. a frame drawn from the floor round both: both chosen, nothing moved; a frame over nothing — nothing chosen
        await Frames(1);
        var pa = view.ToScreen(LevelDocument.MatrixOf(ra).Translation) ?? default;
        var pb = view.ToScreen(LevelDocument.MatrixOf(rb).Translation) ?? default;
        var lo = new Point(Math.Min(pa.X, pb.X) - 50, Math.Min(pa.Y, pb.Y) - 50);
        var hi = new Point(Math.Max(pa.X, pb.X) + 50, Math.Max(pa.Y, pb.Y) + 50);
        // a corner where nothing of the level is under the pointer (the drag there draws the frame, not moves a thing)
        var corners = new[] { lo, hi, new Point(lo.X, hi.Y), new Point(hi.X, lo.Y) };
        var start = corners.FirstOrDefault(p => !(view.PickAt(p)?.Item.Tag is LevelObject or Eck.Core.Formats.Rfc.RfcPlacement), lo);
        var end = new Point(lo.X + hi.X - start.X, lo.Y + hi.Y - start.Y);
        int editsBefore = doc.Edits;
        using var moves = new MoveLog(view, _pointer);
        Raise(view, InputElement.PointerPressedEvent, start, PointerUpdateKind.LeftButtonPressed, KeyModifiers.None);
        for (int i = 1; i <= 6; i++)
            Raise(view, InputElement.PointerMovedEvent, start + (end - start) * (i / 6.0), PointerUpdateKind.Other, KeyModifiers.None, MouseButton.Left);
        bool drawing = view.Tool is BoxSelectTool && gizmo.Box is { Width: > 50 };
        var drawn = gizmo.Box;
        await Frames(2);
        await WindowShot("window_box.png");
        var held = gizmo.Box;
        Raise(view, InputElement.PointerReleasedEvent, end, PointerUpdateKind.LeftButtonReleased, KeyModifiers.None, MouseButton.Left);
        await Frames(1);
        static string Frame(Rect? r) => r is { } b ? $"({b.X:0}, {b.Y:0})–({b.Right:0}, {b.Bottom:0})" : "нет";
        var framed = _window.SelectedRecords.ToList();
        bool boxed = framed.Contains(ra) && framed.Contains(rb) && doc.Edits == editsBefore && gizmo.Box == null && view.Tool == null;
        int none = _window.BoxSelect(new Rect(2, 2, 6, 6), add: false);
        Check("рамка от пола вокруг обоих выбирает их, ничего не двигая; пустая рамка — снимает выбор",
            drawing && boxed && none == 0 && _window.SelectedRecords.Count == 0,
            $"рамка рисовалась: {drawing}; в рамке выбрано {framed.Count}: {string.Join(", ", framed.Select(r => _window.NameOf(r)))}; правок {doc.Edits - editsBefore}; " +
            $"пустая: {none}, выбрано после неё {_window.SelectedRecords.Count}; рамка {Frame(drawn)}, перед отпусканием {Frame(held)}; " +
            $"посторонних движений мыши: {moves.Foreign.Count}{(moves.Foreign.Count > 0 ? " — " + string.Join(", ", moves.Foreign.Take(6)) : "")}");

        // 7. undo all: the room to the byte
        while (doc.Edits > edits && doc.CanUndo)
            _window.UndoEdit();
        await Frames(1);
        bool same = doc.Write().AsSpan().SequenceEqual(bytes);
        Check("Ctrl+Z до конца: комната до байта (выбор нескольких)", same, $"совпадает: {same}; правок {doc.Edits - edits}");
        _window.Select(null);
        await Frames(1);
    }
}
