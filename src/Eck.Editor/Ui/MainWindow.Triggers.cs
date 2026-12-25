using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Triggers of the level (spec §5.1 transitions, spawn points, checkpoints; §11 events): «Правка → Добавить триггер»
/// makes one like the game's own (TriggerTemplates presets), the properties panel changes its kind, name, size, the
/// level and passage of an exit or arrival, its script. Every change is the trigger's own template in the level
/// (<see cref="LevelDocument.SetObjectTemplate"/>), one Ctrl+Z. What the game does with a new trigger the kit has not
/// watched: the formats are the game's, the behaviour is the game's own triggers' (docs/EDITOR_LIMITATIONS.md).
/// </summary>
public partial class MainWindow
{
    /// <summary>The triggers of the game's levels by locale (read once, off the UI thread), for the passage check.</summary>
    private readonly Dictionary<uint, List<TriggerPlace>> _levelTriggers = new();

    /// <summary>The last passage check shown (the self-test reads it).</summary>
    public string PassageCheck { get; private set; } = "";

    private EventsWindow? _eventsWindow;

    /// <summary>Opens (or brings forward) the «События уровня» window of the open level.</summary>
    public EventsWindow ShowEvents()
    {
        if (_eventsWindow is { IsVisible: true })
        {
            _eventsWindow.Refresh();
            _eventsWindow.Activate();
            return _eventsWindow;
        }
        _eventsWindow = new EventsWindow(LevelEventRows, entry => SelectEntry(entry), (kind, checkpoint) => AddTrigger(kind, checkpoint), () => ShowRules());
        if (Program.SelfTestDir != null)
        {
            _eventsWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            _eventsWindow.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_eventsWindow);
        }
        GameLook.Dress(_eventsWindow);
        _eventsWindow.Closed += (_, _) => _eventsWindow = null;
        _eventsWindow.Show(this);
        return _eventsWindow;
    }

    /// <summary>The events of the open level (its objects as the editor shows them now).</summary>
    private IReadOnlyList<LevelEvent> LevelEventRows()
    {
        if (_level == null || _globals == null)
            return [];
        var file = _doc?.File ?? _level.File;
        return file == null ? [] : LevelEvents.Of(file, _level.Objects, _globals);
    }

    /// <summary>The window's table follows the level's edits.</summary>
    private void RefreshEventsWindow()
    {
        if (_eventsWindow is { IsVisible: true } w)
            Dispatcher.UIThread.Post(w.Refresh);
    }

    private MenuItem TriggerMenu() => Ui.Menu("Добавить триггер",
        Ui.Hinted("Контрольная точка", "Сохраняет игру, когда персонаж входит (как в exanima01)", () => AddTrigger(TriggerKind.Script, checkpoint: true)),
        Ui.Hinted("Выход в другой уровень", "Персонаж входит — игра переводит его в выбранный уровень", () => AddTrigger(TriggerKind.Exit)),
        Ui.Hinted("Точка прибытия", "Сюда игра ставит персонажа, пришедшего из другого уровня", () => AddTrigger(TriggerKind.Arrival)),
        Ui.Hinted("Зона со скриптом", "Скрипт игры при входе (разговоры, события)", () => AddTrigger(TriggerKind.Script)),
        Ui.Hinted("Воспоминание", "Событие GameEvent, пока персонаж внутри", () => AddTrigger(TriggerKind.Memory)),
        Ui.Hinted("Тревога", "Игрок входит без пропуска — просыпаются спящие стражи в 8 м (как големы у проходов exanima06). " +
                                  "Засада: в свойствах тревоги — «Сделать стражами существ в 8 м»", () => AddTrigger(TriggerKind.Alarm)));

    /// <summary>
    /// The locale of the level being edited: the game's level it replaces (the start room goes in place of exanima01),
    /// null for a level of another name.
    /// </summary>
    private TriggerLocale? HereLocale => _doc is not { } d ? null
        : StartRoomLevel.IsProjectSource(d.Source) ? TriggerTemplates.LocaleOfLevel(StoryStart.Level.Entry)
        : TriggerTemplates.LocaleOfLevel(d.Source.Entry);

    /// <summary>
    /// A new trigger of <paramref name="kind"/> (a checkpoint with <paramref name="checkpoint"/>) standing on the floor at
    /// <paramref name="floor"/> (null: the surface in the middle of the view); chosen. An exit leads to the next level,
    /// an arrival comes from it (the passage 0, as single passages of the game have).
    /// </summary>
    public RfcObjectInstance? AddTrigger(TriggerKind kind, bool checkpoint = false, Vector3? floor = null)
    {
        if (_doc is not { } doc || _level?.Facility != null)
        {
            _status.Text = NotEditableText(null);
            return null;
        }
        _view.EndTool(false);
        var here = HereLocale;
        // where an exit leads by default: the next level of the story (exanima01 → exanima02), else exanima02
        var next = TriggerTemplates.LevelLocales.SkipWhile(l => l != here).Skip(1).FirstOrDefault() ?? TriggerTemplates.Locale(3)!;
        uint memory = TriggerTemplates.FreeMemoryBit(_level!.Objects.Where(o => o.Trigger?.Kind == TriggerKind.Memory).Select(o => o.Trigger!.B));
        if (kind == TriggerKind.Memory && memory == 0)
        {
            _status.Text = "Все 9 битов воспоминаний модов (0x80–0x8000) в этом уровне уже заняты.";
            return null;
        }
        var (name, trigger) = checkpoint ? TriggerTemplates.Checkpoint() : TriggerTemplates.Preset(kind, next.Id, memory);
        var at = (floor ?? DropPoint()) + new Vector3(0, trigger.Size.Y, 0);
        string what = TriggerTemplates.KindText(kind, checkpoint);
        RfcObjectInstance inst;
        try
        {
            inst = doc.AddTemplateInstance(TriggerTemplates.Record(name, trigger), TriggerTemplates.IndexKind, Matrix4x4.CreateTranslation(at), what);
        }
        catch (InvalidOperationException e)
        {
            _status.Text = e.Message;
            return null;
        }
        SelectRecord(inst);
        _status.Text = $"Добавлен триггер «{what}» в точке ({at.X:0}, {at.Y:0}, {at.Z:0}). Вид, размер и " +
                       (kind is TriggerKind.Exit or TriggerKind.Arrival ? "уровень" : kind == TriggerKind.Alarm ? "пропуск" : "скрипт") +
                       " — в свойствах справа; G — двигать, Ctrl+Z — отменить. Что игра сделает с ним, проверяется в игре (F5).";
        Log.Info("level", $"{doc.Source}: добавлен триггер {what} «{name}» в ({at.X:0}, {at.Y:0}, {at.Z:0})");
        return inst;
    }

    /// <summary>The trigger's template changed (an edit, its undo): the entry takes its new name and part, the list its label.</summary>
    private bool RefreshTrigger(RfcObjectInstance inst)
    {
        if (_doc == null || _globals == null || !_wrappers.TryGetValue(inst, out var o) || o.Trigger == null)
            return false;
        var fresh = LevelObjects.Describe(_doc.File, inst, _globals);
        if (fresh.Trigger == null || (fresh.Trigger == o.Trigger && fresh.Name == o.Name))
            return false;
        o.Trigger = fresh.Trigger;
        o.Name = fresh.Name;
        return true;
    }

    /// <summary>The selected trigger's template with its part and name changed; one edit.</summary>
    private void ChangeTrigger(RfcObjectInstance inst, Func<LevelTrigger, LevelTrigger> change, string text, Func<LevelTrigger, string, string?>? rename = null)
    {
        if (_doc is not { } doc || ObjectRecord(inst) is not { } now || LevelTrigger.Parse(TemplateRecord.Part(now.Record, RdbPart.Trigger)) is not { } t)
            return;
        var after = change(t);
        var record = TriggerTemplates.WithTrigger(now.Record, after);
        string name = TriggerTemplates.Name(now.Record);
        if (rename?.Invoke(after, name) is { } newName && newName != name)
            record = TriggerTemplates.WithName(record, newName);
        doc.SetObjectTemplate(inst, record, now.Kind, text);
    }

    /// <summary>An exit or arrival keeps the name the game gives such triggers when it had it (">exanima02", "Exanima02").</summary>
    private static string? FollowName(LevelTrigger before, LevelTrigger after, string name)
    {
        var old = TriggerTemplates.NameFor(before.Kind, before.B);
        bool usual = old != null && string.Equals(old, name, StringComparison.OrdinalIgnoreCase) || name is "Zone" or "Checkpoint" or "Alarm" ||
                     name.StartsWith("XAU_Memory_", StringComparison.Ordinal) || name.StartsWith("Memory_", StringComparison.Ordinal);
        if (!usual)
            return null;
        return TriggerTemplates.NameFor(after.Kind, after.B) ?? after.Kind switch
        {
            TriggerKind.Memory => TriggerTemplates.MemoryName(after.B),
            TriggerKind.Script when after.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase) => "Checkpoint",
            TriggerKind.Script => "Zone",
            TriggerKind.Alarm => "Alarm",
            _ => null,
        };
    }

    // ---------------------------------------------------------------- commands the panel and the self-test use

    /// <summary>The selected trigger becomes another kind (the game's flags of that kind; an exit or arrival gets a level).</summary>
    public void SetTriggerKind(RfcObjectInstance inst, TriggerKind kind, bool checkpoint = false)
    {
        ChangeTrigger(inst, t =>
        {
            var after = TriggerTemplates.AsKind(t, kind);
            if (kind is TriggerKind.Exit or TriggerKind.Arrival && TriggerTemplates.Locale(after.B)?.Level == null)
                after = after with { B = (TriggerTemplates.LevelLocales.SkipWhile(l => l != HereLocale).Skip(1).FirstOrDefault() ?? TriggerTemplates.Locale(3)!).Id };
            if (kind is TriggerKind.Exit or TriggerKind.Arrival)
                after = after with { Script = "" };
            if (kind == TriggerKind.Memory)
            {
                uint bit = TriggerTemplates.IsMemoryBit(after.B) ? after.B
                    : TriggerTemplates.FreeMemoryBit(_level?.Objects.Where(o => o.Trigger?.Kind == TriggerKind.Memory).Select(o => o.Trigger!.B) ?? []);
                after = after with { A = 0, B = bit, Script = TriggerTemplates.MemoryScript(bit) };
            }
            if (checkpoint)
                after = after with { A = 0, B = 0, Script = TriggerTemplates.Checkpoint().Trigger.Script };
            return after;
        }, $"Триггер: {TriggerTemplates.KindText(kind, checkpoint).ToLowerInvariant()}", (after, name) => FollowName(LevelTriggerOf(inst)!, after, name));
    }

    /// <summary>The level an exit leads to or an arrival comes from (field b).</summary>
    public void SetTriggerLevel(RfcObjectInstance inst, uint locale) =>
        ChangeTrigger(inst, t => t with { B = locale }, $"Триггер: уровень {TriggerTemplates.Locale(locale)?.Name}",
                      (after, name) => FollowName(LevelTriggerOf(inst)!, after, name));

    /// <summary>The passage's number (field a): an exit's a meets the arrival of the same a in the level it leads to.</summary>
    public void SetTriggerGate(RfcObjectInstance inst, uint gate) =>
        ChangeTrigger(inst, t => t with { A = gate }, $"Триггер: проход {gate}");

    /// <summary>The full size in centimetres (the part keeps halves).</summary>
    public void SetTriggerSize(RfcObjectInstance inst, Vector3 full) =>
        ChangeTrigger(inst, t => t with { Size = Vector3.Clamp(full / 2, Vector3.One, new Vector3(TriggerTemplates.MaxHalf)) },
                      $"Триггер: размер {full.X:0} × {full.Y:0} × {full.Z:0} см");

    public void SetTriggerScript(RfcObjectInstance inst, string script) =>
        ChangeTrigger(inst, t => t with { Script = script }, "Триггер: скрипт", (after, name) => FollowName(LevelTriggerOf(inst)!, after, name));

    public void SetTriggerName(RfcObjectInstance inst, string name) =>
        ChangeTrigger(inst, t => t, $"Триггер: имя «{name}»", (_, _) => name);

    /// <summary>An alarm's pass (field b): a thing of objdb.rdb the player may carry to pass without an alarm; 0 — none.</summary>
    public void SetTriggerPass(RfcObjectInstance inst, uint pass) =>
        ChangeTrigger(inst, t => t with { B = pass }, pass == 0 ? "Тревога: без пропуска" : $"Тревога: пропуск {CharacterRecord.Code(pass)}");

    public void SetTriggerFields(RfcObjectInstance inst, uint a, uint b, uint flags) =>
        ChangeTrigger(inst, t => t with { A = a, B = b, Flags = flags }, "Триггер: поля a, b, флаги");

    /// <summary>
    /// «Сделать стражами големов в 8 м» (an ambush, 0.9.40): every golem within 8 m of the alarm that does not sleep yet
    /// becomes a guard (<see cref="AlarmGuards.WithGuard"/>), all in one edit; the number made, 0 when none.
    /// </summary>
    public int MakeAlarmGuards(RfcObjectInstance inst)
    {
        if (_doc is not { } doc || LevelTriggerOf(inst) is not { Kind: TriggerKind.Alarm } ||
            _level?.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, inst)) is not { } o)
            return 0;
        var awake = AlarmGuards.Awake(doc.Creatures, doc.CharacterOf, o.Position);
        if (awake.Count == 0 || GameRoles() is not { } roles)
            return 0;
        int made = 0;
        try
        {
            doc.Batch($"Засада у «{o.Name}»: стражей {awake.Count}", () =>
            {
                foreach (var g in awake)
                {
                    doc.SetCharacter(g.Creature, AlarmGuards.WithGuard(doc.CharacterOf(g.Creature)!, roles), $"Страж спит до тревоги: «{g.Name}»");
                    made++;
                }
            });
            _status.Text = $"Засада у «{o.Name}»: {string.Join(", ", awake.Select(g => g.Name))} спят до тревоги. Ctrl+Z — отменить.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            _status.Text = $"Засада: сделано стражей {made} из {awake.Count} — {ex.Message}";
        }
        return made;
    }

    /// <summary>«Собрать скрипт из блоков» for a trigger (0.9.35); null — the object is no trigger.</summary>
    public ScriptBlocksWindow? ShowScriptBlocks(RfcObjectInstance inst, bool show = true)
    {
        if (LevelTriggerOf(inst) is not { } t)
            return null;
        var name = ObjectRecord(inst) is { } r ? TriggerTemplates.Name(r.Record) : "триггер";
        var w = new ScriptBlocksWindow(name, t.Script, _plugins.ScriptBlocks.Select(c => c.Item), text => SetTriggerScript(inst, text), _project);
        if (show)
            Ui.Quiet(w).Show(this);
        return w;
    }

    private LevelTrigger? LevelTriggerOf(RfcObjectInstance inst) =>
        ObjectRecord(inst) is { } now ? LevelTrigger.Parse(TemplateRecord.Part(now.Record, RdbPart.Trigger)) : null;

    // ---------------------------------------------------------------- panel

    private void AddTriggerControls(LevelObject o, LevelTrigger t)
    {
        var inst = o.Instance;
        _properties.Children.Add(Ui.Text("Триггер", 14, Ui.Accent, FontWeight.SemiBold));
        _properties.Children.Add(Ui.Text(t.Kind switch
        {
            TriggerKind.Exit => "Выход: персонаж входит в объём — игра переводит его в другой уровень.",
            TriggerKind.Arrival => "Точка прибытия: сюда игра ставит персонажа, пришедшего из другого уровня.",
            TriggerKind.Memory => "Воспоминание: пока игрок внутри, игра выполняет GameEvent — надпись воспоминания, один раз за игру на " +
                                  "каждый бит и только у героя с особой чертой (как у героя сюжета, GAMEPLAY_LOGIC §7.4).",
            TriggerKind.Script when t.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase) =>
                "Контрольная точка: игрок входит — игра сохраняется (если контрольные точки в игре включены).",
            TriggerKind.Alarm => "Тревога: игрок входит, а пропуска (вещи ниже) нет ни в сумке, ни в сумках внутри неё — просыпаются " +
                                 "спящие стражи в 8 м от центра зоны и идут на игрока (так у проходов exanima06 стоят пары големов). " +
                                 "Обычные существа тревогу не слышат; других персонажей, кроме игрока, тревога не замечает.",
            TriggerKind.Script => "Зона: персонаж входит — игра выполняет скрипт.",
            _ => "Триггер другого вида: редактор показывает его поля как есть.",
        }, 12));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(8, 2, 0, 2) };
        int row = 0;
        void Put(string label, Control c, string? tip = null)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Ui.Text(label, 12);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(l, row);
            Grid.SetRow(c, row);
            Grid.SetColumn(c, 1);
            if (tip != null)
                ToolTip.SetTip(c, tip);
            grid.Children.Add(l);
            grid.Children.Add(c);
            row++;
        }

        // kind
        bool isCheckpoint = t.Kind == TriggerKind.Script && t.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase);
        var kinds = new List<(TriggerKind Kind, bool Checkpoint)>
        {
            (TriggerKind.Script, true), (TriggerKind.Exit, false), (TriggerKind.Arrival, false), (TriggerKind.Script, false),
            (TriggerKind.Memory, false), (TriggerKind.Alarm, false),
        };
        if (t.Kind == TriggerKind.Other)
            kinds.Add((TriggerKind.Other, false));
        int chosen = kinds.FindIndex(k => k.Kind == t.Kind && k.Checkpoint == isCheckpoint);
        var kindBox = Choice(kinds.Select(k => TriggerTemplates.KindText(k.Kind, k.Checkpoint)).ToList(), chosen, k =>
        {
            if (kinds[k].Kind != TriggerKind.Other)
                SetTriggerKind(inst, kinds[k].Kind, kinds[k].Checkpoint);
        });
        Put("Вид", kindBox, "Флаги, которые у игры у триггеров этого вида; размер и место остаются");

        var name = Field(o.Name, "Имя шаблона: до 15 латинских букв и цифр. У выходов игры — «>exanima02», у прибытий — «Exanima02». Enter — взять", text =>
        {
            if (TriggerTemplates.IsValidName(text))
                SetTriggerName(inst, text!);
            else
                _status.Text = "Имя триггера — от 1 до 15 латинских букв, цифр и знаков (так у всех шаблонов игры).";
        });
        Put("Имя", name);

        var full = t.Size * 2;
        var size = Field(string.Create(CultureInfo.InvariantCulture, $"{full.X:0} {full.Y:0} {full.Z:0}"),
            "Ширина, высота и глубина объёма в сантиметрах (три числа). Контрольная точка игры — 160 246 100. Enter — взять", text =>
            {
                var parts = (text ?? "").Split([' ', ';', 'x', 'х', '×', '*'], StringSplitOptions.RemoveEmptyEntries);
                var v = parts.Select(p => float.TryParse(p.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : -1).ToList();
                if (v.Count == 3 && v.All(f => f is >= 2 and <= 2 * TriggerTemplates.MaxHalf))
                    SetTriggerSize(inst, new Vector3(v[0], v[1], v[2]));
                else
                    _status.Text = "Размер триггера — три числа в сантиметрах (от 2 до 131070), например «160 246 100».";
            });
        Put("Размер, см", size);

        if (t.Kind is TriggerKind.Exit or TriggerKind.Arrival)
        {
            var levels = TriggerTemplates.Locales.ToList();
            var levelBox = Choice(levels.Select(l => l.Level != null ? $"{l.Name} ({l.Level})" : $"{l.Name} (своего файла уровня нет)").ToList(),
                                  levels.FindIndex(l => l.Id == t.B), k => SetTriggerLevel(inst, levels[k].Id));
            Put(t.Kind == TriggerKind.Exit ? "Куда" : "Откуда", levelBox,
                t.Kind == TriggerKind.Exit ? "Уровень, в который ведёт выход (поле b — номер локации игры)" : "Уровень, из которого приходит персонаж (поле b)");
            var gate = Field(t.A.ToString(CultureInfo.InvariantCulture),
                "Номер прохода (поле a): выход с номером N ведёт к прибытию с тем же N в том уровне. У одиночных проходов игры — 0. Enter — взять", text =>
                {
                    if (uint.TryParse(text, out var g) && g < 1000)
                        SetTriggerGate(inst, g);
                    else
                        _status.Text = "Номер прохода — целое число от 0 до 999.";
                });
            Put("Проход", gate);
        }
        else if (t.Kind == TriggerKind.Memory)
        {
            var number = Field($"0x{t.B:X}",
                "Бит воспоминания (поле b): игра показывает воспоминание один раз на бит. Биты 0x1–0x40 — воспоминания самой игры, " +
                "модам — 0x80, 0x100 … 0x8000. Скрипт станет GameEvent(C0xxxx). Enter — взять", text =>
                {
                    var p = (text ?? "").Trim();
                    bool hex = p.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                    if ((hex ? uint.TryParse(p[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n) : uint.TryParse(p, out n)) &&
                        TriggerTemplates.IsMemoryBit(n))
                    {
                        ChangeTrigger(inst, x => x with { B = n, Script = TriggerTemplates.MemoryScript(n) }, $"Воспоминание: бит 0x{n:X}",
                                      (after, nm) => FollowName(LevelTriggerOf(inst)!, after, nm));
                        if (TriggerTemplates.GameMemoryBits.Contains(n))
                            _status.Text = $"Бит 0x{n:X} — воспоминание самой игры: если герой его уже видел, второй раз оно не покажется.";
                    }
                    else
                    {
                        _status.Text = "Бит воспоминания — одно из 0x1, 0x2, 0x4 … 0x8000 (модам — от 0x80).";
                    }
                });
            Put("Бит", number);
        }
        else if (t.Kind == TriggerKind.Alarm && _globals is { } globals && _doc is { } doc)
        {
            // the pass: the game's keys and tokens by name; another thing of objdb.rdb by its number
            var passes = LevelObjects.AlarmPasses(globals);
            var refs = new List<uint> { 0 };
            var labels = new List<string> { "— без пропуска: тревога при каждом входе —" };
            refs.AddRange(passes.Select(p => p.Ref));
            labels.AddRange(passes.Select(LevelObjects.PassLabel));
            if (!refs.Contains(t.B))
            {
                var other = LevelObjects.DescribeRef(t.B, doc.File, globals);
                refs.Add(t.B);
                labels.Add(other.Found ? LevelObjects.PassLabel(other) : $"{CharacterRecord.Code(t.B)} — такой вещи в игре нет");
            }
            var passBox = Choice(labels, refs.IndexOf(t.B), k => SetTriggerPass(inst, refs[k]));
            passBox.Tag = "alarmPass";
            Put("Пропуск", passBox, "Вещь, с которой игрок проходит без тревоги (поле b). Тревоги exanima06 берут жетоны «Key Tkn UB5 A–F»");
            var number = Field(t.B == 0 ? "" : CharacterRecord.Code(t.B),
                "Другая вещь игры как пропуск: её номер, например G231 (номера — под плитками «Библиотеки» и в свойствах вещи). 0 — без пропуска. Enter — взять", text =>
                {
                    var p = (text ?? "").Trim();
                    if (p.StartsWith('G') || p.StartsWith('g'))
                        p = p[1..];
                    if (p.Length == 0)
                        p = "0";
                    if (uint.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && LevelObjects.IsAlarmPass(n, globals))
                        SetTriggerPass(inst, n);
                    else
                        _status.Text = "Пропуск — номер вещи игры (G и число, например G474), у которой есть часть предмета; 0 — без пропуска. " +
                                       "Вещи уровня (L) тревоги игры пропуском не берут.";
                });
            number.Tag = "alarmPassNumber";
            Put("Номер вещи", number);
            // who wakes: the sleeping guards within 8 m of the centre (0.9.39)
            var near = AlarmGuards.Near(doc.Creatures, doc.CharacterOf, o.Position);
            var guards = Ui.Text(near.Count > 0
                    ? $"Разбудит спящих стражей в 8 м: {string.Join(", ", near.Take(6).Select(n => $"{n.Name} ({n.Distance / 100:0.#} м)"))}" +
                      (near.Count > 6 ? $" и ещё {near.Count - 6}." : ".")
                    : "В 8 м от центра нет спящих стражей — тревога никого не разбудит. Стражами бывают только големы: поставьте существо, " +
                      "дайте ему расу «Голем-страж» — и здесь появится кнопка.",
                11, near.Count > 0 ? Ui.Good : Ui.Bad);
            guards.TextWrapping = TextWrapping.Wrap;
            guards.Tag = "alarmGuards";
            Put("Стражи", guards);
            // an ambush as at exanima06's passages: the creatures around fall asleep until the alarm (0.9.40)
            var awake = AlarmGuards.Awake(doc.Creatures, doc.CharacterOf, o.Position);
            if (awake.Count > 0)
            {
                var ambush = Ui.Button($"Сделать стражами големов в 8 м ({awake.Count})", () => Later(() => MakeAlarmGuards(inst)),
                    "Засада, как у проходов exanima06: " +
                    string.Join(", ", awake.Take(6).Select(n => $"{n.Name} ({n.Distance / 100:0.#} м)")) + (awake.Count > 6 ? $" и ещё {awake.Count - 6}" : "") +
                    " уснут до тревоги (галочка «Страж», роль «Golem Sentry» и кристалл силы у каждого) — одна правка, Ctrl+Z отменяет. " +
                    "Проснувшись, страж идёт на игрока. Людей, скелетов и зверей тревога не будит — они нападают сами.");
                ambush.Tag = "alarmAmbush";
                Put("", ambush);
            }
            var note = Ui.Text(t.B == 0
                ? "Без пропуска тревога срабатывает, как только игрок войдёт (проверено в игре: голем проснулся и напал)."
                : $"Игра ищет {CharacterRecord.Code(t.B)} в сумке игрока и в сумках внутри неё; в руках и на теле — не ищет (по коду игры).", 11, Ui.Dim);
            note.TextWrapping = TextWrapping.Wrap;
            Put("", note);
        }
        if (t.Kind == TriggerKind.Alarm)
        {
            var noScript = Ui.Text("Скрипт тревога не выполняет (по коду игры): для скрипта поставьте рядом «Зону со скриптом».", 11,
                                   t.Script.Length > 0 ? Ui.Accent : Ui.Dim);
            noScript.TextWrapping = TextWrapping.Wrap;
            Put("", noScript);
        }
        if (t.Kind is not (TriggerKind.Exit or TriggerKind.Arrival) && !(t.Kind == TriggerKind.Alarm && t.Script.Length == 0))
        {
            var script = Field(t.Script,
                "Скрипт игры одной строкой латиницей, например CheckpointSave(1); или Actor.ActivateTopicN(19, 7, Deeper); Enter — взять", text =>
                {
                    if (TriggerTemplates.IsValidScript(text))
                    {
                        SetTriggerScript(inst, text ?? "");
                        if (ScriptCheck.Check(text) is { Count: > 0 } problems)
                            _status.Text = "Скрипт взят, но: " + ScriptCheck.Describe(problems);
                    }
                    else
                    {
                        _status.Text = "Скрипт пишется латиницей в одну строку, как скрипты триггеров игры.";
                    }
                });
            script.MinWidth = 180;
            Put("Скрипт", script);
            var blocks = Ui.Button("Собрать из блоков…", () => ShowScriptBlocks(inst),
                "Скрипт из готовых блоков: тема разговора, воспоминание, сохранение, роли, условия — и блоки плагинов; текст проверяется");
            blocks.HorizontalAlignment = HorizontalAlignment.Left;
            Put("", blocks);
            foreach (var p in ScriptCheck.Check(t.Script))
            {
                var warn = Ui.Text((p.Level == ScriptProblemLevel.Error ? "Ошибка в скрипте: " : "Скрипт: ") + p.Text, 11, p.Level == ScriptProblemLevel.Error ? Ui.Bad : Ui.Accent);
                warn.TextWrapping = TextWrapping.Wrap;
                Put("", warn);
            }
        }
        _properties.Children.Add(grid);

        if (t.Kind is TriggerKind.Exit or TriggerKind.Arrival)
        {
            var check = Ui.Text("Проверяю пару в другом уровне…", 12, Ui.Dim);
            check.TextWrapping = TextWrapping.Wrap;
            _properties.Children.Add(check);
            CheckPassage(t, check);
        }

        // the raw fields, folded: for triggers the presets do not cover
        var fields = Field(string.Create(CultureInfo.InvariantCulture, $"{t.A} {t.B} 0x{t.Flags:X}"),
            "Поля a, b и флаги (три числа; флаги можно 0x…). Так их хранит игра. Enter — взять", text =>
            {
                var p = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 3 && uint.TryParse(p[0], out var a) && uint.TryParse(p[1], out var b) && ParseFlags(p[2]) is { } f)
                    SetTriggerFields(inst, a, b, f);
                else
                    _status.Text = "Нужно три числа: a, b и флаги, например «0 3 0x1120».";
            });
        var more = new Expander
        {
            Header = Ui.Text("Поля как в файле (a, b, флаги)", 12, Ui.Dim),
            Content = Ui.Column(4, fields, Ui.Text(
                "Флаги игры: 0x1110 — скрипт при входе, 0x1210 — скрипт, пока внутри, 0x1120 — выход, 0x1040 — прибытие, 0x1102 — тревога.", 11, Ui.Dim)),
            Margin = new Thickness(8, 2, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _properties.Children.Add(more);
        _properties.Children.Add(Ui.Text(
            "Триггер — свой шаблон в уровне: другие триггеры не меняются. Как игра поведёт себя с новым триггером, редактор не " +
            "проверял в игре — сделан так же, как триггеры игры (F5 — проверить).", 12, Ui.Dim));
    }

    private static uint? ParseFlags(string s) =>
        s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : null
            : uint.TryParse(s, out var d) ? d : null;

    /// <summary>
    /// Whether the passage meets its pair in the game's level at the other end: an exit an arrival from here of the same
    /// passage, an arrival an exit here. The game's levels are read once, off the UI thread.
    /// </summary>
    private void CheckPassage(LevelTrigger t, TextBlock shown)
    {
        var here = HereLocale;
        var there = TriggerTemplates.Locale(t.B);
        if (there?.Level == null)
        {
            Show($"У локации «{there?.Name ?? t.B.ToString()}» нет своего файла уровня — пару не проверить.", Ui.Dim);
            return;
        }
        if (here == null)
        {
            Show($"Этот уровень сохраняется под своим именем ({_doc?.Source.Entry}), а не вместо уровня игры: номера локации у него нет, " +
                 "игра не знает, откуда пришёл персонаж. Переходы работают у уровней, которые заменяют уровни игры.", Ui.Bad);
            return;
        }
        if (_game is not { } game)
            return;
        uint id = there.Id;
        if (_levelTriggers.TryGetValue(id, out var known))
        {
            Report(known);
            return;
        }
        Task.Run(() => TriggerTemplates.Places(RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", there.Level + ".rfc")))))
            .ContinueWith(task => Dispatcher.UIThread.Post(() =>
            {
                if (task.IsFaulted)
                {
                    Show($"Уровень {there.Level} не прочитан: {task.Exception!.GetBaseException().Message}", Ui.Bad);
                    return;
                }
                _levelTriggers[id] = task.Result;
                Report(task.Result);
            }));

        void Report(List<TriggerPlace> places)
        {
            if (t.Kind == TriggerKind.Exit)
            {
                var pair = TriggerTemplates.ArrivalFor(places, here.Id, t.A);
                Show(pair != null
                    ? $"✓ В уровне {there.Level} игры есть прибытие из {here.Name}, проход {t.A} («{pair.Name}») — туда игра поставит персонажа."
                    : $"В уровне {there.Level} игры нет прибытия из {here.Name} с проходом {t.A}: куда игра поставит персонажа, неизвестно. " +
                      $"Есть проходы оттуда сюда: {Gates(places, TriggerKind.Arrival)}.", pair != null ? Ui.Good : Ui.Bad);
            }
            else
            {
                var pair = TriggerTemplates.ExitTo(places, here.Id, t.A);
                Show(pair != null
                    ? $"✓ В уровне {there.Level} игры есть выход в {here.Name}, проход {t.A} («{pair.Name}») — придя через него, персонаж встанет здесь."
                    : $"В уровне {there.Level} игры нет выхода в {here.Name} с проходом {t.A}: этим прибытием игра не воспользуется. " +
                      $"Есть проходы: {Gates(places, TriggerKind.Exit)}.", pair != null ? Ui.Good : Ui.Bad);
            }
        }

        string Gates(List<TriggerPlace> places, TriggerKind kind)
        {
            var gates = places.Where(p => p.Kind == kind && p.Trigger.B == here!.Id).Select(p => p.Trigger.A).Distinct().Order().ToList();
            return gates.Count == 0 ? "нет" : string.Join(", ", gates);
        }

        void Show(string text, IBrush colour)
        {
            shown.Text = text;
            shown.Foreground = colour;
            PassageCheck = text;
        }
    }
}
