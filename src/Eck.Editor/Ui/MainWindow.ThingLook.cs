using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Вид» of a thing of the level (spec §7.3, §7.4; 0.9.47): an assembled weapon — its pieces, materials and dyes, a
/// garment — the materials and dyes of its layers, both — quality, wear and dirt. For a thing lying in the level and for
/// what a creature holds and wears. The change goes into the thing's own template (<see cref="ThingLook"/>); the view
/// shows it at once.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Whose things have their «Вид» open: the record and the slot (0, 1 — the hands, 2… — worn).</summary>
    private readonly HashSet<(object Record, int Slot)> _looksOpen = new();

    /// <summary>A thing whose look can be changed: an assembled weapon or a garment.</summary>
    private bool HasLook(uint reference) => ThingOf(reference) is { } t && (t.Recipe != null || t.Garment != null);

    /// <summary>A thing by its reference: its template record (a copy of the game's for one of objdb.rdb), the parts as the game has them.</summary>
    private (byte[] Record, uint Kind, FactoryRecipe? Recipe, byte[]? Weapon, byte[]? Garment, uint Source)? ThingOf(uint reference)
    {
        if ((_globals ?? _itemGlobals) is not { } globals || _game is not { } game || reference == 0 || (reference & 0xC0000000) == 0x40000000)
            return null;
        var objects = globals.Database;
        uint id = reference & 0x3FFFFFFF;
        bool own = (reference & RfcObjectInstance.LevelTemplateBit) != 0;
        if (own && _doc == null)
            return null;
        var level = own ? _doc!.LevelTemplates : null;
        if (own ? level?.Contains(id) != true : !objects.Contains(id))
            return null;
        var record = own ? level!.Record(id)! : LevelTemplates.Derive(objects, id);
        var weapon = LoadedPart.Of(reference, RdbPart.Weapon, level, objects);
        var model = LoadedPart.Of(reference, RdbPart.Item, level, objects) is { Length: >= 16 } item ? RdbDatabase.Text16(item) : null;
        var garment = LoadedPart.Of(reference, RdbPart.Apparel, level, objects);
        return (record, own ? level!.KindOf(id) : objects.KindOf(id), weapon != null ? FactoryRecipe.Load(game, model) : null, weapon,
            garment != null && Apparel.Read(garment) != null ? garment : null, own ? LoadedPart.SourceOf(id, level!) : id);
    }

    /// <summary>The «Вид» of a thing lying in the level, in its properties.</summary>
    private void AddObjectLook(LevelObject o, LevelDocument doc)
    {
        if (!HasLook(o.Instance.Ref))
            return;
        var title = Ui.Text("Вид", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 6, 0, 2);
        _properties.Children.Add(title);
        AddLookControls(_properties, o.Instance.Ref, o.Label, (record, kind, text) => doc.SetObjectTemplate(o.Instance, record, kind, text));
    }

    /// <summary>«Вид» of a creature's thing: a button that opens the controls under its line; null — it has nothing to change.</summary>
    private Button? LookButton(RfcCreature creature, int slot, uint reference)
    {
        if (!HasLook(reference))
            return null;
        bool open = _looksOpen.Contains((creature, slot));
        var button = Ui.Button(open ? "Вид ▴" : "Вид ▾", () => Later(() =>
        {
            if (!_looksOpen.Remove((creature, slot)))
                _looksOpen.Add((creature, slot));
            RefreshSelectionPanel();
        }), "Из чего сделана вещь: детали, материалы, краски, износ");
        button.Padding = new Thickness(6, 0);
        button.Tag = $"look-open:{slot}";
        return button;
    }

    /// <summary>The controls of a creature's thing, when its «Вид» is open.</summary>
    private void AddCreatureLook(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, int slot, uint reference, string name)
    {
        if (!_looksOpen.Contains((creature, slot)) || !HasLook(reference))
            return;
        var block = new StackPanel { Margin = new Thickness(10, 2, 0, 8) };
        AddLookControls(block, reference, name, (record, kind, text) => doc.SetCreatureThing(creature, reference, record, kind, (character, fresh) =>
        {
            if (slot < 2)
                return CharacterRecord.WithHeld(character, slot, fresh, SourceOfTemplate);
            var worn = CharacterRecord.Worn(character);
            worn[slot - 2] = fresh;
            return CharacterRecord.WithWorn(character, worn);
        }, $"{text} — «{marker.Title}»"));
        _properties.Children.Add(block);
    }

    private void AddLookControls(Panel to, uint reference, string name, Action<byte[], uint, string> change)
    {
        if (ThingOf(reference) is not { } thing)
            return;
        // a narrow panel: the names of the lines are kept short and may wrap, the lists get the rest
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("92,*"), Margin = new Thickness(0, 0, 0, 4) };
        void Row(string label, Control field, string tip)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(field, tip);
            ToolTip.SetTip(text, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }
        void Header(string label)
        {
            var text = Ui.Text(label, 12, Ui.Dim);
            text.Margin = new Thickness(0, 4, 0, 1);
            Grid.SetRow(text, grid.RowDefinitions.Count);
            Grid.SetColumnSpan(text, 2);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(text);
        }
        // a material and its dye side by side
        void Material(string label, string tag, int material, int dye, Action<int?, int?, string> set)
        {
            var list = FactoryNames.Materials(material);
            var box = Choice(list.Select(m => m.Name).ToList(), list.FindIndex(m => m.Id == material), k => set(list[k].Id, null, $"{label}: {list[k].Name}"));
            box.Tag = $"look-material:{tag}";
            box.Margin = new Thickness(4, 1, 0, 1);
            var palette = new DyePalette(dye);
            var flyout = new Flyout { Content = palette, Placement = PlacementMode.BottomEdgeAlignedRight };
            var swatch = new Button
            {
                Content = new Border { Width = 26, Height = 16, Background = DyePalette.BrushOf(dye), BorderBrush = Ui.Dim, BorderThickness = new Thickness(1) },
                Padding = new Thickness(3), Flyout = flyout, Tag = $"look-dye:{tag}", VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(swatch, $"Краска {dye}: столбец — оттенок, строка — светлее или темнее");
            palette.Picked += n =>
            {
                flyout.Hide();
                Later(() => set(null, n, $"{label}: краска {n}"));
            };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(swatch, 1);
            line.Children.Add(box);
            line.Children.Add(swatch);
            Row(label, line, "Материал игры и его краска");
        }
        void State(float quality, float wear, float dirt, Action<float, float, float, string> set)
        {
            void Percent(string label, float value, string tag, Action<float> put, string tip)
            {
                var box = new NumericUpDown
                {
                    Minimum = 0, Maximum = 100, Increment = 10, Value = (decimal)MathF.Round(value * 100), FormatString = "0", Tag = tag,
                    Margin = new Thickness(4, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                box.ValueChanged += (_, _) =>
                {
                    if (box.Value is { } v)
                        Later(() => put((float)v / 100f));
                };
                Row(label, box, tip);
            }
            Percent("Качество, %", quality, "look-quality", v => set(v, wear, dirt, $"качество {v * 100:0} %"), "Чем выше, тем ровнее и чище материал; оружие — сильнее, броня — крепче");
            Percent("Износ, %", wear, "look-wear", v => set(quality, v, dirt, $"износ {v * 100:0} %"), "Царапины, ржавчина, протёртая ткань; изношенное хуже и дешевле");
            Percent("Грязь, %", dirt, "look-dirt", v => set(quality, wear, v, $"грязь {v * 100:0} %"), "Только вид");
        }

        if (thing is { Recipe: { } recipe, Weapon: { } weapon })
        {
            uint example = WorldBuilder.ExampleSeed(reference);
            var look = Forge.Look(recipe, weapon, example);
            var source = thing.Source != 0 ? SourceWeapon(thing.Source) ?? weapon : weapon;
            void Change(byte[] part, string text) =>
                change(TemplateRecord.WithPart(thing.Record, RdbPart.Weapon, ThingLook.WithNumbers(recipe, part, example, source)), thing.Kind, $"«{name}»: {text}");

            to.Children.Add(Ui.Text(look.Example
                ? "Детали не записаны: игра подберёт их сама при каждой новой игре, показан один из вариантов. Любая правка запишет набор."
                : "Набор записан: в игре — такой же.", 12, Ui.Dim));
            for (int i = 0; i < Math.Min(recipe.Parts.Count, 16); i++)
            {
                int slot = i;
                var part = recipe.Parts[i];
                if (part.Variants.Count == 0 || part.Variants.Count == 1 && part.Chance > 99)
                    continue;
                string label = FactoryNames.Slot(part.Name);
                void Put(int k) => Change(ThingLook.WithPiece(recipe, weapon, example, slot, k), k == 0 ? $"{label} — нет" : $"{label} {k}");
                var names = new List<string> { "— нет —" };
                names.AddRange(part.Variants.Select((v, k) => $"{k + 1} из {part.Variants.Count} · {v.Model}"));
                var box = Choice(names, look.Choices[i], Put);
                box.Tag = $"look-piece:{i}";
                box.Margin = new Thickness(4, 1, 0, 1);
                box.Padding = new Thickness(6, 4, 0, 4);
                Button Step(string arrow, int by)
                {
                    var step = Ui.Button(arrow, () => Later(() =>
                    {
                        int k = Math.Clamp(look.Choices[slot] + by, 0, part.Variants.Count);
                        if (k != look.Choices[slot])
                            Put(k);
                    }), by > 0 ? "Следующая" : "Предыдущая");
                    step.Padding = new Thickness(3, 0);
                    step.Margin = new Thickness(1, 0, 0, 0);
                    step.Tag = $"look-step:{slot}:{by}";
                    return step;
                }
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
                var (back, next) = (Step("◂", -1), Step("▸", 1));
                Grid.SetColumn(back, 1);
                Grid.SetColumn(next, 2);
                line.Children.Add(box);
                line.Children.Add(back);
                line.Children.Add(next);
                Row(label, line, part.IsCut ? "Прорезь в другой детали: только рисунок" : "Деталь игры (Components.rpk)");
            }
            if (recipe.Groups.Count > 0)
                Header("Материалы и краски");
            for (int k = 0; k < Math.Min(recipe.Groups.Count, ThingLook.GroupsMax); k++)
            {
                int group = k;
                var m = look.Materials[k];
                Material(FactoryNames.Group(recipe.Groups[k].Name), k.ToString(), m.Material, m.Colour,
                    (material, dye, text) => Change(ThingLook.WithMaterial(recipe, weapon, example, group, material, dye), text));
            }
            State(look.Quality, look.Wear, look.Dirt, (q, w, d, text) => Change(ThingLook.WithWeaponState(recipe, weapon, example, q, w, d), text));
            to.Children.Add(grid);

            var random = Ui.Button("Другой набор", () => Later(() => Change(ThingLook.Drawn(recipe, weapon, (uint)Random.Shared.Next(1, int.MaxValue)), "другой набор")),
                                   "Детали, материалы и краски наугад — так, как их подбирает сама игра");
            random.HorizontalAlignment = HorizontalAlignment.Left;
            random.Tag = "look-random";
            to.Children.Add(random);

            var basis = (byte[])weapon.Clone();
            if (source.Length >= 0x40)
                source.AsSpan(0x30, 0x10).CopyTo(basis.AsSpan(0x30));
            var numbers = Forge.Numbers(recipe, look, basis);
            var says = Ui.Text($"В игре с этими деталями: вес {numbers[0x30]}, баланс {numbers[0x31]}, укол {numbers[0x33]}, рубящий {numbers[0x37]}, дробящий {numbers[0x38]}, " +
                               $"колющий {numbers[0x39]}" + (numbers[0x3A] != 0 ? $"; обратной стороной: рубящий {numbers[0x3D]}, дробящий {numbers[0x3E]}, колющий {numbers[0x3F]}" : "") + ".", 12, Ui.Dim);
            says.Tag = "look-numbers";
            says.Margin = new Thickness(0, 4, 0, 0);
            to.Children.Add(says);
            return;
        }

        if (thing.Garment is { } garment && Apparel.Read(garment) is { } worn)
        {
            void Change(byte[] part, string text) => change(TemplateRecord.WithPart(thing.Record, RdbPart.Apparel, part), thing.Kind, $"«{name}»: {text}");
            // the layers in the order of the part: the first is the main cloth
            int number = 0;
            for (int k = 0; k < Apparel.LayerCount; k++)
            {
                int layer = k;
                if (garment[Apparel.MaterialsAt + Apparel.MaterialSize * k + 1] == 0)
                    continue;
                var m = worn.Layers[number++];
                Material(number == 1 ? "Основа" : $"Слой {number}", k.ToString(), m.Material, m.Colour, (material, dye, text) => Change(ThingLook.WithLayer(garment, layer, material, dye), text));
            }
            State(worn.QualityAmount, worn.Wear / 255f, worn.Dirt / 255f, (q, w, d, text) => Change(ThingLook.WithGarmentState(garment, q, w, d), text));
            to.Children.Add(grid);
        }
    }

    /// <summary>The weapon's part of an item of the base with the project's numbers in it: what F5 gives the game to reckon from.</summary>
    private byte[]? SourceWeapon(uint id)
    {
        if ((_globals ?? _itemGlobals)?.Database.Record(id) is not { } record)
            return null;
        record = (byte[])record.Clone();
        if (CurrentItemEdits()?.Items.FirstOrDefault(i => i.Id == id) is { } changes)
            foreach (var (key, value) in changes.Stats)
                if (ItemStats.Find(key) is { } stat && ItemStats.Read(record, stat) != null)
                    ItemStats.Write(record, stat, value);
        return TemplateRecord.Part(record, RdbPart.Weapon);
    }

    /// <summary>
    /// A thing lying in the level changed its template: it is put into the view anew. The creature's own things —
    /// <see cref="SyncCreatureName"/>.
    /// </summary>
    private void RefreshThing(RfcObjectInstance instance)
    {
        if (EntryOfRecord(instance) is LevelObject { Category: LevelObjectKind.Weapon or LevelObjectKind.Apparel })
            RebuildObject(instance);
    }

    /// <summary>The object's models put into the view anew: its look or the places of its parts are others.</summary>
    private void RebuildObject(RfcObjectInstance instance)
    {
        if (_builder == null || _doc == null || EntryOfRecord(instance) is not LevelObject o)
            return;
        foreach (var item in _world.Items.Where(i => ReferenceEquals(i.Tag, o)).ToList())
            RemoveItem(item);
        _builder.LevelTemplates = _doc.File.ObjectDb?.Templates;
        if (_builder.AddLevelObject(o, o.Matrix, LevelView.LayerOf(o)))
            _syncEntries.Add(o);
    }
}
