using System.Numerics;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>
/// The trigger editor of 0.9.18 in the start room (ТЗ §5.1 transitions, checkpoints, spawn points; §11): a checkpoint
/// added, made an exit to exanima02 (its pair found in the game's exanima02), resized, its passage changed (the pair
/// missing, said so), every step undone.
/// </summary>
public sealed partial class SelfTest
{
    private async Task TriggerChecks()
    {
        if (!_window.StartRoomOpen || _window.Document is not { } doc || _window.OpenedLevel is not { } level)
        {
            Check("триггеры: контрольная точка", false, "стартовая комната не открыта");
            return;
        }
        int instances = doc.Instances.Count, edits = doc.Edits;
        _window.Select(null);
        await Frames(1);

        // 1. a checkpoint on the floor of the room, chosen, its frame drawn
        var inst = _window.AddTrigger(TriggerKind.Script, checkpoint: true, floor: new Vector3(StartRoom.CharacterFeet.X + 150, 0, StartRoom.CharacterFeet.Z));
        await Frames(2);
        var o = level.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, inst));
        Check("«Правка → Добавить триггер → Контрольная точка»: триггер в комнате, выбран, CheckpointSave(1); 160 × 246 × 100 см",
            inst != null && o?.Trigger is { Kind: TriggerKind.Script } t && t.Script == "CheckpointSave(1);" && t.Size == new Vector3(80, 123, 50) &&
            o.Label == "Контрольная точка" && ReferenceEquals(_window.SelectedRecord, inst) && doc.Instances.Count == instances + 1 &&
            level.Triggers.Contains(o),
            $"«{o?.Label}» в {o?.Position}, скрипт {o?.Trigger?.Script}, половины {o?.Trigger?.Size}; экземпляров {instances} → {doc.Instances.Count}");
        if (inst == null || o == null)
            return;

        // the events window lists it
        var events = _window.ShowEvents();
        await Frames(1);
        bool listed = events.RowTexts.Any(r => r.Contains("сохранение игры (CheckpointSave(1);)"));
        events.Close();
        Check("новая контрольная точка — в «Событиях уровня»: «персонаж входит → сохранение игры»", listed, string.Join(" ‖ ", events.RowTexts));

        // 2. the same trigger an exit: to exanima02 (the next level), its pair in the game's exanima02
        _window.SetTriggerKind(inst, TriggerKind.Exit);
        var pair = await Passage();
        await WindowShot("trigger_exit.png");
        Check("вид «Выход в другой уровень»: имя >exanima02, поле b = 3; в exanima02 игры есть прибытие из Exanima01 того же прохода",
            o.Trigger is { Kind: TriggerKind.Exit, B: 3, A: 0, Script: "" } && o.Name == ">exanima02" && o.Label == "Выход → exanima02" &&
            pair.StartsWith('✓'),
            $"«{o.Label}» имя {o.Name}, флаги 0x{o.Trigger?.Flags:X}, a {o.Trigger?.A}, b {o.Trigger?.B}; {pair}");

        // 3. resized; another passage — no arrival of it there, said so
        _window.SetTriggerSize(inst, new Vector3(300, 200, 100));
        _window.SetTriggerGate(inst, 5);
        var missing = await Passage();
        Check("размер 300 × 200 × 100 см (в файле половины); проход 5 — в exanima02 такого прибытия нет, редактор так и пишет",
            o.Trigger is { Size: var s, A: 5 } && s == new Vector3(150, 100, 50) && missing.Contains("нет прибытия"),
            $"половины {o.Trigger?.Size}, проход {o.Trigger?.A}; {missing}");

        // 4. every step undone: a checkpoint again, then nothing
        for (int k = 0; k < 3; k++)
            doc.Undo();
        await Frames(1);
        bool checkpointAgain = o.Trigger is { Kind: TriggerKind.Script, Script: "CheckpointSave(1);" } && o.Name == "Checkpoint";
        doc.Undo();
        await Frames(2);
        Check("Ctrl + Z: снова контрольная точка, ещё раз — триггера нет, комната как была",
            checkpointAgain && doc.Instances.Count == instances && doc.Edits == edits && !level.Objects.Contains(o) && !doc.Dirty,
            $"после трёх отмен «{o.Label}», после четвёртой экземпляров {doc.Instances.Count} (было {instances}), правок {doc.Edits}, несохранена {doc.Dirty}");

        // 5. a memory takes the first bit free for mods (the game's are 0x1–0x40), its script the bit in hex
        var memory = _window.AddTrigger(TriggerKind.Memory, floor: new Vector3(StartRoom.CharacterFeet.X - 150, 0, StartRoom.CharacterFeet.Z));
        await Frames(1);
        var m = level.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, memory));
        bool memoryOk = m?.Trigger is { Kind: TriggerKind.Memory, B: 0x80, Script: "GameEvent(C00080);" } && m.Name == "Memory_80";
        string memoryText = $"«{m?.Label}» бит 0x{m?.Trigger?.B:X}, {m?.Trigger?.Script}";
        if (memory != null)
            doc.Undo();
        await Frames(1);
        Check("«Добавить триггер → Воспоминание»: свободный бит модов 0x80, GameEvent(C00080); отмена убирает его",
            memoryOk && doc.Instances.Count == instances && !doc.Dirty, $"{memoryText}; экземпляров после отмены {doc.Instances.Count}");

        // 6. (0.9.35) «Собрать из блоков…»: a zone's script from blocks — a theme of talk, a memory, a save guarded by a
        // condition and the example plugin's block; a wrong bit stops it; put in as one edit; opened again — the same blocks
        var zone = _window.AddTrigger(TriggerKind.Script, floor: new Vector3(StartRoom.CharacterFeet.X, 0, StartRoom.CharacterFeet.Z + 150));
        await Frames(1);
        var z = level.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, zone));
        var blocks = zone != null ? _window.ShowScriptBlocks(zone) : null;
        if (blocks == null || z == null || zone == null)
        {
            Check("«Собрать из блоков…»", false, "окно не открылось");
            return;
        }
        await Frames(2);
        int edits0 = doc.Edits;
        ScriptBlockType Type(string id) => blocks.Types.First(t => t.Id == id);
        blocks.Add(Type("topic"));
        blocks.Add(Type("memory"));
        blocks.SetValue(1, "bit", "3");
        bool stopped = !blocks.CanApply && blocks.Problems.Any(p => p.Level == ScriptProblemLevel.Error && p.Text.Contains("бит"));
        blocks.SetValue(1, "bit", "100");
        blocks.Add(Type("hasItem"));
        blocks.Add(Type("checkpoint"));
        var plugin = blocks.Types.FirstOrDefault(t => t.Id == "hello:concern");
        if (plugin != null)
            blocks.Add(plugin);
        await Frames(3);
        var expected = "Actor.ActivateTopicN(19, 7, Deeper); GameEvent(C00100); ?Actor.HasItem(Key01): CheckpointSave(1);" + (plugin != null ? " Actor.AddConcern(10);" : "");
        string built = blocks.ScriptText;
        bool clean = blocks.Problems.Count == 0 && blocks.CanApply;
        PlainShot(blocks, "script_blocks.png");
        blocks.Apply();
        await Frames(2);
        bool applied = z.Trigger?.Script == expected && doc.Edits == edits0 + 1;
        string inTrigger = z.Trigger?.Script ?? "";
        int added = doc.Edits - edits0;
        // (0.9.37) the chain kept in the project's script library under a name
        const string libraryName = "selftest blocks";
        bool saved = blocks.SaveToLibrary(libraryName);
        var project = _window.Project;
        var kept = project != null ? Eck.Core.Projects.ProjectScripts.Find(project, libraryName) : null;
        string savedText = blocks.LibraryStateText;
        bool written = kept != null && File.Exists(kept.Path);
        blocks.Close();
        var again = _window.ShowScriptBlocks(zone, show: false);
        var ids = again?.Blocks.Select(b => b.Type.Id).ToList() ?? [];
        string[] want = ["topic", "memory", "hasItem", "checkpoint", "hello:concern"];
        // a second window: its blocks cleared, then the library's script taken back into blocks
        bool inLibrary = again?.LibraryNames.Contains(libraryName) == true;
        if (again != null)
        {
            while (again.Blocks.Count > 0)
                again.Remove(0);
        }
        bool taken = again?.TakeFromLibrary(libraryName) == true;
        string takenText = again?.ScriptText ?? "";
        bool removed = project != null && Eck.Core.Projects.ProjectScripts.Remove(project, libraryName);
        Check("«Скрипты проекта» в окне блоков: собранный скрипт сохранён в проект (scripts), во втором окне взят обратно в блоки — тот же текст; убран в backups",
            saved && kept?.Text == expected && written && inLibrary && taken && takenText == expected && removed && !File.Exists(kept!.Path),
            $"сохранён: {saved} («{savedText}»); файл {kept?.Path}; в списке: {inLibrary}; взят: {taken}, текст «{takenText}»; убран: {removed}");
        doc.Undo();
        doc.Undo();
        await Frames(1);
        Check("«Собрать из блоков…»: тема разговора, воспоминание 0x100, сохранение при условии «есть предмет» и блок плагина «Встревожить актёра» — один скрипт без замечаний; неверный бит не пускает; вставлен одной правкой; открыт снова — те же блоки",
            plugin != null && stopped && clean && built == expected && applied && ids.SequenceEqual(want) && doc.Instances.Count == instances && !doc.Dirty,
            $"текст «{built}»; замечаний {blocks.Problems.Count}; неверный бит остановил: {stopped}; в триггере «{inTrigger}», правок +{added}; " +
            $"блоки снова: {string.Join(", ", ids)}; блок плагина: {plugin?.Source ?? "нет"}; экземпляров после отмены {doc.Instances.Count}");

        // 7. (0.9.36) «Добавить триггер → Тревога»: an alarm as exanima06's, without a pass and without a script field;
        // the token «Key Tkn UB5 C» (G476) chosen by name in the panel; the events table names it; both steps undone
        var alarm = _window.AddTrigger(TriggerKind.Alarm, floor: new Vector3(StartRoom.CharacterFeet.X - 150, 0, StartRoom.CharacterFeet.Z + 150));
        await Frames(2);
        var al = level.Objects.FirstOrDefault(x => ReferenceEquals(x.Instance, alarm));
        if (alarm == null || al == null)
        {
            Check("«Добавить триггер → Тревога»", false, "тревога не добавлена");
            return;
        }
        bool fresh = al.Trigger is { Kind: TriggerKind.Alarm, B: 0, A: 0, Flags: 0x1102, Script: "" } t7 && t7.Size == new Vector3(170, 100, 150) &&
                     al.Name == "Alarm" && ReferenceEquals(_window.SelectedRecord, alarm);
        T? Field<T>(string tag) where T : Avalonia.Controls.Control =>
            _window.PropertyLines.SelectMany(c => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<T>().Prepend(c as T))
                                 .FirstOrDefault(c => c != null && Equals(c.Tag, tag));
        var passBox = Field<Avalonia.Controls.ComboBox>("alarmPass");
        var labels = passBox?.ItemsSource as IReadOnlyList<string> ?? [];
        // (0.9.39) the start room has no sleeping guard: the panel says the alarm wakes nobody
        string guardsText = Field<Avalonia.Controls.TextBlock>("alarmGuards")?.Text ?? "";
        bool noScript = !_window.PropertyLines.SelectMany(c => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c).OfType<Avalonia.Controls.Button>())
                                .Any(b => b.Content as string == "Собрать из блоков…");
        int token = labels.ToList().FindIndex(l => l.StartsWith("Key Tkn UB5 C", StringComparison.Ordinal));
        int alarmEdits = doc.Edits;
        if (passBox != null && token >= 0)
            passBox.SelectedIndex = token;
        await Frames(3);
        bool passed = al.Trigger is { Kind: TriggerKind.Alarm, B: 476 } && doc.Edits == alarmEdits + 1;
        var shownPass = Field<Avalonia.Controls.ComboBox>("alarmPass")?.SelectedItem as string;
        uint passB = al.Trigger?.B ?? 0;
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("trigger_alarm.png");
        var alarmEvents = _window.ShowEvents();
        await Frames(1);
        var alarmRow = alarmEvents.RowTexts.FirstOrDefault(r => r.Contains("Key Tkn UB5 C")) ?? "";
        bool rowSaysNobody = alarmRow.Contains("спящих стражей в 8 м нет", StringComparison.Ordinal);
        alarmEvents.Close();
        doc.Undo();
        doc.Undo();
        await Frames(1);
        Check("«Добавить триггер → Тревога»: как тревоги exanima06 (0x1102, 340 × 200 × 300 см), без пропуска и без поля скрипта; " +
              "пропуск «Key Tkn UB5 C» (G476) выбран по имени одной правкой; спящих стражей в 8 м нет — так и сказано в свойствах и в «Событиях уровня»; " +
              "две отмены — комната как была",
            fresh && noScript && token > 0 && passed && shownPass?.StartsWith("Key Tkn UB5 C") == true && alarmRow.Length > 0 &&
            guardsText.StartsWith("В 8 м от центра нет спящих стражей", StringComparison.Ordinal) && rowSaysNobody &&
            doc.Instances.Count == instances && !doc.Dirty,
            $"«{al.Label}» имя {al.Name}, флаги 0x{al.Trigger?.Flags:X}, половины {al.Trigger?.Size}; пропусков в списке {labels.Count - 1}, " +
            $"поле скрипта скрыто: {noScript}; стражи «{guardsText}»; b {passB}, в списке «{shownPass}»; событие «{alarmRow}»; экземпляров после отмены {doc.Instances.Count}");
    }

    /// <summary>The passage check of the chosen exit or arrival, once the other level is read.</summary>
    private async Task<string> Passage()
    {
        for (int k = 0; k < 200; k++)
        {
            await Frames(1);
            var text = _window.PassageCheck;
            if (text.Length > 0 && !text.StartsWith("Проверяю", StringComparison.Ordinal) && _lastPassage != text)
            {
                _lastPassage = text;
                return text;
            }
            await Task.Delay(50);
        }
        return _window.PassageCheck;
    }

    private string? _lastPassage;
}
