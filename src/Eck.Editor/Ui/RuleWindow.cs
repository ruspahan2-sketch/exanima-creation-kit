using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Core.Rules;

namespace Eck.Editor.Ui;

/// <summary>Something of the open level an event can speak of: its name, and the line of the lists («дверь Door U01, 3,4 м от персонажа»).</summary>
public sealed record LevelThing(object Record, uint Id, string Title, string Label);

/// <summary>What the window of events asks of the main one.</summary>
/// <param name="Rules">The events of the open level; null — no level is open that can be changed.</param>
/// <param name="Save">Writes them into the project; the word is for the project's history.</param>
/// <param name="Things">What of the level fits a field: creatures, what opens, what a signal moves.</param>
/// <param name="Take">The number and the name to keep of a thing of the level (it gets a number only it has); null — it cannot be.</param>
/// <param name="Point">Waits for a click in the level at a thing that fits the field, or at a place; null — given up.</param>
/// <param name="Show">Chooses in the level what a field names, and shows it.</param>
/// <param name="Items">The things of the game a character can carry.</param>
/// <param name="Others">Other levels of the project that have events, in words.</param>
public sealed record RuleLinks(Func<LevelRuleSet?> Rules, Func<string, bool> Save, Func<AbilityField, IReadOnlyList<LevelThing>> Things, Func<AbilityField, LevelThing, string?> Take,
    Action<AbilityField, Action<string?>> Point, Action<AbilityField, string> Show, IReadOnlyList<(uint Id, string Label)> Items, Func<IReadOnlyList<OwnAbility>> Abilities,
    Func<string> Others, Action Play);

/// <summary>
/// «Свои события уровня» (0.9.53, ТЗ §11): what happens in the open level and when — somebody died, the player came near, a lever was thrown — and
/// what is done then, built of the same blocks as the abilities. Whom an event speaks of is pointed at in the level. Every change is in the project
/// at once (<c>rules/&lt;level&gt;.json</c>), goes into the test copy (F5) and into the mod.
/// </summary>
public sealed class RuleWindow : BlockWindow
{
    private readonly RuleLinks _links;
    private readonly Func<EckProject?> _project;
    private readonly ListBox _list = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly TextBlock _level = Ui.Text("", 14, Ui.Accent, FontWeight.SemiBold), _others = Ui.Text("", 12, Ui.Dim);
    private readonly Button _addButton, _copyButton, _deleteButton, _undoButton, _playButton;

    private LevelRuleSet? _set;
    private LevelRule? _rule;
    private string _saved = "";
    private readonly Stack<(string Text, uint Chosen)> _undo = new();
    private bool _sync;
    private readonly Dictionary<string, List<TriggerPlace>?> _arrivals = new(StringComparer.OrdinalIgnoreCase);

    public RuleWindow(GameData game, Func<EckProject?> project, RuleLinks links)
        : base(game, new AbilityCanvas
        {
            HeadBox = true,
            NothingText = "Событий в этом уровне ещё нет — «＋ Новое событие».",
            EmptyText = "Двойной щелчок здесь или «＋ Блок» — первое, что случится.",
        }, "Событие")
    {
        _project = project;
        _links = links;
        Title = "Свои события уровня";
        Width = 1440;
        Height = 880;
        MinWidth = 1080;
        MinHeight = 600;

        _addButton = Ui.Button("＋ Новое событие ▾", () => { }, "Готовое событие за основу или пустое");
        _addButton.Flyout = NewMenu();
        _copyButton = Ui.Button("Копия", Copy, "Такое же событие рядом");
        _deleteButton = Ui.Button("Удалить", Delete, "Убрать из проекта (файл — в backups)");
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — вернуть, как было до последней правки");
        _playButton = Ui.Button("▶ В игру", Play, "F5 — уровень запускается в игре, события в нём уже действуют");
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2) };
        foreach (var c in new Control[] { _addButton, _copyButton, _deleteButton, _undoButton, _playButton })
        {
            c.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(c);
        }
        _level.VerticalAlignment = VerticalAlignment.Center;
        _level.Margin = new Thickness(10, 0, 0, 4);
        bar.Children.Add(_level);

        var side = new DockPanel { Background = Ui.BarBack };
        _others.TextWrapping = TextWrapping.Wrap;
        _others.Margin = new Thickness(10, 6);
        DockPanel.SetDock(_others, Dock.Bottom);
        side.Children.Add(_others);
        side.Children.Add(_list);
        Content = Layout(bar, side);

        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _list.SelectedItem is Control { Tag: LevelRule r })
                Choose(r.Id);
        };
        Refresh();
    }

    protected override BlockScript? Script => _rule;
    protected override bool OfLevel => true;

    // ---------------------------------------------------------------- for the self-test and the main window

    public LevelRuleSet? Rules => _set;
    public LevelRule? Rule => _rule;
    public string LevelText => _level.Text ?? "";
    /// <summary>The window waits for a click in the level (it is hidden meanwhile).</summary>
    public bool Pointing { get; private set; }

    public override void MotionsChanged() => Refresh();

    /// <summary>The events of the level that is open now (another level, another project, a snapshot put back).</summary>
    public void Refresh()
    {
        uint keep = _rule?.Id ?? 0;
        bool same = ReferenceEquals(_set, _links.Rules()) && _set != null;
        _set = _links.Rules();
        if (!same)
            _undo.Clear();
        _arrivals.Clear();
        _saved = _set == null ? "" : Text(_set);
        _level.Text = _set == null ? "" : "Уровень: " + RuleEdits.LevelName(_set.Level);
        _others.Text = _links.Others();
        _rule = null;
        FillList();
        Choose((_set?.Rules.FirstOrDefault(r => r.Id == keep) ?? _set?.Rules.FirstOrDefault())?.Id ?? 0);
        _state.Text = _set == null ? "Откройте уровень: события принадлежат ему. Уровень, открытый только для просмотра, событий не держит."
            : _set.Rules.Count == 0 ? "Событий в этом уровне нет. Новое — кнопкой «＋ Новое событие»: возьмите готовое и меняйте."
            : $"Событий в уровне: {_set.Rules.Count}.";
    }

    public void Choose(uint id)
    {
        _rule = _set?.Rules.FirstOrDefault(r => r.Id == id);
        _node = 0;
        _onBlock = false;
        MarkInList();
        ShowAll(fit: true);
    }

    private static string Text(LevelRuleSet s) => JsonSerializer.Serialize(s, EckJson.Options);

    /// <summary>A new event from a ready one; it is chosen and in the project.</summary>
    public LevelRule? New(RuleTemplate template) => Add(Spoken.In(template.Make()));

    /// <summary>Adds an event made elsewhere (the properties of a creature, of a door).</summary>
    public LevelRule? Add(LevelRule r)
    {
        if (_set is not { } set)
        {
            _state.Text = "Откройте уровень: события принадлежат ему.";
            return null;
        }
        if (set.Rules.Count >= RuleEdits.MaxRules)
        {
            _state.Text = $"Больше {RuleEdits.MaxRules} событий игра не получит.";
            return null;
        }
        r.Name = FreeName(r.Name);
        Remember();
        set.Rules.Add(r);
        Write($"новое «{r.Name}»");
        FillList();
        Choose(r.Id);
        return r;
    }

    private string FreeName(string name)
    {
        if (_set!.Rules.All(t => t.Name != name))
            return name;
        for (int i = 2; ; i++)
            if (_set.Rules.All(t => t.Name != $"{name} {i}"))
                return $"{name} {i}";
    }

    private MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout();
        foreach (var t in RuleTemplates.All)
        {
            var item = Ui.Item(t.Title, () => New(t));
            ToolTip.SetTip(item, t.Help);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void Copy()
    {
        if (_rule == null)
            return;
        var copy = _rule.Clone();
        copy.Id = LevelRule.NewId();
        Add(copy);
    }

    public void Delete()
    {
        if (_rule is not { } r || _set is not { } set)
            return;
        Remember();
        int at = set.Rules.IndexOf(r);
        set.Rules.Remove(r);
        RuleEdits.Renamed(set.Rules, r.Id, null);
        Write($"убрано «{r.Name}»");
        _rule = null;
        FillList();
        Choose(set.Rules.ElementAtOrDefault(Math.Min(at, set.Rules.Count - 1))?.Id ?? 0);
        _state.Text = $"Событие «{r.Name}» убрано из проекта. Ctrl+Z — вернуть.";
    }

    // ---------------------------------------------------------------- editing

    private void Remember() => _undo.Push((_saved, _rule?.Id ?? 0));

    /// <summary>One change of the chosen event: made and written. What cannot go into the game yet is written too, and named below.</summary>
    public void Edit(Action<LevelRule> change, bool rebuild = true)
    {
        if (_rule is not { } r || _set is not { } set)
            return;
        var (before, name, head) = (_saved, r.Name, r.Beginning);
        change(r);
        if (r.Name != name)
            RuleEdits.Renamed(set.Rules, r.Id, r.Name);
        if (Text(set) == before)
            return;
        _undo.Push((before, r.Id));
        Write(null);
        if (r.Name != name || r.Beginning != head)
            FillList();
        if (rebuild)
            ShowAll();
        else
        {
            _canvas.InvalidateVisual();
            ShowFaults();
        }
    }

    protected override void Change(Action change, bool rebuild = true) => Edit(_ => change(), rebuild);

    private void Write(string? note)
    {
        _saved = Text(_set!);
        if (_links.Save(note ?? ""))
            _state.Text = $"Сохранено в проект: {RuleEdits.Folder}/{System.IO.Path.GetFileName(RuleEdits.PathOf(_project()!, _set!.Level))}. В игре — после F5.";
        else
            _state.Text = "Не сохранилось: подробности в журнале.";
    }

    /// <summary>The main window has changed what the events speak of (a creature got another number): shown anew, no edit of its own.</summary>
    public void Followed()
    {
        _saved = _set == null ? "" : Text(_set);
        // (what was before has the old numbers)
        _undo.Clear();
        FillList();
        ShowAll();
    }

    public override void Undo()
    {
        if (_set is not { } set || !_undo.TryPop(out var before))
            return;
        set.Rules = JsonSerializer.Deserialize<LevelRuleSet>(before.Text, EckJson.Options)!.Rules;
        Write(null);
        FillList();
        Choose(before.Chosen);
        _state.Text = "Отменено. " + _state.Text;
    }

    protected override void Play()
    {
        _links.Play();
        if (_rule != null)
            _state.Text = "Игра запускается: события действуют с начала уровня.";
    }

    // ---------------------------------------------------------------- showing

    private void FillList()
    {
        _sync = true;
        var rows = new List<Control>();
        foreach (var r in _set?.Rules ?? [])
        {
            var on = new CheckBox { IsChecked = !r.Off, MinWidth = 0, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(on, "Включено: событие идёт в игру");
            on.IsCheckedChanged += (_, _) =>
            {
                if (_sync)
                    return;
                Choose(r.Id);
                Edit(x => x.Off = on.IsChecked != true);
                FillList();
            };
            var what = Ui.Text(r.Beginning, 11, Ui.Dim);
            what.TextWrapping = TextWrapping.Wrap;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Tag = r };
            var words = Ui.Column(1, Ui.Text(r.Name, 13, r.Off ? Ui.Dim : null), what);
            Grid.SetColumn(words, 1);
            row.Children.Add(on);
            row.Children.Add(words);
            rows.Add(row);
        }
        _list.ItemsSource = rows;
        _sync = false;
        MarkInList();
    }

    private void MarkInList()
    {
        _sync = true;
        _list.SelectedItem = (_list.ItemsSource as List<Control>)?.FirstOrDefault(c => ReferenceEquals(c.Tag, _rule));
        _sync = false;
    }

    protected override void ShowAll(bool fit = false)
    {
        _canvas.Show(_rule, _node, fit);
        BuildPanel();
        ShowFaults();
        _addButton.IsEnabled = _set != null;
        _copyButton.IsEnabled = _deleteButton.IsEnabled = _rule != null;
        _blockButton.IsEnabled = _rule is { IsBeing: false };
        _undoButton.IsEnabled = _undo.Count > 0;
    }

    private void ShowFaults()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        var list = _rule is { } r ? RuleEdits.Problems(r, _set) : null;
        if (list != null && LevelSkies.Missing(_project(), _set?.Level, _rule!) is { } dark)
            list.Add(dark);
        ShowProblems(list);
    }

    /// <summary>The page of the event itself: what is waited for, how often.</summary>
    protected override void BuildOwn()
    {
        if (_rule is not { } r)
        {
            _panel.Children.Add(Ui.Text("Событие — это «когда что-то случилось — сделать то-то»: страж погиб — открылась решётка; игрок подошёл — из темноты вышел враг; взял ключ — рассказчик сказал слово.", 13, Ui.Dim));
            _panel.Children.Add(Ui.Text(_set == null ? "Сначала откройте уровень." : "Начните с готового: «＋ Новое событие».", 13));
            return;
        }
        var form = new Form();
        var name = new TextBox { MaxLength = RuleEdits.NameMax, Tag = "rule-name" };
        Fields.Committed(name, () => r.Name, text => Edit(x => x.Name = text.Trim()));
        form.Row("Название", name, "Для вас: в игре его не видно");
        var all = RuleEvents.All;
        form.Row("Когда", Fields.Choice(all.Select(e => e.Title).ToList(), all.ToList().FindIndex(e => e.Key == r.Event), k => Edit(x => x.Event = all[k].Key)), "Чего ждёт событие").Tag = "rule-event";
        _panel.Children.Add(form);
        _panel.Children.Add(Ui.Text(r.Kind.Help, 12, Ui.Dim));
        form = new Form();
        var values = new Values(k => r[k], (k, v) => r[k] = v, r.Text, r.SetText, "rule-");
        foreach (var p in r.Kind.Params.Where(p => RuleEvents.Asked(r, p)))
            AddParam(form, values, p);
        if (r.IsBeing)
        {
            _panel.Children.Add(form);
            _panel.Children.Add(Ui.Text("То же — в свойствах самого существа: «Особые числа». Числа — во сколько раз больше, чем у его расы; игра получит их по F5 и в моде.", 12, Ui.Dim));
            return;
        }
        form.Row("Сколько раз", Fields.Choice(["один раз за игру", "один раз за приход в уровень", "каждый раз"], (int)r.Once, k => Edit(x => x.Once = (RuleOnce)k)),
            "Один раз за игру — сохранение игры это помнит. За приход — снова, когда игрок вернётся в уровень или загрузит сохранение").Tag = "rule-once";
        if (r.Once == RuleOnce.Never)
        {
            var rest = Fields.Number(r.Rest, 0, 3600, 1, v => Edit(x => x.Rest = v));
            rest.Tag = "rule-rest";
            form.Row("Не чаще чем раз в", Ui.Row(rest, Ui.Text("с", 12, Ui.Dim)));
        }
        _panel.Children.Add(form);
        _panel.Children.Add(Ui.Text(RuleEvents.HasTarget(r) && r.Kind.About.Length > 0 ? $"Цель для блоков — {r.Kind.About}." : "Цели у блоков нет, пока её не выберет блок «Существо уровня», «Найти цель» или «Появляется».", 12, Ui.Dim));
        if (r.Nodes.Count == 0)
            _panel.Children.Add(Ui.Text("Что случится — складывается из блоков: «＋ Блок» над полем.", 13));
    }

    // ---------------------------------------------------------------- what is chosen in the level

    protected override Control? OwnField(AbilityParam p, Values values, AbilityNode? node)
    {
        var now = values.Text(p.Key);
        void Set(string text) => Change(() => values.SetText(p.Key, text));
        string tag = values.Tag + p.Key;
        switch (p.Field)
        {
            case AbilityField.Creature or AbilityField.Thing or AbilityField.Driven or AbilityField.Lever:
            {
                var things = _links.Things(p.Field);
                uint id = LevelRef.Of(now).Id;
                int chosen = id == 0 ? 0 : things.ToList().FindIndex(t => t.Id == id) + 1;
                var labels = new List<string> { "— не выбрано —" };
                labels.AddRange(things.Select(t => t.Label));
                if (id != 0 && chosen == 0)
                {
                    labels.Insert(1, $"{LevelRef.Of(now).Name} — в уровне его нет");
                    things = [new LevelThing(this, id, "", ""), .. things];
                    chosen = 1;
                }
                var list = Fields.Choice(labels, chosen, k =>
                {
                    if (k == 0)
                        Set("");
                    else if (things[k - 1].Record is not RuleWindow && _links.Take(p.Field, things[k - 1]) is { } text)
                        Set(text);
                });
                list.Tag = tag;
                return Beside(list, Pointer(p.Field, Set), Shower(p.Field, now));
            }
            case AbilityField.Object or AbilityField.Place:
            {
                string words = p.Field == AbilityField.Place ? LevelPlace.Of(now)?.Name ?? "— не выбрано —" : LevelRef.Of(now) is { Id: > 0 } r ? r.Name : "— не выбрано —";
                var text = Ui.Text(words, 13);
                text.VerticalAlignment = VerticalAlignment.Center;
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                var box = new Border { Background = Ui.Overlay, Padding = new Thickness(8, 4), Child = text, Tag = tag };
                return Beside(box, Pointer(p.Field, Set), Shower(p.Field, now));
            }
            case AbilityField.Actor:
            {
                var like = _links.Things(AbilityField.Creature).GroupBy(t => t.Title).Select(g => g.First()).ToList();
                var labels = LevelActor.Known.Select(k => k.Title).ToList();
                labels.AddRange(like.Select(t => $"такой же, как «{t.Title}»"));
                int at = LevelActor.Like(now) is { } l ? like.FindIndex(t => t.Id == l.Id) is >= 0 and var k ? LevelActor.Known.Count + k : -1 : LevelActor.Known.ToList().FindIndex(x => x.Name == now);
                var list = Fields.Choice(labels, at, i =>
                {
                    if (i < LevelActor.Known.Count)
                        Set(LevelActor.Known[i].Name);
                    else if (_links.Take(AbilityField.Creature, like[i - LevelActor.Known.Count]) is { } text)
                        Set("@" + text);
                });
                list.PlaceholderText = LevelActor.Title(now);
                list.Tag = tag;
                return Beside(list, Pointer(AbilityField.Creature, text => Set("@" + text), "Щёлкнуть в 3D-виде по существу: появится такое же"));
            }
            case AbilityField.Rule:
            {
                var others = _set!.Rules.Where(r => r != _rule).ToList();
                uint id = LevelRef.Of(now).Id;
                var list = Fields.Choice(others.Select(r => r.Name).ToList(), others.FindIndex(r => r.Id == id), k => Set(new LevelRef(others[k].Id, others[k].Name).ToString()));
                list.PlaceholderText = others.Count == 0 ? "других событий в уровне нет" : "— не выбрано —";
                list.Tag = tag;
                return list;
            }
            case AbilityField.Level:
            {
                var levels = TriggerTemplates.LevelLocales.Select(l => l.Level!).ToList();
                var list = Fields.Choice(levels, levels.FindIndex(l => l.Equals(now, StringComparison.OrdinalIgnoreCase)), k => Set(levels[k]));
                list.PlaceholderText = "— не выбрано —";
                list.Tag = tag;
                var note = Ui.Text("", 12, Ui.Dim);
                note.TextWrapping = TextWrapping.Wrap;
                if (now.Length > 0 && node != null)
                    _ = ShowArrival(note, now, (uint)Math.Max(0, node.Int("gate")));
                return Ui.Column(2, list, note);
            }
            case AbilityField.Power:
            {
                // the project's own abilities after the game's powers
                var all = PowerCatalog.All.Select(x => (Id: x.Identity, Label: PowerLabel(x))).Concat(_links.Abilities().Select(a => (Id: a.Identity, Label: $"«{a.Name}» — своя способность"))).ToList();
                uint id = (uint)Math.Max(0, values.Number(p.Key));
                if (node != null)
                    all = all.Where(x => !AbilityEdits.IsOwn(x.Id)).ToList();
                var list = Fields.Choice(all.Select(x => x.Label).ToList(), all.FindIndex(x => x.Id == id || AbilityEdits.IsOwn(id) && AbilityEdits.Same(x.Id, id)), k => Change(() => values.SetNumber(p.Key, all[k].Id)));
                list.PlaceholderText = "— такой способности в проекте нет —";
                list.Tag = tag;
                return list;
            }
        }
        return null;
    }

    protected override IReadOnlyList<(uint Id, string Label)> Items => _links.Items;

    protected override Control ItemField(Values values, string key, Action<string> set) => Beside(base.ItemField(values, key, set), Pointer(AbilityField.Item, set));

    private static Control Beside(Control field, params Control?[] buttons)
    {
        var row = new DockPanel();
        foreach (var b in buttons.OfType<Control>().Reverse())
        {
            b.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        row.Children.Add(field);
        return row;
    }

    /// <summary>«Указать»: the window steps aside, the next click in the level says what is meant.</summary>
    private Button Pointer(AbilityField field, Action<string> set, string? tip = null)
    {
        var button = Ui.Button("Указать", () =>
        {
            var (rule, node) = (_rule?.Id ?? 0, _node);
            Pointing = true;
            Hide();
            _links.Point(field, text =>
            {
                Pointing = false;
                // the event the click was meant for (the window may have been given another one meanwhile)
                if (text != null && _rule?.Id == rule && _node == node)
                    set(text);
            });
        }, tip ?? (field == AbilityField.Place ? "Щёлкнуть в 3D-виде по полу или по предмету" : "Щёлкнуть в 3D-виде"));
        button.Tag = "point-" + field.ToString().ToLowerInvariant();
        return button;
    }

    private Button? Shower(AbilityField field, string now) =>
        (field == AbilityField.Place ? LevelPlace.Of(now) != null : LevelRef.Of(now).Id != 0) ? Ui.Button("◎", () => _links.Show(field, now), "Показать в 3D-виде") : null;

    /// <summary>Whether the level an event leads to has a place for one who comes from here.</summary>
    private async Task ShowArrival(TextBlock note, string level, uint gate)
    {
        if (_set is not { } set || !AssetPath.TryParse(set.Level, out var here))
            return;
        // the start room and the level of the test copy stand in place of the first one
        uint from = TriggerTemplates.LocaleOfLevel(here.Entry)?.Id ?? 2;
        try
        {
            if (!_arrivals.TryGetValue(level, out var places))
            {
                note.Text = "Смотрю, есть ли там точка прибытия…";
                var project = _project();
                places = await Task.Run(() =>
                {
                    var path = new AssetPath("Resource.rpk", level + ".rfc");
                    var data = project != null ? RuleEdits.LevelOf(_game, project, path.ToString()) : _game.FindEntry(path) != null ? _game.Read(path) : null;
                    return data == null ? null : TriggerTemplates.Places(RfcReader.Parse(data));
                });
                _arrivals[level] = places;
            }
            note.Text = places == null ? $"Уровня {level} в игре нет."
                : TriggerTemplates.ArrivalFor(places, from, gate) is { } arrival ? $"Там есть прибытие отсюда: «{arrival.Name}»."
                : $"Точки прибытия отсюда (проход {gate}) в {level} нет: поставьте её там («Добавить триггер → Точка прибытия»), иначе игрок окажется в пустоте.";
            note.Foreground = places != null && TriggerTemplates.ArrivalFor(places, from, gate) != null ? Ui.Dim : Ui.Bad;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Eck.Core.IO.EckFormatException)
        {
            note.Text = $"{level} не читается: {ex.Message}";
            Log.Warn("rules", note.Text);
        }
    }

    /// <summary>A word of the main window about what to do next.</summary>
    public void Say(string text) => _state.Text = text;

    /// <summary>Comes back after a click in the level.</summary>
    public void Return(Window owner)
    {
        Show(owner);
        Dispatcher.UIThread.Post(Activate);
    }
}
