using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Talk;

namespace Eck.Editor.Ui;

/// <summary>
/// «Разговоры» (0.9.50, spec §9.2 «реакция на события», §11): what a creature says, what the player can answer and what comes of
/// it — topics as boxes with arrows, the lines of the chosen one as a tree, ready conditions and actions. Every change is in the
/// project at once (<c>talks/&lt;number&gt;.json</c>), goes into the test copy (F5) and into the mod.
/// </summary>
public sealed class TalkWindow : Window
{
    private readonly GameData _game;
    private readonly Func<EckProject?> _project;
    private readonly Func<EckProject> _ensureProject;
    private readonly Action<uint> _changed;
    private readonly Func<uint, bool> _give;
    private readonly Func<uint, string> _users;
    private readonly Func<uint, bool> _forget;
    private readonly IReadOnlyList<(uint Id, string Label)> _things;
    private readonly CharacterRoles? _roles;

    private readonly ComboBox _list = new() { MinWidth = 260, MaxDropDownHeight = 420 };
    private readonly TextBox _name = new() { Width = 260, PlaceholderText = "название разговора" };
    private readonly ComboBox _feeling = new() { MinWidth = 220 };
    private readonly ComboBox _greeting = new() { MinWidth = 220 };
    private readonly TextBlock _who = Ui.Text("", 12, Ui.Dim);
    private readonly TalkCanvas _canvas = new();
    private readonly StackPanel _topicPanel = new() { Spacing = 4 };
    private readonly StackPanel _lines = new() { Spacing = 2 };
    private readonly StackPanel _linePanel = new() { Spacing = 4 };
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _problems = Ui.Text("", 12, Ui.Dim);
    private readonly Button _undoButton, _giveButton;
    private readonly StackPanel _talkBar;

    private List<OwnTalk> _talks = [];
    private OwnTalk? _talk;
    private int _topic = -1;
    private TalkLine? _line;
    /// <summary>The first field of words of each line shown.</summary>
    private readonly Dictionary<TalkLine, TextBox> _boxes = new(ReferenceEqualityComparer.Instance);
    private string _saved = "";
    private readonly Stack<string> _undo = new();
    private bool _sync;

    /// <summary>How the creature feels about the player, the values the list offers.</summary>
    private static readonly (int? Value, string Label)[] Feelings =
        [(null, "как по его стороне"), (75, "друг"), (50, "приветлив"), (20, "вежлив"), (0, "равнодушен"), (-50, "недруг")];

    /// <param name="things">The things a condition «у игрока есть вещь» offers: the game's items by number.</param>
    /// <param name="changed">Something of a talk was saved (its number).</param>
    /// <param name="give">Gives a talk to the creature chosen in the level; false — none is chosen.</param>
    /// <param name="users">Who has a talk, in words («» — nobody).</param>
    /// <param name="forget">Takes a talk from everybody before it is deleted; false — it cannot be.</param>
    public TalkWindow(GameData game, Func<EckProject?> project, Func<EckProject> ensureProject, IReadOnlyList<(uint, string)> things,
        Action<uint> changed, Func<uint, bool> give, Func<uint, string> users, Func<uint, bool> forget)
    {
        _game = game;
        _project = project;
        _ensureProject = ensureProject;
        _things = things;
        _changed = changed;
        _give = give;
        _users = users;
        _forget = forget;
        try
        {
            _roles = CharacterRoles.Load(game);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            Log.Warn("talk", "Роли игры не прочитаны: " + ex.Message);
        }
        Title = "Разговоры и реакции";
        Width = 1360;
        Height = 880;
        MinWidth = 1080;
        MinHeight = 600;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var add = Ui.Button("＋ Новый разговор ▾", () => { }, "Готовый разговор за основу, пустой или один из разговоров игры");
        add.Flyout = NewMenu();
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — вернуть, как было до последней правки");
        _giveButton = Ui.Button("Дать выбранному существу", Give, "Существо, выбранное в уровне, получит этот разговор вместо прежнего");
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2) };
        foreach (var c in new Control[] { _list, add, Ui.Button("Копия", Copy, "Такой же разговор под другим номером"), Ui.Button("Удалить", Delete), _undoButton, _giveButton })
        {
            c.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(c);
        }
        _who.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_who);
        _talkBar = Ui.Row(Ui.Text("Название", 12), _name, Ui.Text("  К игроку", 12), _feeling, Ui.Text("  При встрече", 12), _greeting);
        _talkBar.Spacing = 6;
        _talkBar.Margin = new Thickness(8, 0, 8, 6);
        ToolTip.SetTip(_feeling, "Как он относится к игроку: решает, нападёт ли. «Как по его стороне» — по роли стороны в свойствах существа");
        ToolTip.SetTip(_greeting, "Тема, с которой он заговаривает, когда впервые замечает игрока (до 6 м, если спокоен)");
        ToolTip.SetTip(_name, "Как разговор называется здесь и в свойствах существа; в игре названия не видно");

        var right = new Border
        {
            Background = Ui.BarBack,
            Child = new ScrollViewer { Content = new Border { Padding = new Thickness(10, 8, 18, 12), Child = Ui.Column(8, _topicPanel, _lines, _linePanel) } },
        };
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,620") };
        var split = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        Grid.SetColumn(split, 1);
        Grid.SetColumn(right, 2);
        middle.Children.Add(_canvas);
        middle.Children.Add(split);
        middle.Children.Add(right);
        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = Ui.Column(3, _state, _problems) };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_talkBar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(_talkBar);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        Content = root;

        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _list.SelectedIndex >= 0 && _list.SelectedIndex < _talks.Count)
                Choose(_talks[_list.SelectedIndex].Id);
        };
        Fields.Committed(_name, () => _talk?.Name ?? "", text =>
        {
            if (text.Trim().Length > 0)
                Edit(t => t.Name = text.Trim());
            else
                ShowTalkBar();
        });
        _feeling.SelectionChanged += (_, _) =>
        {
            if (!_sync && _talk != null && _feeling.SelectedItem is string s && FeelingOptions().FirstOrDefault(f => f.Label == s) is { Label: not null } f && f.Value != _talk.Feeling)
                Edit(t => t.Feeling = f.Value);
        };
        _greeting.SelectionChanged += (_, _) =>
        {
            if (!_sync && _talk != null && _greeting.SelectedIndex >= 0)
                Edit(t => t.Greeting = _greeting.SelectedIndex == 0 ? null : t.Topics[_greeting.SelectedIndex - 1].Name);
        };
        _canvas.Chosen += k => ChooseTopic(k);
        _canvas.Moved += _ => Edit(_ => { }, rebuild: false);
        _canvas.NewAt += p => AddTopic((float)Math.Round(p.X), (float)Math.Round(p.Y));
        _canvas.DeleteAsked += DeleteTopic;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && FocusManager?.GetFocusedElement() is not TextBox)
            {
                Undo();
                e.Handled = true;
            }
        };
        Refresh();
    }

    // ---------------------------------------------------------------- for the self-test and the main window

    public IReadOnlyList<OwnTalk> Talks => _talks;
    public OwnTalk? Talk => _talk;
    public int ChosenTopic => _topic;
    public TalkLine? ChosenLine => _line;
    public TalkCanvas Canvas => _canvas;
    public string StateText => _state.Text ?? "";
    public string ProblemsText => _problems.Text ?? "";

    /// <summary>Reads the project's talks again (another project, a snapshot put back).</summary>
    public void Refresh()
    {
        var faults = new List<string>();
        uint? keep = _talk?.Id;
        _talks = _project() is { } p ? TalkEdits.Load(p, faults) : [];
        _undo.Clear();
        _talk = null;
        _topic = -1;
        _line = null;
        FillList();
        Choose(_talks.Any(t => t.Id == keep) ? keep : _talks.FirstOrDefault()?.Id);
        _state.Text = faults.Count > 0 ? string.Join("; ", faults)
            : _talks.Any(t => t.Straightened > 0) ? $"Фразы, записанные подряд, теперь идут одна за другой: {string.Join(", ", _talks.Where(t => t.Straightened > 0).Select(t => $"«{t.Name}»"))}. Раньше игра говорила только первую из них."
            : _talks.Count == 0 ? "Разговоров в проекте нет. Новый — кнопкой «＋ Новый разговор»; потом дайте его существу: «Свойства → Разговор»." : $"В проекте разговоров: {_talks.Count}.";
    }

    public void Choose(uint? id)
    {
        _talk = _talks.FirstOrDefault(t => t.Id == id);
        _undo.Clear();
        _saved = _talk == null ? "" : JsonSerializer.Serialize(_talk, TalkEdits.Json);
        _topic = _talk is { Topics.Count: > 0 } ? 0 : -1;
        _line = null;
        _sync = true;
        _list.SelectedIndex = _talk == null ? -1 : _talks.IndexOf(_talk);
        _sync = false;
        ShowAll(fit: true);
    }

    /// <summary>A new talk from a ready one; it is chosen and in the project.</summary>
    public OwnTalk? New(TalkTemplate template) => Add(Spoken.In(template.Make()), Tongue.T(template.Key == "empty" ? "Разговор" : template.Title));

    private OwnTalk? Add(OwnTalk talk, string name)
    {
        try
        {
            var p = _ensureProject();
            talk.Id = TalkEdits.NextId(p, _talks);
            talk.Name = FreeName(name);
            TalkEdits.Save(p, talk);
            _talks.Add(talk);
            _talks = _talks.OrderBy(t => t.Id).ToList();
            FillList();
            Choose(talk.Id);
            _state.Text = $"Новый разговор «{talk.Name}» — в проекте. Дайте его существу: выберите существо в уровне и нажмите «Дать выбранному существу».";
            _changed(talk.Id);
            return talk;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            _state.Text = "Разговор не создан: " + ex.Message;
            Log.Error("talk", "новый разговор", ex);
            return null;
        }
    }

    private string FreeName(string name)
    {
        if (_talks.All(t => t.Name != name))
            return name;
        for (int i = 2; ; i++)
            if (_talks.All(t => t.Name != $"{name} {i}"))
                return $"{name} {i}";
    }

    private MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout();
        foreach (var t in TalkTemplates.All)
        {
            var item = Ui.Item(t.Title, () => New(t));
            ToolTip.SetTip(item, t.Help);
            menu.Items.Add(item);
        }
        var own = new MenuItem { Header = "Из разговоров игры" };
        try
        {
            // a talk of the game's as a beginning: its words are English (or the russifier's), its roles go on working
            foreach (var (_, role, entry) in TalkEdits.GameTalks(_game))
            {
                string with = entry.Target == 0 ? "с кем угодно" : "с " + (_roles?.Name(entry.Target) ?? entry.Target.ToString());
                own.Items.Add(Ui.Item($"{role.Name} {with} — тем {entry.Talk!.Topics.Count}", () =>
                {
                    var talk = OwnTalk.From(0, role.Name, role, entry);
                    // for the player, whoever it was with: the story roles are the story's
                    talk.With = CharacterRoles.PlayerRole;
                    Add(talk, $"Как {role.Name}");
                }));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            Log.Warn("talk", "Разговоры игры не прочитаны: " + ex.Message);
        }
        if (own.Items.Count > 0)
        {
            menu.Items.Add(Ui.Separator());
            menu.Items.Add(own);
        }
        return menu;
    }

    private void Copy()
    {
        if (_talk != null)
            Add(_talk.Clone(), _talk.Name);
    }

    private void Delete()
    {
        if (_talk is not { } talk || _project() is not { } p)
            return;
        try
        {
            if (!_forget(talk.Id))
                return;
            TalkEdits.Remove(p, talk.Id);
            _talks.Remove(talk);
            FillList();
            Choose(_talks.FirstOrDefault()?.Id);
            _state.Text = $"Разговор «{talk.Name}» убран из проекта (файл — в backups).";
            _changed(talk.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _state.Text = "Не удалилось: " + ex.Message;
        }
    }

    private void Give()
    {
        if (_talk == null)
            return;
        _state.Text = _give(_talk.Id) ? $"Разговор «{_talk.Name}» — у выбранного существа. Проверить — F5." : "Сначала выберите существо в уровне (щелчок по нему в 3D-виде).";
        ShowUsers();
    }

    // ---------------------------------------------------------------- editing

    /// <summary>
    /// One change: made, checked, saved. A talk the game would choke on stays in the window and is not written until it is mended
    /// (the file keeps the last good one).
    /// </summary>
    public void Edit(Action<OwnTalk> change, bool rebuild = true)
    {
        if (_talk is not { } talk)
            return;
        var before = _saved;
        change(talk);
        var now = JsonSerializer.Serialize(talk, TalkEdits.Json);
        if (now == before)
            return;
        _undo.Push(before);
        _saved = now;
        Save();
        if (rebuild)
            ShowAll();
        else
            ShowProblems();
    }

    private void Save()
    {
        if (_talk is not { } talk)
            return;
        try
        {
            TalkEdits.Save(_ensureProject(), talk);
            _state.Text = $"Сохранено в проект: {TalkEdits.Folder}/{talk.FileName}. В игре — после F5.";
            _changed(talk.Id);
        }
        catch (InvalidDataException ex)
        {
            _state.Text = "Ещё не сохранено — " + ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Не сохранилось: " + ex.Message;
            Log.Error("talk", "сохранение разговора", ex);
        }
    }

    public void Undo()
    {
        if (_talk == null || !_undo.TryPop(out var before))
            return;
        var back = JsonSerializer.Deserialize<OwnTalk>(before, TalkEdits.Json)!;
        int at = _talks.IndexOf(_talk);
        _talks[at] = back;
        _talk = back;
        _saved = before;
        _topic = Math.Min(_topic, back.Topics.Count - 1);
        _line = null;
        FillList();
        Save();
        ShowAll();
        _state.Text = "Отменено. " + _state.Text;
    }

    private void FillList()
    {
        _sync = true;
        _list.ItemsSource = _talks.Select(t => t.Name).ToList();
        _list.PlaceholderText = _talks.Count == 0 ? "разговоров нет" : "выберите разговор";
        _list.SelectedIndex = _talk == null ? -1 : _talks.IndexOf(_talk);
        _sync = false;
    }

    // ---------------------------------------------------------------- showing

    private void ShowAll(bool fit = false)
    {
        ShowTalkBar();
        _canvas.Show(_talk, _topic, fit);
        BuildTopic();
        BuildLines();
        BuildLine();
        ShowProblems();
        // (who has it is read from the level files: when a talk is chosen or given, not at every word)
        if (fit)
            ShowUsers();
        _undoButton.IsEnabled = _undo.Count > 0;
    }

    private List<(int? Value, string Label)> FeelingOptions()
    {
        var list = Feelings.ToList();
        if (_talk?.Feeling is { } v && list.All(f => f.Value != v))
            list.Add((v, v.ToString("+0;-0;0", CultureInfo.InvariantCulture)));
        return list;
    }

    private void ShowTalkBar()
    {
        _sync = true;
        _talkBar.IsVisible = _talk != null;
        _giveButton.IsEnabled = _talk != null;
        _name.Text = _talk?.Name ?? "";
        var feelings = FeelingOptions();
        _feeling.ItemsSource = feelings.Select(f => f.Label).ToList();
        _feeling.SelectedIndex = feelings.FindIndex(f => f.Value == _talk?.Feeling);
        _greeting.ItemsSource = new[] { "молчит" }.Concat((_talk?.Topics ?? []).Select(t => $"«{t.Name}»")).ToList();
        _greeting.SelectedIndex = _talk == null ? -1 : _talk.Topics.FindIndex(t => t.Name == _talk.Greeting) + 1;
        if (_talk != null && _list.SelectedIndex >= 0 && (_list.ItemsSource as IList<string>)?[_list.SelectedIndex] != _talk.Name)
            FillList();
        _sync = false;
    }

    /// <summary>Who has the talk, beside the buttons (called again when a creature is given another).</summary>
    public void ShowUsers() => _who.Text = _talk == null ? "" : _users(_talk.Id) is { Length: > 0 } w ? "  У кого: " + w : "  Пока ни у кого.";

    private void ShowProblems()
    {
        if (_talk == null)
        {
            _problems.Text = "";
            return;
        }
        var list = TalkEdits.Problems(_talk, _roles);
        _problems.Text = list.Count > 0 ? string.Join("\n", list.Take(4).Select(p => (p.Fatal ? "Ошибка: " : "Внимание: ") + p.Text)) + (list.Count > 4 ? $"\n… и ещё {list.Count - 4}" : "")
            : "Замечаний нет.";
        _problems.Foreground = list.Any(p => p.Fatal) ? Ui.Bad : Ui.Dim;
        _undoButton.IsEnabled = _undo.Count > 0;
    }

    private TalkTopic? Topic => _talk != null && _topic >= 0 && _topic < _talk.Topics.Count ? _talk.Topics[_topic] : null;

    public void ChooseTopic(int topic)
    {
        _topic = topic;
        _line = null;
        _canvas.Show(_talk, _topic);
        BuildTopic();
        BuildLines();
        BuildLine();
    }

    public void ChooseLine(TalkLine? line)
    {
        if (ReferenceEquals(line, _line))
            return;
        _line = line;
        foreach (var row in _lines.Children.OfType<Border>())
            Mark(row);
        BuildLine();
    }

    public void AddTopic(float x, float y)
    {
        if (_talk == null)
            return;
        int n = _talk.Topics.Count + 1;
        while (_talk.Topics.Any(t => t.Name == $"Тема {n}"))
            n++;
        Edit(t => t.Topics.Add(new TalkTopic { Name = $"Тема {n}", Again = 14, X = x, Y = y, Lines = [new TalkLine { Texts = [new TalkText(2, "Вопрос игрока?")], Then = [new TalkLine { Texts = [new TalkText(1, "Ответ.")] }] }] }), rebuild: false);
        _topic = _talk.Topics.Count - 1;
        _line = null;
        ShowAll();
    }

    private void DeleteTopic(int topic)
    {
        if (_talk == null || topic < 0 || topic >= _talk.Topics.Count)
            return;
        Edit(t =>
        {
            var gone = t.Topics[topic];
            t.Topics.RemoveAt(topic);
            foreach (var o in t.Topics)
            {
                // links count from 1; one to the gone topic is emptied (its number in the lines stays another's)
                for (int i = 0; i < o.Links.Count; i++)
                {
                    int to = (int)(o.Links[i] & 0xFFFF) - 1;
                    o.Links[i] = to == topic ? 0 : to > topic ? o.Links[i] - 1 : o.Links[i];
                }
                DropEmptyLinks(o);
            }
            if (t.Greeting == gone.Name)
                t.Greeting = null;
        }, rebuild: false);
        _topic = Math.Min(topic, _talk.Topics.Count - 1);
        _line = null;
        ShowAll();
    }

    /// <summary>Links nobody uses go; the lines keep pointing at theirs.</summary>
    private static void DropEmptyLinks(TalkTopic t)
    {
        for (int k = t.Links.Count; k >= 1; k--)
        {
            bool empty = (t.Links[k - 1] & 0xFFFF) == 0;
            if (!empty && t.AllLines().Any(l => l.Next == k))
                continue;
            if (!empty && t.AllLines().All(l => l.Next == 0))
                continue;
            t.Links.RemoveAt(k - 1);
            foreach (var l in t.AllLines())
                l.Next = l.Next == k ? 0 : l.Next > k ? l.Next - 1 : l.Next;
        }
    }

    // ---------------------------------------------------------------- the topic

    private void BuildTopic()
    {
        _topicPanel.Children.Clear();
        if (_talk is not { } talk)
            return;
        if (Topic is not { } topic)
        {
            _topicPanel.Children.Add(Ui.Button("＋ Тема", () => AddTopic(40, 40)));
            return;
        }
        var head = Ui.Row(Ui.Title("Тема"), Ui.Button("＋ Тема", () => AddTopic(topic.X, topic.Y + 110), "Новая тема (или двойной щелчок по пустому месту слева)"),
                          Ui.Button("Удалить тему", () => DeleteTopic(_topic)));
        _topicPanel.Children.Add(head);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        void Row(string label, Control field, string tip)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 0, 10, 0);
            field.Margin = new Thickness(0, 1);
            ToolTip.SetTip(field, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }

        // what brings the topic up: the event's name is the topic's name, the game looks for it
        var spoken = TalkEvents.All.Where(e => e.Speaks).ToList();
        var silent = TalkEvents.All.Where(e => !e.Speaks).ToList();
        var ways = new List<string> { "игрок: выбирает в списке реплик", "он сам: когда спокоен и видит игрока" };
        ways.AddRange(spoken.Select(e => "он сам: " + char.ToLower(e.Title[0]) + e.Title[1..]));
        ways.Add("он сам: когда позовёт другая реплика");
        ways.AddRange(silent.Select(e => "без слов: " + char.ToLower(e.Title[0]) + e.Title[1..]));
        int called = 2 + spoken.Count;
        int way = topic.Kind == TalkTopicKind.Event ? called + 1 + Math.Max(0, silent.FindIndex(e => e.Name == topic.Name))
            : topic.Kind == TalkTopicKind.Open ? 0
            : spoken.FindIndex(e => e.Name == topic.Name) is >= 0 and var s ? 2 + s : topic.Calls > 0 ? called : 1;
        bool linked = talk.IsLinkedIn(_topic);
        if (linked && topic.Kind == TalkTopicKind.Open)
            ways[0] = "другая тема: это продолжение";
        Row("Начинает", Fields.Choice(ways, way, k => SetWay(k, called, spoken, silent)),
            "Кто и когда заводит тему. «Когда позовёт другая реплика» — у той реплики действие «Потом заговорит о…». «Без слов» — действия, которые существо делает сразу, как это случилось");
        bool named = topic.Kind != TalkTopicKind.Event && TalkEvents.Find(topic.Name) == null;
        if (named)
        {
            var name = new TextBox { MaxLength = TalkTopic.NameMax };
            Fields.Committed(name, () => topic.Name, text => Rename(topic, text.Trim()));
            Row("Название", name, $"До {TalkTopic.NameMax} знаков; по нему темы находят скрипты. Игрок его не видит");
        }
        if (topic.Kind != TalkTopicKind.Event && !linked)
        {
            var again = new[] { 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 3, 0 };
            if (!again.Contains(topic.Again))
                again = [.. again, topic.Again];
            Row("Повторяется", Fields.Choice(again.Select(TalkTimes.AgainText).ToList(), Array.IndexOf(again, topic.Again == 15 ? 14 : topic.Again), k => Edit(_ => topic.Again = again[k])),
                "Как часто тему можно завести снова (время игры идёт, как настоящее)");
        }
        if (topic.Kind == TalkTopicKind.CreatureStarts && way >= 2)
        {
            var delays = Enumerable.Range(0, 7).ToList();
            Row("Заговорит", Fields.Choice(delays.Select(TalkTimes.DelayText).ToList(), topic.Delay == 7 ? 0 : topic.Delay, k => Edit(_ => topic.Delay = k)), "Через сколько после события");
            int[] calm = [0, 1, 2, 3];
            Row("Если он", Fields.Choice(["спокоен", "немного встревожен или спокоен", "встревожен или спокоен", "в любом настроении, даже в бою"], Math.Min(topic.Tension, 3), k => Edit(_ => topic.Tension = calm[k])),
                "В каком напряжении он ещё станет говорить");
        }
        _topicPanel.Children.Add(grid);
    }

    private void SetWay(int k, int called, List<TalkEvent> spoken, List<TalkEvent> silent)
    {
        if (Topic is not { } topic)
            return;
        Edit(talk =>
        {
            string old = topic.Name;
            var ev = k >= 2 && k < called ? spoken[k - 2] : k > called ? silent[k - called - 1] : null;
            topic.Kind = k == 0 ? TalkTopicKind.Open : k > called ? TalkTopicKind.Event : TalkTopicKind.CreatureStarts;
            bool waits = k >= 2 && k <= called;
            topic.Calls = waits ? 1 : 0;
            topic.Holds = waits ? 11 : 0;
            topic.Delay = waits ? 1 : 0;
            topic.Tension = waits ? 2 : 0;
            if (topic.Kind == TalkTopicKind.Event)
            {
                topic.Again = 14;
                if (topic.Lines.Count == 0 || topic.Lines.Any(l => l.Then.Count > 0))
                    topic.Lines = [new TalkLine { Texts = [new TalkText(1, "")] }];
                foreach (var l in topic.Lines)
                    l.Texts = [new TalkText(1, "")];
            }
            else
            {
                if (topic.Again == 14 && topic.Kind == TalkTopicKind.CreatureStarts)
                    topic.Again = waits ? 11 : 0;
                foreach (var x in topic.AllLines().SelectMany(l => l.Texts).Where(x => x.Text.Length == 0))
                    x.Text = "…";
            }
            if (ev != null)
            {
                // the game looks for the event by this name; one more such topic cannot be
                if (talk.Topics.Any(t => !ReferenceEquals(t, topic) && t.Name == ev.Name))
                    _state.Text = $"Тема на это событие уже есть.";
                topic.Name = ev.Name;
                if (talk.Greeting == old)
                    talk.Greeting = null;
            }
            else if (TalkEvents.Find(old) != null)
            {
                int n = 1;
                while (talk.Topics.Any(t => t.Name == $"Тема {n}"))
                    n++;
                topic.Name = $"Тема {n}";
            }
        });
    }

    /// <summary>Another name: the greeting and the scripts that call the topic follow.</summary>
    private void Rename(TalkTopic topic, string name)
    {
        if (name == topic.Name)
            return;
        if (TalkEdits.NameProblem(name) is { } bad || _talk!.Topics.Any(t => !ReferenceEquals(t, topic) && t.Name == name) && (bad = "такая тема уже есть.") != null)
        {
            _state.Text = $"Название «{name}»: {bad}";
            BuildTopic();
            return;
        }
        Edit(talk =>
        {
            string old = topic.Name;
            if (talk.Greeting == old)
                talk.Greeting = name;
            foreach (var l in talk.Topics.SelectMany(t => t.AllLines()))
            {
                l.If = Follow(l.If, old, name);
                l.Do = Follow(l.Do, old, name);
            }
            topic.Name = name;
        });
    }

    private static string Follow(string script, string old, string name) => script
        .Replace($"({old})", $"({name})", StringComparison.Ordinal).Replace($", {old})", $", {name})", StringComparison.Ordinal).Replace($", {old},", $", {name},", StringComparison.Ordinal);

    // ---------------------------------------------------------------- the lines

    private void BuildLines()
    {
        _lines.Children.Clear();
        if (Topic is not { } topic)
            return;
        bool silent = topic.Kind == TalkTopicKind.Event;
        _boxes.Clear();
        _lines.Children.Add(Ui.Title(silent ? "Что делает" : "Реплики"));
        // lines that stand beside one another where only the first is heard: put one after another at a click
        if (!silent && topic.AllLines().Select(l => l.Then).Prepend(topic.Lines).Any(p => TalkOrder.LostFrom(p) > 0))
        {
            var mend = Ui.Button("Поставить одну за другой", () => Edit(_ => TalkOrder.Straighten(topic.Lines)), "Каждая фраза встанет под ту, после которой записана");
            mend.Tag = "talk-straighten";
            var why = Ui.Text("Красные фразы не прозвучат: они стоят рядом с первой, а не под ней. ", 12, Ui.Bad);
            _lines.Children.Add(new WrapPanel { Children = { why, mend }, Margin = new Thickness(0, 0, 0, 4) });
        }
        AddLines(topic.Lines, topic, 0, silent);
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        void Add(string text, Action click, string tip)
        {
            var b = Ui.Button(text, click, tip);
            b.Margin = new Thickness(0, 0, 6, 4);
            row.Children.Add(b);
        }
        // the talk is written on: what is said next goes under what was said last
        if (!silent && topic.AllLines().LastOrDefault(TalkOrder.Ends) is { } last)
            Add(TalkOrder.Speaker(last) == 2 ? "＋ его слова дальше" : "＋ слова игрока дальше", () => SayNext(last), "Следующая фраза: она встанет под последнюю и прозвучит после неё");
        Add(silent ? "＋ иначе" : topic.Lines.Count == 0 ? "＋ первая фраза" : "＋ другое начало", () =>
        {
            var line = new TalkLine { Texts = [new TalkText(silent ? 1 : topic.Lines.FirstOrDefault()?.Texts.FirstOrDefault()?.Who ?? 1, silent ? "" : "…")] };
            Edit(_ => topic.Lines.Add(line), rebuild: false);
            ShowNew(line);
        }, silent ? "Ещё одно действие: сработает первое, у которого выполнено условие"
            : topic.Lines.Count == 0 ? "С чего начинается тема" : "Тема может начаться и так: игрок выберет любое начало, он скажет первое, у которого выполнено условие «Если»");
        _lines.Children.Add(row);
    }

    /// <summary>What the other side says after a line.</summary>
    public void SayNext(TalkLine line)
    {
        var made = new TalkLine { Texts = [new TalkText(TalkOrder.Speaker(line) == 2 ? 1 : 2, "…")] };
        Edit(_ =>
        {
            line.Then.Add(made);
            line.Next = 0;
        }, rebuild: false);
        ShowNew(made);
    }

    /// <summary>A line just made: chosen, its field waits for the words.</summary>
    private void ShowNew(TalkLine line)
    {
        _line = line;
        ShowAll();
        if (_boxes.TryGetValue(line, out var box))
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
                box.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void AddLines(IReadOnlyList<TalkLine> lines, TalkTopic topic, int depth, bool silent)
    {
        int lost = silent ? -1 : TalkOrder.LostFrom(lines);
        for (int k = 0; k < lines.Count; k++)
            AddLine(lines[k], topic, depth, silent, lost > 0 && k >= lost);
    }

    private void AddLine(TalkLine line, TalkTopic topic, int depth, bool silent, bool lost)
    {
        int who = line.Texts.FirstOrDefault()?.Who ?? 1;
        var body = new StackPanel { Spacing = 1 };
        var row = new DockPanel();
        var speaker = Ui.Text(silent ? "" : who == 2 ? "Игрок" : "Он", 12, new SolidColorBrush(who == 2 ? TalkCanvas.PlayerColour : TalkCanvas.CreatureColour));
        speaker.Width = silent ? 0 : 52;
        speaker.VerticalAlignment = VerticalAlignment.Top;
        speaker.Margin = new Thickness(0, 5, 0, 0);
        DockPanel.SetDock(speaker, Dock.Left);
        row.Children.Add(speaker);
        // what is said after it, right where it is read: nothing yet, or one more choice of the player
        if (!silent && !lost && (TalkOrder.Ends(line) || line.Then.Count > 0 && line.Then.All(l => TalkOrder.Speaker(l) == 2)))
        {
            var next = Ui.Button("＋", () => SayNext(line), who == 2 ? "Что он на это ответит" : line.Then.Count > 0 ? "Ещё один ответ игрока на выбор" : "Что ответит игрок");
            next.Padding = new Thickness(7, 1);
            next.Margin = new Thickness(6, 0, 0, 0);
            next.VerticalAlignment = VerticalAlignment.Top;
            next.Tag = "talk-next";
            DockPanel.SetDock(next, Dock.Right);
            row.Children.Add(next);
        }
        if (silent)
            row.Children.Add(Ui.Text(TalkScripts.Say(TalkScripts.Actions, line.Do, ThingName) is { Length: > 0 } act ? act : "ничего", 12));
        else
        {
            var texts = new StackPanel { Spacing = 1 };
            foreach (var x in line.Texts)
            {
                var box = new TextBox { TextWrapping = TextWrapping.Wrap, MinHeight = 26, Padding = new Thickness(6, 3) };
                box.GotFocus += (_, _) => ChooseLine(line);
                // Shift+Enter — a pause: the words after it are said separately
                box.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                    {
                        int at = box.CaretIndex;
                        box.Text = (box.Text ?? "").Insert(at, "\n");
                        box.CaretIndex = at + 1;
                        e.Handled = true;
                    }
                }, RoutingStrategies.Tunnel);
                Fields.Committed(box, () => x.Text.Replace("\r\n", "\n"), text => Edit(_ => x.Text = text.Trim(), rebuild: false));
                texts.Children.Add(box);
                _boxes.TryAdd(line, box);
            }
            row.Children.Add(texts);
        }
        body.Children.Add(row);
        var notes = new List<string>();
        if (line.If.Trim().Length > 0)
            notes.Add("если: " + LowerFirst(TalkScripts.Say(TalkScripts.Conditions, line.If, ThingName)));
        if (!silent && line.Do.Trim().Length > 0)
            notes.Add("→ " + LowerFirst(TalkScripts.Say(TalkScripts.Actions, line.Do, ThingName)));
        if (line.Next > 0 && line.Next <= topic.Links.Count && _talk is { } talk && (int)(topic.Links[line.Next - 1] & 0xFFFF) - 1 is >= 0 and var to && to < talk.Topics.Count)
            notes.Add($"дальше тема «{talk.Topics[to].Name}»");
        if (lost)
            notes.Add("не прозвучит");
        else if (!silent && TalkOrder.Ends(line))
            notes.Add(who == 2 ? "он не ответит: разговор кончится" : "конец разговора");
        if (notes.Count > 0)
        {
            var note = Ui.Text(string.Join("  ·  ", notes), 12, lost ? Ui.Bad : Ui.Dim);
            note.Margin = new Thickness(silent ? 0 : 52, 0, 0, 2);
            body.Children.Add(note);
        }
        var frame = new Border { Child = body, Margin = new Thickness(depth * 24, 1, 0, 1), Padding = new Thickness(6, 3), BorderThickness = new Thickness(2, 0, 0, 0), Tag = line };
        frame.PointerPressed += (_, _) => ChooseLine(line);
        Mark(frame);
        _lines.Children.Add(frame);
        AddLines(line.Then, topic, depth + 1, silent);
    }

    private void Mark(Border frame)
    {
        bool chosen = ReferenceEquals(frame.Tag, _line) && _line != null;
        int who = (frame.Tag as TalkLine)?.Texts.FirstOrDefault()?.Who ?? 1;
        var c = who == 2 ? TalkCanvas.PlayerColour : TalkCanvas.CreatureColour;
        frame.BorderBrush = new SolidColorBrush(chosen ? Colors.White : Color.FromArgb(0x90, c.R, c.G, c.B));
        frame.Background = chosen ? new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
    }

    private static string LowerFirst(string s) => s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLower(s[0]) + s[1..] : s;

    private string ThingName(uint id) => _things.FirstOrDefault(t => t.Id == id).Label ?? $"G{id}";

    /// <summary>The list a line stands in.</summary>
    private static List<TalkLine>? ListOf(List<TalkLine> lines, TalkLine line)
    {
        if (lines.Contains(line))
            return lines;
        foreach (var l in lines)
            if (ListOf(l.Then, line) is { } o)
                return o;
        return null;
    }

    // ---------------------------------------------------------------- the chosen line

    private void BuildLine()
    {
        _linePanel.Children.Clear();
        if (Topic is not { } topic || _line is not { } line || ListOf(topic.Lines, line) is not { } owner)
        {
            if (Topic != null)
                _linePanel.Children.Add(Ui.Text("Щёлкните по реплике — здесь появятся её условие, действие и продолжение. Shift+Enter в реплике — пауза между фразами.", 12, Ui.Dim));
            return;
        }
        bool silent = topic.Kind == TalkTopicKind.Event;
        int who = line.Texts.FirstOrDefault()?.Who ?? 1;
        _linePanel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(GameLook.LineDim), Margin = new Thickness(0, 6) });
        _linePanel.Children.Add(Ui.Title(silent ? "Это действие" : "Эта реплика"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        void Row(string label, Control field, string? tip = null)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Top;
            text.Margin = new Thickness(0, 5, 10, 0);
            field.Margin = new Thickness(0, 1);
            if (tip != null)
                ToolTip.SetTip(field, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }

        if (!silent)
            Row("Говорит", Fields.Choice(["он", "игрок"], who - 1, k => Edit(_ => line.Texts.ForEach(x => x.Who = k + 1))),
                "Реплики игрока — варианты списка в игре (клавиша T открывает его)");
        Row("Если", ScriptField(TalkScripts.Conditions, "всегда", () => line.If, s => Edit(_ => line.If = s)), "Условие: без него реплика есть всегда. Он говорит первую подходящую из стоящих рядом");
        Row("Происходит", ScriptField(TalkScripts.Actions, "ничего", () => line.Do, s => Edit(_ => line.Do = s)), "Что случается, когда реплика сказана");
        if (!silent)
        {
            var targets = _talk!.Topics.Select((t, i) => (t, i)).Where(x => x.i != _topic && x.t.Kind != TalkTopicKind.Event).ToList();
            int now = line.Next > 0 && line.Next <= topic.Links.Count ? (int)(topic.Links[line.Next - 1] & 0xFFFF) - 1 : -1;
            var labels = new List<string> { line.Then.Count > 0 ? "ответы ниже" : "конец разговора" };
            labels.AddRange(targets.Select(x => $"тема «{x.t.Name}»"));
            Row("Дальше", Fields.Choice(labels, now < 0 ? 0 : targets.FindIndex(x => x.i == now) + 1, k => SetNext(topic, line, k == 0 ? -1 : targets[k - 1].i)),
                "Куда идёт разговор после этой реплики, если под ней нет ответов");
            if (who == 1)
                Row("Когда", Fields.Choice(["только спокойно", "и встревоженным", "и в бою"], line.Alarm, k => Edit(_ => line.Alarm = k)), "В тревоге и в бою он говорит только такие реплики");
        }
        _linePanel.Children.Add(grid);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        void Button(string text, Action click, string tip, bool enabled = true)
        {
            var b = Ui.Button(text, click, tip);
            b.IsEnabled = enabled;
            b.Margin = new Thickness(0, 0, 6, 4);
            buttons.Children.Add(b);
        }
        void Insert(TalkLine made, Action<TalkLine> put)
        {
            Edit(_ => put(made), rebuild: false);
            ShowNew(made);
        }
        int at = owner.IndexOf(line);
        if (!silent)
        {
            Button(who == 2 ? "＋ ответ его" : "＋ ответ игрока", () => Insert(new TalkLine { Texts = [new TalkText(who == 2 ? 1 : 2, "…")] }, l =>
            {
                line.Then.Add(l);
                line.Next = 0;
            }), "Реплика, которая идёт за этой");
            Button("＋ другими словами", () => Edit(_ => line.Texts.Add(new TalkText(who, "…"))), who == 2 ? "Ещё один вариант с тем же продолжением" : "Он скажет что-нибудь одно из этого наугад");
            Button("− слова", () => Edit(_ => line.Texts.RemoveAt(line.Texts.Count - 1)), "Убрать последний вариант слов", line.Texts.Count > 1);
        }
        Button(silent ? "＋ рядом" : who == 2 ? "＋ другой ответ" : "＋ иначе", () => Insert(new TalkLine { Texts = [new TalkText(who, silent ? "" : "…")] }, l => owner.Insert(!silent && who == 1 ? at : at + 1, l)),
            silent ? "Ещё одно действие на том же месте" : who == 2 ? "Ещё один вариант на том же месте: игрок выберет любой"
                : "Другие слова на том же месте: он скажет первые, у которых выполнено условие «Если», — дайте его им; эти останутся на случай, когда оно не выполнено");
        Button("↑", () => Edit(_ => (owner[at - 1], owner[at]) = (owner[at], owner[at - 1])), "Выше: из подходящих он говорит первую", at > 0);
        Button("↓", () => Edit(_ => (owner[at + 1], owner[at]) = (owner[at], owner[at + 1])), "Ниже", at < owner.Count - 1);
        Button("Удалить", () =>
        {
            Edit(_ => owner.Remove(line), rebuild: false);
            _line = null;
            ShowAll();
        }, "Убрать реплику и всё, что под ней");
        _linePanel.Children.Add(buttons);
    }

    private void SetNext(TalkTopic topic, TalkLine line, int to)
    {
        Edit(_ =>
        {
            if (to < 0)
            {
                line.Next = 0;
                DropEmptyLinks(topic);
                return;
            }
            int link = topic.Links.FindIndex(l => (l & 0xFFFF) == to + 1);
            if (link < 0)
            {
                DropEmptyLinks(topic);
                if (topic.Links.Count >= 7)
                {
                    _state.Text = "У темы уже семь продолжений — больше игра не читает.";
                    return;
                }
                // the high half is what the game's own links have there
                topic.Links.Add(0x10000u | (uint)(to + 1));
                link = topic.Links.Count - 1;
            }
            line.Next = link + 1;
            line.Then.Clear();
        });
    }

    /// <summary>A ready condition or action with what it asks for, or a script of one's own.</summary>
    private Control ScriptField(IReadOnlyList<TalkScript> among, string none, Func<string> get, Action<string> set)
    {
        var script = get();
        var found = TalkScripts.Find(among, script);
        bool own = script.Trim().Length > 0 && found == null;
        var labels = new List<string> { none };
        labels.AddRange(among.Select(a => a.Title));
        labels.Add("свой скрипт…");
        int now = script.Trim().Length == 0 ? 0 : own ? labels.Count - 1 : among.TakeWhile(a => a.Key != found!.Value.Kind.Key).Count() + 1;
        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(Fields.Choice(labels, now, k =>
        {
            if (k == 0)
                set("");
            else if (k == labels.Count - 1)
                set(script.Trim().Length > 0 ? script + (script.EndsWith(' ') ? "" : " ") : ReferenceEquals(among, TalkScripts.Conditions) ? "result = (Actor[1].Health > 50);" : "Actor[0].AddConcern(Actor[1], 5);");
            else
            {
                var kind = among[k - 1];
                set(kind.Param switch
                {
                    TalkParam.Topic => kind.Make(_talk!.Topics.FirstOrDefault(t => !ReferenceEquals(t, Topic) && t.Kind != TalkTopicKind.Event)?.Name ?? Topic!.Name),
                    TalkParam.Memory => kind.Make("Answer", "1"),
                    TalkParam.Thing => kind.Make(_things.Count > 0 ? _things[0].Id.ToString("X", CultureInfo.InvariantCulture) : "1DA"),
                    _ => kind.Make(kind.Default),
                });
            }
        }));
        if (own)
        {
            var box = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 52 };
            ToolTip.SetTip(box, "Язык скриптов игры: Actor[0] — он, Actor[1] — игрок, Role.Имя — память разговора; каждое действие кончается «;»");
            Fields.Committed(box, () => get().Replace("\r\n", "\n"), text => set(text.Trim().Replace("\r\n", "\n").Replace("\n", "\r\n")));
            panel.Children.Add(box);
            return panel;
        }
        if (found is not { } f || f.Kind.Param == TalkParam.None)
        {
            if (found is { } plain)
                panel.Children.Add(Ui.Text(plain.Kind.Help, 12, Ui.Dim));
            return panel;
        }
        Control field;
        switch (f.Kind.Param)
        {
            case TalkParam.Number:
            {
                var number = new NumericUpDown { Minimum = -100000, Maximum = 100000, Increment = 1, FormatString = "0", Width = 160, Value = decimal.TryParse(f.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0 };
                Fields.Committed(number, n => set(f.Kind.Make(((int)n).ToString(CultureInfo.InvariantCulture))));
                field = f.Kind.Unit.Length > 0 ? Ui.Row(number, Ui.Text(f.Kind.Unit, 12)) : number;
                break;
            }
            case TalkParam.Thing:
            {
                var ids = _things.Select(t => t.Id).ToList();
                var names = _things.Select(t => t.Label).ToList();
                uint.TryParse(f.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id);
                if (!ids.Contains(id))
                {
                    ids.Insert(0, id);
                    names.Insert(0, $"G{id}");
                }
                field = Fields.Choice(names, ids.IndexOf(id), k => set(f.Kind.Make(ids[k].ToString("X", CultureInfo.InvariantCulture))));
                break;
            }
            case TalkParam.Topic:
            {
                var names = _talk!.Topics.Where(t => t.Kind != TalkTopicKind.Event).Select(t => t.Name).ToList();
                if (!names.Contains(f.Value))
                    names.Insert(0, f.Value);
                field = Fields.Choice(names, names.IndexOf(f.Value), k => set(f.Kind.Make(names[k])));
                break;
            }
            default:
            {
                var name = new TextBox { Width = 160, MaxLength = TalkTopic.NameMax };
                Fields.Committed(name, () => f.Value, text => set(f.Kind.Make(Latin(text, f.Value), f.Second)));
                ToolTip.SetTip(name, "Имя в памяти разговора: латинские буквы и цифры");
                var number = new NumericUpDown { Minimum = -100000, Maximum = 100000, Increment = 1, FormatString = "0", Width = 140, Value = decimal.TryParse(f.Second, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0 };
                Fields.Committed(number, n => set(f.Kind.Make(f.Value, ((int)n).ToString(CultureInfo.InvariantCulture))));
                field = Ui.Row(name, Ui.Text("=", 12), number);
                break;
            }
        }
        panel.Children.Add(field);
        panel.Children.Add(Ui.Text(f.Kind.Help, 12, Ui.Dim));
        return panel;
    }

    private static string Latin(string text, string old)
    {
        var s = new string(text.Trim().Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').ToArray());
        return s.Length == 0 || char.IsAsciiDigit(s[0]) ? old : s[..Math.Min(s.Length, TalkTopic.NameMax)];
    }
}
