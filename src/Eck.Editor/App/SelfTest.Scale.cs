using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Eck.Core.Levels;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The size of a thing of the start room (0.9.5): S and the pointer twice as far from it — twice as big, the view with
/// it; Ctrl — steps of 10 %, a cancelled S leaves it as it was; the field «Масштаб, %» sets it exactly and keeps the
/// limits; undo brings the room back to the byte.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ScaleChecks()
    {
        var view = _window.View;
        var world = _window.World;
        if (!_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("масштаб", false, "стартовая комната не открыта");
            return;
        }
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var bytes = doc.Write();
        int edits = doc.Edits;
        // a thing on the floor (not a torch: its flame and light would go with it too — fine, but a sword is plainer)
        var thing = _window.LevelRows.Keys.OfType<LevelObject>()
            .Where(o => o.HasModel && o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true)
            .OrderBy(o => o.Name.Contains("sword", StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault();
        if (thing == null)
        {
            Check("масштаб", false, "в комнате нет предмета с моделью");
            return;
        }
        var record = thing.Instance;
        _window.SelectEntry(thing);
        await Frames(1);
        var m0 = LevelDocument.MatrixOf(record);
        float s0 = LevelDocument.ScaleOf(m0);
        var centre = view.ToScreen(m0.Translation) ?? new Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
        float ShownScale() => world.Items.Where(i => ReferenceEquals(i.Tag, thing)).Select(i => LevelDocument.ScaleOf(i.World)).DefaultIfEmpty(0).Max();

        // 1. S: the pointer from 80 px to 160 px away — twice as big, the point stays, the view's model with it
        var tool = _window.StartScale(centre + new Point(80, 0));
        tool?.PointerMoved(centre + new Point(160, 0), KeyModifiers.None);
        bool previewed = MathF.Abs(ShownScale() / s0 - 2f) < 0.01f;
        view.EndTool(true);
        var m1 = LevelDocument.MatrixOf(record);
        float grew = LevelDocument.ScaleOf(m1) / s0;
        Check("S: указатель вдвое дальше — предмет вдвое больше, в виде тоже",
            tool != null && previewed && MathF.Abs(grew - 2f) < 0.01f && m1.Translation == m0.Translation && MathF.Abs(ShownScale() / s0 - 2f) < 0.01f &&
            doc.Edits == edits + 1 && doc.UndoText?.StartsWith("Масштаб") == true && _window.StatusText.Contains('%'),
            $"«{thing.Name}»: стало ×{grew:0.000}, в виде ×{ShownScale() / s0:0.000} (на ходу: {previewed}); правок {doc.Edits - edits}; «{doc.UndoText}»; " +
            $"строка: {_window.StatusText}");

        // 2. Ctrl: steps of 10 %; Esc (cancel) leaves it as it was
        var stepped = _window.StartScale(centre + new Point(100, 0));
        stepped?.PointerMoved(centre + new Point(133, 0), KeyModifiers.Control);
        float shownStep = stepped?.Scale ?? 0;
        view.EndTool(false);
        var m2 = LevelDocument.MatrixOf(record);
        Check("Ctrl — шаг 10 %, отмена — как было", stepped != null && MathF.Abs(shownStep - 2.7f) < 0.001f && m2 == m1 && doc.Edits == edits + 1,
            $"с Ctrl: {shownStep * 100:0.#} % (ждём 270 %), после отмены ×{LevelDocument.ScaleOf(m2) / s0:0.000}");

        // 3. the field «Масштаб, %»: 50 + Enter — half the model's size; 5000 — kept at the limit
        TextBox? Field() => _window.PropertyLines.OfType<Grid>().Select(g => g.Children.OfType<TextBox>().ToList()).FirstOrDefault(l => l.Count == 5)?[4];
        void Type(TextBox box, string text)
        {
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        }
        var field = Field();
        string shown = field?.Text ?? "";
        if (field != null)
            Type(field, "50");
        float half = LevelDocument.ScaleOf(LevelDocument.MatrixOf(record));
        string halfText = Field()?.Text ?? "";
        if (Field() is { } again)
            Type(again, "5000");
        float most = LevelDocument.ScaleOf(LevelDocument.MatrixOf(record));
        Check("поле «Масштаб, %»: 50 — вдвое меньше модели, 5000 — не больше 1000 %",
            field != null && field.IsVisible && shown == (MathF.Round(s0 * 200f, 1)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) &&
            MathF.Abs(half - 0.5f) < 0.001f && halfText == "50" && MathF.Abs(most - LevelDocument.MaxScale) < 0.001f &&
            LevelDocument.MatrixOf(record).Translation == m0.Translation && doc.Edits == edits + 3,
            $"поле было «{shown}», после 50 — ×{half:0.000} («{halfText}»), после 5000 — ×{most:0.000}; правок {doc.Edits - edits}; строка: {_window.StatusText}");

        // a picture for the guide: twice as big, chosen, the gizmo with its white circle
        _window.UndoEdit();
        _window.UndoEdit();
        _window.SelectEntry(thing);
        view.FrameSelection();
        await Task.Delay(400);
        await Frames(3);
        if (_window.Transform.GripOf(GizmoHandle.Scale) is { } rim)
            Raise(view, InputElement.PointerMovedEvent, rim, PointerUpdateKind.Other, KeyModifiers.None);
        await Frames(2);
        await WindowShot("window_scale.png");

        // 4. undo all: the room to the byte
        while (doc.Edits > edits && doc.CanUndo)
            _window.UndoEdit();
        await Frames(1);
        bool same = doc.Write().AsSpan().SequenceEqual(bytes);
        Check("Ctrl+Z до конца: комната до байта, предмет прежнего размера", same && MathF.Abs(ShownScale() - s0) < 0.001f,
            $"совпадает: {same}; в виде ×{ShownScale() / s0:0.000}");

        // 5. S, then Y: along the thing's own Y only (as Blender's S Y) — twice as tall, as wide as it was; the panel
        //    shows the sizes along the axes; Y again — evenly; undo — as it was (0.9.32)
        _window.SelectEntry(thing);
        await Frames(1);
        // the camera has moved since: the thing's point on the screen now
        var at = view.ToScreen(m0.Translation) ?? new Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
        var axisTool = _window.StartScale(at + new Point(80, 0));
        Press(view, PhysicalKey.Y, Key.Y);
        axisTool?.PointerMoved(at + new Point(160, 0), KeyModifiers.None);
        char along = axisTool?.Axis ?? '?';
        string toolText = axisTool?.Text ?? "";
        view.EndTool(true);
        await Frames(1);
        var ma = LevelDocument.MatrixOf(record);
        var axes = LevelDocument.AxisScales(ma) / s0;
        var shownAxes = world.Items.Where(i => ReferenceEquals(i.Tag, thing)).Select(i => LevelDocument.AxisScales(i.World)).DefaultIfEmpty(Vector3.Zero).First();
        string panel = _window.PropertyLines.OfType<TextBlock>().Select(t => t.Text ?? "").FirstOrDefault(t => t.StartsWith("По своим осям")) ?? "";
        Check("S, затем Y — вдвое выше вдоль своей оси Y, ширина и глубина те же (в виде тоже); в свойствах — размеры по осям",
            axisTool != null && along == 'Y' && toolText.Contains("вдоль оси Y") && MathF.Abs(axes.Y - 2f) < 0.01f && MathF.Abs(axes.X - 1f) < 0.001f &&
            MathF.Abs(axes.Z - 1f) < 0.001f && ma.Translation == m0.Translation && shownAxes.Y > shownAxes.X * 1.9f && panel.Contains("Y 2") &&
            doc.UndoText?.StartsWith("Масштаб") == true && _window.StatusText.Contains("Y 2"),
            $"ось «{along}»; по осям ×{axes.X:0.000} / ×{axes.Y:0.000} / ×{axes.Z:0.000}; в виде {shownAxes}; панель «{panel}»; строка: {_window.StatusText}");
        var evenTool = _window.StartScale(at + new Point(80, 0));
        Press(view, PhysicalKey.Y, Key.Y);
        Press(view, PhysicalKey.Y, Key.Y);
        char back = evenTool?.Axis ?? '?';
        view.EndTool(false);
        _window.UndoEdit();
        await Frames(1);
        bool undone = doc.Write().AsSpan().SequenceEqual(bytes);
        Check("Y ещё раз — снова равномерно; Ctrl+Z — комната до байта", back == '\0' && undone, $"ось после двух Y: «{(back == '\0' ? "равномерно" : back.ToString())}»; до байта: {undone}");
        _window.Select(null);
        view.ToCharacterCamera(animate: false);
        await Frames(2);
    }
}
