using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Ai;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>
/// «ИИ существ» (spec §9, 0.9.16): the «Поведение (ИИ)» block of a chosen creature — its traits as the game's AI reads
/// them, typed and picked from the ready characters, a power given for the fight (the NPC bar) and taken back with
/// Ctrl+Z; the window with the picture of the AI's circles and states, the level's creatures and what the code makes
/// of them; the engine's AI numbers for the test copy (into the project, the exe changes checked against the game's).
/// </summary>
public sealed partial class SelfTest
{
    private async Task AiChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game || _window.Document is not { } doc)
        {
            Check("«Поведение (ИИ)» существа", false, "нет проекта, игры или уровня");
            return;
        }
        var part = _window.World.Items.FirstOrDefault(i => i.Visible && i.Tag is LevelView.CreatureMarker { Record: { } c } && doc.CharacterOf(c) is { } r &&
                                                           CharacterRecord.Type(r) == CharacterRecord.Version7 && CreatureAi.Powers(r) == null);
        if (part?.Tag is not LevelView.CreatureMarker { Record: { } creature } marker)
        {
            Check("«Поведение (ИИ)» существа", false, "в уровне нет существа с записью версии 7");
            return;
        }
        _window.Select(part);
        await Frames(2);
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<T>().Prepend(c as T))
                                                                         .FirstOrDefault(c => c != null && Equals(c.Tag, tag));
        var before = doc.CharacterOf(creature)!;
        var t0 = CreatureAi.Traits(before)!.Value;
        var aggression = Field<NumericUpDown>("ai-aggression");
        var courage = Field<NumericUpDown>("ai-courage");
        var skill = Field<NumericUpDown>("ai-skill");
        bool outlook = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text?.StartsWith("К игроку") == true);
        bool title = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text == "Поведение (ИИ)");
        Check("«Поведение (ИИ)» выбранного существа: агрессия, смелость, умение из записи; отношение к игроку по ролям",
            title && outlook && aggression?.Value == t0.Aggression && courage?.Value == t0.Courage && skill?.Value == (decimal)t0.Skill,
            $"«{marker.Title}»: агрессия {aggression?.Value} (в записи {t0.Aggression}), смелость {courage?.Value} ({t0.Courage}), умение {skill?.Value} ({t0.Skill}); " +
            $"заголовок {title}, отношение {outlook}");

        // 1. aggression typed: the byte W+22 = value + 100
        if (aggression != null)
            aggression.Value = 100;
        await Until(() => CreatureAi.Traits(doc.CharacterOf(creature)!)?.Aggression == 100, 5);
        await Frames(2);
        var r1 = doc.CharacterOf(creature)!;
        Check("агрессия 100 в поле — байт записи W+22 = 200, остальные черты прежние",
            r1[CreatureAi.TraitsAt(r1) + CreatureAi.AggressionAt] == 200 && CreatureAi.Traits(r1)!.Value.Courage == t0.Courage,
            $"байт {r1[CreatureAi.TraitsAt(r1) + CreatureAi.AggressionAt]}, черты {CreatureAi.Traits(r1)}");

        // 2. a ready character: «Трус»
        var characters = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<ComboBox>())
            .FirstOrDefault(b => b.ItemsSource is IReadOnlyList<string> l && l.Contains("Трус"));
        if (characters?.ItemsSource is IReadOnlyList<string> names)
            characters.SelectedIndex = names.ToList().IndexOf("Трус");
        await Until(() => CreatureAi.Traits(doc.CharacterOf(creature)!)?.Courage == -100, 5);
        await Frames(2);
        var t2 = CreatureAi.Traits(doc.CharacterOf(creature)!)!.Value;
        Check("«Характер» — «Трус»: смелость −100, агрессия 0, умение 0", characters != null && (t2.Courage, t2.Aggression, t2.Skill) == (-100, 0, 0f),
            $"список {(characters != null)}; черты {t2}");

        // 2b. (0.9.39) «Страж: спит, пока не поднимут тревогу»: only a golem has it (0.9.49, seen in the game) — the bit and the
        // role Golem Sentry; no alarm within 8 m of it — said so; Ctrl+Z takes it back (the steps below count their own undos)
        var beforeSleep = doc.CharacterOf(creature)!;
        bool offered = Field<CheckBox>("ai-dormant") != null;
        doc.SetCharacter(creature, CharacterLook.WithRace(beforeSleep, 17), "голем");
        await Until(() => Field<TextBlock>("creature-crystal") != null, 5);
        bool lifeless = Field<TextBlock>("creature-crystal") != null && Field<Button>("creature-crystal-put") != null;
        await Until(() => Field<CheckBox>("ai-dormant") != null, 5);
        if (Field<CheckBox>("ai-dormant") is { } sleep)
            sleep.IsChecked = true;
        await Until(() => AlarmGuards.Sleeps(doc.CharacterOf(creature)), 5);
        await Frames(2);
        var asleep = doc.CharacterOf(creature)!;
        string sleepNote = Field<TextBlock>("ai-dormant-alarms")?.Text ?? "";
        bool crystal = lifeless && !GolemPower.Lacks(asleep) && Field<TextBlock>("creature-crystal") == null;
        doc.Undo();
        doc.Undo();
        await Until(() => !AlarmGuards.IsDormant(doc.CharacterOf(creature)), 5);
        await Frames(2);
        // a man marked so by an older version: said that the game does not keep him asleep
        doc.SetCharacter(creature, AlarmGuards.WithDormant(beforeSleep, true), "как в 0.9.48");
        await Until(() => Field<TextBlock>("ai-dormant-other") != null, 5);
        string otherNote = Field<TextBlock>("ai-dormant-other")?.Text ?? "";
        doc.Undo();
        await Frames(2);
        Check("«Страж: спит, пока не поднимут тревогу» — только у голема: бит записи, роль «Golem Sentry» и кристалл силы (до того сказано, что его нет), как у големов exanima06; тревог в 8 м нет — так и " +
              "написано; у человека галочки нет, а отмеченному прежней версией сказано, что игра его не усыпит; Ctrl+Z — запись как была",
            !offered && crystal && AlarmGuards.Sleeps(asleep) && CharacterRecord.Roles(asleep)!.Any(e => e.Direct && e.Id == AlarmGuards.SentryRole) && sleepNote.StartsWith("Тревог в 8 м от него нет") &&
            otherNote.StartsWith("Это не голем") && doc.CharacterOf(creature)!.SequenceEqual(beforeSleep),
            $"у человека галочка {offered}; кристалл: не было и сказано {lifeless}, стал {crystal}; голем спит {AlarmGuards.Sleeps(asleep)}; «{sleepNote}»; «{otherNote}»; снова как было: {doc.CharacterOf(creature)!.SequenceEqual(beforeSleep)}");

        // 3. a power for the fight: Blast on the bar and in the known list {0x201, 0x5FFF}
        var add = Field<ComboBox>("ai-power-add");
        if (add?.ItemsSource is IReadOnlyList<string> powers)
            add.SelectedIndex = powers.ToList().FindIndex(l => l.Contains("Blast"));
        await Until(() => CreatureAi.Powers(doc.CharacterOf(creature)!) != null, 5);
        await Frames(2);
        var r3 = doc.CharacterOf(creature)!;
        var bar = CreatureAi.Powers(r3);
        bool line = _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text == $"Силы в бою (1 из {NpcPowers.BarSlots}):");
        Check("«＋ дать силу в бою» — Взрыв: панель сил NPC (блок 0xCDEC01 в конце записи), известная сила {0x201, 0x5FFF}; сумка и роли прежние",
            add != null && bar != null && bar.Keys.SequenceEqual([0x201u]) && bar.Entries.SingleOrDefault()?.State == NpcPowers.KnownState && line &&
            CharacterRecord.IsValid(r3) && CreatureAi.SubChunks(r3)?.LastOrDefault().Type == CreatureAi.PowersTag &&
            CharacterRecord.Inventory(r3).SequenceEqual(CharacterRecord.Inventory(before)) &&
            CharacterRecord.Roles(r3)!.Select(e => e.Id).SequenceEqual(CharacterRecord.Roles(before)!.Select(e => e.Id)),
            $"панель {string.Join(", ", bar?.Keys.Select(k => k.ToString("X")) ?? [])}; строка {line}; запись {before.Length} → {r3.Length} байт");
        await Frames(1);
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("ai_creature.png");

        // 4. the window: the picture, the table, a row chooses the creature
        var w = _window.ShowAi();
        await Frames(4);
        int rows = w.RowTexts.Count;
        string row = w.RowTexts.FirstOrDefault(x => x.StartsWith(marker.Title + " |")) ?? "";
        Check("меню «Редакторы» → «ИИ существ»: круги обнаружения и состояния ИИ (с погоней и целью вне вида) нарисованы, существа уровня в таблице (силы, прогноз)",
            w.Diagram.DrawnCircles == 3 && w.Diagram.DrawnStates == 6 && rows >= 2 && row.Contains("Взрыв") && row.Contains("| -100 |"),
            $"кругов {w.Diagram.DrawnCircles}, состояний {w.Diagram.DrawnStates}; строк {rows}; «{row}»");
        PlainShot(w, "ai_window.png");

        // 5. the engine's numbers: notice radius 20 m → project file, 5 exe changes that fit the game's exe
        T? Engine<T>(string tag) where T : Control => w.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        if (Engine<NumericUpDown>("ai-detect") is { } detect)
            detect.Value = 20;
        await Until(() => File.Exists(project.ScenePath(AiEngineSettings.File)), 5);
        await Frames(2);
        var saved = File.Exists(project.ScenePath(AiEngineSettings.File)) ? AiEngineSettings.Load(project) : null;
        var patches = AiEngineSettings.Build(project);
        var exe = File.ReadAllBytes(game.Install.ExePath);
        Check("«Дистанция обнаружения» 20 м — сразу в проекте (ai/engine.json); 5 правок exe тестовой копии сходятся с exe игры; круги перерисованы",
            saved?.DetectionMetres == 20f && patches.Count == 5 && ExePatching.Check(exe, patches) == null && Math.Abs(w.Diagram.DetectionMetres - 20) < 0.01f,
            $"в файле {saved?.DetectionMetres}; правок {patches.Count}: {string.Join("; ", patches.Select(p => p.What))}; {w.StateText}");

        // 5b. (0.9.43) looking for and closing in on an enemy: memory ×4, running after a standing enemy from 10 m
        if (Engine<NumericUpDown>("ai-memory") is { } memory)
            memory.Value = 4;
        await Until(() => w.Settings.MemoryFactor == 4, 5);
        await Frames(2);
        if (Engine<NumericUpDown>("ai-chase-still") is { } chase)
            chase.Value = 10;
        await Until(() => w.Settings.ChaseStillMetres == 10, 5);
        await Frames(2);
        var more = AiEngineSettings.Build(project);
        string pursuit = w.RuleTexts.FirstOrDefault(r => r.StartsWith("Погоня")) ?? "", hidden = w.RuleTexts.FirstOrDefault(r => r.StartsWith("Цель скрылась")) ?? "";
        Check("«Память о враге» ×4 и «Бежит к стоящему дальше» 10 м — в проекте; ещё 3 правки exe сходятся с exe игры; схема и правила «Поиск и приближение» — с новыми числами",
            more.Count == 8 && ExePatching.Check(exe, more) == null && w.Diagram.ChaseStillMetres == 10 && w.Diagram.MemoryFactor == 4 &&
            pursuit.Contains("10–12 м") && hidden.Contains("мин") && w.RuleTexts.Count == 6,
            $"правок {more.Count}; «{pursuit}»; «{hidden}»; {w.StateText}");
        PlainShot(w, "ai_pursuit.png");

        // 6. «Как в игре»: the file goes; a row's click chooses the creature
        w.SetEngine(new AiEngineSettings());
        await Frames(1);
        _window.Select(null);
        w.ChooseRow(w.RowTexts.ToList().FindIndex(x => x.StartsWith(marker.Title + " |")));
        await Frames(2);
        Check("«Как в игре» убирает ai/engine.json; щелчок по строке выбирает существо в уровне",
            !File.Exists(project.ScenePath(AiEngineSettings.File)) && AiEngineSettings.Build(project).Count == 0 &&
            (_window.Selected?.Tag ?? _window.SelectedEntry) is LevelView.CreatureMarker m && m == marker,
            $"файл {File.Exists(project.ScenePath(AiEngineSettings.File))}; выбрано {(_window.Selected?.Tag as LevelView.CreatureMarker)?.Title}");
        w.Close();
        await Frames(1);

        // 7. Ctrl+Z three times: the power, the character, the aggression — the record as it was
        for (int k = 0; k < 3; k++)
            _window.UndoEdit();
        await Frames(2);
        var back = doc.CharacterOf(creature)!;
        Check("Ctrl+Z ×3 — сила, характер и агрессия отменены: запись как была",
            back.AsSpan().SequenceEqual(before) && CreatureAi.Powers(back) == null,
            $"запись {back.Length} байт (была {before.Length}); черты {CreatureAi.Traits(back)}");
        _window.Select(null);
        await Frames(1);

        // 8. (0.9.40) an ambush: this creature a golem, an alarm on it; «Сделать стражами големов в 8 м (1)» puts it to sleep
        // until the alarm, the others around stay as they are; the alarm's properties and the events table name it; undone
        doc.SetCharacter(creature, CharacterLook.WithRace(before, 17), "голем");
        await Frames(2);
        int edits8 = doc.Edits, creatures8 = doc.Creatures.Count, instances8 = doc.Instances.Count;
        var alarm = _window.AddTrigger(TriggerKind.Alarm, floor: creature.Position);
        await Frames(2);
        var centre = _window.OpenedLevel?.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, alarm))?.Position ?? creature.Position;
        var awake = AlarmGuards.Awake(doc.Creatures, doc.CharacterOf, centre);
        var ambush = Field<Button>("alarmAmbush");
        string ambushText = ambush?.Content as string ?? "";
        ambush?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => AlarmGuards.IsDormant(doc.CharacterOf(creature)), 5);
        await Frames(3);
        var guards = AlarmGuards.Near(doc.Creatures, doc.CharacterOf, centre);
        int ambushEdits = doc.Edits - edits8;
        string guardsText = Field<TextBlock>("alarmGuards")?.Text ?? "";
        bool noButton = Field<Button>("alarmAmbush") == null;
        var events = _window.ShowEvents();
        await Frames(1);
        var ambushRow = events.RowTexts.FirstOrDefault(r => r.Contains($"просыпаются спящие стражи в 8 м — {awake.Count}", StringComparison.Ordinal)) ?? "";
        events.Close();
        doc.Undo();
        doc.Undo();
        doc.Undo();
        await Frames(2);
        var after = doc.CharacterOf(creature)!;
        Check("Засада: тревога у голема, «Сделать стражами големов в 8 м» — он спит до тревоги одной правкой, людей рядом она не трогает; " +
              "в свойствах тревоги и в «Событиях уровня» назван страж; отмены — уровень как был",
            alarm != null && awake.Count == 1 && ReferenceEquals(awake[0].Creature, creature) && ambushText == "Сделать стражами големов в 8 м (1)" && ambushEdits == 2 &&
            guards.Select(g => g.Creature).SequenceEqual(awake.Select(a => a.Creature)) &&
            guardsText.StartsWith("Разбудит спящих стражей в 8 м: ", StringComparison.Ordinal) && noButton && ambushRow.Length > 0 &&
            after.AsSpan().SequenceEqual(before) && doc.Creatures.Count == creatures8 && doc.Instances.Count == instances8,
            $"кнопка «{ambushText}» (не спят в 8 м: {string.Join(", ", awake.Select(a => $"{a.Name} {a.Distance / 100:0.#} м"))}); правок {ambushEdits}; " +
            $"спят {guards.Count}; после кнопки её нет: {noButton}; стражи «{guardsText}»; событие «{ambushRow}»; после отмены запись как была: " +
            $"{after.AsSpan().SequenceEqual(before)}, существ {doc.Creatures.Count}, экземпляров {doc.Instances.Count} (было {instances8})");
        _window.Select(null);
        await Frames(1);
    }
}
