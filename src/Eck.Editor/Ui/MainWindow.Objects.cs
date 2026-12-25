using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using System.Numerics;

namespace Eck.Editor.Ui;

/// <summary>
/// Properties of a chosen object's template (0.9.0): what a chest holds and which key a door takes, with the door's
/// lock. A change gives the object a level template of its own (LevelDocument.SetObjectTemplate), so other objects
/// of the same template stay as they were.
/// </summary>
public sealed partial class MainWindow
{
    private List<LevelObjects.ItemTemplate>? _containerThings;
    private RfcFile? _containerThingsFor;

    /// <summary>The «Содержимое» and «Замок» parts of an object's properties (nothing for an object without them).</summary>
    private void AddObjectTemplateControls(LevelObject o)
    {
        if (_doc is not { } doc || _globals is not { } globals || ObjectRecord(o.Instance) is not { } now)
            return;
        if (TemplateRecord.Part(now.Record, RdbPart.Container) is { } box && ContainerPart.IsValid(box))
            AddContainerControls(o, doc, globals, box);
        if (TemplateRecord.Part(now.Record, RdbPart.Door) is { Length: >= 8 } door)
            AddDoorControls(o, doc, globals, door);
        AddLinkControls(o, doc, globals, now.Record);
        AddObjectLook(o, doc);
        AddItemLink(o, now.Record);
    }

    /// <summary>
    /// The template record an object has now and its index kind: the level's own, or for a template of objdb.rdb a
    /// copy linked to it the way the game's levels have them (LevelTemplates.Derive); null for another base.
    /// </summary>
    private (byte[] Record, uint Kind)? ObjectRecord(RfcObjectInstance inst)
    {
        if (_doc is not { } doc || _globals is not { } globals)
            return null;
        if (inst.UsesLevelTemplate)
            return doc.LevelTemplates is { } t && t.Record(inst.TemplateId) is { } r ? (r, t.KindOf(inst.TemplateId)) : null;
        if (inst.UsesOtherBase || !globals.Database.Contains(inst.TemplateId))
            return null;
        return (LevelTemplates.Derive(globals.Database, inst.TemplateId), globals.Database.KindOf(inst.TemplateId));
    }

    /// <summary>The object's template with part <paramref name="kind"/> changed by <paramref name="change"/>.</summary>
    private void ChangePart(RfcObjectInstance inst, uint kind, Func<byte[], byte[]> change, string text)
    {
        if (_doc is not { } doc || ObjectRecord(inst) is not { } now || TemplateRecord.Part(now.Record, kind) is not { } part)
            return;
        doc.SetObjectTemplate(inst, TemplateRecord.WithPart(now.Record, kind, change(part)), now.Kind, text);
    }

    // ---------------------------------------------------------------- chest

    private void AddContainerControls(LevelObject o, LevelDocument doc, LevelObjects.Globals globals, byte[] box)
    {
        var inst = o.Instance;
        int largest = ContainerPart.LargestSize(box);
        _properties.Children.Add(Ui.Text("Содержимое", 14, Ui.Accent, FontWeight.SemiBold));
        _properties.Children.Add(Ui.Text($"Панель {ContainerPart.Width(box)} × {ContainerPart.Height(box)}, ёмкость {ContainerPart.Capacity(box)}, " +
                                         $"вещи размером до {largest}", 12, Ui.Dim));
        var entries = ContainerPart.Entries(box);
        if (entries.Count == 0)
            _properties.Children.Add(Ui.Text("Пусто", 12));
        for (int k = 0; k < entries.Count; k++)
        {
            int at = k;
            var e = entries[k];
            var thing = e.IsEmpty ? null : LevelObjects.DescribeRef(e.Ref, doc.File, globals);
            string label = thing?.Label ?? "— пустое место —";
            var take = Ui.Button("✕", () => Later(() => ChangePart(inst, RdbPart.Container, d =>
            {
                var list = ContainerPart.Entries(d);
                list.RemoveAt(at);
                return ContainerPart.WithEntries(d, list);
            }, $"Вынуть «{thing?.Title ?? thing?.Name ?? "пустое место"}» из «{o.Label}»")), "Вынуть");
            take.Padding = new Thickness(6, 0);
            var line = Ui.Row(take, Ui.Text("  " + label, 12, thing is { Found: false } ? Ui.Bad : null));
            line.Margin = new Thickness(8, 1, 0, 1);
            if (thing is { IsTable: true })
                ToolTip.SetTip(line, "Таблица: игра выбирает вещь (или ничего) случайно, когда загружает уровень");
            _properties.Children.Add(line);
        }

        // what can be put: the level's keys and tables, the game's tables, then the game's things of a fitting size
        if (_containerThings == null || !ReferenceEquals(_containerThingsFor, doc.File))
        {
            _containerThings = [.. LevelObjects.Keys(doc.File, globals).Where(k => (k.Ref & RfcObjectInstance.LevelTemplateBit) != 0),
                                .. LevelObjects.LootTables(doc.File, globals),
                                .. LevelObjects.ContainerItems(globals, int.MaxValue)];
            _containerThingsFor = doc.File;
        }
        var fits = _containerThings.Where(t => t.IsTable || t.Size <= largest).ToList();
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 420,
            PlaceholderText = "＋ положить…",
            ItemsSource = fits.Select(t => t.Label).ToList(),
            Margin = new Thickness(8, 2, 0, 6),
        };
        SearchList.SetView(add, ThingsView(fits, globals));
        ToolTip.SetTip(add, "Ключи и таблицы уровня, таблицы игры, затем вещи игры, которые влезают в это хранилище");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex < 0)
                return;
            var thing = fits[add.SelectedIndex];
            Later(() => ChangePart(inst, RdbPart.Container, d =>
            {
                var list = ContainerPart.Entries(d);
                list.Add(ContainerPart.NewEntry(d, thing.Ref, list.Count));
                return ContainerPart.WithEntries(d, list);
            }, $"Положить «{thing.Title ?? thing.Name}» в «{o.Label}»"));
        };
        _properties.Children.Add(add);
        _properties.Children.Add(Ui.Text(
            "Содержимое — свой шаблон этого хранилища в уровне: другие сундуки того же шаблона не меняются. Размер панели и " +
            "ёмкость игра берёт из шаблона игры.", 12, Ui.Dim));
    }

    // ---------------------------------------------------------------- door

    private void AddDoorControls(LevelObject o, LevelDocument doc, LevelObjects.Globals globals, byte[] door)
    {
        var inst = o.Instance;
        AddLeafControls(o, doc);
        _properties.Children.Add(Ui.Text("Замок", 14, Ui.Accent, FontWeight.SemiBold));
        var locked = new CheckBox
        {
            Content = Ui.Text("Заперта", 12),
            IsChecked = (inst.Variant & 1) != 0,
            Margin = new Thickness(8, 0, 0, 0),
            Tag = "door-locked",
        };
        ToolTip.SetTip(locked, "Дверь в начале игры заперта; открывает её ключ ниже (или механизм). Запертая створка закрывается: приоткрытую игра так и держала бы приоткрытой");
        locked.IsCheckedChanged += (_, _) =>
        {
            bool on = locked.IsChecked == true;
            if (on == ((inst.Variant & 1) != 0))
                return;
            string text = $"{(on ? "Запереть" : "Отпереть")} «{o.Label}»";
            Later(() => doc.Batch(text, () =>
            {
                doc.SetVariant(inst, on ? inst.Variant | 1 : inst.Variant & ~1u, text);
                if (on && DoorModel(o) is { } model)
                    doc.SetPoses(inst, DoorLeaf.Pose(model, inst.LocalMatrix, inst.SubChunks, _ => 0), text);
            }));
        };
        _properties.Children.Add(locked);
        AddDoorMechanism(o, door);

        uint key = DoorPart.Key(door);
        var keys = LevelObjects.Keys(doc.File, globals);
        if (key != 0 && !keys.Any(k => k.Ref == key))
        {
            // the reference names something else (a mechanism): shown, not changed
            _properties.Children.Add(Ui.Text($"Связана с «{LevelObjects.DescribeRef(key, doc.File, globals).Label}» — это не ключ, " +
                                             "редактор эту связь не меняет.", 12));
            return;
        }
        var refs = new List<uint> { 0 };
        var labels = new List<string> { "— без ключа —" };
        refs.AddRange(keys.Select(k => k.Ref));
        labels.AddRange(keys.Select(k => k.Label));
        var choice = Choice(labels, refs.IndexOf(key), k => ChangePart(inst, RdbPart.Door, d => DoorPart.WithKey(d, refs[k]),
                                                                        $"Ключ «{o.Label}»: {labels[k]}"));
        ToolTip.SetTip(choice, "Ключ, который отпирает дверь: ключи уровня (L), затем ключи игры (G)");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(8, 0, 0, 4) };
        var text = Ui.Text("Ключ", 12);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(choice, 1);
        row.Children.Add(text);
        row.Children.Add(choice);
        _properties.Children.Add(row);
        if (key != 0 && keys.FirstOrDefault(k => k.Ref == key) is { } current && (current.Ref & RfcObjectInstance.LevelTemplateBit) != 0)
            _properties.Children.Add(Ui.Text(WhereIsKey(doc, current.Ref), 12, Ui.Dim));
    }

    private readonly Dictionary<string, RfcFile?> _doorModels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The model file of a door (its hinges say how it opens); null — none, or it does not read.</summary>
    private RfcFile? DoorModel(LevelObject o) => o.ModelPath is { } path ? DoorModel(path) : null;

    private RfcFile? DoorModel(Eck.Core.Assets.AssetPath path)
    {
        if (_game is not { } game)
            return null;
        if (_doorModels.TryGetValue(path.ToString(), out var known))
            return known;
        RfcFile? model = null;
        try
        {
            model = game.ReadModel(game.ItemModelPath(path.Entry));
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or KeyNotFoundException)
        {
            Eck.Core.Diagnostics.Log.Warn("level", $"Модель двери {path} не читается: {ex.Message}");
        }
        return _doorModels[path.ToString()] = model;
    }

    /// <summary>
    /// How the moving parts of a thing of the game's template <paramref name="template"/> put at <paramref name="at"/> stand at the
    /// start (0.9.50): a door shut, the handle of a lever at «выкл»; null — nothing in it is kept by the level.
    /// </summary>
    private List<RfcRawChunk>? StartPoses(uint template, string model, Matrix4x4 at)
    {
        if (_globals is not { Database: var db } || DoorModel(new Eck.Core.Assets.AssetPath(LevelObjects.Library, model)) is not { } file)
            return null;
        if (db.Part(template, RdbPart.Door) != null)
            return DoorLeaf.Of(file).Count > 0 ? DoorLeaf.Pose(file, at, [], _ => 0) : null;
        return db.Part(template, RdbPart.Operative) is { } op && OperativeFields.Class(op) == 3 && LeverHandle.Of(file) != null
            ? LeverHandle.Pose(file, at, [], up: (OperativeFields.Flags(op) & 1) == 0)
            : null;
    }

    /// <summary>«Створка» (0.9.50): how open each leaf stands when the game begins.</summary>
    private void AddLeafControls(LevelObject o, LevelDocument doc)
    {
        var inst = o.Instance;
        if (DoorModel(o) is not { } model || DoorLeaf.Read(model, inst.LocalMatrix, inst.SubChunks) is not { Count: > 0 } leaves)
            return;
        _properties.Children.Add(Ui.Text(leaves.Count > 1 ? "Створки" : "Створка", 14, Ui.Accent, FontWeight.SemiBold));
        void Set(Func<DoorLeaf, float?> opening, string text) =>
            Later(() => doc.SetPoses(inst, DoorLeaf.Pose(model, inst.LocalMatrix, inst.SubChunks, opening), $"{text} «{o.Label}»"));
        for (int k = 0; k < leaves.Count; k++)
        {
            var (leaf, opening) = leaves[k];
            string unit = leaf.Slides ? "см" : "°";
            decimal now = Math.Round((decimal)Math.Clamp(opening * leaf.Travel, 0, leaf.Travel), leaf.Slides ? 0 : 1), most = Math.Round((decimal)leaf.Travel, leaf.Slides ? 0 : 1);
            var box = new NumericUpDown
            {
                Minimum = 0, Maximum = most, Increment = leaf.Slides ? 10 : 5, Value = now, FormatString = "0.#", Tag = $"door-leaf:{k}",
                Margin = new Thickness(8, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            box.ValueChanged += (_, _) =>
            {
                if (box.Value is { } v && v != now)
                    Set(l => l.Index == leaf.Index ? (float)v / leaf.Travel : null, v == 0 ? "Закрыть" : $"Открыть на {v:0.#} {unit}");
            };
            string tip = (leaf.Slides ? "Ездит вбок" : "Поворачивается на петлях") + $": 0 — закрыта, {most:0.#} {unit} — настежь (упор модели). Так она стоит в начале игры; дальше её двигают руками или механизмом.";
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var label = Ui.Text(leaves.Count > 1 ? $"Створка {k + 1} открыта, {unit}" : $"Открыта, {unit}", 12);
            label.Margin = new Thickness(8, 0, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(label, tip);
            ToolTip.SetTip(box, tip);
            Grid.SetColumn(box, 1);
            row.Children.Add(label);
            row.Children.Add(box);
            _properties.Children.Add(row);
        }
        var shut = Ui.Button("Закрыть", () => Set(_ => 0, "Закрыть"));
        shut.Tag = "door-shut";
        var wide = Ui.Button("Настежь", () => Set(_ => 1, "Открыть настежь"));
        wide.Tag = "door-wide";
        var buttons = Ui.Row(shut, wide);
        buttons.Margin = new Thickness(8, 2, 0, 4);
        _properties.Children.Add(buttons);
        AddDoorwayControls(o, doc, model);
        var poses = NodePose.Read(inst.SubChunks);
        if (leaves.Any(l => !poses.Any(p => string.Equals(p.Node, l.Leaf.Node, StringComparison.OrdinalIgnoreCase))))
        {
            var none = Ui.Text("Положение створки в уровне не записано — в игре она будет приоткрыта, как в модели. Нажмите «Закрыть» или поставьте угол.", 12, Ui.Bad);
            none.Tag = "door-no-pose";
            _properties.Children.Add(none);
        }
        else if ((inst.Variant & 1) != 0 && leaves.Any(l => l.Opening * l.Leaf.Travel > 2))
        {
            var ajar = Ui.Text("Дверь заперта приоткрытой: сквозь щель видно и можно пройти, а закрыть её нельзя.", 12, Ui.Accent);
            ajar.Tag = "door-locked-ajar";
            _properties.Children.Add(ajar);
        }
    }

    /// <summary>How far the kit looks for a doorway: for a door just added, and by the button.</summary>
    private const float DoorwayNear = 450, DoorwayFar = 3000;

    /// <summary>The nearest doorway of the level no door stands in; null — none so near, or the model is no door of a doorway.</summary>
    private DoorwayPlace? FreeDoorway(RfcFile? model, Vector3 at, float within, RfcObjectInstance? except = null)
    {
        if (_doc is not { Grid: { } grid } doc || model == null || !Doorways.Fits(model))
            return null;
        var doors = doc.Instances.Where(i => i != except && (ObjectRecord(i)?.Kind & (RdbPart.Door | RdbPart.Operative)) == RdbPart.Door).Select(i => i.LocalMatrix);
        return Doorways.Nearest(grid, at, within, doors);
    }

    /// <summary>A door and the doorway it stands in: into the nearest one, to the other side of it (0.9.50).</summary>
    private void AddDoorwayControls(LevelObject o, LevelDocument doc, RfcFile model)
    {
        if (doc.Grid is not { } grid || !Doorways.Fits(model))
            return;
        var inst = o.Instance;
        var standing = GridBrush.DoorwayOf(grid, inst.LocalMatrix) is var (c, r, side)
            ? Doorways.All(grid).Where(d => d.Column == c && d.Row == r && d.Side == side).Cast<DoorwayPlace?>().FirstOrDefault()
            : null;
        Button button;
        if (standing is { } here)
        {
            button = Ui.Button("Развернуть в проёме", () => Later(() => doc.Move(inst, here.Other.Door)), "Та же дверь в том же проёме, но открывается в другую сторону");
            button.Tag = "door-turn";
        }
        else
        {
            button = Ui.Button("Поставить в ближайший проём", () => Later(() =>
            {
                if (FreeDoorway(model, inst.Position, DoorwayFar, inst) is not { } place)
                {
                    _status.Text = $"Свободного проёма ближе {DoorwayFar / 100:0} м нет: сделайте его кистью «Стены и пол» (B → «Проём»).";
                    return;
                }
                doc.Move(inst, place.Door);
                _status.Text = $"«{o.Label}» стоит в проёме ({place.Middle.X:0}, {place.Middle.Z:0}). «Развернуть в проёме» — открывать в другую сторону.";
            }), "Дверь встаёт ровно в проём стены, как в уровнях игры; проём делает кисть «Стены и пол»");
            button.Tag = "door-doorway";
        }
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(8, 0, 0, 4);
        _properties.Children.Add(button);
    }

    /// <summary>«Механизм двери» (0.9.50): what the door does on a signal of a lever, a button, a plate and by itself.</summary>
    private void AddDoorMechanism(LevelObject o, byte[] door)
    {
        var inst = o.Instance;
        uint flags = DoorPart.Flags(door);
        var list = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        void Flag(uint bit, string title, string tip)
        {
            var box = new CheckBox { Content = Ui.Text(title, 12), IsChecked = (flags & bit) != 0, Tag = $"door-flag:{bit:X}", Margin = new Thickness(0, 0, 0, 0) };
            ToolTip.SetTip(box, tip);
            box.IsCheckedChanged += (_, _) =>
            {
                bool on = box.IsChecked == true;
                if (on != ((flags & bit) != 0))
                    Later(() => ChangePart(inst, RdbPart.Door, d => DoorPart.WithFlag(d, bit, on), $"{title}: {(on ? "да" : "нет")} — «{o.Label}»"));
            };
            list.Children.Add(box);
        }
        Flag(DoorPart.Motor, "Мотор: по сигналу открывается сама", "Сигнал рычага, кнопки или плиты открывает её до конца, заперта она или нет; створку на петлях конец сигнала и закроет. " +
             "Без мотора сигнал отпирает запертую дверь и приоткрывает её (запертая решётка отъезжает), а незапертую не трогает");
        Flag(DoorPart.ShutsOnEnd, "Закрывается, когда сигнал кончился", "Для решёток и потайных дверей, что ездят вбок: без этого они остаются открытыми. Дверь на петлях с мотором закроется быстрее");
        Flag(DoorPart.Inverted, "Сигнал наоборот", "Есть сигнал — закрыта, нет — открыта (так у ловушек-люков игры)");
        Flag(DoorPart.SelfLocks, "Закрылась — заперлась", "Стоит ей закрыться, она заперта: дальше — ключ или механизм");
        Flag(DoorPart.NoHand, "Рукой не взять", "Щелчок по ней ничего не делает — ни потянуть, ни отпереть ключом: только механизм");
        var more = new Expander
        {
            Header = Ui.Text("Механизм двери" + (flags & (DoorPart.Motor | DoorPart.ShutsOnEnd | DoorPart.Inverted | DoorPart.SelfLocks | DoorPart.NoHand)) switch { 0 => "", _ => " — настроен" }, 12),
            Content = list, IsExpanded = _doorMechanismOpen, Margin = new Thickness(8, 2, 0, 2), Tag = "door-mechanism", HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        more.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty)
                _doorMechanismOpen = more.IsExpanded;
        };
        _properties.Children.Add(more);
    }

    private bool _doorMechanismOpen;

    /// <summary>Where the level holds a key: lying in the level, in a chest, or nowhere.</summary>
    private static string WhereIsKey(LevelDocument doc, uint key)
    {
        int lying = doc.Instances.Count(i => i.Ref == key);
        int inChests = 0;
        if (doc.LevelTemplates is { } t)
        {
            foreach (var e in t.Entries)
            {
                if (t.Part(e.Id, RdbPart.Container) is { } box && ContainerPart.IsValid(box) && ContainerPart.Entries(box).Any(x => x.Ref == key))
                    inChests++;
            }
        }
        return lying == 0 && inChests == 0
            ? "Этот ключ в уровне нигде не лежит (может быть у существа или в таблице)."
            : $"Ключ в уровне: на полу — {lying}, в хранилищах — {inChests}.";
    }
}
