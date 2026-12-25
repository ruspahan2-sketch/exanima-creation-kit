using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Ai;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Powers;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Поведение (ИИ)» of a chosen creature (§9, research ai): the traits the game's AI reads from its record (aggression,
/// courage, combat skill), a ready character of the game's own creatures, the powers it casts in a fight (the bar of
/// the 0xCDEC01 block) and what the game's code makes of its roles toward the player. The engine's fixed numbers are
/// shown with the project's changes for the test copy (Редакторы → ИИ существ…).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Characters of the game's own creatures (their records' traits, research ai §2) and two plain ones.</summary>
    public static readonly IReadOnlyList<(string Name, int Courage, int Aggression, float Skill, string Tip)> AiCharacters =
    [
        ("Как зомби игры", -80, -20, 0, "Zombie01: робкий, медленно злится, без умения"),
        ("Как скелет игры", 58, 58, 30, "Skeleton L: смел и зол наполовину, умение 30"),
        ("Как стражник UB6", 100, 0, 50, "UB6 Police: бесстрашен, без злости, умение 50"),
        ("Как горожанин UB6", -20, -40, 25, "UB6 Civilian: робкий, незлой, умение 25"),
        ("Бесстрашный боец", 100, 100, 100, "Голем, гуль, маги UBM: всё по 100"),
        ("Трус", -100, 0, 0, "Смелость −100: бежит раньше всех"),
        ("Не нападает первым", 0, -100, 50, "Агрессия −100: неприязнь не копится (Manipulator игры); если ударить — ответит"),
    ];

    private AiWindow? _aiWindow;

    /// <summary>Opens (or brings forward) the «ИИ существ» window.</summary>
    public AiWindow ShowAi()
    {
        if (_aiWindow is { IsVisible: true })
        {
            _aiWindow.Refresh();
            _aiWindow.Activate();
            return _aiWindow;
        }
        _aiWindow = new AiWindow(AiRows, GameRoles, () => _project, EnsureProject, entry => SelectEntry(entry), text => _status.Text = text);
        if (Program.SelfTestDir != null)
        {
            _aiWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            _aiWindow.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_aiWindow);
        }
        GameLook.Dress(_aiWindow);
        _aiWindow.Closed += (_, _) => _aiWindow = null;
        _aiWindow.Show(this);
        return _aiWindow;
    }

    /// <summary>The open level's creatures that have a record in its base, list order.</summary>
    private IReadOnlyList<AiCreatureRow> AiRows()
    {
        var rows = new List<AiCreatureRow>();
        if (_doc is not { } doc)
            return rows;
        foreach (var (creature, marker) in _creatureMarkers.OrderBy(m => m.Value.Creature.Index))
            if (doc.Contains(creature) && doc.CharacterOf(creature) is { } record && CharacterRecord.IsValid(record))
                rows.Add(new AiCreatureRow(marker.Title, marker, record));
        return rows;
    }

    /// <summary>The window's table follows the level's edits (called after a change of the document).</summary>
    private void RefreshAiWindow()
    {
        if (_aiWindow is { IsVisible: true } w)
            Dispatcher.UIThread.Post(w.Refresh);
    }

    private AiEngineSettings ProjectAiEngine()
    {
        if (_project == null)
            return new AiEngineSettings();
        try
        {
            return AiEngineSettings.Load(_project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Warn("ai", $"{AiEngineSettings.File} не прочитан: {ex.Message}");
            return new AiEngineSettings();
        }
    }

    private void AddAiControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc)
    {
        var record = doc.CharacterOf(creature)!;
        if (CreatureAi.Traits(record) is not { } traits)
            return;
        var title = Ui.Text("Поведение (ИИ)", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 2);
        _properties.Children.Add(title);

        void Change(Func<byte[], byte[]> edit, string text)
        {
            var now = doc.CharacterOf(creature)!;
            doc.SetCharacter(creature, edit(now), text);
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 2, 0, 2) };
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

        NumericUpDown Number(decimal value, decimal min, decimal max, decimal step, string tag, Action<decimal> set)
        {
            var box = new NumericUpDown
            {
                Minimum = min, Maximum = max, Increment = step, Value = value, FormatString = "0.#", Tag = tag,
                Margin = new Thickness(8, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            box.ValueChanged += (_, _) =>
            {
                if (box.Value is { } v && v != value)
                    Later(() => set(v));
            };
            return box;
        }

        // ready characters: the traits of the game's own creatures
        var names = new List<string> { "— свой —" };
        names.AddRange(AiCharacters.Select(c => c.Name));
        int current = AiCharacters.ToList().FindIndex(c => c.Courage == traits.Courage && c.Aggression == traits.Aggression && c.Skill == traits.Skill);
        Row("Характер", Choice(names, current + 1, k =>
            {
                if (k == 0)
                    return;
                var c = AiCharacters[k - 1];
                Change(r => CreatureAi.WithTraits(r, c.Courage, c.Aggression, c.Skill), $"Характер «{marker.Title}»: {c.Name}");
            }),
            "Готовый набор черт, как у существ игры (смелость, агрессия, умение). Роли (сторона, занятие) не меняются.\n" +
            string.Join("\n", AiCharacters.Select(c => $"{c.Name}: {c.Tip}")));
        Row("Агрессия", Number(traits.Aggression, CreatureAi.MinTrait, CreatureAi.MaxTrait, 10, "ai-aggression",
                v => Change(r => CreatureAi.WithTraits(r, aggression: (int)v), $"Агрессия «{marker.Title}»: {v:0}")),
            "−100…100 (в игре: монстры 100, скелеты 58, горожане −40). Как быстро копится враждебность к тому, кого существо " +
            "не любит по ролям: множитель (1 + агрессия/100). −100 — от неприязни не нападёт никогда, только если ударить " +
            "(код игры FUN_1000b17b0).");
        Row("Смелость", Number(traits.Courage, CreatureAi.MinTrait, CreatureAi.MaxTrait, 10, "ai-courage",
                v => Change(r => CreatureAi.WithTraits(r, courage: (int)v), $"Смелость «{marker.Title}»: {v:0}")),
            "−100…100 (в игре: почти все 100 или 58, зомби −80). Начальная смелость, её нижний предел и как быстро она " +
            "возвращается. Существо бежит, когда страх превысит смелость на 3 при угрозе выше 0,75 (FUN_1000b2160).");
        Row("Боевое умение", Number((decimal)traits.Skill, (decimal)CreatureAi.MinSkill, (decimal)CreatureAi.MaxSkill, 10, "ai-skill",
                v => Change(r => CreatureAi.WithTraits(r, skill: (float)v), $"Боевое умение «{marker.Title}»: {v:0.#}")),
            "0…100 (в игре: 100 у 219 существ, 0 у 119). Чем выше, тем чаще существо пускает в ход свои приёмы, например «Удар ногой " +
            "с разворота»: при 100 — почти без передышки, как вы сами, при 0 — раз в пять-шесть секунд. Обычных ударов от него не прибавится: " +
            "ими игра бьёт примерно раз в секунду при любом умении; оно меняет, как существо держит дистанцию, парирует и делает финты.");
        _properties.Children.Add(grid);

        // a guard asleep until an alarm (0.9.39): only golems can be one (0.9.49: the game itself showed it)
        bool dormant = AlarmGuards.IsDormant(record), golem = AlarmGuards.IsGolem(record);
        if (golem || dormant)
        {
            var sleep = new CheckBox
            {
                Content = Ui.Text("Страж: спит, пока не поднимут тревогу", 12), IsChecked = dormant, Tag = "ai-dormant",
                Margin = new Thickness(0, 4, 0, 0),
            };
            ToolTip.SetTip(sleep, "Так в игре стоят 46 големов и GolemBoss в exanima06: голем ждёт, пока игрок не войдёт без пропуска в зону тревоги " +
                                  "в 8 м от него, — тогда просыпается (звук golem_act) и нападает на игрока (проверено в игре). Галочка ставит и роль " +
                                  "«Golem Sentry» — без неё он бродит — и кристалл силы: без него не проснётся.");
            sleep.IsCheckedChanged += (_, _) =>
            {
                bool on = sleep.IsChecked == true;
                if (on != dormant)
                    Later(() => Change(r => on && GameRoles() is { } known ? AlarmGuards.WithGuard(r, known) : AlarmGuards.WithDormant(r, on),
                        $"{(on ? "Страж спит до тревоги" : "Страж не спит")}: «{marker.Title}»"));
            };
            _properties.Children.Add(sleep);
        }
        if (dormant && !golem)
        {
            var other = Ui.Text("Это не голем: игра его не усыпит и по тревоге не разбудит — он сам заметит игрока и нападёт (проверено в игре). Снимите галочку.", 12, Ui.Bad);
            other.Tag = "ai-dormant-other";
            _properties.Children.Add(other);
        }
        else if (dormant)
        {
            if (!AlarmGuards.Sleeps(record))
            {
                var walks = Ui.Text("Роли «Golem Sentry» у него нет — до тревоги он будет бродить. Снимите галочку и поставьте снова: роль добавится.", 12, Ui.Bad);
                walks.Tag = "ai-dormant-role";
                _properties.Children.Add(walks);
            }
            var alarms = _level?.Objects.Where(o => o.Trigger?.Kind == TriggerKind.Alarm &&
                                                    AlarmGuards.FloorDistance(o.Position, creature.Position) < AlarmGuards.Radius).ToList() ?? [];
            var wake = Ui.Text(alarms.Count > 0
                    ? $"Будит его тревога в 8 м: {string.Join(", ", alarms.Take(4).Select(a => $"«{a.Name}» ({AlarmGuards.FloorDistance(a.Position, creature.Position) / 100:0.#} м)"))}."
                    : "Тревог в 8 м от него нет — по коду игры его ничто не разбудит (кроме, может быть, удара — не разобрано). " +
                      "Поставьте рядом «Тревогу» (Правка → Добавить триггер).",
                12, alarms.Count > 0 ? Ui.Dim : Ui.Bad);
            wake.TextWrapping = TextWrapping.Wrap;
            wake.Tag = "ai-dormant-alarms";
            _properties.Children.Add(wake);
        }
        if (traits.Decay > 0)
            _properties.Children.Add(Ui.Text($"Разложение {traits.Decay:0.##}: у гниющих существ слабее боевые расчёты и голос нежити (это облик — не правится здесь).", 12, Ui.Dim));

        // what the roles make of the player
        var roles = GameRoles();
        var engine = ProjectAiEngine();
        if (roles != null)
        {
            var outlook = Ui.Text(AiRules.Outlook(roles, CharacterRecord.Roles(record), traits, engine), 12);
            outlook.TextWrapping = TextWrapping.Wrap;
            ToolTip.SetTip(outlook, "По коду игры на свежем уровне (без памяти о встречах): отношение = значение первой роли существа, " +
                                    "у которой есть отношение к роли игрока (Player, Human), × вес роли. Порог нападения 2 + c + 7c² " +
                                    "(c — «сдержанность» отношения). Нападение решают ещё тревога и угроза — их нет в данных. " +
                                    "Проверено в игре: зомби с агрессией 100 нападает через 10 с, с −20 — за полминуты нет.");
            _properties.Children.Add(outlook);
        }

        // powers it casts in a fight
        AddAiPowerControls(marker, creature, doc, record);

        float detect = engine.DetectionMetres ?? AiEngineSettings.Game.Detection, keep = engine.KeepMetres ?? AiEngineSettings.Game.Keep;
        var facts = Ui.Text($"Движок: замечает за {detect:0.#} м (спящее — за {detect * AiRules.SleepFactor:0.#} м и просыпается), только при прямой " +
                            $"видимости и разнице высот до 1,5 м; теряет цель дальше {detect + keep:0.#} м. Свет и шум в коде восприятия NPC " +
                            "не найдены. Дистанция атаки — от оружия в руке. Числа движка — Редакторы → ИИ существ…", 12, Ui.Dim);
        facts.TextWrapping = TextWrapping.Wrap;
        _properties.Children.Add(facts);
    }

    private void AddAiPowerControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, byte[] record)
    {
        if (CreatureAi.WhyNoPowers(record) is { } why)
        {
            _properties.Children.Add(Ui.Text("Силы в бою: " + why + ".", 12, Ui.Dim));
            return;
        }
        var bar = CreatureAi.Powers(record)?.Keys.ToList() ?? [];
        var head = Ui.Text(bar.Count == 0 ? "Силы в бою: нет" : $"Силы в бою ({bar.Count} из {NpcPowers.BarSlots}):", 12);
        head.Margin = new Thickness(0, 4, 0, 0);
        ToolTip.SetTip(head, "Панель сил существа (блок 0xCDEC01 записи): ИИ в бою выбирает из неё силу по оценке её таблицы " +
                             $"(перезарядка {AiRules.CooldownShort}/{AiRules.CooldownWeak}/{AiRules.CooldownLong} с, нужен фокус). " +
                             "Так колдуют маги UBM и GdnShaperD игры.");
        _properties.Children.Add(head);

        void SetBar(List<uint> keys, string text)
        {
            var now = doc.CharacterOf(creature)!;
            doc.SetCharacter(creature, CreatureAi.WithBar(now, keys), text);
        }

        foreach (uint key in bar)
        {
            uint k = key;
            string name = PowerName(k, out bool there);
            var off = Ui.Button("✕", () => Later(() => SetBar(bar.Where(x => x != k).ToList(), $"Убрать силу {name} у «{marker.Title}»")),
                                "Убрать силу с панели");
            off.Padding = new Thickness(6, 0);
            var line = Ui.Row(off, Ui.Text("  " + name, 12, there ? null : Ui.Bad));
            if (there && Eck.Core.Abilities.AbilityEdits.IsOwn(k))
                line.Children.Add(Ui.Button("Изменить…", () => ShowAbilities(k), "Окно своих способностей"));
            line.Margin = new Thickness(8, 1, 0, 1);
            _properties.Children.Add(line);
        }
        if (bar.Count >= NpcPowers.BarSlots)
            return;
        // the project's own first, then what the game's AI knows how to use
        var free = ProjectAbilities().Where(a => bar.All(k => !Eck.Core.Abilities.AbilityEdits.Same(k, a.Identity))).Select(a => (Key: a.Identity, Title: $"«{a.Name}» — {WhoseIs(a)}")).ToList();
        free.AddRange(CreatureAi.Castable.Where(p => !bar.Contains(p.Identity)).Select(p => (p.Identity, $"{p.Title} — {PowerKey.DomainName(p.Domain).ToLowerInvariant()}")));
        free.Add((0, "＋ своя способность…"));
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 420,
            PlaceholderText = "＋ дать силу в бою…",
            ItemsSource = free.Select(p => p.Title).ToList(),
            Margin = new Thickness(8, 2, 0, 4),
            Tag = "ai-power-add",
        };
        ToolTip.SetTip(add, "Свои способности проекта, приёмы ближнего боя и силы, которые ИИ игры применяет сам: сила (Взрыв, Барьер, Оболочка, Удары), энергия (Шок, Шоковое оружие), " +
                            "перемещение (Исчезновение и три силы NPC). Силы разума он не применяет.");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex < 0)
                return;
            var p = free[add.SelectedIndex];
            Later(() =>
            {
                if (p.Key != 0)
                    SetBar([.. bar, p.Key], $"Дать силу {p.Title} «{marker.Title}»");
                else
                {
                    ShowAbilities();
                    RefreshSelectionPanel();
                }
            });
        };
        _properties.Children.Add(add);
    }
}
