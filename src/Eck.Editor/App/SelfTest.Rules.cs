using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Abilities;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Rules;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// Events of a level of the project's own (0.9.53, §11): a ready one taken, a place pointed at with the mouse in the 3D view, a creature and a gate
/// chosen in lists, an event made in the properties of a creature, the events following a creature that gets another number, what F5 and the mod get.
/// </summary>
public sealed partial class SelfTest
{
    private async Task RuleChecks()
    {
        if (_window.Document is not { } doc || _window.Game is not { } game || _window.Project is not { } project)
        {
            Check("свои события", false, "нет уровня или проекта");
            return;
        }
        var written = doc.Write();
        // (the level as the project has it: the check of the mod saves its own)
        var saved = project.FindLevel(doc.Source);
        var kept = saved != null ? File.ReadAllBytes(project.LevelPath(saved)) : null;
        if (_window.ShowRules() is not { } w)
        {
            Check("свои события", false, "окно не открылось");
            return;
        }
        await Frames(3);
        T? Field<T>(string tag) where T : Control => w.Panel.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        List<LevelRule> Saved() => RuleEdits.Load(project, doc.Source.ToString()).Rules;
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // 1. a ready one: in the project, in the list, its blocks under the box of what it waits for
        var ambush = w.New(RuleTemplates.All.First(t => t.Key == "ambush"));
        await Frames(4);
        Check("«＋ Новое событие → Засада»: файл в проекте, над блоками — чего ждёт событие, названо, чего не хватает",
            ambush != null && Saved().Count == 1 && w.Canvas.DrawnBoxes == 3 && w.Canvas.DrawnArrows == 2 && w.ProblemsText.StartsWith("Ошибка: Событие: не выбрано место."),
            $"в проекте {Saved().Count}, блоков {w.Canvas.DrawnBoxes}, стрелок {w.Canvas.DrawnArrows}; «{w.ProblemsText}»; {w.StateText}; {w.LevelText}");
        if (ambush == null)
            return;

        // 2. «Указать»: the window steps aside, a click in the view says the place; the box of the beginning says it then
        var view = _window.View;
        if (_hwnd == 0)
            _hwnd = OperatingSystem.IsWindows() ? _window.TryGetPlatformHandle()?.Handle ?? 0 : 0;
        view.ToCharacterCamera(animate: false);
        await Frames(3);
        // a place on the floor, in the middle of the view (the panels float over its sides): no thing under the pointer, only the ground
        var feet = new Vector3(0, _window.CharacterFeet?.Y ?? 0, 0);
        var floor = Enumerable.Range(0, 81).Select(k => new Point(view.Bounds.Width * (0.34 + 0.04 * (k % 9)), view.Bounds.Height * (0.72 - 0.05 * (k / 9)))).Cast<Point?>()
            .FirstOrDefault(p => view.PickAt(p!.Value) is null or { Item.Layer: LevelView.Terrain } && view.PlaneAt(p.Value, feet, Vector3.UnitY) != null);
        bool asked = false, aside = false;
        if (floor is { } at && Field<Button>("point-place") is { } point)
        {
            Press(point);
            await Frames(2);
            asked = view.Tool is PointTool tool && tool.Text.StartsWith("Щёлкните по месту");
            aside = !w.IsVisible && w.Pointing;
            await Mouse(WmMouseMove, view, at);
            await Mouse(WmLeftDown, view, at, MkLeft);
            await Mouse(WmLeftUp, view, at);
            await Until(() => w.IsVisible, 5);
            await Frames(3);
        }
        var place = LevelPlace.Of(ambush.Text("where"));
        var where = floor is { } spot && (view.PickAt(spot)?.Point ?? view.PlaneAt(spot, feet, Vector3.UnitY)) is { } ground ? ground : default;
        Check("«Указать» — щелчок в 3D-виде по полу: место записано, окно вернулось, замечаний нет",
            asked && aside && place != null && Vector3.Distance(new(place.X, place.Y, place.Z), where) < 5 && w.IsVisible && !w.Pointing && w.ProblemsText == "Замечаний нет." && Saved()[0].Text("where") == ambush.Text("where"),
            $"спрошено {asked}, отошло {aside}, место «{ambush.Text("where")}», щёлкнуто ({where.X:0}; {where.Y:0}; {where.Z:0}); «{w.ProblemsText}»; видно {w.IsVisible}, ждёт {w.Pointing}, {view.Tool?.Text ?? "без инструмента"}; {_window.StatusText}");
        PlainShot(w, "window_rules.png");

        // (the menu of blocks: those of a level first)
        if (w.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content, "＋ Блок ▾")) is { Flyout: MenuFlyout blocks } opener)
        {
            blocks.ShowAt(opener);
            await Frames(2);
            var first = blocks.Items.OfType<MenuItem>().First();
            first.IsSubMenuOpen = true;
            await Frames(3);
            if (first.Items.OfType<MenuItem>().FirstOrDefault() is { } inner && TopLevel.GetTopLevel(inner) is { } sub && sub != (TopLevel)w)
                PlainShot(sub, "rules_blocks.png");
            blocks.Hide();
            await Frames(1);
        }

        // 3. somebody and a gate out of the lists: the gate gets its motor, the copy of the creature its own number
        var gate = w.New(RuleTemplates.All.First(t => t.Key == "gate"))!;
        await Frames(3);
        var creature = doc.Creatures.First(c => doc.CharacterOf(c) != null);
        var copy = (RfcCreature)doc.Duplicate(creature, creature.Matrix * Matrix4x4.CreateTranslation(150, 0, 0));
        await Frames(3);
        w.Refresh();
        w.Choose(gate.Id);
        await Frames(2);
        async Task Pick(string tag, object record, AbilityField field)
        {
            var things = _window.RuleThings(field);
            if (Field<ComboBox>(tag) is { } list)
                list.SelectedIndex = things.ToList().FindIndex(t => ReferenceEquals(t.Record, record)) + 1;
            await Frames(4);
        }
        uint first0 = RuleEdits.NumberOf(creature);
        await Pick("rule-who", copy, AbilityField.Creature);
        bool own = RuleEdits.NumberOf(copy) != first0 && LevelRef.Of(gate.Text("who")).Id == RuleEdits.NumberOf(copy);
        w.ChooseNode(gate.Nodes[0].Id);
        await Frames(2);
        var door = _window.RuleThings(AbilityField.Driven).Select(t => (Thing: t, Label: t.Label)).FirstOrDefault(t => t.Label.StartsWith("дверь"));
        if (door.Thing != null)
            await Pick("block-what", door.Thing.Record, AbilityField.Driven);
        var leaf = (RfcObjectInstance?)door.Thing?.Record;
        var part = leaf == null ? null : (leaf.UsesLevelTemplate ? doc.LevelTemplates : null)?.Part(leaf.TemplateId, Eck.Core.Formats.Rdb.RdbPart.Door);
        Check("существо и дверь — из списков: у копии существа свой номер, дверь получила мотор, событие названо словами",
            own && part != null && (DoorPart.Flags(part) & DoorPart.Motor) != 0 && LevelRef.Of(gate.Nodes[0].Text("what")).Id == leaf!.Ref && w.ProblemsText == "Замечаний нет." && gate.Beginning.StartsWith("Погибло «"),
            $"свой номер {own} (у первого {first0:X}, у копии {RuleEdits.NumberOf(copy):X}), дверь {leaf?.Ref:X}, мотор {(part == null ? "нет части" : DoorPart.Flags(part).ToString("X"))}; {gate.Beginning}; «{w.ProblemsText}»");
        PlainShot(w, "window_rules_block.png");

        // 4. the creature gets other clothes in the level, so another number: the event speaks of the new one; undone — of the old one again
        uint was = RuleEdits.NumberOf(creature);
        w.ShowPage(false);
        await Frames(2);
        await Pick("rule-who", creature, AbilityField.Creature);
        bool same = LevelRef.Of(gate.Text("who")).Id == was;
        var record = doc.CharacterOf(creature)!;
        doc.SetCharacter(creature, CharacterRecord.WithHand(record, 0, 0) is var bare && bare.AsSpan().SequenceEqual(record) ? CharacterRecord.WithHand(record, 0, 0x19) : bare);
        await Frames(3);
        uint now = RuleEdits.NumberOf(creature);
        bool followed = now != was && LevelRef.Of(Saved()[1].Text("who")).Id == now;
        doc.Undo();
        await Frames(3);
        Check("существо сменило вещи и номер — событие идёт за ним; отмена в уровне возвращает и его",
            same && followed && LevelRef.Of(Saved()[1].Text("who")).Id == was, $"было {was:X}, стало {now:X}, в событии потом {Saved()[1].Text("who")}");

        // 5. the properties of the creature: the events about it, a new one from its menu
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, creature)));
        await Frames(3);
        List<Control> Shown() => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<Control>().Prepend(l)).ToList();
        bool listed = Shown().OfType<Button>().Any(b => Equals(b.Content, gate.Name));
        await WindowShot("window_rules_props.png");
        var add = Shown().OfType<Button>().FirstOrDefault(b => Equals(b.Tag, "rule-add"));
        var menu = (add?.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().ToList() ?? [];
        menu.FirstOrDefault(m => Equals(m.Header, "Когда вступит в бой"))?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Frames(4);
        var fight = w.Rule;
        w.AddAfter("text");
        await Frames(2);
        if (Field<TextBox>("block-text") is { } words)
        {
            words.Focus();
            words.Text = "Он вас заметил!";
            w.Canvas.Focus();
        }
        await Until(() => fight?.Nodes.FirstOrDefault()?.Text("text") == "Он вас заметил!", 5);
        Check("в свойствах существа — его события и «＋ Событие»: «Когда вступит в бой» уже о нём, слова — из поля блока",
            listed && menu.Count == 4 && fight is { Event: "fight" } && LevelRef.Of(fight.Text("who")).Id == was && Saved().Count == 3 && Saved()[2].Nodes[0].Text("text") == "Он вас заметил!" && w.ProblemsText == "Замечаний нет.",
            $"в свойствах {listed}, пунктов {menu.Count}, событие {fight?.Event} о «{fight?.Text("who")}»; «{w.ProblemsText}»");

        // (the numbers of one creature, stronger than its race: a record among the events; as the race has them again — no record)
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, creature)));
        await Frames(3);
        _window.SetBeing(creature, "Вожак", "health", 3);
        _window.SetBeing(creature, "Вожак", "strength", 1.5f);
        await Frames(3);
        var boss = Saved().FirstOrDefault(r => r.IsBeing);
        string? spoken = boss == null ? null : RuleEdits.Lines([boss], 2).Trim();
        bool fields = Shown().OfType<NumericUpDown>().FirstOrDefault(b => Equals(b.Tag, "being-health")) is { Value: 3m };
        await WindowShot("window_being.png");
        _window.SetBeing(creature, "Вожак", "health", 1);
        _window.SetBeing(creature, "Вожак", "strength", 1);
        await Frames(2);
        Check("«Особые числа» существа: здоровье ×3 и сила ×1,5 — строка для игры; всё как у расы — записи нет",
            spoken == $"being locale 2 id {RuleEdits.NumberOf(creature):x} health 3 speed 1 tempo 1 strength 1.5 balance 0 reach 1" && fields && Saved().All(r => !r.IsBeing), $"{spoken}; в поле {fields}; осталось записей {Saved().Count(r => r.IsBeing)}");

        // 6. one event calls another; a new name goes with it, undone too; switched off it stays in the project
        w.Choose(ambush.Id);
        w.ChooseNode(ambush.Nodes[^1].Id);
        var call = w.AddAfter("call");
        await Frames(2);
        if (Field<ComboBox>("block-which") is { } which)
            which.SelectedIndex = 1;
        await Frames(4);
        w.Choose(fight!.Id);
        w.Edit(r => r.Name = "Замечен");
        bool renamed = call != null && call.Text("which") == new LevelRef(fight.Id, "Замечен").ToString();
        w.Undo();
        await Frames(2);
        bool back = Saved()[0].Nodes.Last().Text("which") == new LevelRef(fight.Id, fight.Name == "Замечен" ? Saved()[2].Name : fight.Name).ToString();
        w.Choose(gate.Id);
        w.Edit(r => r.Off = true);
        await Frames(2);
        Check("«Другое событие» вызывает соседнее и знает его новое имя; отмена возвращает; выключенное остаётся в проекте и в игру не идёт",
            renamed && back && RuleEdits.Ready(w.Rules!).Count == 2 && Saved().Count == 3, $"имя пошло следом {renamed}, вернулось {back}, в игру {RuleEdits.Ready(w.Rules!).Count} из {Saved().Count}");
        w.Edit(r => r.Off = false);

        // (somebody is sent on his own feet: the round of a guard out of the ready ones, both places pointed at; then «к вещи», where a place is not asked)
        var round = w.New(RuleTemplates.All.First(t => t.Key == "patrol"))!;
        await Frames(3);
        w.ChooseNode(round.Nodes[0].Id);
        await Frames(2);
        await Pick("block-who", creature, AbilityField.Creature);
        var goes = round.Nodes.Where(n => n.Kind == "go").ToList();
        foreach (var (n, k) in goes.Select((n, k) => (n, k)))
        {
            w.ChooseNode(n.Id);
            await Frames(2);
            if (floor is not { } first || Field<Button>("point-place") is not { } to)
                break;
            Press(to);
            await Frames(2);
            var spot2 = first + new Avalonia.Vector(0, 40 * k);
            await Mouse(WmMouseMove, view, spot2);
            await Mouse(WmLeftDown, view, spot2, MkLeft);
            await Mouse(WmLeftUp, view, spot2);
            await Until(() => w.IsVisible, 5);
            await Frames(3);
        }
        bool walks = w.ProblemsText == "Замечаний нет." && w.Canvas.DrawnBoxes == 5 && w.Canvas.DrawnArrows == 7 && goes.Select(n => n.Text("where")).Distinct().Count() == 2 &&
                     RuleEdits.Lines([round], 2).Split('\n').Count(l => l.StartsWith("step 54 who 1 ")) == 2;
        string said = $"{w.ProblemsText} блоков {w.Canvas.DrawnBoxes}, стрелок {w.Canvas.DrawnArrows}; {string.Join(" → ", round.Nodes.Select(n => AbilityBlocks.Say(n)))}";
        PlainShot(w, "window_rules_go.png");
        if (Field<ComboBox>("block-to") is { } whereto)
            whereto.SelectedIndex = 2;
        await Frames(4);
        bool thingAsked = Field<Button>("point-object") != null && Field<Button>("point-place") == null && w.ProblemsText.Contains("не выбрано, что");
        Check("«Дозор по точкам»: существо — из списка, оба места — щелчками; ходит по кругу без замечаний; «к вещи» спрашивает вещь, а не место",
            walks && thingAsked, $"{said}; к вещи {thingAsked}: «{w.ProblemsText}»");
        w.Delete();
        await Frames(2);

        // (a lever's handle: only levers are offered)
        var pulls = w.New(RuleTemplates.All.First(t => t.Key == "words"))!;
        await Frames(2);
        w.ChooseNode(pulls.Nodes[0].Id);
        w.AddAfter("lever");
        await Frames(3);
        var levers = _window.RuleThings(AbilityField.Lever);
        Check("«Перевести рычаг» предлагает только рычаги", Field<ComboBox>("block-what") is { } offered && offered.ItemCount == levers.Count + 1 && levers.All(l => l.Label.StartsWith("рычаг")) &&
                                                         _window.RuleThings(AbilityField.Thing).Count(t => t.Label.StartsWith("рычаг")) == levers.Count, $"рычагов {levers.Count}; «{w.ProblemsText}»");
        w.Delete();
        await Frames(2);

        // (a thing on the floor: the item out of the game's list, the place left before the player)
        w.Choose(gate.Id);
        // (the events were read anew by the undo: it is another object now)
        var thing = w.AddAfter("item")!;
        await Frames(2);
        if (Field<ComboBox>("block-what") is { } what)
            what.SelectedIndex = 4;
        await Frames(4);
        Check("«Появляется вещь»: вещь — из списка вещей игры, без места — впереди игрока",
            LevelRef.Of(thing.Text("what")).Id > 0 && w.ProblemsText == "Замечаний нет." && AbilityBlocks.Say(thing).EndsWith("впереди, в 1,5 м"), $"{AbilityBlocks.Say(thing)}; «{w.ProblemsText}»");
        PlainShot(w, "window_rules_thing.png");

        // 7. what the game gets: F5 with the level as it is open, unsaved; the mod
        var levels = new List<BuiltLevel>(Eck.Core.Playtest.StartPoint.InPlaceOfFirst(game, doc.Source, doc.Write(), "открытый уровень"));
        var problems = new List<string>();
        var lines = RuleEdits.AddTo(game, project, levels, problems).Split('\n');
        project.SaveLevel(doc.Source, doc.Write(), 1);
        var content = ModBuilder.Collect(game, project);
        Check("F5: строки событий для модуля игры — с номером первого уровня; мод несёт события блоками",
            problems.Count == 0 && lines.Count(l => l.StartsWith("event ")) == 3 && lines.All(l => !l.StartsWith("event ") || l.Contains(" locale 2 once 2 key ")) && content.Rules.Sum(s => s.Rules.Count) == 3,
            $"замечаний {problems.Count} {problems.FirstOrDefault()}; {string.Join(" | ", lines.Where(l => l.StartsWith("event ")))}; в моде {content.Rules.Sum(s => s.Rules.Count)}");

        // 8. all deleted, the level as it was
        while (w.Rules!.Rules.Count > 0)
        {
            w.Delete();
            await Frames(1);
        }
        bool gone = !File.Exists(RuleEdits.PathOf(project, doc.Source.ToString()));
        w.Close();
        if (kept != null)
            project.SaveLevel(doc.Source, kept, saved!.Edits);
        else
            project.RemoveLevel(doc.Source);
        while (doc.CanUndo && !doc.Write().AsSpan().SequenceEqual(written))
            doc.Undo();
        await Frames(2);
        Check("«Удалить» убирает события и их файл; после отмены — уровень как был", gone && doc.Write().AsSpan().SequenceEqual(written), $"файл убран {gone}, правок {doc.Edits}");
    }
}
