using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Trade;
using Eck.Editor.App;
using Eck.Editor.Scene;
using Eck.Editor.Render;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// «Свои события уровня» (0.9.53): the events of the open level, their window, what of the level they speak of — chosen in lists or by a click in
/// the view — and the events of a chosen creature, door or thing in its properties. A creature an event speaks of has a number of its own in the
/// level; when an edit gives it another, its events follow.
/// </summary>
public sealed partial class MainWindow
{
    private RuleWindow? _ruleWindow;
    private LevelRuleSet? _openRules;
    private (EckProject? Project, string? Level) _openRulesFor;
    /// <summary>Whom of the level the events mean: the records by the numbers they had when it was looked at last.</summary>
    private readonly Dictionary<(bool Creature, uint Id), object> _ruleMeant = new();

    /// <summary>The events of the open level; null — no level is open that can be changed.</summary>
    public LevelRuleSet? OpenRules()
    {
        if (_doc is not { } doc)
            return null;
        var key = (_project, (string?)doc.Source.ToString());
        if (_openRules != null && ReferenceEquals(_openRulesFor.Project, _project) && _openRulesFor.Level == key.Item2)
            return _openRules;
        var problems = new List<string>();
        _openRules = _project is { } p ? RuleEdits.Load(p, key.Item2!, problems) : new LevelRuleSet { Level = key.Item2! };
        _openRulesFor = key;
        foreach (var s in problems)
        {
            Log.Warn("rules", s);
            _status.Text = "События уровня не прочитаны: " + s;
        }
        RememberMeant();
        return _openRules;
    }

    /// <summary>
    /// The level has just been opened. What the project keeps of creatures that are not in it — the numbers of a special one, the goods of a trader — belonged to edits nobody has saved: it goes, or the next creature that is
    /// put into the level would get its number and all that with it (the user's point 87).
    /// </summary>
    private void ForgetAbsent()
    {
        if (_doc is not { CreaturesEditable: true } doc || _project is not { } project)
            return;
        var here = doc.Creatures.Select(RuleEdits.NumberOf).ToHashSet();
        if (OpenRules() is { } set && RuleEdits.Idle(set, here) is { Count: > 0 } idle)
        {
            foreach (var r in idle)
                set.Rules.Remove(r);
            Log.Info("rules", $"{doc.Source}: убраны записи о существах, которых в уровне нет: {string.Join(", ", idle.Select(r => $"«{r.Name}»"))}");
            SaveRules("убраны особые числа существ, которых в уровне нет");
        }
        var traders = TradeEdits.Of(project, doc.Source);
        if (traders.All(t => here.Contains(t.Number)))
            return;
        try
        {
            TradeEdits.KeepLevel(project, doc.Source, traders.Where(t => here.Contains(t.Number)).ToDictionary(t => t.Number));
            Log.Info("trade", $"{doc.Source}: убраны торговцы, которых в уровне нет: {traders.Count(t => !here.Contains(t.Number))}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("trade", "Торговцы не сохранены", ex);
        }
    }

    /// <summary>Another level or another project is open: the window shows its events.</summary>
    private void RulesChangeLevel()
    {
        _openRules = null;
        _ruleMeant.Clear();
        ForgetTraders();
        _ruleWindow?.Refresh();
    }

    private bool SaveRules(string note)
    {
        if (_openRules is not { } set)
            return false;
        try
        {
            var project = EnsureProject();
            _openRulesFor.Project = project;
            RuleEdits.Save(project, set, note.Length > 0 ? note : null);
            RememberMeant();
            if (_selectedEntry != null)
                Later(RefreshSelectionPanel);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            _status.Text = "События уровня не сохранились: " + ex.Message;
            Log.Error("rules", "сохранение событий", ex);
            return false;
        }
    }

    /// <summary>Opens (or brings forward) «Свои события уровня», at an event when its number is given; null when the game is not open.</summary>
    public RuleWindow? ShowRules(uint? id = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — звуки, силы и уровни читаются из её файлов.";
            return null;
        }
        if (_ruleWindow == null)
        {
            _ruleWindow = new RuleWindow(game, () => _project, new RuleLinks(OpenRules, SaveRules, RuleThings, TakeThing, PointAt, ShowThing, CarriedThings(), ProjectAbilities, OtherRules, PlayNow)) { Motions = MotionField() };
            if (Program.SelfTestDir != null)
            {
                _ruleWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _ruleWindow.Position = new PixelPoint(-20000, -20000);
            }
            Ui.Quiet(_ruleWindow);
            _ruleWindow.Closed += (_, _) => _ruleWindow = null;
            _ruleWindow.Show(this);
        }
        else if (_ruleWindow.IsVisible)
            _ruleWindow.Activate();
        else
        {
            // it waited for a click in the level
            _view.EndTool(false);
            if (_ruleWindow is { IsVisible: false } hidden)
                hidden.Return(this);
        }
        if (id is { } k)
            _ruleWindow.Choose(k);
        return _ruleWindow;
    }

    /// <summary>«В других уровнях проекта: exanima02 — 3».</summary>
    private string OtherRules()
    {
        if (_project is not { } p)
            return "";
        var others = RuleEdits.LoadAll(p).Where(s => _doc == null || !SameLevel(s.Level, _doc)).ToList();
        return others.Count == 0 ? "" : "В других уровнях проекта: " + string.Join(", ", others.Select(s => $"{RuleEdits.LevelName(s.Level)} — {s.Rules.Count}"));
    }

    /// <summary>What the started game has of events: «Событий уровня: 3. ».</summary>
    private string RuleWords() => OpenRules() is { } set && RuleEdits.Ready(set) is { Count: > 0 } ready ? $"Своих событий в уровне: {RuleEdits.Count(ready)}. " : "";

    // ---------------------------------------------------------------- whom they mean

    private void RememberMeant()
    {
        _ruleMeant.Clear();
        if (_doc is not { } doc || _openRules is not { Rules.Count: > 0 } set)
            return;
        var (creatures, objects) = RuleEdits.Refs(set.Rules);
        if (creatures.Count > 0)
            foreach (var c in doc.Creatures)
                if (creatures.Contains(RuleEdits.NumberOf(c)))
                    _ruleMeant.TryAdd((true, RuleEdits.NumberOf(c)), c);
        if (objects.Count > 0)
            foreach (var i in doc.Instances)
                if (objects.Contains(i.Ref))
                    _ruleMeant.TryAdd((false, i.Ref), i);
    }

    /// <summary>After an edit of the level (or its undo): those the events mean may have other numbers now.</summary>
    private void FollowRules()
    {
        if (_doc is not { } doc || OpenRules() is not { Rules.Count: > 0 } set)
            return;
        var creatures = new Dictionary<uint, uint>();
        var objects = new Dictionary<uint, uint>();
        foreach (var ((creature, id), record) in _ruleMeant)
        {
            uint now = record is RfcCreature c ? RuleEdits.NumberOf(c) : ((RfcObjectInstance)record).Ref;
            if (now != id && now != 0 && doc.Contains(record))
                (creature ? creatures : objects)[id] = now;
        }
        if (creatures.Count + objects.Count > 0 && RuleEdits.Follow(set.Rules, creatures, objects))
        {
            SaveRules("");
            _ruleWindow?.Followed();
        }
        else
            RememberMeant();
    }

    /// <summary>Where the player's character stands (the self-test).</summary>
    public Vector3? CharacterFeet => _characterPoint?.Feet;

    /// <summary>How far something is from where the character stands, metres.</summary>
    private float FromCharacter(Vector3 at) => Vector3.Distance(at, _characterPoint?.Feet ?? _view.Camera.Pivot) / 100;

    /// <summary>What of the open level fits a field, the nearest to the character first among those of one name.</summary>
    public IReadOnlyList<LevelThing> RuleThings(AbilityField field)
    {
        if (_doc is not { } doc)
            return [];
        var found = new List<(object Record, uint Id, string Title, string Kind, float Far)>();
        if (field == AbilityField.Creature)
        {
            foreach (var c in doc.Creatures)
                if (doc.CharacterOf(c) != null && _creatureMarkers.TryGetValue(c, out var marker))
                    found.Add((c, RuleEdits.NumberOf(c), marker.Title, "", FromCharacter(c.Position)));
        }
        else
        {
            foreach (var i in doc.Instances)
                if (RuleKind(i, field) is { } kind)
                    found.Add((i, i.Ref, _wrappers.GetValueOrDefault(i)?.Label ?? "?", kind, FromCharacter(i.Position)));
        }
        return found.OrderBy(f => f.Kind, StringComparer.CurrentCulture).ThenBy(f => f.Title, StringComparer.CurrentCulture).ThenBy(f => f.Far)
            .Select(f => new LevelThing(f.Record, f.Id, f.Title, $"{(f.Kind.Length > 0 ? f.Kind + " " : "")}{f.Title}, {f.Far.ToString("0.#", CultureInfo.CurrentCulture)} м от персонажа")).ToList();
    }

    /// <summary>What an object is for a field: «дверь», «рычаг», «плита», «огонь», «вещь»; null — it does not fit.</summary>
    private string? RuleKind(RfcObjectInstance i, AbilityField field)
    {
        var db = i.UsesLevelTemplate ? _doc?.LevelTemplates : i.UsesOtherBase ? null : _globals?.Database;
        if (db == null || !db.Contains(i.TemplateId))
            return null;
        if (field == AbilityField.Object)
            return db.Part(i.TemplateId, RdbPart.Trigger) == null ? "" : null;
        if (field == AbilityField.Item)
            return db.Part(i.TemplateId, RdbPart.Item) != null ? "вещь" : null;
        bool door = db.Part(i.TemplateId, RdbPart.Door) != null;
        var op = db.Part(i.TemplateId, RdbPart.Operative);
        int cls = op is { Length: > 1 } ? op[0] : -1;
        if (door)
            return field == AbilityField.Lever ? null : "дверь";
        return field switch
        {
            AbilityField.Thing or AbilityField.Lever when cls == 3 && op![1] != 6 => "рычаг",
            AbilityField.Thing when cls == 5 => (OperativeFields.Flags(op!) & 4) != 0 ? "плита" : "кнопка",
            AbilityField.Driven when cls == 6 => "огонь",
            AbilityField.Driven when cls == 5 => "кнопка",
            _ => null,
        };
    }

    /// <summary>
    /// The number and the name an event keeps of a thing of the level: one that shares its number with others gets its own; a door a signal is to open
    /// gets the motor, as the target of a lever does.
    /// </summary>
    private string? TakeThing(AbilityField field, LevelThing thing)
    {
        if (_doc is not { } doc)
            return null;
        try
        {
            switch (thing.Record)
            {
                case RfcCreature c:
                    doc.OwnTemplate(c, $"Событие о «{thing.Title}»");
                    return new LevelRef(RuleEdits.NumberOf(c), thing.Title).ToString();
                case RfcObjectInstance i when field == AbilityField.Item:
                    return new LevelRef(i.Ref, thing.Title).ToString();
                case RfcObjectInstance i:
                {
                    string text = $"Событие о «{thing.Title}»";
                    bool driven = false;
                    doc.Batch(text, () =>
                    {
                        if (doc.Instances.Count(x => x.Ref == i.Ref) > 1)
                            doc.ChangeTemplates(i, text, c => c.Own(i, _globals?.Database));
                        driven = field == AbilityField.Driven && Drive(doc, i, text);
                    });
                    if (driven)
                        _status.Text = $"«{thing.Title}»: мотор включён — откроется и закроется сама (снять — у неё в «Механизме двери»). Сохраните уровень: Ctrl+S.";
                    return new LevelRef(i.Ref, thing.Title).ToString();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _status.Text = $"«{thing.Title}» для события не годится: {ex.Message}";
        }
        return null;
    }

    // ---------------------------------------------------------------- pointing in the view

    private static string PointWords(AbilityField field) => field switch
    {
        AbilityField.Creature => "Щёлкните по существу",
        AbilityField.Thing => "Щёлкните по двери, решётке, рычагу или плите",
        AbilityField.Driven => "Щёлкните по двери, решётке или огню",
        AbilityField.Lever => "Щёлкните по рычагу",
        AbilityField.Item => "Щёлкните по вещи, которую можно взять",
        AbilityField.Place => "Щёлкните по месту: по полу, двери, предмету",
        _ => "Щёлкните по предмету",
    };

    /// <summary>The next click in the view says what is meant; a click at something else asks again.</summary>
    private void PointAt(AbilityField field, Action<string?> done)
    {
        void Finish(string? text)
        {
            done(text);
            if (_ruleWindow is { IsVisible: false } window)
                window.Return(this);
        }
        if (_doc == null)
        {
            Finish(null);
            return;
        }
        SetBrush(false);
        SetGroundBrush(false);
        Activate();
        void Wait(string words) => _view.StartTool(new PointTool(words, at => Dispatcher.UIThread.Post(() =>
        {
            if (at is not { } p)
                Finish(null);
            else if (Pointed(field, p) is { } text)
                Finish(text);
            else
                Wait("Это не подходит. " + PointWords(field));
        })));
        Wait(PointWords(field));
    }

    /// <summary>What a click at a point of the view means for a field; null — nothing that fits.</summary>
    public string? Pointed(AbilityField field, Point p)
    {
        if (field == AbilityField.Place)
        {
            var entry = _view.PickAt(p)?.Item is { } item ? EntryOf(item) : null;
            if (entry is LevelObject { Trigger: null } o)
                return new LevelPlace(o.Position.X, o.Position.Y, o.Position.Z, o.Label).ToString();
            if (entry is LevelView.CreatureMarker { Record: { } who } m)
                return new LevelPlace(who.Position.X, who.Position.Y, who.Position.Z, m.Title).ToString();
            var (at, wall) = SurfaceAt(p);
            if (at is not { } hit)
                return null;
            // on a wall: the floor before it
            var floor = wall is { } w ? FloorBy(hit, w, BeforeWall) : hit;
            return new LevelPlace(floor.X, floor.Y, floor.Z, $"точка {floor.X / 100:0.#}; {floor.Z / 100:0.#}").ToString();
        }
        LevelThing? Thing(RenderItem i) => EntryOf(i) switch
        {
            LevelView.CreatureMarker { Record: { } c } marker when field == AbilityField.Creature && _doc?.CharacterOf(c) != null => new LevelThing(c, RuleEdits.NumberOf(c), marker.Title, ""),
            LevelObject o when field != AbilityField.Creature && RuleKind(o.Instance, field) != null => new LevelThing(o.Instance, o.Instance.Ref, o.Label, ""),
            _ => null,
        };
        return MeantAt(p, i => Thing(i) != null) is { } meant && Thing(meant.Item) is { } thing ? TakeThing(field, thing) : null;
    }

    private DispatcherTimer? _placeMark;

    /// <summary>Chooses in the level what a field names and shows it; a place gets a ring for a while.</summary>
    private void ShowThing(AbilityField field, string text)
    {
        if (_doc is not { } doc)
            return;
        if (field == AbilityField.Place)
        {
            if (LevelPlace.Of(text) is not { } place)
                return;
            var at = new Vector3(place.X, place.Y, place.Z);
            _view.Frame(at - new Vector3(180, 0, 180), at + new Vector3(180, 180, 180), keepAngle: true);
            DrawDragMark(at, 40);
            _placeMark?.Stop();
            _placeMark = new DispatcherTimer(TimeSpan.FromSeconds(6), DispatcherPriority.Background, (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                if (_drag == null && _view.Tool == null)
                    DrawDragMark(null, 0);
            });
            _placeMark.Start();
            return;
        }
        uint id = LevelRef.Of(text).Id;
        object? record = field == AbilityField.Creature ? doc.Creatures.FirstOrDefault(c => RuleEdits.NumberOf(c) == id) : doc.Instances.FirstOrDefault(i => i.Ref == id);
        if (record == null)
        {
            _status.Text = $"В уровне нет «{LevelRef.Of(text).Name}».";
            return;
        }
        SelectRecord(record);
        _view.FrameSelection();
    }

    // ---------------------------------------------------------------- the properties of what is chosen

    /// <summary>«События»: those that speak of the chosen creature or thing, and a new one about it.</summary>
    private void AddRuleControls(object? entry, object record)
    {
        if (_doc is not { } doc || OpenRules() is not { } set)
            return;
        var ready = new List<(string Title, Func<LevelRule> Make)>();
        string name;
        uint number = 0;
        LevelRule New(string title, string kind, params (string Key, object Value)[] values)
        {
            var r = new LevelRule { Id = LevelRule.NewId(), Name = title, Event = kind };
            foreach (var (key, value) in values)
                if (value is string s)
                    r.SetText(key, s);
                else
                    r[key] = Convert.ToSingle(value, CultureInfo.InvariantCulture);
            return r;
        }
        switch (entry)
        {
            case LevelView.CreatureMarker { Record: { } c } marker when doc.CharacterOf(c) != null:
            {
                name = marker.Title;
                number = RuleEdits.NumberOf(c);
                string Me() => TakeThing(AbilityField.Creature, new LevelThing(c, number, name, "")) ?? "";
                ready.Add(("Когда погибнет", () => New($"Гибель «{name}»", "died", ("who", Me()))));
                ready.Add(("Когда игрок подойдёт", () => New($"Встреча с «{name}»", "near", ("who", Me()))));
                ready.Add(("Когда вступит в бой", () => New($"Бой с «{name}»", "fight", ("who", Me()))));
                ready.Add(("Когда будет ранено", () => New($"«{name}» ранено", "hurt", ("who", Me()), ("whom", 1))));
                break;
            }
            case LevelObject { Trigger: null } o:
            {
                name = o.Label;
                number = o.Instance.Ref;
                string It(AbilityField field) => TakeThing(field, new LevelThing(o.Instance, number, name, "")) ?? "";
                string? kind = RuleKind(o.Instance, AbilityField.Thing);
                if (kind != null)
                {
                    ready.Add((kind switch { "дверь" => "Когда откроется", "рычаг" => "Когда переведут во «вкл»", "плита" => "Когда наступят", _ => "Когда нажмут" }, () => New($"«{name}»: вкл", "switched", ("what", It(AbilityField.Thing)))));
                    ready.Add((kind switch { "дверь" => "Когда закроется", "рычаг" => "Когда вернут в «выкл»", "плита" => "Когда сойдут", _ => "Когда отпустят" }, () => New($"«{name}»: выкл", "switched", ("what", It(AbilityField.Thing)), ("way", 1))));
                }
                if (RuleKind(o.Instance, AbilityField.Item) != null)
                    ready.Add(("Когда окажется в сумке", () => New($"«{name}» у игрока", "took", ("what", It(AbilityField.Item)))));
                if (kind == null)
                {
                    ready.Add(("Когда сдвинут или возьмут", () => New($"«{name}» не на месте", "moved", ("what", It(AbilityField.Object)))));
                    ready.Add(("Когда ударится", () => New($"Удар «{name}»", "struck", ("what", It(AbilityField.Object)))));
                }
                ready.Add(("Когда игрок подойдёт", () => New($"У «{name}»", "near", ("to", 1), ("where", new LevelPlace(o.Position.X, o.Position.Y, o.Position.Z, name).ToString()))));
                break;
            }
            case RfcPlacement p:
                name = EntryTitle(p);
                ready.Add(("Когда игрок подойдёт", () => New($"У «{name}»", "near", ("to", 1), ("where", PlaceOf(p, name)))));
                break;
            default:
                return;
        }
        _properties.Children.Add(Ui.Text("События", 14, Ui.Accent, FontWeight.SemiBold));
        bool creature = record is RfcCreature;
        foreach (var rule in number == 0 ? [] : set.Rules.Where(r => !r.IsBeing && RuleEdits.Refs([r]) is var refs && (creature ? refs.Creatures : refs.Objects).Contains(number)).ToList())
        {
            var open = Ui.Button(rule.Name, () => ShowRules(rule.Id), $"{RuleEvents.SayWhole(rule)}. Щелчок — открыть");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 0, 0, 3);
            _properties.Children.Add(open);
        }
        var add = Ui.Button("＋ Событие ▾", () => { }, "Своё событие уровня: когда это случится — сделать то-то");
        add.Tag = "rule-add";
        add.HorizontalAlignment = HorizontalAlignment.Left;
        var menu = new MenuFlyout();
        foreach (var (title, make) in ready)
            menu.Items.Add(Ui.Item(title, () => NewRuleOf(make)));
        add.Flyout = menu;
        _properties.Children.Add(add);
    }

    /// <summary>What sets a creature apart from its race (0.9.54): the numbers of its record «Особое существо» among the events of the level.</summary>
    private void AddBeingControls(RfcCreature c, string name, LevelRuleSet set)
    {
        uint number = RuleEdits.NumberOf(c);
        var mine = set.Rules.FirstOrDefault(r => r.IsBeing && number != 0 && LevelRef.Of(r.Text("who")).Id == number);
        var title = Ui.Text("Особые числа", 14, Ui.Accent, FontWeight.SemiBold);
        ToolTip.SetTip(title, "Во сколько раз больше, чем у расы: вожак, чемпион, слабак. Действует в игре (F5) и в моде, только на это существо");
        _properties.Children.Add(title);
        var form = new Form { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var p in RuleEvents.Find(RuleEvents.Being)!.Params.Where(p => p.Field == AbilityField.Number))
        {
            float now = mine?[p.Key] ?? p.Default;
            var box = Fields.Number(now, p.Min, p.Max, p.Step, v => Later(() => SetBeing(c, name, p.Key, v)));
            box.Tag = "being-" + p.Key;
            box.Width = 110;
            form.Row(p.Title, Ui.Row(box, Ui.Text(p.Unit == "×" ? "×" : "+", 12, now == p.Default ? Ui.Dim : Ui.Accent)), p.Help);
        }
        _properties.Children.Add(form);
        if (mine is { Off: true })
            _properties.Children.Add(Ui.Text("Выключено в «Своих событиях уровня»: в игру не идёт.", 12, Ui.Bad));
    }

    /// <summary>Gives a creature a number of its own; when all are as its race has them again, its record goes.</summary>
    public void SetBeing(RfcCreature c, string name, string key, float value)
    {
        if (OpenRules() is not { } set || _doc == null || RuleEvents.Find(RuleEvents.Being)!.Params.FirstOrDefault(p => p.Key == key) is not { } param)
            return;
        uint number = RuleEdits.NumberOf(c);
        var mine = set.Rules.FirstOrDefault(r => r.IsBeing && number != 0 && LevelRef.Of(r.Text("who")).Id == number);
        if (mine == null)
        {
            if (value == param.Default)
                return;
            if (set.Rules.Count >= RuleEdits.MaxRules)
            {
                _status.Text = $"Больше {RuleEdits.MaxRules} событий и особых существ игра не получит.";
                return;
            }
            // (one that shares its record with others gets its own)
            if (TakeThing(AbilityField.Creature, new LevelThing(c, number, name, "")) is not { } who)
                return;
            mine = new LevelRule { Id = LevelRule.NewId(), Name = $"Особое: {name}", Event = RuleEvents.Being };
            mine.SetText("who", who);
            set.Rules.Add(mine);
        }
        mine[key] = value;
        if (mine.Kind.Params.Where(p => p.Field == AbilityField.Number).All(p => mine[p.Key] == p.Default))
            set.Rules.Remove(mine);
        if (SaveRules($"«{name}»: {RuleEvents.Different(mine)}"))
            _status.Text = $"«{name}»: {RuleEvents.Different(mine)}. Действует в игре — F5.";
        _ruleWindow?.Refresh();
    }

    /// <summary>A new event about what is chosen, open in its window.</summary>
    public LevelRule? NewRuleOf(Func<LevelRule> make)
    {
        if (ShowRules() is not { } window)
            return null;
        var made = window.Add(make());
        if (made != null)
            window.Say("Событие есть. Теперь — что случится: «＋ Блок».");
        return made;
    }

    /// <summary>Where furniture stands: its model may be drawn far from its own origin, so the middle of what is seen, on its lowest point.</summary>
    private string PlaceOf(RfcPlacement p, string name)
    {
        var at = p.LocalMatrix.Translation;
        if (_world.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, p)) is { } item)
        {
            var (min, max) = item.WorldBounds;
            at = new Vector3((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
        }
        return new LevelPlace(at.X, at.Y, at.Z, name).ToString();
    }
}
