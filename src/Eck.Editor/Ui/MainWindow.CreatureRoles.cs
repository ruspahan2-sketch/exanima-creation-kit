using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Talk;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// A creature's bag (what can be taken from its body) and roles (whose side it is on, what it does) — research r8.
/// Bag entries are written as the game's own "add" writes them ({ref, 0, 40, 4}); roles are given and taken the way
/// the game gives them (CharacterRoles), so roles the editor does not offer (story roles) stay as they are.
/// </summary>
public sealed partial class MainWindow
{
    private CharacterRoles? _charRoles;
    private bool _charRolesTried;
    private EckProject? _charRolesFor;
    private List<LevelObjects.ItemTemplate>? _bagThings;
    private object? _bagThingsFor;

    /// <summary>The game's roles and the project's talks among them (read once for a project; null when the file does not read).</summary>
    private CharacterRoles? GameRoles()
    {
        if ((!_charRolesTried || !ReferenceEquals(_charRolesFor, _project)) && _game is { } game)
        {
            _charRolesTried = true;
            _charRolesFor = _project;
            _charRoles = null;
            try
            {
                _charRoles = TalkEdits.Roles(game, _project);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
            {
                Log.Warn("roles", $"Роли игры (charroles.rdb) не прочитаны: {ex.Message}");
            }
        }
        return _charRoles;
    }

    /// <summary>Which game item a level template copies (its base +20), 0 — none or not a level template.</summary>
    private uint SourceOfTemplate(uint reference)
    {
        if ((reference & RfcObjectInstance.LevelTemplateBit) == 0 || _doc?.LevelTemplates is not { } templates)
            return 0;
        return templates.Part(reference & 0x3FFFFFFF, RdbPart.Base) is { Length: >= 24 } b ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;
    }

    /// <summary>«В сумке»: the things the creature carries besides what it holds; ✕ takes one out, the list puts one in.</summary>
    private void AddBagControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, LevelObjects.Globals globals)
    {
        var record = doc.CharacterOf(creature)!;
        if (CharacterRecord.Locate(record) == null)
            return;
        bool hero = doc.IsHero(creature);
        var bag = CharacterRecord.Inventory(record);
        var carried = bag.Select((e, k) => (Entry: e, Index: k)).Where(x => !x.Entry.InHand && x.Entry.Ref != 0).ToList();
        var title = Ui.Text(carried.Count == 0 ? "В сумке: ничего" : hero ? "В сумке:" : "В сумке (можно забрать с тела):", 12);
        title.Margin = new Thickness(0, 4, 0, 0);
        _properties.Children.Add(title);
        foreach (var (entry, index) in carried)
        {
            var item = LevelObjects.DescribeRef(entry.Ref, doc.File, globals);
            var take = Ui.Button("✕", () => Later(() =>
            {
                var now = doc.CharacterOf(creature)!;
                var list = CharacterRecord.Inventory(now);
                int at = list.FindIndex(e => e == entry);
                if (at < 0)
                    return;
                list.RemoveAt(at);
                doc.SetCharacter(creature, CharacterRecord.WithInventory(now, list), $"Вынуть «{item.Title ?? item.Name}» из сумки «{marker.Title}»");
            }), "Вынуть из сумки");
            take.Padding = new Thickness(6, 0);
            var line = Ui.Row(take, Ui.Text("  " + item.Label, 12, item.Found ? null : Ui.Bad));
            line.Margin = new Thickness(8, 1, 0, 1);
            _properties.Children.Add(line);
        }

        // the level's keys first (they open its doors), then the game's things; no loot tables (a table is not an item)
        if (_bagThings == null || !ReferenceEquals(_bagThingsFor, doc.File))
        {
            _bagThings = [.. LevelObjects.Keys(doc.File, globals).Where(k => (k.Ref & RfcObjectInstance.LevelTemplateBit) != 0 && k.Found),
                          .. LevelObjects.ContainerItems(globals, int.MaxValue)];
            _bagThingsFor = doc.File;
        }
        // the keys of a level are nothing to a character who begins in any of them; the note of the story he gets from the game itself
        var things = hero ? _heroThings ??= LevelObjects.ContainerItems(globals, int.MaxValue).Where(t => !t.IsTable && (t.Ref & 0xC0000000) == 0 && CanBeHeld(t)).ToList() : _bagThings;
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 420,
            PlaceholderText = "＋ положить в сумку…",
            ItemsSource = things.Select(t => t.Label).ToList(),
            Margin = new Thickness(8, 2, 0, 6),
        };
        SearchList.SetView(add, ThingsView(things, globals));
        ToolTip.SetTip(add, hero ? "Вещи игры и свои предметы проекта: они будут у него с начала игры" : "Ключи этого уровня, затем вещи игры. Игрок заберёт их с тела (двойной щелчок по телу)");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex < 0)
                return;
            var thing = things[add.SelectedIndex];
            Later(() =>
            {
                var now = doc.CharacterOf(creature)!;
                var list = CharacterRecord.Inventory(now);
                var (x, y) = hero ? Hero.PlaceFor(list) : CharacterRecord.PlaceFor(list);
                list.Add(new InventoryEntry(thing.Ref, 0, x, y));
                doc.SetCharacter(creature, CharacterRecord.WithInventory(now, list), $"Положить «{thing.Title ?? thing.Name}» в сумку «{marker.Title}»");
            });
        };
        _properties.Children.Add(add);
    }

    /// <summary>«Сторона» and «Занятие»: the creature's side (who it attacks) and what it does when it is not fighting.</summary>
    private void AddRoleControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc)
    {
        var record = doc.CharacterOf(creature)!;
        var list = CharacterRecord.Roles(record);
        var roles = GameRoles();
        if (list == null || roles == null)
        {
            if (list == null)
                _properties.Children.Add(Ui.Text("Роли: запись старой версии игры — роли не правятся.", 12, Ui.Dim));
            return;
        }
        if (list.Any(e => !roles.Has(e.Id)))
        {
            _properties.Children.Add(Ui.Text($"Роли: {roles.Describe(list)} — есть роль, которой нет в игре; роли не правятся.", 12, Ui.Bad));
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 2, 0, 2) };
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

        void Change(List<RoleEntry> next, string text)
        {
            var now = doc.CharacterOf(creature)!;
            doc.SetCharacter(creature, CharacterRecord.WithRoles(now, next), text);
        }

        // the side: the first side role given; a creature with a story role only shows that role first
        uint faction = CharacterRoles.FactionOf(list);
        var ids = new List<uint>();
        var labels = new List<string>();
        if (faction == 0)
        {
            uint own = CharacterRoles.OwnRoleOf(list);
            ids.Add(0);
            labels.Add(own != 0 ? $"своя роль игры: {roles.Name(own)}" : "— нет —");
        }
        foreach (var (id, label) in CharacterRoles.Factions)
        {
            ids.Add(id);
            labels.Add($"{label} ({roles.Name(id)})");
        }
        Row("Сторона", Choice(labels, ids.IndexOf(faction), k =>
            {
                if (ids[k] != 0)
                    Change(roles.WithFaction(CharacterRecord.Roles(doc.CharacterOf(creature)!)!, ids[k]), $"Сторона «{marker.Title}»: {CharacterRoles.Factions.First(f => f.Id == ids[k]).Label}");
            }),
            "Чью сторону держит существо. Игра решает, нападать ли, по ролям: «Нежить», «Скелет», «Демон» враждебны людям, " +
            "«Человек» и «Животное» — нет (зомби с ролью «Человек» не нападёт первым, но ответит на удар). Роль ставится " +
            "первой — её отношения решают; сюжетные роли игры остаются.");

        uint activity = CharacterRoles.ActivityOf(list);
        var actIds = CharacterRoles.Activities.Select(a => a.Id).ToList();
        var actLabels = CharacterRoles.Activities.Select(a => a.Id == 0 ? a.Label : $"{a.Label} ({roles.Name(a.Id)})").ToList();
        if (!actIds.Contains(activity))
        {
            actIds.Insert(0, activity);
            actLabels.Insert(0, roles.Name(activity));
        }
        Row("Занятие", Choice(actLabels, actIds.IndexOf(activity), k =>
                Change(roles.WithActivity(CharacterRecord.Roles(doc.CharacterOf(creature)!)!, actIds[k]),
                       $"Занятие «{marker.Title}»: {CharacterRoles.Activities.FirstOrDefault(a => a.Id == actIds[k]).Label ?? roles.Name(actIds[k])}")),
            "Что существо делает, пока не дерётся: роль занятия игры задаёт Actor.Activity (стоит — 2, спит — 3, дозор — 7). " +
            "Бродит — от выхода к выходу и по комнатам; дозором — от выхода к выходу почти без остановок, поэтому в комнате без " +
            "выходов он просто встанет в углу (проверено в игре). Если на него напали, оно дерётся при любом занятии.");
        _properties.Children.Add(grid);
        var all = Ui.Text($"Роли в записи: {roles.Describe(list)}", 12, Ui.Dim);
        ToolTip.SetTip(all, "«*» — роль дана сама, «+N» — родитель N данных ролей. Новая роль встаёт в начало списка, как её ставит игра.");
        _properties.Children.Add(all);
    }
}
