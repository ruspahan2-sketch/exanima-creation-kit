using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// Editing a level of the game (0.8.0): in exanima01 as the user would — choose, move (G, a drag), turn (R), delete,
/// add from the resource browser, undo and redo, save into a project of the self-test's folder, open again, F5.
/// </summary>
public sealed partial class SelfTest
{
    /// <summary>Templates of objdb.rdb with a plain model (the start room's loose things): one of them is added.</summary>
    private static readonly uint[] AddCandidates = [1159, 1008, 1057, 80, 59];

    private async Task EditChecks()
    {
        var view = _window.View;
        var world = _window.World;
        var level = _window.OpenedLevel;
        var doc = _window.Document;
        var game = _window.Game;
        Check("уровень игры открыт для правки", level != null && doc != null && !doc.Dirty && doc.Edits == 0 && LevelView.SamePath(doc.Source, StoryStart.Level),
            doc == null ? "документа нет" : $"{doc.Source}: обстановки {doc.Placements.Count()}, объектов базы {doc.Instances.Count}");
        if (level == null || doc == null || game == null)
            return;
        var original = game.Read(StoryStart.Level);
        var projectDir = Path.Combine(_dir, $"project_{DateTime.Now:HHmmss}");
        var project = EckProject.Create(projectDir, "Самопроверка", game.Install);
        _window.UseProject(project);
        view.ToCharacterCamera(animate: false);
        await Frames(2);

        // 1. a piece of furniture near the start point whose middle the pointer hits — big enough to be told apart in a
        //    picture of the game (the project of this run is the one checked in the game)
        var near = ShownNearStart(world, view, t => t is RfcPlacement, minSize: 30).ToList();
        if (near.Count < 2)
        {
            Check("обстановка у точки старта видна и выбирается", false, $"найдено {near.Count}");
            return;
        }
        var (item, at) = near[0];
        var placement = (RfcPlacement)item.Tag!;
        _window.Select(item);
        var boxes = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();
        // X, Y, Z, turn and (0.9.5) scale; Move, Turn, Scale, Copy, Delete
        Check("выбранная обстановка правится: поля места, поворота и масштаба, кнопки", _window.SelectedRecord == placement && boxes.Count == 5 &&
                                                                          boxes.All(b => b.IsVisible) &&
                                                                          _window.PropertyLines.OfType<WrapPanel>().Any(w => w.Children.OfType<Button>().Count() >= 5),
            $"«{placement.Name.Text}» в ({placement.Position.X:0}, {placement.Position.Y:0}, {placement.Position.Z:0}); полей {boxes.Count}: " +
            string.Join(", ", boxes.Select(b => b.Text)));

        // 2. G: the pointer 60 px to the right — the object goes along the floor, the height stays
        var before = placement.Position;
        var move = _window.StartMove(at);
        move?.PointerMoved(at + new Point(60, 0), KeyModifiers.None);
        bool overlay = view.Tool == move && move != null;
        await Frames(2);
        await WindowShot("window_edit_move.png");
        view.EndTool(true);
        var after = placement.Position;
        var itemAt = item.World.Translation;
        // (the ground of exanima01 is not a table: what stands on it follows its small ups and downs, 0.9.70)
        float ups = _window.GroundShown is { } land ? (land.HeightAt(after.X, after.Z) ?? 0) - (land.HeightAt(before.X, before.Z) ?? 0) : 0;
        Check("G: объект едет за мышью по полу", overlay && doc.Edits == 1 && doc.Dirty && Vector3.Distance(before, after) > 5 &&
                                                 MathF.Abs(after.Y - before.Y - ups) < 0.05f && Vector3.Distance(itemAt, after) < 0.01f,
            $"сдвиг ({after.X - before.X:0.#}, {after.Y - before.Y:0.#}, {after.Z - before.Z:0.#}) см, модель в виде там же: {Vector3.Distance(itemAt, after) < 0.01f}; " +
            $"правок {doc.Edits}, отменить: {doc.UndoText}");

        // X locks the axis, Ctrl moves by 10 cm
        before = placement.Position;
        move = _window.StartMove(at);
        view.ToolKey(new KeyEventArgs { Key = Key.X });
        move?.PointerMoved(at + new Point(47, 33), KeyModifiers.Control);
        view.EndTool(true);
        var d = placement.Position - before;
        Check("G, X, Ctrl: только по оси X и шагами по 10 см", MathF.Abs(d.Y) < 0.01f && MathF.Abs(d.Z) < 0.01f && MathF.Abs(d.X) >= 10 &&
                                                              MathF.Abs(d.X / 10 - MathF.Round(d.X / 10)) < 0.01f && doc.Edits == 2,
            $"сдвиг ({d.X:0.##}, {d.Y:0.##}, {d.Z:0.##}) см");

        // the right button (here: cancel) puts it back and changes nothing
        before = placement.Position;
        move = _window.StartMove(at);
        move?.PointerMoved(at + new Point(-80, 25), KeyModifiers.None);
        bool moved = Vector3.Distance(placement.Position, before) > 5;
        view.EndTool(false);
        Check("отмена движения возвращает объект", moved && placement.Position == before && item.World.Translation == before && doc.Edits == 2,
            $"во время движения сдвинут: {moved}; после отмены на месте: {placement.Position == before}");

        // 3. R: the pointer a quarter round the object on the screen — the object turns the same way on the screen
        var pivot = placement.LocalMatrix.Translation;
        var centre = view.ToScreen(pivot) ?? at;
        var yaw0 = RotateTool.YawDegrees(placement.LocalMatrix);
        var axis0 = ScreenAngle(view, pivot, placement.LocalMatrix, centre);
        var turn = _window.StartRotate(centre + new Point(80, 0));
        turn?.PointerMoved(centre + new Point(56, 56), KeyModifiers.None);
        turn?.PointerMoved(centre + new Point(0, 80), KeyModifiers.Control);
        view.EndTool(true);
        var yaw1 = RotateTool.YawDegrees(placement.LocalMatrix);
        var axis1 = ScreenAngle(view, pivot, placement.LocalMatrix, centre);
        double turned = Wrap(yaw1 - yaw0), onScreen = Wrap(axis1 - axis0);
        Check("R: поворот за мышью, Ctrl — по 15°", MathF.Abs(MathF.Abs((float)turned) - 90) < 0.6f && onScreen > 30 && doc.Edits == 3 &&
                                                   Vector3.Distance(placement.LocalMatrix.Translation, pivot) < 0.01f,
            $"угол {yaw0:0.#}° → {yaw1:0.#}° ({turned:0.#}°), на экране ось повернулась на {onScreen:0}° (мышь — на 90° по часовой)");

        // 4. a drag with the left button on another object: it is chosen and goes with the pointer
        var (other, otherAt) = near[1];
        var otherRecord = other.Tag is LevelObject lo ? lo.Instance : other.Tag!;
        var otherBefore = LevelDocument.MatrixOf(otherRecord).Translation;
        var drag = view.LeftDrag?.Invoke(otherAt);
        bool chosen = drag is MoveTool { ConfirmOnRelease: true } && _window.Selected == other;
        if (drag != null)
        {
            view.StartTool(drag);
            ((MoveTool)drag).PointerMoved(otherAt + new Point(0, -40), KeyModifiers.None);
            view.EndTool(true);
        }
        var otherAfter = LevelDocument.MatrixOf(otherRecord).Translation;
        Check("перетаскивание левой кнопкой: объект выбирается и едет", chosen && Vector3.Distance(otherBefore, otherAfter) > 5 && doc.Edits == 4,
            $"выбран: {chosen}; сдвиг {Vector3.Distance(otherBefore, otherAfter):0} см; правок {doc.Edits}");

        // 5. delete an object of the level's database near the start
        var victim = (ShownNearStart(world, view, t => t is LevelObject { HasModel: true }, minSize: 25).FirstOrDefault().Item
                      ?? ShownNearStart(world, view, t => t is LevelObject { HasModel: true }).FirstOrDefault().Item);
        int instances = doc.Instances.Count;
        LevelObject? removed = victim?.Tag as LevelObject;
        if (victim != null)
        {
            _window.Select(victim);
            _window.DeleteSelected();
        }
        await Frames(1);
        Check("Del: объект уровня удалён из уровня, вида и списка", removed != null && doc.Instances.Count == instances - 1 &&
                                                                    !world.Items.Any(i => i.Tag == removed) && !_window.LevelRows.ContainsKey(removed) &&
                                                                    _window.Selected == null && doc.Edits == 5,
            removed == null ? "рядом со стартом нет объекта с моделью" : $"«{removed.Label}» в ({removed.Position.X:0}, {removed.Position.Y:0}, {removed.Position.Z:0}): объектов базы {instances} → {doc.Instances.Count}");

        // 6. add a model from the resource browser, as the user does: its preview, «Добавить в уровень»
        var globals = _window.Globals!;
        var used = level.Objects.Select(o => o.Model).Where(m => m != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var model = AddCandidates.Select(id => globals.Database.Model(id)).FirstOrDefault(m => !string.IsNullOrEmpty(m) && !used.Contains(m!))
                    ?? globals.Database.Model(AddCandidates[0]);
        var asset = await Preview(LevelObjects.Library, null, model!, a => string.Equals(a.Path.Entry, model, StringComparison.OrdinalIgnoreCase));
        var button = _window.Preview.AddToLevelButton;
        bool visible = asset != null && button.IsVisible;
        instances = doc.Instances.Count;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => doc.Instances.Count == instances + 1, 20);
        var added = doc.Instances.Count == instances + 1 ? doc.Instances[^1] : null;
        var addedEntry = _window.SelectedEntry as LevelObject;
        await Until(() => addedEntry != null && world.Items.Any(i => i.Tag == addedEntry), 20);
        await Frames(2);
        var addedItem = world.Items.FirstOrDefault(i => i.Tag == addedEntry);
        var (amin, amax) = addedItem?.WorldBounds ?? default;
        var floor = view.PickAt(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2))?.Point.Y ?? 0;
        Check("«Добавить в уровень» из ресурсов: новый объект базы в середине вида, выбран", visible && added != null &&
                                                                                         addedEntry?.Instance == added && _window.Selected?.Tag == addedEntry &&
                                                                                         _window.LevelRows.ContainsKey(addedEntry!) && doc.Edits == 6,
            $"модель {model}: кнопка видна {visible}; добавлен {(added != null ? $"шаблон {added.TemplateId} в ({added.Position.X:0}, {added.Position.Y:0}, {added.Position.Z:0})" : "нет")}; " +
            $"«{addedEntry?.Label}», в виде {addedItem != null}");
        Check("новый предмет лежит на полу, а не торчит из него", addedItem != null && amax.Y - amin.Y < 40 && amin.Y > -10 && amin.Y < 15,
            $"низ {amin.Y:0.#}, верх {amax.Y:0.#} см, размер {(amax - amin).X:0} × {(amax - amin).Y:0} × {(amax - amin).Z:0}; пол в середине вида на {floor:0.#}");
        await WindowShot("window_edit.png");

        // furniture of Objlib, and the game's rule: no TorchA02 of the level's own in exanima01
        int placements = doc.Placements.Count();
        var holder = _window.AddToLevel(new AssetPath(LevelScene.Library, StartRoomLevel.HolderName), StoryStart.Player + new Vector3(120, 0, 120));
        await Until(() => doc.Placements.Count() == placements + 1, 20);
        var torch = _window.AddToLevel(StartRoom.StartTorchModel, StoryStart.Player + new Vector3(-120, 0, 120));
        await Frames(1);
        Check("обстановка Objlib добавляется, TorchA02 в exanima01 — нет", holder == null && torch != null && doc.Placements.Count() == placements + 1 &&
                                                                         doc.Edits == 7,
            $"держатель: {holder ?? "добавлен"}; факел TorchA02: {torch ?? "добавлен (ошибка)"}");

        // 7. undo everything: the level is the game's again, byte for byte; redo brings it all back
        int edits = doc.Edits;
        while (doc.CanUndo)
            _window.UndoEdit();
        bool same = doc.Write().AsSpan().SequenceEqual(original);
        await Until(() => removed != null && world.Items.Any(i => i.Tag == removed), 20);
        bool back = removed != null && world.Items.Any(i => i.Tag == removed) && !world.Items.Any(i => i.Tag == addedEntry) &&
                    placement.Position == near[0].Item.World.Translation;
        Check("Ctrl+Z до конца: уровень снова как в игре, байт в байт", same && back && !doc.Dirty && level.Placements.Count == placements,
            $"правок отменено {edits}; файл {(same ? "совпадает" : "отличается")}; удалённый объект вернулся в вид: {back}");
        while (doc.CanRedo)
            _window.RedoEdit();
        Check("Ctrl+Shift+Z: правки вернулись", doc.Edits == edits && doc.Dirty && doc.Instances.Count == instances + 1,
            $"правок {doc.Edits} из {edits}");

        // 8. Ctrl+S: into the project (levels/, the game untouched); F5 offers the first level with the edits
        bool saved = _window.SaveLevel();
        var entry = project.FindLevel(StoryStart.Level);
        var file = entry != null ? project.LevelPath(entry) : null;
        bool onDisk = file != null && File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(doc.Write());
        bool gameSame = game.Read(StoryStart.Level).AsSpan().SequenceEqual(original);
        Check("Ctrl+S: уровень в проекте, игра не тронута", saved && onDisk && !doc.Dirty && gameSame && !_window.Title!.Contains('*'),
            $"{file}; совпадает с правкой: {onDisk}; файл игры прежний: {gameSame}; заголовок «{_window.Title}»");
        var built = _window.EditedLevels();
        if (_window.RunTestCopy() is { } dialog)
        {
            await Task.Delay(300);
            var radios = LaunchPlaces(dialog);
            var texts = radios.Select(r => (r.Content as TextBlock)?.Text ?? "").ToList();
            Check("F5 предлагает первый уровень с вашими правками; есть «Открытый уровень» — где стоит персонаж и под центром вида",
                radios.Count == 6 && radios[2].IsChecked == true && texts[2].Contains("правками") &&
                texts[3] == "Открытый уровень «exanima01» — где стоит персонаж" && texts[4] == "Открытый уровень «exanima01» — под центром 3D-вида" &&
                built.Count == 1 && LevelView.SamePath(built[0].Target, StoryStart.Level),
                $"{string.Join("; ", texts)}; выбран {radios.FindIndex(r => r.IsChecked == true) + 1}-й; в копию: {string.Join(", ", built.Select(b => $"{b.Target} ← {b.SceneFile}"))}");
            PlainShot(dialog, "playtest_edited.png");
            dialog.Close();
        }

        // 9. opened again, the level comes from the project with the edits
        int savedPlacements = doc.Placements.Count(), savedInstances = doc.Instances.Count;
        int movedIndex = doc.IndexOf(placement);
        var movedTo = placement.Position;
        _window.OpenLevel(StoryStart.Level);
        bool loaded = await WaitLevel(240);
        var reopened = _window.Document;
        var again = reopened?.Placements.ElementAtOrDefault(movedIndex);
        _window.Select(null);
        view.ToCharacterCamera(animate: false);
        await Task.Delay(300);
        await Shot("level_edited_character.png");
        Check("открыт снова — из проекта, с правками", loaded && _window.OpenedLevel?.EditedFile != null && reopened != null && !reopened.Dirty &&
                                                       reopened.Placements.Count() == savedPlacements && reopened.Instances.Count == savedInstances &&
                                                       again != null && Vector3.Distance(again.Position, movedTo) < 0.01f,
            $"файл {_window.OpenedLevel?.EditedFile}; обстановки {reopened?.Placements.Count()}, объектов {reopened?.Instances.Count}; " +
            $"сдвинутая «{again?.Name.Text}» в ({again?.Position.X:0}, {again?.Position.Y:0}, {again?.Position.Z:0})");
        await DoorwayDoorCheck();
        // two editors on one project (0.9.41)
        await CollabChecks();
    }

    /// <summary>
    /// 0.9.8: the brush turns a doorway with a door of exanima01 into a wall — the door goes in the same edit; one Ctrl+Z
    /// brings both back.
    /// </summary>
    private async Task DoorwayDoorCheck()
    {
        if (_window.Document is not { Grid: { } grid } doc)
            return;
        // the door in a doorway nearest the start point
        var door = doc.Instances
            .Select(i => (Inst: i, At: Eck.Core.Levels.GridBrush.DoorwayOf(grid, i.LocalMatrix)))
            .Where(x => x.At is var (c, r, s) && ((grid.Walls[r * grid.Width + c] >> (4 * s)) & 0xF) == 0xB &&
                        _window.DoorsLeftWithoutDoorway(grid, Eck.Core.Levels.GridState.Of(grid), WithWall(grid, c, r, s)).Contains(x.Inst))
            .OrderBy(x => Vector3.Distance(x.Inst.LocalMatrix.Translation, StoryStart.Player))
            .FirstOrDefault();
        if (door.At is not var (dc, dr, ds))
        {
            Check("кисть: дверь уходит вместе с проёмом", false, "в exanima01 не нашлось двери в проёме");
            return;
        }
        int instances = doc.Instances.Count, edits = doc.Edits;
        _window.SetBrush(true);
        _window.SetBrushMode(BrushMode.Doorway);
        var centre = grid.CellCentre(dc, dr);
        var offset = ds switch { 0 => new Vector2(0, -280), 1 => new Vector2(-280, 0), 2 => new Vector2(0, 280), _ => new Vector2(280, 0) };
        if (_window.Paint is { } paint)
        {
            paint.Begin(erase: true);
            paint.At(new Vector3(centre.X + offset.X, 0, centre.Y + offset.Y));
            paint.End(keep: true);
        }
        uint side = (grid.Walls[dr * grid.Width + dc] >> (4 * ds)) & 0xF;
        int afterStroke = doc.Instances.Count;
        bool gone = !doc.Instances.Contains(door.Inst) && afterStroke == instances - 1 && side == 7 && doc.Edits == edits + 1;
        string text = doc.UndoText ?? "";
        _window.UndoEdit();
        uint sideBack = (grid.Walls[dr * grid.Width + dc] >> (4 * ds)) & 0xF;
        bool back = doc.Instances.Contains(door.Inst) && doc.Instances.Count == instances && sideBack == 0xB && doc.Edits == edits;
        _window.SetBrush(false);
        Check("кисть: проём с дверью стал стеной — дверь убрана той же правкой, Ctrl+Z вернул обе", gone && back &&
                                                                                                   text.Contains("1 дверь из проёма убрана"),
            $"дверь в клетке ({dc}, {dr}), сторона {ds}; после мазка: сторона {side:X}, объектов {afterStroke} (было {instances}), " +
            $"«{text}»; после отмены: сторона {sideBack:X}, дверь на месте {doc.Instances.Contains(door.Inst)}");
        await Frames(2);

        static Eck.Core.Levels.GridState WithWall(RfcGridChunk g, int c, int r, int s)
        {
            var st = Eck.Core.Levels.GridState.Of(g);
            st.Walls[r * g.Width + c] = (st.Walls[r * g.Width + c] & ~(0xFu << (4 * s))) | (7u << (4 * s));
            return st;
        }
    }

    /// <summary>Models of the level near the start point whose middle the pointer hits on the screen, nearest first.</summary>
    private static IEnumerable<(RenderItem Item, Point At)> ShownNearStart(RenderWorld world, SceneViewport view, Func<object?, bool> what,
        float minSize = 0)
    {
        foreach (var i in world.Items.Where(i => what(i.Tag))
                     .OrderBy(i => Vector3.Distance(i.World.Translation, StoryStart.Player)).Take(80))
        {
            var (min, max) = i.WorldBounds;
            if (MathF.Max(max.X - min.X, max.Z - min.Z) < minSize || max.Y - min.Y < minSize)
                continue;
            if (view.ToScreen((min + max) / 2) is not { } p || p.X < 20 || p.Y < 20 || p.X > view.Bounds.Width - 20 || p.Y > view.Bounds.Height - 20)
                continue;
            if (view.PickAt(p)?.Item == i)
                yield return (i, p);
        }
    }

    /// <summary>The screen angle (degrees, clockwise) of an object's X axis round its point.</summary>
    private static double ScreenAngle(SceneViewport view, Vector3 pivot, Matrix4x4 m, Point centre)
    {
        var axis = new Vector3(m.M11, 0, m.M13);
        if (axis.LengthSquared() < 1e-6f)
            return 0;
        var q = view.ToScreen(pivot + Vector3.Normalize(axis) * 50f) ?? centre;
        return Math.Atan2(q.Y - centre.Y, q.X - centre.X) * 180 / Math.PI;
    }

    private static double Wrap(double degrees)
    {
        while (degrees > 180) degrees -= 360;
        while (degrees < -180) degrees += 360;
        return degrees;
    }
}
