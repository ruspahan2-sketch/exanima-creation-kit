using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Editor.Ui;

/// <summary>
/// Links of mechanisms (0.9.0): what a lever, a button, a plate or a secret switch sends its signal to (refA, refB),
/// its flags and timer; for a door, a gate, a fire — what drives it. The game sends a signal to the first object of
/// the level with the target's template, so a chosen target gets a template of its own when it shares one
/// (TemplateChange.Own); the links to the first object of that template go along with it.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A target in the lists: an object of the level or logic without an object (its template).</summary>
    private sealed record LinkChoice(string Label, RfcObjectInstance? Instance, uint Ref);

    /// <summary>The «Связи» part of an object's properties: for a mechanism — its targets and flags; for a target — what drives it.</summary>
    private void AddLinkControls(LevelObject o, LevelDocument doc, LevelObjects.Globals globals, byte[] record)
    {
        var op = TemplateRecord.Part(record, RdbPart.Operative);
        bool door = TemplateRecord.Part(record, RdbPart.Door) != null;
        bool source = OperativeFields.SendsSignal(op);
        bool target = OperativeFields.TakesSignal(op, door);
        if (OperativeFields.IsLampSwitch(op))
            AddLampControls(o, doc);
        if (!source && !target)
            return;
        _properties.Children.Add(Ui.Text("Связи", 14, Ui.Accent, FontWeight.SemiBold));
        if (source)
            AddSourceControls(o, doc, globals, op!);
        if (target)
            AddDrivenBy(o, doc, door ? TemplateRecord.Part(record, RdbPart.Door) : null);
        if (FloorPlates.Fits(o.Model))
            AddPlateControls(o, doc);
    }

    /// <summary>A lamp that its own handle lights and puts out (0.9.57): up — it burns, down — it does not (seen in the game).</summary>
    private void AddLampControls(LevelObject o, LevelDocument doc)
    {
        var inst = o.Instance;
        if (DoorModel(o) is not { } lamp || LeverHandle.Of(lamp) == null)
            return;
        string[] states = ["горит", "погашена"];
        var choice = Choice([.. states], LeverHandle.IsUp(lamp, inst.LocalMatrix, inst.SubChunks) == false ? 1 : 0,
            k => doc.SetPoses(inst, LeverHandle.Pose(lamp, inst.LocalMatrix, inst.SubChunks, up: k == 0), $"«{o.Label}»: {states[k]}"));
        choice.Tag = "lamp-lit";
        ToolTip.SetTip(choice, "Какой лампа будет в начале игры. В игре её зажигают и гасят ручкой: вверх — горит, вниз — погашена");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 2, 0, 2) };
        var text = Ui.Text("Лампа", 12);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(choice, 1);
        row.Children.Add(text);
        row.Children.Add(choice);
        _properties.Children.Add(row);
    }

    /// <summary>A plate made for a hole in the floor that lies on top of it (0.9.50): a man on it presses it too little to signal.</summary>
    private void AddPlateControls(LevelObject o, LevelDocument doc)
    {
        if (doc.Grid is not { } grid || FloorPlates.In(grid, o.Instance.LocalMatrix))
            return;
        var cell = FloorPlates.Cell(grid, o.Instance.Position);
        var note = Ui.Text(cell != null
            ? "Плита лежит поверх пола: под человеком она почти не опускается и сигнала не шлёт. В игре она стоит в плитке с выемкой."
            : "Эта плита работает только в плитке пола с выемкой, а она есть лишь у набора GEFS_UWA01. На любом полу работает «PressPlate U01».", 12, Ui.Bad);
        note.Tag = "plate-note";
        note.TextWrapping = TextWrapping.Wrap;
        _properties.Children.Add(note);
        if (cell is not { } place)
            return;
        var put = Ui.Button("Вставить в пол", () => Later(() => doc.Batch($"Вставить «{o.Label}» в пол", () =>
        {
            doc.SetGrid(FloorPlates.WithTile(grid, place), "Плитка с выемкой");
            doc.Move(o.Instance, FloorPlates.Place(grid, place));
        })), "Плитка под плитой сменится на плитку с выемкой, плита встанет в неё — как в уровнях игры");
        put.Tag = "plate-put";
        put.HorizontalAlignment = HorizontalAlignment.Left;
        put.Margin = new Thickness(8, 0, 0, 4);
        _properties.Children.Add(put);
    }

    private void AddSourceControls(LevelObject o, LevelDocument doc, LevelObjects.Globals globals, byte[] op)
    {
        var inst = o.Instance;
        int cls = OperativeFields.Class(op), sub = OperativeFields.Subclass(op), flags = OperativeFields.Flags(op);
        var lever = cls == 3 ? DoorModel(o) : null;
        string what = cls switch
        {
            3 => "Рычаг: ручку перевели во «вкл» (вниз) — шлёт цели 1, в «выкл» (вверх) — 0.",
            5 when (flags & 4) != 0 => "Нажимная плита: на неё наступили — шлёт цели 1, сошли — 0.",
            5 => "Кнопка: нажали — шлёт цели 1, отпустилась — 0.",
            _ => "Тайный рычажок: щелчок — через 2,1 с шлёт сигнал цели.",
        };
        _properties.Children.Add(Ui.Text($"{what} Игра ищет цель по шаблону: сигнал получает первый объект уровня с ним.", 12, Ui.Dim));

        var choices = LinkChoices(doc, o);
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
        foreach (var field in cls == 0 ? new[] { LinkField.A } : new[] { LinkField.A, LinkField.B })
        {
            uint now = OperativeFields.Target(op, field);
            var list = new List<LinkChoice>(choices);
            int chosen = now == 0 ? 0 : FindChoice(doc, list, now);
            if (chosen < 0)
            {
                var d = LevelObjects.DescribeRef(now, doc.File, globals);
                list.Insert(1, new LinkChoice($"{d.Title ?? d.Name} ({CharacterRecord.Code(now)}) — объекта с этим шаблоном в уровне нет", null, now));
                chosen = 1;
            }
            var f = field;
            Row(field == LinkField.A ? "Цель" : "Вторая цель",
                Choice(list.Select(c => c.Label).ToList(), chosen, k => SetLink(inst, o.Label, f, list[k], globals)),
                field == LinkField.A
                    ? "Кому идёт сигнал: двери и решётки, огонь, кнопки, логика уровня. Цель получает свой шаблон, если делит его с другими."
                    : "Вторая цель: работает с галочкой «Шлёт и во вторую цель» (флаг 0x10)");
        }
        // the handle at the start (0.9.50): the game takes the end it stands at as already told, so nothing is sent then
        bool swapped = (flags & 1) != 0;
        if (lever != null && LeverHandle.Of(lever) != null)
        {
            var up = LeverHandle.IsUp(lever, inst.LocalMatrix, inst.SubChunks);
            var handle = Choice([$"«выкл» — ручка {(swapped ? "внизу" : "вверху")}", $"«вкл» — ручка {(swapped ? "вверху" : "внизу")}"], up is not { } u ? -1 : u != swapped ? 0 : 1,
                k => doc.SetPoses(inst, LeverHandle.Pose(lever, inst.LocalMatrix, inst.SubChunks, up: k == 0 != swapped), $"Ручка «{o.Label}»: {(k == 0 ? "выкл" : "вкл")}"));
            handle.Tag = "lever-handle";
            handle.PlaceholderText = "не записано — встанет сама";
            Row("Ручка в начале", handle, "Где стоит ручка, когда начинается игра. Сигнала это не шлёт: он уйдёт, когда её переведут. Закрытой решётке нужен «выкл»: первый рывок её откроет");
        }
        _properties.Children.Add(grid);

        // flags of the mechanism, as the game reads them (GAMEPLAY_LOGIC.md §2)
        var flagBoxes = cls switch
        {
            3 => new (int Bit, string Text)[]
            {
                (0x2, "Пружина: ручка сама возвращается в покой"),
                (0x8, "Без «выкл»: каждый рывок переключает цель"),
                (0x1, "«Вкл» — верхнее положение ручки (обычно нижнее)"),
                (0x10, "Шлёт и во вторую цель"),
            },
            5 => new (int, string)[]
            {
                (0x2, "Отпускается сама"),
                (0x4, "Нажимная плита: давят тела, щелчком не нажать"),
                (0x8, "Переключатель: каждое нажатие переключает цель"),
                (0x10, "Шлёт и во вторую цель"),
            },
            _ => [],
        };
        foreach (var (bit, text) in flagBoxes)
        {
            var box = new CheckBox { Content = Ui.Text(text, 12), IsChecked = (flags & bit) != 0, Margin = new Thickness(8, 0, 0, 0) };
            ToolTip.SetTip(box, $"Флаг 0x{bit:X} механизма (по коду игры; в игре проверено не всё — GAMEPLAY_LOGIC.md §2)");
            box.IsCheckedChanged += (_, _) =>
            {
                bool on = box.IsChecked == true;
                string title = $"{(on ? "Включить" : "Снять")} «{text}» у «{o.Label}»";
                void Change() => ChangeOperative(inst, title, globals, d => OperativeFields.WithFlags(d, on ? OperativeFields.Flags(d) | bit : OperativeFields.Flags(d) & ~bit));
                // the ends change places: the handle goes to the other one, so that the lever stays «выкл» (or «вкл») as it was
                if (bit == 1 && lever != null && LeverHandle.IsUp(lever, inst.LocalMatrix, inst.SubChunks) is { } high)
                    Later(() => doc.Batch(title, () =>
                    {
                        Change();
                        doc.SetPoses(inst, LeverHandle.Pose(lever, inst.LocalMatrix, inst.SubChunks, !high), title);
                    }));
                else
                    Later(Change);
            };
            _properties.Children.Add(box);
        }
        if (cls == 3)
        {
            var timer = new TextBox { Text = OperativeFields.Timer(op).ToString(CultureInfo.InvariantCulture), MinWidth = 80, Margin = new Thickness(8, 2, 0, 2) };
            ToolTip.SetTip(timer, "Через сколько ручка сама вернётся и пошлёт «выкл», в десятых долях секунды: 50 — это 5 с " +
                                  "(по коду игры; у рычагов игры 2…100); 0 — без таймера. Enter — записать");
            void Apply()
            {
                if (!int.TryParse(timer.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < 0 || v > ushort.MaxValue)
                {
                    timer.Text = OperativeFields.Timer(op).ToString(CultureInfo.InvariantCulture);
                    return;
                }
                if (v != OperativeFields.Timer(op))
                    Later(() => ChangeOperative(inst, $"Таймер «{o.Label}»: {v}", globals, d => OperativeFields.WithTimer(d, v)));
            }
            timer.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Apply();
                    e.Handled = true;
                }
            };
            timer.LostFocus += (_, _) => Apply();
            int now = OperativeFields.Timer(op);
            var row = Ui.Row(Ui.Text("Таймер", 12), timer, Ui.Text("× 0,1 с", 12, Ui.Dim));
            row.Margin = new Thickness(0, 2, 0, 0);
            _properties.Children.Add(row);
            string meaning = now == 0 ? "без таймера: ручка остаётся, где её поставили"
                : OperativeFields.Return(op) is { Length: > 0 } back ? back
                : "не действует: ручка с пружиной возвращается сразу";
            var seconds = Ui.Text(char.ToUpper(meaning[0], CultureInfo.CurrentCulture) + meaning[1..] + ".", 12, Ui.Dim);
            seconds.Tag = "lever-seconds";
            seconds.TextWrapping = TextWrapping.Wrap;
            seconds.Margin = new Thickness(8, 0, 0, 2);
            _properties.Children.Add(seconds);
        }
    }

    /// <summary>What drives a target: the mechanisms whose refA or refB is its template; why a signal may do nothing.</summary>
    private void AddDrivenBy(LevelObject o, LevelDocument doc, byte[]? door)
    {
        var inst = o.Instance;
        if (!inst.UsesLevelTemplate || doc.LevelTemplates is not { } table)
        {
            _properties.Children.Add(Ui.Text("Им ничто не управляет (шаблон игры: связи бывают только у шаблонов уровня).", 12, Ui.Dim));
            return;
        }
        var incoming = LevelLinks.To(table, inst.Ref);
        var first = doc.Instances.FirstOrDefault(i => i.Ref == inst.Ref);
        int sharing = doc.Instances.Count(i => i.Ref == inst.Ref);
        if (incoming.Count == 0)
        {
            _properties.Children.Add(Ui.Text("Им ничто не управляет. Цель задают у рычага или кнопки: блок «Связи», список «Цель».", 12, Ui.Dim));
            return;
        }
        _properties.Children.Add(Ui.Text("Им управляют:", 12));
        foreach (var link in incoming)
        {
            uint id = link.From & 0x3FFFFFFF;
            var from = doc.Instances.FirstOrDefault(i => i.Ref == link.From);
            string where = from != null ? $", {Vector3.Distance(from.Position, inst.Position) / 100:0.#} м отсюда" : " — логика без объекта";
            var line = Ui.Text($"  {table.Name(id) ?? $"#{id}"} (L{id}), {(link.Field == LinkField.A ? "цель" : "вторая цель")}{where}", 12);
            line.Margin = new Thickness(8, 0, 0, 0);
            _properties.Children.Add(line);
        }
        if (sharing > 1)
            _properties.Children.Add(Ui.Text(ReferenceEquals(first, inst)
                ? $"Этот шаблон у {sharing} объектов: сигнал получает этот — он первый."
                : $"Этот шаблон у {sharing} объектов: сигнал получает первый, не этот. Выберите этот объект целью у рычага — он получит свой шаблон.",
                12, Ui.Bad));
        if (door != null && (DoorPart.Flags(door) & DoorPart.Motor) == 0)
        {
            // as the game's own levers without a timer have it; in the game the gate moves by a few centimetres
            var note = Ui.Text((inst.Variant & 1) != 0
                ? "Мотора у неё нет: сигнал её только отпирает, дальше её двигают рукой."
                : "Мотора у неё нет, и она не заперта: сигнал «вкл» с ней ничего не сделает.", 12, Ui.Accent);
            note.Tag = "door-no-motor";
            note.TextWrapping = TextWrapping.Wrap;
            _properties.Children.Add(note);
            var drive = Ui.Button("Пусть открывается сама", () => Later(() => Drive(doc, inst, $"Мотор «{o.Label}»")),
                "Включит мотор: по сигналу откроется до конца, сигнал кончился — закроется");
            drive.Tag = "door-drive";
            drive.HorizontalAlignment = HorizontalAlignment.Left;
            drive.Margin = new Thickness(8, 0, 0, 4);
            _properties.Children.Add(drive);
        }
    }

    /// <summary>
    /// A door that its mechanism opens and shuts by itself (0.9.50): the motor on (<see cref="DoorPart.Driven"/>), a gate that stands
    /// shut also locked — nobody pushes it aside. One edit; false — it was so already, or it is no door.
    /// </summary>
    private bool Drive(LevelDocument doc, RfcObjectInstance door, string text)
    {
        if (ObjectRecord(door) is not { } now || TemplateRecord.Part(now.Record, RdbPart.Door) is not { } part || (DoorPart.Flags(part) & DoorPart.Motor) != 0)
            return false;
        var db = door.UsesLevelTemplate ? doc.LevelTemplates : _globals?.Database;
        var file = (db?.Model(door.TemplateId) ?? _globals?.Database.Model(door.TemplateId)) is { Length: > 0 } model
            ? DoorModel(new Eck.Core.Assets.AssetPath(LevelObjects.Library, model)) : null;
        var leaves = file == null ? [] : DoorLeaf.Read(file, door.LocalMatrix, door.SubChunks);
        bool slides = leaves.Any(l => l.Leaf.Slides);
        doc.Batch(text, () =>
        {
            ChangePart(door, RdbPart.Door, d => DoorPart.Driven(d, slides), text);
            if (slides && (door.Variant & 1) == 0 && leaves.All(l => l.Opening * l.Leaf.Travel < 20))
                doc.SetVariant(door, door.Variant | 1, text);
        });
        return true;
    }

    /// <summary>What a mechanism can be linked to: nothing; the doors, fires and buttons of the level by distance; logic without objects.</summary>
    private List<LinkChoice> LinkChoices(LevelDocument doc, LevelObject source)
    {
        var list = new List<LinkChoice> { new("— нет цели —", null, 0) };
        var table = doc.LevelTemplates;
        var game = _globals?.Database;
        var objects = new Dictionary<RfcObjectInstance, LevelObject>(ReferenceEqualityComparer.Instance);
        foreach (var x in _level?.Objects ?? [])
            objects[x.Instance] = x;
        var near = new List<(float Distance, LinkChoice Choice)>();
        foreach (var inst in doc.Instances)
        {
            if (ReferenceEquals(inst, source.Instance))
                continue;
            var db = inst.UsesLevelTemplate ? table : inst.UsesOtherBase ? null : game;
            if (db == null || !db.Contains(inst.TemplateId))
                continue;
            bool isDoor = db.Part(inst.TemplateId, RdbPart.Door) != null;
            var op = db.Part(inst.TemplateId, RdbPart.Operative);
            if (!OperativeFields.TakesSignal(op, isDoor) || op is { Length: > 0 } && op[0] == 7)
                continue;
            string kind = isDoor ? "дверь" : op![0] == 6 ? "огонь" : "кнопка";
            string name = objects.TryGetValue(inst, out var lo) ? lo.Label : db.Name(inst.TemplateId) ?? $"#{inst.TemplateId}";
            float d = Vector3.Distance(inst.Position, source.Position);
            near.Add((d, new LinkChoice($"{kind} «{name}» ({CharacterRecord.Code(inst.Ref)}), {d / 100:0.#} м", inst, inst.Ref)));
        }
        list.AddRange(near.OrderBy(n => n.Distance).Select(n => n.Choice));
        if (table != null)
        {
            foreach (var e in table.Entries)
            {
                if (table.Part(e.Id, RdbPart.Operative) is { Length: > 1 } op && op[0] == 7)
                    list.Add(new LinkChoice($"логика «{table.Name(e.Id) ?? $"#{e.Id}"}» (L{e.Id}), без объекта", null, RfcObjectInstance.LevelTemplateBit | e.Id));
            }
        }
        return list;
    }

    /// <summary>The choice a reference means now: the first object of the level with it (that is where the game sends), or that logic.</summary>
    private static int FindChoice(LevelDocument doc, List<LinkChoice> list, uint reference)
    {
        var first = doc.Instances.FirstOrDefault(i => i.Ref == reference);
        return first != null ? list.FindIndex(c => ReferenceEquals(c.Instance, first)) : list.FindIndex(c => c.Instance == null && c.Ref == reference);
    }

    private void SetLink(RfcObjectInstance source, string label, LinkField field, LinkChoice choice, LevelObjects.Globals globals)
    {
        if (_doc is not { } doc)
            return;
        try
        {
            string text = $"{(field == LinkField.A ? "Цель" : "Вторая цель")} «{label}»: {choice.Label}";
            bool driven = false;
            doc.Batch(text, () =>
            {
                doc.ChangeTemplates(source, text, c =>
                {
                    uint mine = c.Own(source, globals.Database);
                    uint target = choice.Instance != null ? c.Own(choice.Instance, globals.Database) : choice.Ref;
                    var record = c.Record(mine);
                    c.Put(mine, TemplateRecord.WithPart(record, RdbPart.Operative,
                        OperativeFields.WithTarget(TemplateRecord.Part(record, RdbPart.Operative)!, field, target)));
                });
                // a gate without a motor would only be unlocked: the one a mechanism is given opens by itself
                driven = choice.Instance != null && Drive(doc, choice.Instance, text);
            });
            if (driven)
                _status.Text = $"{text}. Мотор включён: откроется и закроется сама (снять — у неё в «Механизме двери»).";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _status.Text = "Связь не записана: " + ex.Message;
        }
    }

    private void ChangeOperative(RfcObjectInstance source, string text, LevelObjects.Globals globals, Func<byte[], byte[]> change)
    {
        if (_doc is not { } doc)
            return;
        doc.ChangeTemplates(source, text, c =>
        {
            uint mine = c.Own(source, globals.Database);
            var record = c.Record(mine);
            c.Put(mine, TemplateRecord.WithPart(record, RdbPart.Operative, change(TemplateRecord.Part(record, RdbPart.Operative)!)));
        });
    }
}
