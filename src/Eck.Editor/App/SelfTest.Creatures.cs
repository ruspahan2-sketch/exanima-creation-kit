using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// Editing the creatures of a level (0.9.0), in exanima01 opened again from the self-test's project: a zombie chosen,
/// Num . to it, moved with G and turned with R by the real mouse and keyboard (its body goes along), copied (Shift+D)
/// and the copy deleted, a lying body moved by its fields (its bones go along), a new zombie added in the middle of
/// the character's view; undo to the byte, redo, save into the project (that project is the one checked in the game).
/// </summary>
public sealed partial class SelfTest
{
    private async Task CreatureEditChecks()
    {
        var view = _window.View;
        var world = _window.World;
        var level = _window.OpenedLevel;
        var doc = _window.Document;
        Check("существа уровня открыты для правки", level != null && doc is { CreaturesEditable: true } && level.Markers.Count == doc.Creatures.Count &&
                                                    level.Markers.All(m => m.Record != null && doc.Contains(m.Record)),
            $"существ в списке {level?.Markers.Count}, записей {doc?.Creatures.Count}, правятся {doc?.CreaturesEditable}");
        if (level == null || doc is not { CreaturesEditable: true } || _hwnd == 0)
            return;
        var before = doc.Write();
        int markers = level.Markers.Count, creatures = doc.Creatures.Count, edits0 = doc.Edits;
        var zombie = level.Markers.FirstOrDefault(m => m.Creature.Name == "Zombie01" && m.Record is { HasPose: false });
        var parts = world.Items.Where(i => ReferenceEquals(i.Tag, zombie)).ToList();
        if (zombie?.Record is not { } record || parts.Count == 0)
        {
            Check("зомби уровня виден и выбирается", false, zombie == null ? "Zombie01 нет" : "тела нет");
            return;
        }
        var origin = record.Matrix;
        // each part of the body in the frame of its record: that must not change, whatever the record does
        var rels = new Dictionary<RenderItem, Matrix4x4>(ReferenceEqualityComparer.Instance);
        foreach (var p in parts)
            rels[p] = Rel(p, origin);
        Matrix4x4 Rel0(RenderItem p) => rels[p];

        // 1. chosen: the same fields and buttons as an object
        _window.Select(parts[0]);
        view.Focus();
        await Frames(2);
        var boxes = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();
        var notes = _window.PropertyLines.OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        // a creature has no scale: its field is hidden and there is no «Масштаб» button
        Check("выбранное существо правится: поля места и поворота, кнопки", _window.SelectedRecord == record && boxes.Count(b => b.IsVisible) == 4 &&
                                                                         _window.PropertyLines.OfType<WrapPanel>().Any(w => w.Children.OfType<Button>().Count() == 4) &&
                                                                         notes.Any(n => n.StartsWith("Существо уровня")),
            $"«{zombie.Title}» в ({record.Position.X:0}, {record.Position.Z:0}); поля: {string.Join(", ", boxes.Select(b => b.Text))}");

        // 2. Num . brings the camera to it
        await KeyPress(VkDecimal, ScanNumDot);
        await Task.Delay(500);
        await Frames(2);
        Check("Num . — камера к выбранному существу (сообщения Windows)",
            view.FreeCamera && Vector3.Distance(view.Camera.Pivot, record.Position + new Vector3(0, 95, 0)) < 60 && view.Camera.Distance < 700,
            $"центр вида в {Vector3.Distance(view.Camera.Pivot, record.Position):F0} см от ног, до него {view.Camera.Distance:F0}");

        // 3. G and the pointer 60 px right: the record and the whole body go
        var at = view.ToScreen(record.Position + new Vector3(0, 100, 0)) ?? new Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
        var start = record.Position;
        await Mouse(WmMouseMove, view, at);
        await KeyPress(VkG, ScanG);
        bool moving = view.Tool is MoveTool;
        await Mouse(WmMouseMove, view, at);
        for (int i = 1; i <= 6; i++)
            await Mouse(WmMouseMove, view, at + new Point(i * 10, 0));
        await Mouse(WmLeftDown, view, at + new Point(60, 0), MkLeft);
        await Mouse(WmLeftUp, view, at + new Point(60, 0));
        var moved = record.Position;
        Check("G и мышь двигают существо, тело идёт с ним (сообщения Windows)",
            moving && view.Tool == null && Vector3.Distance(start, moved) > 20 && MathF.Abs(moved.Y - start.Y) < 0.01f && doc.Edits == edits0 + 1 &&
            parts.All(p => Same(Rel(p, record.Matrix), Rel0(p))),
            $"({start.X:0}, {start.Z:0}) → ({moved.X:0}, {moved.Z:0}); частей тела {parts.Count}, все на месте относительно записи: " +
            $"{parts.All(p => Same(Rel(p, record.Matrix), Rel0(p)))}; правок {doc.Edits - edits0}");
        await Shot("creature_move.png");

        // 4. R and a quarter turn of the pointer round it
        await Frames(2);
        if (view.ToScreen(record.Position) is { } pivot)
        {
            float yaw = RotateTool.YawDegrees(record.Matrix);
            var p0 = pivot + new Point(80, 0);
            using var moves = new MoveLog(view, _pointer);
            await Mouse(WmMouseMove, view, p0);
            await KeyPress(VkR, ScanR);
            bool turning = view.Tool is RotateTool;
            await Mouse(WmMouseMove, view, p0);
            for (int i = 1; i <= 6; i++)
            {
                double a = i * 15 * Math.PI / 180;
                await Mouse(WmMouseMove, view, pivot + new Point(80 * Math.Cos(a), 80 * Math.Sin(a)));
            }
            var p1 = pivot + new Point(0, 80);
            await Mouse(WmLeftDown, view, p1, MkLeft);
            await Mouse(WmLeftUp, view, p1);
            double turned = Wrap(RotateTool.YawDegrees(record.Matrix) - yaw);
            Check("R и мышь поворачивают существо вместе с телом (сообщения Windows)",
                turning && Math.Abs(Math.Abs(turned) - 90) < 8 && doc.Edits == edits0 + 2 && parts.All(p => Same(Rel(p, record.Matrix), Rel0(p))),
                $"поворот {turned:F1}° (ждём ±90°), запись {record.Yaw * 180 / MathF.PI:F1}°; правок {doc.Edits - edits0}; " +
                $"инструмент {(turning ? "запущен" : "не запущен")}; выбрано {_window.SelectedRecord?.GetType().Name ?? "ничего"}; ось на экране {pivot}; " +
                $"движения мыши ({moves.All.Count}, ждём 8): {string.Join(" ", moves.All.Take(16))}");
        }

        // 5. Shift+D: a copy goes with the pointer; a click leaves it; it gets a body of its own
        var q = view.ToScreen(record.Position + new Vector3(0, 100, 0)) ?? at;
        await Mouse(WmMouseMove, view, q);
        _window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.D, KeyModifiers = KeyModifiers.Shift, Source = view });
        await Frames(1);
        var copy = _window.SelectedRecord as RfcCreature;
        bool copyMoving = view.Tool is MoveTool;
        await Mouse(WmMouseMove, view, q);
        for (int i = 1; i <= 8; i++)
            await Mouse(WmMouseMove, view, q - new Point(i * 10, 0));
        await Mouse(WmLeftDown, view, q - new Point(80, 0), MkLeft);
        await Mouse(WmLeftUp, view, q - new Point(80, 0));
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(2);
        var copyMarker = level.Markers.FirstOrDefault(m => copy != null && m.Record == copy);
        var copyParts = world.Items.Where(i => copyMarker != null && ReferenceEquals(i.Tag, copyMarker)).ToList();
        Check("Shift+D: копия существа со своим телом, едет за мышью", copy != null && copy != record && copy.Id != record.Id && doc.CharacterOf(copy)!.AsSpan().SequenceEqual(doc.CharacterOf(record)) && copyMoving &&
                                                                     doc.Creatures.Count == creatures + 1 && level.Markers.Count == markers + 1 &&
                                                                     Vector3.Distance(copy.Position, record.Position) > 20 && copyParts.Count == parts.Count &&
                                                                     copyParts.All(p => parts.Any(o => Same(Rel(p, copy.Matrix), Rel0(o)))) &&
                                                                     copyMarker != null && _window.LevelRows.ContainsKey(copyMarker),
            $"копия {(copy != null ? $"в ({copy.Position.X:0}, {copy.Position.Z:0})" : "нет")}; частей {copyParts.Count} из {parts.Count}; " +
            $"существ {doc.Creatures.Count}");
        await Shot("creature_copy.png");

        // 6. Delete takes the copy away: the record and its body
        await KeyPress(VkDelete, ScanNumDot | Extended);
        await Frames(1);
        Check("Delete убирает копию: запись и тело (сообщения Windows)", copy != null && !doc.Contains(copy) && doc.Creatures.Count == creatures &&
                                                                        level.Markers.Count == markers && !world.Items.Any(i => copyMarker != null && ReferenceEquals(i.Tag, copyMarker)),
            $"существ {doc.Creatures.Count}, в списке {level.Markers.Count}");

        // 7. a new zombie in the middle of the character's view, facing the camera
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        var templates = _window.CreatureTemplates();
        var zombieTemplate = templates.FirstOrDefault(t => t.Name == "Zombie01");
        int soundsBefore = _window.SoundsPlayed;
        var added = zombieTemplate.Name != null ? _window.AddCreature(zombieTemplate.Id, zombieTemplate.Name) : null;
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(2);
        var addedMarker = level.Markers.FirstOrDefault(m => added != null && m.Record == added);
        var addedParts = world.Items.Where(i => addedMarker != null && ReferenceEquals(i.Tag, addedMarker)).ToList();
        Check("«Добавить существо»: Zombie01 из базы уровня в середине вида, выбран", added != null && added.State == 0 && added.Extra == 0 &&
                                                                                     added.Template != zombieTemplate.Id && doc.CharacterOf(added)!.AsSpan().SequenceEqual(doc.CreatureBase!.Record(zombieTemplate.Id)) &&
                                                                                     addedParts.Count == parts.Count &&
                                                                                     _window.SelectedRecord == added && doc.Creatures.Count == creatures + 1 &&
                                                                                     Vector3.Distance(added.Position, StoryStart.Player) < 1500,
            $"шаблонов для новых {templates.Count} ({string.Join(", ", templates.Take(8).Select(t => t.Name))}…); " +
            (added != null ? $"встал в ({added.Position.X:0}, {added.Position.Y:0}, {added.Position.Z:0}), до точки старта {Vector3.Distance(added.Position, StoryStart.Player):0} см" : "не добавлен"));

        Check("существо ставится в сцену молча", _window.SoundsPlayed == soundsBefore, $"звуков {_window.SoundsPlayed - soundsBefore}");

        // 7b. its character: a sword, a shield, a helmet picked in the lists of «Персонаж»; a template of its own
        if (added != null && addedMarker != null)
            await CharacterChecks(doc, level, added, addedMarker, record);

        // 8. a lying body moved by its fields, next to the start point: its bones go along
        var lying = level.Markers.FirstOrDefault(m => m.Record is { HasPose: true });
        var lyingPart = world.Items.FirstOrDefault(i => lying != null && ReferenceEquals(i.Tag, lying));
        if (lying?.Record is { } body && lyingPart != null && added != null)
        {
            var bones0 = body.BonePositions().ToList();
            var from = body.Position;
            var target = Vector3.Lerp(StoryStart.Player, added.Position, 0.5f) + new Vector3(0, 0, 60);
            _window.Select(lyingPart);
            await Frames(1);
            var fields = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();
            bool note = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text?.StartsWith("Лежащее тело") == true);
            if (fields.Count >= 4)
            {
                Type(fields[0], target.X);
                Type(fields[2], target.Z);
            }
            var d = body.Position - from;
            var bones1 = body.BonePositions().ToList();
            bool bonesFollow = bones1.Count == bones0.Count && bones0.Count > 0 &&
                               bones0.Zip(bones1).All(b => Vector3.Distance(b.First + d, b.Second) < 0.05f);
            Check("лежащее тело: поля X и Z переносят запись и кости", note && Vector3.Distance(body.Position with { Y = 0 }, target with { Y = 0 }) < 0.2f &&
                                                                      bonesFollow,
                $"«{lying.Title}»: ({from.X:0}, {from.Z:0}) → ({body.Position.X:0}, {body.Position.Z:0}); костей {bones1.Count}, все со сдвигом: {bonesFollow}");
        }
        else
        {
            Check("лежащее тело: поля X и Z переносят запись и кости", false, "лежащего тела нет");
        }
        await Shot("creature_added.png");

        // 9. undo everything: the level as it was opened, byte for byte; the body back where it stood; redo all
        int edits = doc.Edits;
        while (doc.Edits > edits0 && doc.CanUndo)
            _window.UndoEdit();
        // «Кто» built the body anew (another template is another look, 0.9.12; clothes are a model of their own for every
        // body, 0.9.46): the parts now in the view are compared with the first ones by file and part
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(1);
        bool same = doc.Write().AsSpan().SequenceEqual(before);
        var firstRel = parts.GroupBy(p => (p.Model.Path, p.Part)).ToDictionary(g => g.Key, g => Rel0(g.First()));
        var partsNow = world.Items.Where(i => ReferenceEquals(i.Tag, zombie)).ToList();
        bool bodyBack = partsNow.Count == parts.Count && record.Matrix == origin &&
                        partsNow.All(p => firstRel.TryGetValue((p.Model.Path, p.Part), out var r0) && Same(Rel(p, origin), r0));
        Check("Ctrl+Z до конца: существа как были, байт в байт; тело на старом месте", same && bodyBack && level.Markers.Count == markers &&
                                                                                    doc.Creatures.Count == creatures,
            $"правок отменено {edits - edits0}; файл {(same ? "совпадает" : "отличается")}; тело на месте: {bodyBack} (частей было {parts.Count}, стало {partsNow.Count})");
        while (doc.CanRedo)
            _window.RedoEdit();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);

        // 10. saved into the project: the file reads with the new zombie and the moved body
        bool saved = _window.SaveLevel();
        var reread = LevelCreatures.Read(RfcReader.Parse(doc.Write()));
        Check("Ctrl+S: существа в проекте", saved && !doc.Dirty && reread.Count == creatures + 1 && doc.Edits == edits &&
                                           added != null && reread.Any(c => Vector3.Distance(c.Position, added.Position) < 0.01f && c.State == 0),
            $"существ в файле {reread.Count}; правок {doc.Edits - edits0}");
        _window.Select(null);
        view.ToCharacterCamera(animate: false);
        await Task.Delay(300);
        await Shot("creature_level_character.png");
    }

    /// <summary>
    /// The «Персонаж» lists of a chosen creature, used as the user would: a sword in the hand, a heater shield in the
    /// other, a helmet put on; then «Кто» turns <paramref name="other"/> into Brennis and Ctrl+Z turns it back.
    /// </summary>
    private async Task CharacterChecks(LevelDocument doc, LevelView.Level level, RfcCreature added, LevelView.CreatureMarker marker, RfcCreature other)
    {
        uint template0 = added.Template, max0 = doc.CreatureBase?.MaxId ?? 0;
        var other0 = doc.CharacterOf(other)?.ToArray();
        // the lists of «Внешность» are checked by BodyChecks
        List<ComboBox> Lists() => _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<ComboBox>())
            .Where(b => (b.Tag as string)?.StartsWith("body-") != true && b.Tag as string != "creature-talk").ToList();
        ComboBox? AddList() => _window.PropertyLines.OfType<ComboBox>().FirstOrDefault(b => b.PlaceholderText?.Contains("надеть") == true);
        async Task<bool> Pick(Func<ComboBox?> list, Func<string, bool> what)
        {
            var box = list();
            if (box?.ItemsSource is not IReadOnlyList<string> labels)
                return false;
            int k = labels.ToList().FindIndex(l => what(l));
            if (k < 0)
                return false;
            box.SelectedIndex = k;
            await Frames(2);
            return true;
        }

        var lists = Lists();
        var rec = doc.CharacterOf(added);
        string hand = rec != null ? LevelObjects.DescribeRef(CharacterRecord.Hand(rec, 0), doc.File, _window.Globals!).Label : "";
        Check("«Персонаж» выбранного существа: кто, в руке, вторая рука, надето, сторона, занятие, характер ИИ", lists.Count == 6 && AddList() != null &&
                                                                               lists[1].SelectedItem is string h && h == hand,
            $"списков {lists.Count}; в руке «{lists.ElementAtOrDefault(1)?.SelectedItem}», надето {(rec != null ? CharacterRecord.WornCount(rec) : -1)}");

        bool sword = await Pick(() => Lists().ElementAtOrDefault(1), l => l.StartsWith("Long Sword") || l.StartsWith("Arming Sword") || l.Contains("Sword ("));
        bool shield = await Pick(() => Lists().ElementAtOrDefault(2), l => l.StartsWith("Heater Shield"));
        bool helmet = await Pick(AddList, l => l.Contains("Helm"));
        var now = doc.CharacterOf(added);
        var labels = now == null ? [] : CharacterRecord.Worn(now).Select(r => LevelObjects.DescribeRef(r, doc.File, _window.Globals!).Label).ToList();
        string Name(uint r) => LevelObjects.DescribeRef(r, doc.File, _window.Globals!).Label;
        Check("меч, щит и шлем из списков — в своей записи, что у него с начала; Zombie01 рядом прежний",
            sword && shield && helmet && now != null && added.Template == template0 && doc.CreatureBase!.MaxId == max0 &&
            Name(CharacterRecord.Hand(now, 0)).Contains("Sword") && Name(CharacterRecord.Hand(now, 1)).StartsWith("Heater Shield") &&
            labels.Any(l => l.Contains("Helm")) && other0 != null && doc.CharacterOf(other)!.AsSpan().SequenceEqual(other0) &&
            _window.SelectedRecord == added,
            now == null ? "записи нет"
                : $"шаблон {template0} → {added.Template}; в руке {Name(CharacterRecord.Hand(now, 0))}, вторая {Name(CharacterRecord.Hand(now, 1))}; " +
                  $"надето: {string.Join(", ", labels)}");

        // 7c. the bag: the sword in the hand has its "in hand" entry (the hatchet's level copy went); a key of the level
        // put in the bag as the game puts things ({ref, 0, x, y}); ✕ takes it out again
        if (now != null)
        {
            var bag0 = CharacterRecord.Inventory(now);
            bool heldEntry = bag0.Count(e => e.InHand && e.Ref == CharacterRecord.Hand(now, 0)) == 1 && !bag0.Any(e => e.InHand && e.Ref == 0x80000000u + 2768);
            ComboBox? BagList() => _window.PropertyLines.OfType<ComboBox>().FirstOrDefault(c => c.PlaceholderText?.Contains("сумку") == true);
            bool key = await Pick(BagList, l => l.Contains("(L"));
            var bag1 = CharacterRecord.Inventory(doc.CharacterOf(added)!);
            var put = bag1.Count > bag0.Count ? bag1[^1] : default;
            var keyRow = _window.PropertyLines.OfType<StackPanel>()
                .FirstOrDefault(p => p.Children.OfType<TextBlock>().Any(t => t.Text?.Contains(CharacterRecord.Code(put.Ref)) == true) && p.Children.OfType<Button>().Any());
            bool listed = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text == "В сумке (можно забрать с тела):") && keyRow != null;
            keyRow?.Children.OfType<Button>().First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Until(() => CharacterRecord.Inventory(doc.CharacterOf(added)!).Count == bag0.Count, 5);
            await Frames(2);
            var bag2 = CharacterRecord.Inventory(doc.CharacterOf(added)!);
            Check("«В сумке»: ключ уровня положен {ref, 0, 40, 4}, ✕ вынимает; у меча в руке — своя запись «в руке»",
                heldEntry && key && put.Flags == 0 && (put.Ref & 0x80000000) != 0 && (put.X, put.Y) == (CharacterRecord.NewX, CharacterRecord.NewY) &&
                listed && bag2.SequenceEqual(bag0),
                $"сумка до: {string.Join(", ", bag0.Select(e => $"{CharacterRecord.Code(e.Ref)}/0x{e.Flags:X}"))}; положен {CharacterRecord.Code(put.Ref)} 0x{put.Flags:X} ({put.X}, {put.Y}); " +
                $"строка {listed}; после ✕ {bag2.Count} вещей");

            // 7d. the side and the activity: «Человек», «Стоит на месте» — the roles as the game gives them
            bool side = await Pick(() => Lists().ElementAtOrDefault(3), l => l.StartsWith("Человек"));
            bool act = await Pick(() => Lists().ElementAtOrDefault(4), l => l.StartsWith("Стоит на месте"));
            var roles = CharacterRecord.Roles(doc.CharacterOf(added)!) ?? [];
            bool shown = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text == "Роли в записи: Activity Wait* | Human*");
            Check("«Сторона» — Человек, «Занятие» — стоит на месте: роли Activity Wait* | Human* (были Corpse* | Undead+1)",
                side && act && shown && roles.Select(e => (e.Id, e.Direct, e.Inherited)).SequenceEqual([(33u, true, (byte)0), (1u, true, (byte)0)]),
                $"роли: {string.Join(" | ", roles.Select(e => $"{e.Id}{(e.Direct ? "*" : "")}{(e.Inherited > 0 ? "+" + e.Inherited : "")}"))}; строка {shown}");
        }

        // «Кто»: another creature becomes Brennis (its name in the list follows), Ctrl+Z turns it back
        var otherMarker = level.Markers.First(m => m.Record == other);
        var otherPart = _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, otherMarker));
        if (otherPart != null)
        {
            _window.Select(otherPart);
            await Frames(1);
            uint was = other.Template;
            bool picked = await Pick(() => Lists().ElementAtOrDefault(0), l => l.StartsWith("Brennis"));
            string title = otherMarker.Title;
            bool row = _window.LevelRows.TryGetValue(otherMarker, out var r) && r.Text.Contains("Brennis");
            _window.UndoEdit();
            await Frames(1);
            Check("«Кто»: существо становится Brennis, имя в списке следует; Ctrl+Z — обратно", picked && title == "Brennis" && row &&
                                                                                              other.Template == was && otherMarker.Title != "Brennis",
                $"было «{CharacterRecord.Name(doc.CreatureBase!.Record(was)!)}», стало «{title}», строка списка: {row}; после отмены шаблон {other.Template}");
        }
        if (_window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, marker)) is { } back)
            _window.Select(back);
        await Frames(1);
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("window_character.png");
    }

    /// <summary>A body part's matrix in the frame of its record.</summary>
    private static Matrix4x4 Rel(RenderItem part, Matrix4x4 record) =>
        Matrix4x4.Invert(record, out var inverse) ? part.World * inverse : part.World;

    private static bool Same(Matrix4x4 a, Matrix4x4 b) =>
        Vector3.Distance(a.Translation, b.Translation) < 0.5f &&
        MathF.Abs(a.M11 - b.M11) + MathF.Abs(a.M13 - b.M13) + MathF.Abs(a.M31 - b.M31) + MathF.Abs(a.M33 - b.M33) < 4e-3f;

    /// <summary>A number typed into a field and Enter.</summary>
    private static void Type(TextBox box, float value)
    {
        box.Text = value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = box });
    }
}
