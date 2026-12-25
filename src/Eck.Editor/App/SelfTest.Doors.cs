using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Render;

namespace Eck.Editor.App;

/// <summary>
/// Doors (0.9.50): the leaves of the level's doors stand in the view where the level keeps them; a door put into the level is shut,
/// opens by the angle in its properties, shuts when it is locked, takes a motor; a sliding gate goes by centimetres; Ctrl+Z.
/// </summary>
public sealed partial class SelfTest
{
    private async Task DoorChecks()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder || _window.Game is not { } game)
        {
            Check("двери", false, "нет уровня");
            return;
        }
        var written = doc.Write();
        int start = doc.Edits;
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : [])).FirstOrDefault(c => Equals(c.Tag, tag));
        async Task Settled()
        {
            await Frames(2);
            await Until(() => builder.Pending == 0, 30);
            await Frames(2);
        }
        var models = new Dictionary<string, RfcFile>();
        RfcFile Model(LevelObject o) => models.TryGetValue(o.ModelPath!.Value.ToString(), out var m) ? m : models[o.ModelPath!.Value.ToString()] = game.ReadModel(o.ModelPath!.Value);
        // how far a leaf in the view is from its pose in the level (cm, the worst of its corners); null — not shown apart
        float? Off(object tag, Matrix4x4 at, NodePose pose)
        {
            foreach (var item in _window.World.Items.Where(i => ReferenceEquals(i.Tag, tag)))
                for (int k = 0; k < item.Model.Parts.Count; k++)
                {
                    var part = item.Model.Parts[k];
                    if ((item.Part >= 0 && item.Part != k) || !string.Equals(part.Name, pose.Node, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var shown = part.Transform * item.World;
                    return new[] { part.BoundsMin, part.BoundsMax }.Max(c => Vector3.Distance(Vector3.Transform(c, shown), Vector3.Transform(c, pose.Place)));
                }
            return null;
        }

        // 1. everything of the level that has parts of its own: doors, levers, sacks, buckets
        await Settled();
        int doors = 0, open = 0, parts = 0, hidden = 0;
        float worst = 0;
        string worstOne = "";
        foreach (var o in _window.OpenedLevel!.Objects.Where(o => o.ModelPath != null && o.Trigger == null))
        {
            foreach (var p in NodePose.Read(o.Instance.SubChunks))
                Take(o, o.Instance.LocalMatrix, p, o.Label);
            if (o.Category == LevelObjectKind.Door && DoorLeaf.Read(Model(o), o.Instance.LocalMatrix, o.Instance.SubChunks) is { Count: > 0 } leaves)
            {
                doors++;
                open += leaves.Any(l => l.Opening * l.Leaf.Travel > 2) ? 1 : 0;
            }
        }
        foreach (var p in _window.OpenedLevel.Placements)
            foreach (var pose in NodePose.Read(p.SubChunks))
                Take(p, p.LocalMatrix, pose, p.Name.Text);
        void Take(object tag, Matrix4x4 at, NodePose pose, string name)
        {
            parts++;
            if (Off(tag, at, pose) is not { } off)
                hidden++;
            else if (off > worst)
                (worst, worstOne) = (off, $"{name} · {pose.Node}");
        }
        Check("подвижные части уровня стоят, как в уровне: створки дверей, рычаги, мешки, вёдра", doors > 60 && open > 10 && open < doors && parts > 150 && hidden < parts / 20 && worst < 0.2f,
            $"дверей {doors}, из них открыто {open}; частей {parts}, без сетки {hidden}; наибольшее расхождение {worst:0.000} см ({worstOne})");

        // 2. a door of the game put into the level: shut, though its model has the leaf half open
        const uint plain = 221;
        _window.AddItemToLevel(plain, new Vector3(8100, 0, 3700));
        await Until(() => _window.SelectedEntry is LevelObject { Instance.Ref: plain } && doc.Edits > start, 20);
        await Settled();
        var door = _window.SelectedEntry as LevelObject;
        float Opening() => door == null ? -1 : DoorLeaf.Read(Model(door), door.Instance.LocalMatrix, door.Instance.SubChunks) is [var l, ..] ? l.Opening : -1;
        NodePose? Pose() => door == null ? null : NodePose.Read(door.Instance.SubChunks).FirstOrDefault();
        float ShownOff() => door != null && Pose() is { } p ? Off(door, door.Instance.LocalMatrix, p) ?? 999 : 999;
        var angle = Field<NumericUpDown>("door-leaf:0");
        Check("дверь из «Предметов» — в уровне закрытой (в модели створка приоткрыта на 48°), «Створка: открыта, ° — 0»",
            door != null && MathF.Abs(Opening()) < 0.001f && ShownOff() < 0.1f && angle is { Value: 0 } && angle.Maximum is > 90 and < 100 && Pose()?.On.Count == 1 && doc.Edits == start + 1,
            $"{door?.Label}: открыта на {Opening():0.000}, в виде мимо на {ShownOff():0.00} см; поле {angle?.Value} из {angle?.Maximum}; на створке частей {Pose()?.On.Count}; правок {doc.Edits - start}");
        if (door == null)
            return;

        // 3. an angle typed in; the view and the file follow; wide open by the button
        if (angle != null)
            angle.Value = 45;
        await Until(() => Opening() > 0.4f, 5);
        await Settled();
        float half = Opening(), halfOff = ShownOff();
        await WindowShot("window_door.png");
        Field<Button>("door-wide")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => Opening() > 0.99f, 5);
        await Settled();
        float wide = Opening(), wideOff = ShownOff();
        // 4. locked — shut, in one edit; back — wide open and not locked
        if (Field<CheckBox>("door-locked") is { } locked)
            locked.IsChecked = true;
        await Until(() => (door.Instance.Variant & 1) != 0, 5);
        await Settled();
        bool lockedShut = MathF.Abs(Opening()) < 0.001f && ShownOff() < 0.1f && doc.Edits == start + 4;
        doc.Undo();
        await Settled();
        Check("«Открыта на 45°» — створка повернулась, «Настежь» — до упора; «Заперта» закрывает её той же правкой, Ctrl+Z возвращает и то и другое",
            MathF.Abs(half * 95.7f - 45) < 0.5f && halfOff < 0.1f && wide is > 0.999f and < 1.001f && wideOff < 0.1f && lockedShut && Opening() > 0.99f && (door.Instance.Variant & 1) == 0,
            $"45°: {half * 95.7f:0.0}, мимо {halfOff:0.00}; настежь {wide:0.000}, мимо {wideOff:0.00}; заперта и закрыта {lockedShut}; после отмены {Opening():0.00}, вариант {door.Instance.Variant}");

        // 5. a motor: a template of its own, the other doors of the same one stay as they were
        if (Field<Expander>("door-mechanism") is { } more)
            more.IsExpanded = true;
        await Frames(2);
        if (Field<CheckBox>("door-flag:10") is { } motor)
            motor.IsChecked = true;
        await Until(() => door.Instance.UsesLevelTemplate, 5);
        await Settled();
        uint flags = doc.LevelTemplates?.Part(door.Instance.TemplateId, RdbPart.Door) is { } part10 ? DoorPart.Flags(part10) : 0;
        int same = doc.Instances.Count(i => i.Ref == plain);
        bool still = Field<Expander>("door-mechanism")?.IsExpanded == true;
        doc.Undo();
        await Settled();
        Check("«Механизм двери → Мотор» — свой шаблон двери с битом 0x10, у остальных таких дверей его нет; список остаётся раскрытым; Ctrl+Z",
            (flags & DoorPart.Motor) != 0 && same > 5 && still && door.Instance.Ref == plain,
            $"флаги {flags:X}; других дверей этого шаблона {same}; раскрыт {still}; после отмены {(door.Instance.UsesLevelTemplate ? "L" : "G")}{door.Instance.TemplateId}");

        // 5b. into the nearest doorway, and round in it: the leaf in the same opening, the door in the other cell
        void Press(string tag) => Field<Button>(tag)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int placing = doc.Edits;
        bool there = Field<Button>("door-turn") != null;
        if (!there)
        {
            Press("door-doorway");
            await Until(() => Field<Button>("door-turn") != null, 5);
            await Settled();
        }
        Press("door-shut");
        await Until(() => MathF.Abs(Opening()) < 0.001f, 5);
        await Settled();
        var stands = GridBrush.DoorwayOf(doc.Grid!, door.Instance.LocalMatrix);
        var firstPlace = door.Instance.LocalMatrix;
        Vector3 LeafAt() => Pose() is { } p && Model(door).Nodes.ToList() is var ns ? Vector3.Transform(new Vector3(-82, 120, 0), p.Place) : default;
        var leafAt = LeafAt();
        Press("door-turn");
        await Until(() => door.Instance.LocalMatrix != firstPlace, 5);
        await Settled();
        var turned = GridBrush.DoorwayOf(doc.Grid!, door.Instance.LocalMatrix);
        bool sameSpot = Vector3.Distance(leafAt with { Y = 0 }, LeafAt() with { Y = 0 }) < 40 && ShownOff() < 0.1f;
        while (doc.Edits > placing && doc.CanUndo)
            doc.Undo();
        await Settled();
        Check("дверь — в проёме стены (сама или кнопкой «Поставить в ближайший проём»), «Развернуть в проёме» ставит её в тот же проём с другой стороны",
            stands != null && turned != null && turned != stands && sameSpot && ShownOff() < 0.1f,
            $"сразу в проёме {there}; клетка {stands}, после разворота {turned}; створка на том же месте {sameSpot}; {_window.StatusText}");

        // 6. a gate that slides: by centimetres
        _window.AddToLevel(new AssetPath("Objects.rpk", "PortCullis UWA"), new Vector3(8400, 0, 3900));
        await Until(() => _window.SelectedEntry is LevelObject { Model: "PortCullis UWA" }, 20);
        await Settled();
        var gate = _window.SelectedEntry as LevelObject;
        float Slid() => gate == null ? -1 : DoorLeaf.Read(Model(gate), gate.Instance.LocalMatrix, gate.Instance.SubChunks) is [var l, ..] ? l.Opening * l.Leaf.Travel : -1;
        float slidAt = Slid();
        var way = Field<NumericUpDown>("door-leaf:0");
        if (way != null)
            way.Value = 100;
        await Until(() => MathF.Abs(Slid() - 100) < 0.5f, 5);
        await Settled();
        float slid = Slid(), slidOff = gate != null && NodePose.Read(gate.Instance.SubChunks) is [var gp, ..] ? Off(gate, gate.Instance.LocalMatrix, gp) ?? 999 : 999;
        Check("решётка ездит вбок: в поле сантиметры, 170 — настежь", gate != null && MathF.Abs(slidAt) < 1 && way is { Maximum: 170 } && MathF.Abs(slid - 100) < 0.5f && slidOff < 0.1f,
            $"{gate?.Label}: стояла на {slidAt:0.0} см, поле до {way?.Maximum}, стала {slid:0.0} см, в виде мимо на {slidOff:0.00} см");

        // 7. a lever: its handle up («выкл»), as the game's; put to «вкл» it is down; the ends swapped — it stays what it was, on the other end
        uint leverId = LevelObjects.TemplatesWithModel(_window.Globals!, "Lever A01").FirstOrDefault().Id;
        _window.AddItemToLevel(leverId, new Vector3(8000, 0, 3800));
        await Until(() => _window.SelectedEntry is LevelObject { Model: "Lever A01" }, 20);
        await Settled();
        var lever = _window.SelectedEntry as LevelObject;
        bool? Up() => lever == null ? null : LeverHandle.IsUp(Model(lever), lever.Instance.LocalMatrix, lever.Instance.SubChunks);
        bool? upAtFirst = Up();
        int shownAs = Field<ComboBox>("lever-handle")?.SelectedIndex ?? -1;
        if (Field<ComboBox>("lever-handle") is { } handle)
            handle.SelectedIndex = 1;
        await Until(() => Up() == false, 5);
        await Settled();
        bool? upWhenOn = Up();
        var swap = _window.PropertyLines.OfType<CheckBox>().FirstOrDefault(b => (b.Content as TextBlock)?.Text?.StartsWith("«Вкл» — верхнее") == true);
        if (swap != null)
            swap.IsChecked = true;
        await Until(() => Up() == true, 5);
        await Settled();
        int swappedAs = Field<ComboBox>("lever-handle")?.SelectedIndex ?? -1;
        float leverOff = lever != null && NodePose.Read(lever.Instance.SubChunks) is [var lp, ..] ? Off(lever, lever.Instance.LocalMatrix, lp) ?? 999 : 999;
        await WindowShot("window_lever.png");
        Check("рычаг: ручка вверху — «выкл», «вкл» — внизу; «Вкл — верхнее положение» перекидывает её, и рычаг остаётся «вкл»",
            upAtFirst == true && shownAs == 0 && upWhenOn == false && Up() == true && swappedAs == 1 && leverOff < 0.1f,
            $"сначала вверху {upAtFirst} (список {shownAs}); «вкл» — вверху {upWhenOn}; концы переставлены — вверху {Up()} (список {swappedAs}); в виде мимо на {leverOff:0.00} см");

        // 8. a lamp of the game shines where it is put, goes out with its handle down; a campfire burns above its zero (0.9.57)
        List<RenderLight> Lights(object? o) => _window.World.Lights.Where(l => l.Tag is RenderItem i && ReferenceEquals(i.Tag, o)).ToList();
        async Task<LevelObject?> Put(uint template, string model, Vector3 at)
        {
            _window.AddItemToLevel(template, at);
            await Until(() => _window.SelectedEntry is LevelObject s && string.Equals(s.Model, model, StringComparison.OrdinalIgnoreCase), 20);
            await Settled();
            return _window.SelectedEntry as LevelObject;
        }
        int soundsBefore = _window.SoundsPlayed;
        var lamp = await Put(LevelObjects.TemplatesWithModel(_window.Globals!, "USwrALmpS2").FirstOrDefault().Id, "USwrALmpS2", new Vector3(8200, 200, 3700));
        var burns = Lights(lamp);
        await Frames(2);
        bool glass = _window.World.Items.Any(i => ReferenceEquals(i.Tag, lamp) && i.Part >= 0 && i.Model.Parts[i.Part].Name.StartsWith("Light ON") && i.Model.Parts[i.Part].Surfaces.Any(s => s.Material is { Unlit: true, Emissive: not null }));
        await WindowShot("window_lamp.png");
        int lampAs = Field<ComboBox>("lamp-lit")?.SelectedIndex ?? -1;
        if (Field<ComboBox>("lamp-lit") is { } lampLit)
            lampLit.SelectedIndex = 1;
        await Until(() => Lights(lamp).Count == 0, 5);
        await Settled();
        int whenOut = Lights(lamp).Count;
        var fire = await Put(LevelObjects.TemplatesWithModel(_window.Globals!, "Fire M01").FirstOrDefault().Id, "Fire M01", new Vector3(8200, 0, 4300));
        var flames = Lights(fire);
        await Frames(2);
        Check("вещи ставятся в сцену молча", _window.SoundsPlayed == soundsBefore, $"звуков {_window.SoundsPlayed - soundsBefore}");
        Check("лампа, поставленная в уровень, светит в виде, «погашена» — гаснет; костёр горит",
            burns is [{ Flame: false } l0] && Vector3.Distance(l0.Position, lamp!.Instance.Position) < 90 && l0.Clear?.Count > 0 && glass && lampAs == 0 && whenOut == 0 &&
            flames is [{ Flame: true } f0] && MathF.Abs(f0.FlameAt!.Value.Y - fire!.Instance.Position.Y - 45) < 0.5f && f0.Position.Y - f0.FlameAt.Value.Y is > 49 and < 51,
            $"{lamp?.Label}: светов {burns.Count}, стекло светится {glass}, список {lampAs}; погашена — {whenOut}; {fire?.Label}: огней {flames.Count}" +
            (flames.Count > 0 ? $" на высоте {flames[0].FlameAt?.Y - fire?.Instance.Position.Y:0} см, свет ещё выше на {flames[0].Position.Y - flames[0].FlameAt?.Y:0.#}" : "") +
            (burns.Count > 0 && lamp != null ? $"; свет лампы в {Vector3.Distance(burns[0].Position, lamp.Instance.Position):0} см от неё, без тени от {burns[0].Clear?.Count ?? 0} частей" : ""));

        while (doc.Edits > start && doc.CanUndo)
            doc.Undo();
        await Settled();
        Check("двери: отмены — уровень байт в байт как был", doc.Write().AsSpan().SequenceEqual(written), $"правок {doc.Edits - start}");
        _window.Select(null);
        await Frames(1);
    }
}
