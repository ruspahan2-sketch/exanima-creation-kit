using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The character of a chosen creature (0.9.0): who it is (a template of the level's creature base), what it holds
/// and what it wears, what it carries in its bag and its roles (MainWindow.CreatureRoles.cs). A change gives the creature a template of its own in the base (LevelDocument.SetCharacter), so
/// the other creatures of its old template stay as they were.
/// </summary>
public sealed partial class MainWindow
{
    private List<LevelObjects.ItemTemplate>? _weapons, _shieldsAndWeapons, _apparel;

    /// <summary>The «Персонаж» part of a creature's properties (nothing for one of another base).</summary>
    private void AddCharacterControls(LevelView.CreatureMarker marker, RfcCreature creature)
    {
        if (_doc is not { } doc || _globals is not { } globals || doc.CharacterOf(creature) is not { } record || !CharacterRecord.IsValid(record))
            return;
        bool hero = doc.IsHero(creature);
        // (a few records of the game name models it does not have: such a thing cannot be held — «Unable to resolve item»)
        _weapons ??= LevelObjects.GlobalTemplates(globals, LevelObjectKind.Weapon).Where(CanBeHeld).ToList();
        // what takes both hands goes into the first one only
        _shieldsAndWeapons ??= LevelObjects.GlobalTemplates(globals, LevelObjectKind.Shield, LevelObjectKind.Weapon)
            .Where(t => CanBeHeld(t) && !WeaponKinds.ForBoth(globals.Database.Part(t.Ref, RdbPart.Weapon))).ToList();
        _apparel ??= LevelObjects.GlobalTemplates(globals, LevelObjectKind.Apparel);

        _properties.Children.Add(Ui.Text("Персонаж", 14, Ui.Accent, FontWeight.SemiBold));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 4) };
        void Row(string label, Control field, string tip)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(field, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }

        if (hero)
            Row("Имя", HeroName(record), "Как его зовут в игре, до 15 знаков. В моде имя выбирает игрок");
        else
        {
            // who: another template of the base (the current one first when it is not of the current version)
            var templates = CreatureTemplates();
            if (!templates.Any(t => t.Id == creature.Template))
                templates.Insert(0, (creature.Template, CharacterRecord.Name(record) is { Length: > 0 } n ? n : $"шаблон {creature.Template}"));
            Row("Кто", Choice(templates.Select(t => $"{t.Name}  (шаблон {t.Id})").ToList(), templates.FindIndex(t => t.Id == creature.Template),
                    k => doc.SetTemplate(creature, templates[k].Id, $"Сменить «{marker.Title}» на «{templates[k].Name}»")),
                "Другая запись базы существ этого уровня: облик, вещи и роли — её");
        }

        // the hands
        var right = ItemChoice(_weapons, CharacterRecord.Hand(record, 0), globals,
            r => doc.SetCharacter(creature, CharacterRecord.WithHeld(doc.CharacterOf(creature)!, 0, r, SourceOfTemplate), $"Оружие «{marker.Title}»"));
        right.Tag = "creature-hand:0";
        Row("В руке", right, "Оружие в руке: все виды оружия игры и свои предметы проекта");
        var left = ItemChoice(_shieldsAndWeapons, CharacterRecord.Hand(record, 1), globals,
            r => doc.SetCharacter(creature, CharacterRecord.WithHeld(doc.CharacterOf(creature)!, 1, r, SourceOfTemplate), $"Вторая рука «{marker.Title}»"));
        left.Tag = "creature-hand:1";
        Row("Вторая рука", left, "Щит или второе оружие");
        _properties.Children.Add(grid);
        // the look of what is in the hands
        for (int hand = 0; hand < 2; hand++)
        {
            uint held = CharacterRecord.Hand(record, hand);
            // (another look makes a thing of the level; the player's character has things of the game and of the project — «Свой предмет»)
            if (hero || LookButton(creature, hand, held) is not { } look)
                continue;
            string name = LevelObjects.DescribeRef(held, doc.File, globals) is var h ? h.Title ?? h.Name : "";
            var line = Ui.Row(look, Ui.Text($"  {(hand == 0 ? "в руке" : "во второй руке")}: {name}", 12));
            line.Margin = new Thickness(8, 1, 0, 1);
            _properties.Children.Add(line);
            AddCreatureLook(marker, creature, doc, hand, held, name);
        }
        var (held0, held1) = (LoadedPart.Of(CharacterRecord.Hand(record, 0), RdbPart.Weapon, doc.LevelTemplates, globals.Database),
                              LoadedPart.Of(CharacterRecord.Hand(record, 1), RdbPart.Weapon, doc.LevelTemplates, globals.Database));
        if (WeaponKinds.HandsProblem(held0, CharacterRecord.Hand(record, 1) != 0, held1) is { } clash)
        {
            var both = Ui.Text(clash, 12, Ui.Bad);
            both.Tag = "creature-hands";
            _properties.Children.Add(both);
        }
        AddRaceControls(marker, creature, doc, record);
        AddBodyControls(marker, creature, doc, record);

        // worn: each thing with a button to take it off, then a list to put one more on
        var worn = CharacterRecord.Worn(record);
        _properties.Children.Add(Ui.Text(worn.Count == 0 ? "Надето: ничего" : "Надето:", 12));
        for (int k = 0; k < worn.Count; k++)
        {
            int at = k;
            var item = LevelObjects.DescribeRef(worn[k], doc.File, globals);
            var off = Ui.Button("✕", () => Later(() =>
            {
                var list = CharacterRecord.Worn(doc.CharacterOf(creature)!);
                list.RemoveAt(at);
                doc.SetCharacter(creature, CharacterRecord.WithWorn(doc.CharacterOf(creature)!, list), $"Снять «{item.Title ?? item.Name}»");
            }), "Снять");
            off.Padding = new Thickness(6, 0);
            var line = Ui.Row(off);
            if (!hero && LookButton(creature, 2 + k, worn[k]) is { } look)
                line.Children.Add(look);
            line.Children.Add(Ui.Text("  " + item.Label, 12, item.Found ? null : Ui.Bad));
            line.Margin = new Thickness(8, 1, 0, 1);
            _properties.Children.Add(line);
            if (!hero)
                AddCreatureLook(marker, creature, doc, 2 + k, worn[k], item.Title ?? item.Name);
        }
        int race = CharacterLook.Read(record)?.RaceId ?? RaceStats.Human;
        var clothes = ClothesFor(race, globals);
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 420,
            PlaceholderText = "＋ надеть…",
            ItemsSource = clothes.Select(a => a.Label).ToList(),
            Margin = new Thickness(8, 2, 0, 6),
            Tag = "creature-wear",
        };
        SearchList.SetView(add, ClothesView(clothes, race, globals));
        ToolTip.SetTip(add, "Одежда и броня: поиск по словам, отбор по месту на теле; сначала — то, что сделано на тело этой расы. Наденется поверх остального");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex < 0)
                return;
            var thing = clothes[add.SelectedIndex];
            Later(() =>
            {
                var list = CharacterRecord.Worn(doc.CharacterOf(creature)!);
                list.Add(thing.Ref);
                doc.SetCharacter(creature, CharacterRecord.WithWorn(doc.CharacterOf(creature)!, list), $"Надеть «{thing.Title ?? thing.Name}»");
            });
        };
        _properties.Children.Add(add);
        AddBagControls(marker, creature, doc, globals);
        if (hero)
        {
            AddHeroRest(record);
            return;
        }
        AddRoleControls(marker, creature, doc);
        AddTalkControls(marker, creature, doc);
        AddTradeControls(marker, creature, doc, globals);
        AddAiControls(marker, creature, doc);
        if (OpenRules() is { } set)
            AddBeingControls(creature, marker.Title, set);
        _properties.Children.Add(Ui.Text(
            "Вещи — шаблоны игры; надетое и то, что в руках, видно на нём сразу. Правка даёт этому существу свою запись в базе " +
            "существ уровня: другие существа того же шаблона не меняются.", 12, Ui.Dim));
    }

    /// <summary>The game has a model for a thing, or puts it together of parts.</summary>
    private bool CanBeHeld(LevelObjects.ItemTemplate t) => _globals?.Database.Model(t.Ref) is { Length: > 0 } m && (m.StartsWith('@') || _game?.FindEntry(_game.ItemModelPath(m)) != null);

    /// <summary>A list of things with the current one chosen («— ничего —» first; a thing not in the list is added for itself).</summary>
    private ComboBox ItemChoice(List<LevelObjects.ItemTemplate> things, uint current, LevelObjects.Globals globals, Action<uint> change)
    {
        var refs = new List<uint> { 0 };
        var labels = new List<string> { "— ничего —" };
        if (current != 0 && !things.Any(t => t.Ref == current))
        {
            refs.Add(current);
            labels.Add(LevelObjects.DescribeRef(current, _doc!.File, globals).Label);
        }
        var lead = labels.ToList();
        refs.AddRange(things.Select(t => t.Ref));
        labels.AddRange(things.Select(t => t.Label));
        var box = Choice(labels, refs.IndexOf(current), k => change(refs[k]));
        SearchList.SetView(box, ThingsView(things, globals, lead));
        return box;
    }

    /// <summary>A drop-down list with <paramref name="chosen"/> shown; picking another runs <paramref name="pick"/> after the event.</summary>
    private ComboBox Choice(List<string> labels, int chosen, Action<int> pick)
    {
        var box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 420,
            ItemsSource = labels,
            SelectedIndex = chosen,
            Margin = new Thickness(8, 1, 0, 1),
        };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex != chosen)
            {
                int k = box.SelectedIndex;
                Later(() => pick(k));
            }
        };
        return box;
    }

    /// <summary>The properties panel scrolled to its end (the self-test's pictures of the «Персонаж» block).</summary>
    public void ScrollPropertiesToEnd()
    {
        if (_properties.Parent?.Parent is ScrollViewer scroller)
            scroller.ScrollToEnd();
    }

    /// <summary>An edit after the control's event: the properties are built again by the change.</summary>
    private static void Later(Action edit) => Dispatcher.UIThread.Post(edit);

    /// <summary>The marker's name and list row follow the record's template.</summary>
    private void SyncCreatureName(LevelView.CreatureMarker marker)
    {
        if (marker.Record is not { } r)
            return;
        if (r.Id != marker.Creature.Id)
        {
            marker.Creature = marker.Creature with { Id = r.Id, Name = CreatureName(r.Id) };
            if (_rows.TryGetValue(marker, out var row))
            {
                row.Text = marker.Title;
                RedrawRow(row);
            }
        }
        // another template — or its own one changed — may be another race, build, skin or clothes: the body is built anew
        // where the record is now
        var look = LevelView.LookOf(_doc?.CreatureBase, r.Id);
        var worn = LevelView.WornBy(_doc?.CreatureBase, r.Id);
        var hands = LevelView.HandsOf(_doc?.CreatureBase, r.Id);
        // the same things may have been changed themselves (0.9.47): their pieces, dyes, wear
        var templates = _doc?.File.ObjectDb?.Templates;
        bool others = !ReferenceEquals(templates, marker.LevelTemplates) && Outfit.Differ([.. worn, .. hands], marker.LevelTemplates, templates);
        marker.LevelTemplates = templates;
        if ((look != marker.Look || others || !worn.SequenceEqual(marker.Worn) || !hands.SequenceEqual(marker.Hands)) && _builder != null)
        {
            marker.Look = look;
            marker.Worn = worn;
            marker.Hands = hands;
            RebuildCreature(marker);
        }
    }

    /// <summary>The creature's body, clothes and weapons put into the view anew, where its record is now.</summary>
    private void RebuildCreature(LevelView.CreatureMarker marker)
    {
        if (_builder == null || marker.Record is not { } r)
            return;
        foreach (var part in _world.Items.Where(i => ReferenceEquals(i.Tag, marker)).ToList())
            RemoveItem(part);
        _placedParts.RemoveWhere(i => ReferenceEquals(i.Tag, marker));
        marker.Built = marker.Shown = r.Matrix;
        LevelView.AddCreature(_builder, marker);
        _syncEntries.Add(marker);
        // every build is a mesh of its own on the graphics card: now and then the ones no longer shown are let go
        if (++_rebuiltBodies % 40 == 0)
            _view.RunOnGl(_ => _view.Renderer?.ForgetModels(_world.Items.Select(i => i.Model).ToHashSet()));
    }

    private int _rebuiltBodies;
}
