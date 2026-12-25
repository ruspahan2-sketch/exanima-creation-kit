using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>What starts an event of the level (the groups of the «События уровня» window).</summary>
public enum LevelEventKind
{
    /// <summary>An exit: the player goes to another level.</summary>
    Exit,
    /// <summary>An arrival: where the player appears coming from another level.</summary>
    Arrival,
    /// <summary>A checkpoint: the game is saved.</summary>
    Checkpoint,
    /// <summary>A zone with a script on entering (dialog topics and the like).</summary>
    Script,
    /// <summary>A memory: GameEvent while the player is inside.</summary>
    Memory,
    Alarm,
    /// <summary>A lever, button, plate or secret switch sends a signal to a door, fire, logic.</summary>
    Signal,
    /// <summary>A key opens a door.</summary>
    Key,
    Other,
}

/// <summary>
/// One event of the level and what follows: «when» (the player enters a volume, a lever is pulled, a key is used) and
/// «then» (another level, a save, a script, a signal to a door). <paramref name="Subject"/> — the object that starts
/// it, <paramref name="Target"/> — the object it acts on, when there is one in the level; <paramref name="Outcome"/> —
/// what it leads to (or comes from) when that is not an object of the level: another level, a save, a script, a target
/// or a key the level does not hold (for the graph of events).
/// </summary>
public sealed record LevelEvent(LevelEventKind Kind, string When, string Then, LevelObject Subject, LevelObject? Target = null, string? Outcome = null);

/// <summary>
/// The events the game reads from a level (ТЗ §11), as data: triggers (their kind and script), the links of mechanisms
/// (refA/refB of the operative part — the game sends to the first object of the target's template) and the keys of
/// doors. Nothing here runs: it is what the level's files say will happen.
/// </summary>
public static class LevelEvents
{
    public static List<LevelEvent> Of(RfcFile level, IReadOnlyList<LevelObject> objects, LevelObjects.Globals globals)
    {
        var list = new List<LevelEvent>();
        var table = level.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;

        foreach (var o in objects)
        {
            if (o.Trigger is { } trigger)
                list.Add(OfTrigger(o, trigger, trigger.Kind == TriggerKind.Alarm ? LevelObjects.AlarmPassText(trigger.B, level, globals) : null,
                                   trigger.Kind == TriggerKind.Alarm ? Ai.AlarmGuards.Near(level, o.Position).Count : 0));
        }

        if (table != null)
        {
            // the first object of a template is the one the game's signal reaches
            var first = new Dictionary<uint, LevelObject>();
            foreach (var o in objects)
                first.TryAdd(o.Instance.Ref, o);
            foreach (var link in LevelLinks.All(table))
            {
                var op = table.Part(link.From & 0x3FFFFFFF, RdbPart.Operative)!;
                var target = first.GetValueOrDefault(link.To);
                string to = target?.Label ?? LevelObjects.DescribeRef(link.To, level, globals).Label;
                string field = link.Field == LinkField.B ? " (вторая цель)" : "";
                string back = OperativeFields.Return(op) is { Length: > 0 } r ? "; " + r : "";
                foreach (var source in objects.Where(o => o.Instance.Ref == link.From))
                    list.Add(new LevelEvent(LevelEventKind.Signal, $"{SignalWhen(op)} «{source.Label}»", $"сигнал → «{to}»{field}{back}", source, target,
                        target == null ? to : null));
            }
            // a door's part names what opens it: a key, or a mechanism (the door then waits for its signal)
            var keys = LevelObjects.Keys(level, globals).Select(k => k.Ref).ToHashSet();
            foreach (var door in objects.Where(o => o.Instance.UsesLevelTemplate))
            {
                if (table.Part(door.Instance.TemplateId, RdbPart.Door) is not { Length: >= 8 } part || DoorPart.Key(part) is var key && key == 0)
                    continue;
                var opener = first.GetValueOrDefault(key);
                var info = LevelObjects.DescribeRef(key, level, globals);
                string name = opener?.Label ?? info.Title ?? info.Name;
                string locked = (door.Instance.Variant & 1) != 0 ? " (заперта с начала)" : "";
                if (opener == null && !info.Found)
                {
                    // exanima01's Door UW01A L131 points to L132, which its table does not have
                    list.Add(new LevelEvent(LevelEventKind.Other, $"ссылка на {name}: такого шаблона нет",
                                            $"«{door.Label}» ничто не открывает{locked}", door, null, $"{name}: шаблона нет"));
                    continue;
                }
                // a lever that both names the door and is named by it: one event (its signal, listed above)
                if (!keys.Contains(key) && opener != null &&
                    list.Any(e => e.Kind == LevelEventKind.Signal && ReferenceEquals(e.Subject, opener) && ReferenceEquals(e.Target, door)))
                    continue;
                list.Add(keys.Contains(key)
                    ? new LevelEvent(LevelEventKind.Key, $"ключ «{name}»", $"отпирает «{door.Label}»{locked}", door, opener, opener == null ? name : null)
                    : new LevelEvent(LevelEventKind.Signal, $"сработал «{name}»", $"открывает «{door.Label}»{locked}", opener ?? door, door,
                        opener == null ? name : null));
            }
        }
        return list;
    }

    private static LevelEvent OfTrigger(LevelObject o, LevelTrigger t, string? pass, int guards)
    {
        string name = o.Name;
        return t.Kind switch
        {
            TriggerKind.Exit => new LevelEvent(LevelEventKind.Exit, $"персонаж входит в «{name}»",
                $"переход в {Place(t.B)}" + (t.A != 0 ? $", проход {t.A}" : ""), o, null, Place(t.B)),
            TriggerKind.Arrival => new LevelEvent(LevelEventKind.Arrival, $"персонаж приходит из {Place(t.B)}" + (t.A != 0 ? $", проход {t.A}" : ""),
                $"встаёт у «{name}»", o, null, Place(t.B)),
            TriggerKind.Script when t.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase) =>
                new LevelEvent(LevelEventKind.Checkpoint, $"персонаж входит в «{name}»", "сохранение игры (" + t.Script + ")", o, null, "сохранение игры"),
            TriggerKind.Script => new LevelEvent(LevelEventKind.Script, $"персонаж входит в «{name}»",
                t.Script.Length > 0 ? "скрипт: " + t.Script : "скрипта нет", o, null, t.Script.Length > 0 ? t.Script : null),
            TriggerKind.Memory => new LevelEvent(LevelEventKind.Memory, $"персонаж в «{name}»", "воспоминание: " + t.Script, o, null, t.Script.Length > 0 ? t.Script : null),
            TriggerKind.Alarm => new LevelEvent(LevelEventKind.Alarm, $"игрок входит в «{name}» ({pass})",
                guards > 0 ? $"тревога: просыпаются спящие стражи в 8 м — {guards}" : "тревога: спящих стражей в 8 м нет — никто не проснётся", o, null,
                "тревога" + (t.Script.Length > 0 ? ": " + t.Script : "")),
            _ => new LevelEvent(LevelEventKind.Other, $"триггер «{name}» (флаги 0x{t.Flags:X})", t.Script.Length > 0 ? "скрипт: " + t.Script : "—", o),
        };
    }

    private static string Place(uint locale) => TriggerTemplates.Locale(locale) is { } l ? l.Level ?? l.Name : $"локацию {locale}";

    private static string SignalWhen(byte[] op) => OperativeFields.Class(op) switch
    {
        3 => "переключили рычаг",
        5 when (OperativeFields.Flags(op) & 4) != 0 => "наступили на плиту",
        5 => "нажали кнопку",
        _ => "щёлкнули тайный рычажок",
    };

    /// <summary>What a group of events is called in the window.</summary>
    public static string KindText(LevelEventKind kind) => kind switch
    {
        LevelEventKind.Exit => "Выходы",
        LevelEventKind.Arrival => "Прибытия",
        LevelEventKind.Checkpoint => "Сохранения",
        LevelEventKind.Script => "Скрипты",
        LevelEventKind.Memory => "Воспоминания",
        LevelEventKind.Alarm => "Тревоги",
        LevelEventKind.Signal => "Механизмы",
        LevelEventKind.Key => "Ключи",
        _ => "Другое",
    };
}
