using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Ai;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>One creature of the open level for <see cref="AiWindow"/>.</summary>
public sealed record AiCreatureRow(string Title, object Entry, byte[] Record);

/// <summary>
/// «ИИ существ» (ТЗ §9): how the game's AI decides (a picture of its circles of seeing and its states, at the
/// engine's or the project's numbers), every creature of the open level with its traits, powers and what the code
/// makes of it toward the player, and the AI's own numbers of the engine for the test copy (<c>ai/engine.json</c>,
/// written into the copy's Exanima.exe; a mod cannot carry them). A creature's traits and powers are edited in its
/// properties (a row's click chooses it in the level).
/// </summary>
public sealed class AiWindow : Window
{
    private readonly Func<IReadOnlyList<AiCreatureRow>> _creatures;
    private readonly Func<CharacterRoles?> _roles;
    private readonly Func<EckProject?> _project;
    private readonly Func<EckProject> _ensureProject;
    private readonly Action<object> _select;
    private readonly Action<string> _report;
    private readonly AiDiagram _diagram = new();
    private readonly StackPanel _rows = new() { Spacing = 1 };
    private readonly StackPanel _engine = new() { Spacing = 6 };
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly List<string> _rowTexts = new();
    private readonly List<object> _entries = new();
    private readonly List<string> _rules = new();
    private static readonly IBrush Hover = new SolidColorBrush(Color.FromArgb(0x40, 0xE8, 0xA8, 0x4A));
    private AiEngineSettings _settings = new();
    private bool _sync;

    public AiWindow(Func<IReadOnlyList<AiCreatureRow>> creatures, Func<CharacterRoles?> roles, Func<EckProject?> project, Func<EckProject> ensureProject,
                    Action<object> select, Action<string> report)
    {
        _creatures = creatures;
        _roles = roles;
        _project = project;
        _ensureProject = ensureProject;
        _select = select;
        _report = report;
        Title = "ИИ существ";
        Width = 1320;
        Height = 900;
        MinWidth = 1200;
        MinHeight = 620;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var intro = Ui.Text("Поведение существ задаёт движок игры; данные существа — его черты (агрессия, смелость, боевое умение), роли " +
                            "(сторона, занятие) и силы в бою. Их правят в свойствах существа: щёлкните строку — существо выберется в уровне. " +
                            "Ниже — что код игры делает с этими данными (исследование exe). Проверено в игре: агрессия и дистанция обнаружения.", 12, Ui.Dim);
        intro.TextWrapping = TextWrapping.Wrap;
        var head = new Border { Padding = new Thickness(10, 8), Child = intro };

        var table = new DockPanel();
        var header = RowLine(["Существо", "Роли", "К игроку", "Агр.", "Смел.", "Умен.", "Силы в бою", "Что решит код"], Ui.Accent, true);
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        table.Children.Add(new ScrollViewer { Content = _rows });

        var engineBox = new Border
        {
            Width = 400,
            Background = Ui.BarBack,
            Child = new ScrollViewer { Content = new Border { Padding = new Thickness(10), Child = _engine } },
        };
        var middle = new DockPanel();
        DockPanel.SetDock(engineBox, Dock.Right);
        middle.Children.Add(engineBox);
        middle.Children.Add(new Border { Padding = new Thickness(6, 4), Child = table });

        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = _state };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_diagram, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(_diagram);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        Content = root;
        LoadSettings();
        BuildEngine();
        Refresh();
    }

    public AiDiagram Diagram => _diagram;
    public AiEngineSettings Settings => _settings;
    public IReadOnlyList<string> RowTexts => _rowTexts;
    public string StateText => _state.Text ?? "";

    /// <summary>The engine's rules of losing, looking for and closing in on a target, as the window shows them.</summary>
    public IReadOnlyList<string> RuleTexts => _rules;

    /// <summary>Chooses the creature of row <paramref name="k"/> in the level, as a click on the row does.</summary>
    public void ChooseRow(int k)
    {
        if (k >= 0 && k < _entries.Count)
            _select(_entries[k]);
    }

    private void LoadSettings()
    {
        _settings = new AiEngineSettings();
        if (_project() is not { } p)
            return;
        try
        {
            _settings = AiEngineSettings.Load(p);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            _state.Text = $"{AiEngineSettings.File} не прочитан: {ex.Message}";
        }
    }

    /// <summary>The table again from the level (after an edit of a creature).</summary>
    public void Refresh()
    {
        _rows.Children.Clear();
        _rowTexts.Clear();
        _entries.Clear();
        _diagram.Show(_settings);
        var roles = _roles();
        var list = _creatures();
        int hostile = 0;
        foreach (var c in list)
        {
            if (CreatureAi.Traits(c.Record) is not { } t)
                continue;
            var roleList = CharacterRecord.Roles(c.Record);
            string side = roles == null ? "—" : roleList == null ? "старая запись" : Sides(roles, roleList);
            string toward = "—", verdict = "роли не читаются";
            IBrush colour = Ui.Dim;
            if (roles != null && roleList != null)
            {
                var j = AiRules.Judge(roles, roleList, t, _settings);
                toward = j.Attitude.By == 0 ? "нейтр." : $"{j.Attitude.Disposition:+0;-0;0}";
                verdict = AiRules.Short(j.Verdict);
                colour = j.Verdict switch
                {
                    AiVerdict.Attacks => Ui.Bad,
                    AiVerdict.NeedsAlarm => Ui.Accent,
                    _ => Ui.Good,
                };
                if (j.Verdict is AiVerdict.Attacks or AiVerdict.NeedsAlarm)
                    hostile++;
            }
            string powers = CreatureAi.Powers(c.Record) is { } p && p.Keys.Any()
                ? string.Join(", ", p.Keys.Select(k => Eck.Core.Powers.PowerCatalog.Find(k)?.Russian ?? $"{k:X}"))
                : "—";
            string[] cells = [c.Title, side, toward, $"{t.Aggression}", $"{t.Courage}", $"{t.Skill:0.#}", powers, verdict];
            _rowTexts.Add(string.Join(" | ", cells));
            var entry = c.Entry;
            var line = new Border { Background = Brushes.Transparent, Child = RowLine(cells, null, false, colour), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            ToolTip.SetTip(line, roles != null && roleList != null ? AiRules.Outlook(roles, roleList, t, _settings) : null);
            line.PointerEntered += (_, _) => line.Background = Hover;
            line.PointerExited += (_, _) => line.Background = Brushes.Transparent;
            line.PointerPressed += (_, _) => _select(entry);
            _entries.Add(entry);
            _rows.Children.Add(line);
        }
        if (_rowTexts.Count == 0)
            _rows.Children.Add(Ui.Text(list.Count == 0 ? "Откройте уровень с существами (Файл → Открыть уровень игры…) — здесь появятся его существа."
                                                       : "У существ этого уровня нет записей в его базе существ.", 12, Ui.Dim));
        if (string.IsNullOrEmpty(_state.Text) || _state.Text.StartsWith("Существ") || Tongue.English && _state.Text.StartsWith("Creature", StringComparison.OrdinalIgnoreCase))
            _state.Text = $"Существ в уровне: {_rowTexts.Count}, нападут на игрока сами или встревожившись: {hostile}. " +
                          $"Числа движка: {AiEngineSettings.Describe(_settings)}.";
    }

    private static string Sides(CharacterRoles roles, IReadOnlyList<RoleEntry> list)
    {
        var direct = list.Where(e => e.Direct).Select(e => roles.Name(e.Id)).ToList();
        return direct.Count == 0 ? "—" : string.Join(", ", direct);
    }

    /// <summary>Columns: creature, roles, toward the player, aggression, courage, skill, powers, the verdict (the rest).</summary>
    private const string Columns = "160,150,76,44,50,56,120,*";

    private static Control RowLine(IReadOnlyList<string> cells, IBrush? colour, bool bold, IBrush? last = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns) };
        for (int k = 0; k < cells.Count; k++)
        {
            var t = Ui.Text(cells[k], 12, k == cells.Count - 1 && last != null ? last : colour, bold ? FontWeight.SemiBold : FontWeight.Normal);
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Margin = new Thickness(4, 2);
            Grid.SetColumn(t, k);
            grid.Children.Add(t);
        }
        return grid;
    }

    // --- the engine's numbers for the test copy

    private void BuildEngine()
    {
        _sync = true;
        _engine.Children.Clear();
        _engine.Children.Add(Ui.Title("Числа движка"));
        var note = Ui.Text("Действуют в тестовой копии (F5) и в моде для игроков, только для сборки игры V 0.9.5.2g; сама игра не меняется. " +
                           "Меняются только числа, которые читает один ИИ: силы сохраняют свою дальность.", 12, Ui.Dim);
        note.TextWrapping = TextWrapping.Wrap;
        _engine.Children.Add(note);
        var game = AiEngineSettings.Game;
        Add("Дистанция обнаружения, м", "ai-detect", _settings.DetectionMetres ?? game.Detection, AiEngineSettings.MinDetection, AiEngineSettings.MaxDetection, 1,
            $"Игра: {game.Detection:0} м (1200 единиц). Спящее видит половину. Четыре загрузки этого числа в коде ИИ (FUN_1000ab060, " +
            "FUN_1000b26b0) переводятся на своё число рядом — силы (Взрыв и др.) по-прежнему берут 1200.",
            (s, v) => s.DetectionMetres = v);
        Add("Запас до потери цели, м", "ai-keep", _settings.KeepMetres ?? game.Keep, AiEngineSettings.MinKeep, AiEngineSettings.MaxKeep, 1,
            $"Игра: {game.Keep:0} м. Замеченную цель существо теряет дальше «обнаружение + запас». Это же число — одна из боевых " +
            "дистанций ИИ (FUN_1000ad420): меняется и она.",
            (s, v) => s.KeepMetres = v);
        Add("Скорость враждебности, ×", "ai-hostility", _settings.HostilityFactor ?? game.Factor, AiEngineSettings.MinFactor, AiEngineSettings.MaxFactor, 0.5m,
            "Игра: ×1 (5·10⁻⁵ за тик). Во сколько раз быстрее копится враждебность к тем, кого существо не любит по ролям — " +
            "все существа нападают раньше (×10) или позже (×0,5). Число читает только FUN_1000b17b0.",
            (s, v) => s.HostilityFactor = v);
        Add("Множитель сдержанности (c²)", "ai-restraint", _settings.RestraintSquare ?? game.Square, AiEngineSettings.MinSquare, AiEngineSettings.MaxSquare, 1,
            "Игра: 7. Порог боя = 2 + c + 7·c², c — «сдержанность» отношения ролей (у союзников арены 1, у врагов 0). " +
            "Чем больше множитель, тем труднее сдержанным существам начать бой. Читает только FUN_1000b2160.",
            (s, v) => s.RestraintSquare = v);
        Add("Память о враге, ×", "ai-memory", _settings.MemoryFactor ?? game.Memory, AiEngineSettings.MinMemory, AiEngineSettings.MaxMemory, 0.5m,
            "Игра: ×1. Во сколько раз дольше держится тревога от врага — и от того, кто скрылся из виду (в игре гаснет вдвое за 28 с). " +
            "Больше — существа дольше помнят и преследуют, меньше — быстрее успокаиваются. Число читает только FUN_1000b17b0.",
            (s, v) => s.MemoryFactor = v);
        Add("Бежит к стоящему дальше, м", "ai-chase-still", _settings.ChaseStillMetres ?? game.ChaseStill, AiEngineSettings.MinChase, AiEngineSettings.MaxChase, 0.5m,
            "Игра: 6 м (и до 2 м сверху наугад). Дальше — бежит к врагу по пути, ближе — подходит шагами боя. Поставьте больше дистанции " +
            "обнаружения — за видимым врагом не погонится (кроме врага на другой высоте или без прямой дороги). Только FUN_1000b8440.",
            (s, v) => s.ChaseStillMetres = v);
        Add("Бежит за идущим дальше, м", "ai-chase-moving", _settings.ChaseMovingMetres ?? game.ChaseMoving, AiEngineSettings.MinChase, AiEngineSettings.MaxChase, 0.5m,
            "Игра: 2 м (и до 1 м сверху наугад). С какого расстояния существо бежит за врагом, который идёт или бежит. Только FUN_1000b8440.",
            (s, v) => s.ChaseMovingMetres = v);
        var back = Ui.Button("Как в игре", () => SetEngine(new AiEngineSettings()), "Вернуть все числа игры (файл ai/engine.json убирается, копия — в backups)");
        back.IsEnabled = !_settings.IsEmpty;
        _engine.Children.Add(back);
        var facts = Ui.Text("Не меняются (общие с боем и силами или не найдены): разница высот 1,5 м, «спящее ×0,5», пороги бегства " +
                            "(страх 3, угроза 0,75, тревога 8), перезарядки сил 3/6/30 с. Дистанцию атаки задаёт оружие в руке.", 12, Ui.Dim);
        facts.TextWrapping = TextWrapping.Wrap;
        _engine.Children.Add(facts);
        _engine.Children.Add(Ui.Title("Поиск и приближение (по коду игры)"));
        _rules.Clear();
        foreach (var (title, text) in AiRules.Rules(_settings))
        {
            var line = Ui.Text(text, 12);
            line.TextWrapping = TextWrapping.Wrap;
            _engine.Children.Add(Ui.Column(1, Ui.Text(title, 12, Ui.Accent), line));
            _rules.Add($"{title}: {text}");
        }
        _sync = false;
    }

    private void Add(string label, string tag, float value, float min, float max, decimal step, string tip, Action<AiEngineSettings, float> set)
    {
        var text = Ui.Text(label, 12);
        text.TextWrapping = TextWrapping.Wrap;
        text.VerticalAlignment = VerticalAlignment.Center;
        var box = new NumericUpDown
        {
            Minimum = (decimal)min, Maximum = (decimal)max, Increment = step, Value = (decimal)value, FormatString = "0.##", Width = 150, Tag = tag,
        };
        ToolTip.SetTip(box, tip);
        ToolTip.SetTip(text, tip);
        box.ValueChanged += (_, _) =>
        {
            if (_sync || box.Value is not { } v)
                return;
            Dispatcher.UIThread.Post(() =>
            {
                var next = _settings.Clone();
                set(next, (float)v);
                SetEngine(next);
            });
        };
        var line = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        line.Children.Add(box);
        line.Children.Add(text);
        _engine.Children.Add(line);
    }

    /// <summary>Takes the numbers into the project at once (null fields — the game's).</summary>
    public bool SetEngine(AiEngineSettings next)
    {
        try
        {
            next = next.Clone();
            next.Normalize();
            var project = next.IsEmpty ? _project() : _ensureProject();
            if (project != null)
                AiEngineSettings.Save(project, next);
            _settings = next;
            _state.Text = $"Числа движка: {AiEngineSettings.Describe(_settings)} — {(project != null ? "в проекте, " : "")}" +
                          (next.IsEmpty ? "будут числа игры." : "попадут в игру по F5 и с модом.");
            _report(_state.Text);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Числа не взяты: " + ex.Message;
            Log.Warn("ai", _state.Text);
            BuildEngine();
            return false;
        }
        BuildEngine();
        Refresh();
        return true;
    }
}
