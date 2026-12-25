using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The level's lights in the start room (0.9.4): «Правка → Добавить свет» makes a light (and the room's nodes chunk),
/// a click on its mark chooses it, G moves it, the colour field and the values change it, Shift+D copies, Del removes;
/// undo brings the room back to the byte.
/// </summary>
public sealed partial class SelfTest
{
    /// <summary>The text of a light's row in the level's list.</summary>
    private string RowText(RfcNode light) =>
        _window.LevelRows.TryGetValue(light, out var row) ? row.Text : "";

    private async Task LightChecks()
    {
        var view = _window.View;
        var world = _window.World;
        if (!_window.StartRoomOpen || _window.Document is not { Grid: { } grid } doc)
        {
            Check("свет уровня", false, "стартовая комната не открыта");
            return;
        }
        var bytes = doc.Write();
        int edits = doc.Edits, shownBefore = world.Lights.Count;
        const int c0 = StartRoomLevel.FirstColumn, r0 = StartRoomLevel.FirstRow;
        var a = grid.CellCentre(c0, r0);
        var b = grid.CellCentre(c0 + 2, r0 + 2);
        view.Frame(new Vector3(a.X, 0, a.Y), new Vector3(b.X, 300, b.Y), animate: false);
        view.LookFrom(Eck.Editor.View.ViewSide.Top, animate: false); // the shot below must not catch the turn half done
        await Frames(2);

        // 1. a new light over the far middle cell: chosen, shown, listed, its properties
        var far = grid.CellCentre(c0 + 1, r0);
        var light = _window.AddLight(new Vector3(far.X, 0, far.Y));
        var lamp = world.Lights.FirstOrDefault(l => ReferenceEquals(l.Tag, light));
        var fields = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();
        int visibleFields = fields.Count(f => f.IsVisible);
        Check("«Добавить свет»: свет в комнате, выбран, в списке, значок и свойства",
            light != null && doc.Lights.Count == 1 && lamp != null && world.Lights.Count == shownBefore + 1 &&
            ReferenceEquals(_window.SelectedEntry, light) && _window.LevelRows.ContainsKey(light) && world.Lines.Count > 5 &&
            fields.Any(f => f.Text == "#FFE6CC") && doc.UndoText == "Добавить свет",
            $"светов в документе {doc.Lights.Count}, в виде {world.Lights.Count} (было {shownBefore}), линий значков {world.Lines.Count}, " +
            $"полей {visibleFields} из {fields.Count}: {string.Join(", ", fields.Where(f => f.IsVisible).Select(f => f.Text))}; «{doc.UndoText}»");
        if (light == null || lamp == null)
            return;

        // 2. a click on its mark chooses it; a click away does not
        _window.Select(null);
        var mark = view.ToScreen(lamp.Position) ?? default;
        bool away = _window.LightAt(mark + new Point(120, 0)) == null;
        bool picked = view.PickOverlay?.Invoke(mark, KeyModifiers.None) == true && ReferenceEquals(_window.SelectedEntry, light);
        Check("щелчок по значку выбирает свет", picked && away, $"значок в ({mark.X:0}, {mark.Y:0}), выбран: {picked}, мимо — ничего: {away}");

        // 3. G: it goes with the pointer (towards the middle of the room: a light in a wall is shadowed by it), the view's light with it
        var before = light.LocalMatrix.Translation;
        var middle = grid.CellCentre(c0 + 1, r0 + 1);
        var towards = view.ToScreen(new Vector3(middle.X, 300, middle.Y)) ?? mark;
        var step = towards - mark;
        double length = Math.Max(1, Math.Sqrt(step.X * step.X + step.Y * step.Y));
        var move = _window.StartMove(mark);
        move?.PointerMoved(mark + step * (60 / length), KeyModifiers.None);
        view.EndTool(true);
        var after = light.LocalMatrix.Translation;
        Check("G: свет едет за мышью, свет в виде — с ним", move != null && Vector3.Distance(before, after) > 20 && MathF.Abs(after.Y - before.Y) < 0.01f &&
                                                           Vector3.Distance(lamp.Position, after) < 0.01f && doc.Edits == edits + 2,
            $"сдвиг ({after.X - before.X:0}, {after.Y - before.Y:0}, {after.Z - before.Z:0}) см; правок {doc.Edits - edits}");
        bool inside = after.Z > grid.CellCentre(c0, r0).Y - 200;

        // 4. colour by the field (as typed, Enter), intensity and range by the values
        var hex = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).FirstOrDefault(f => f.Text?.StartsWith('#') == true);
        if (hex != null)
        {
            hex.Text = "#FF261A";
            hex.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        }
        _window.SetLightValues(light, null, 4f, 1500f, "Сила света");
        var (srgb, intensity, range) = LevelLight.ValuesOf(light);
        Check("цвет из поля, сила и дальность — правки, свет в виде красный", hex != null && MathF.Abs(srgb.X - 1f) < 0.01f && srgb.Y < 0.2f &&
                                                                              intensity == 4f && range == 1500f && light.Radius == 1500f &&
                                                                              lamp.Color.X > 0.9f && lamp.Color.Y < 0.05f && lamp.Range == 1500f &&
                                                                              doc.Edits == edits + 4 && inside && RowText(light).Contains("сила 4"),
            $"цвет {MainWindow.Hex(srgb)}, сила {intensity}, дальность {range}; в виде цвет ({lamp.Color.X:0.00}, {lamp.Color.Y:0.00}, {lamp.Color.Z:0.00}), " +
            $"дальность {lamp.Range}; правок {doc.Edits - edits}; строка списка «{RowText(light)}»");
        _window.SelectEntry(light);
        await Frames(3);
        await WindowShot("window_light_top.png");
        _window.Select(null);
        view.ToCharacterCamera(animate: false);
        await Frames(3);
        await WindowShot("window_lights.png");

        // 5. Shift+D and Del
        _window.SelectEntry(light);
        var copy = _window.DuplicateSelected(move: false) as RfcNode;
        bool copied = copy != null && doc.Lights.Count == 2 && world.Lights.Count == shownBefore + 2 && ReferenceEquals(_window.SelectedEntry, copy) &&
                      LevelLight.ValuesOf(copy) == LevelLight.ValuesOf(light);
        _window.DeleteSelected();
        bool removed = doc.Lights.Count == 1 && world.Lights.Count == shownBefore + 1 && !world.Lights.Any(l => ReferenceEquals(l.Tag, copy));
        Check("Shift+D — копия света, Del — удалить", copied && removed, $"копия: {copied}, удалена: {removed}, светов {doc.Lights.Count}");

        // 6. undo all: the room to the byte, no nodes chunk, the view's lights as before
        while (doc.Edits > edits)
            _window.UndoEdit();
        bool same = doc.Write().AsSpan().SequenceEqual(bytes);
        Check("Ctrl+Z до конца: комната до байта, своего света нет", same && doc.Lights.Count == 0 && world.Lights.Count == shownBefore &&
                                                                    !doc.File.Chunks.Any(c => c.Type == RfcChunkTypes.Nodes),
            $"совпадает: {same}, светов {doc.Lights.Count}, в виде {world.Lights.Count}");
        _window.Select(null);
        await Frames(2);
    }
}
