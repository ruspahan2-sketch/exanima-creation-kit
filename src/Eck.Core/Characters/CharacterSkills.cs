using Eck.Core.IO;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// A technique of a skill as the game's own table has it (exe, 0x1002b97e0 + 0x100 · skill, 0x20 a row): its number in a record (from 1), what it does, the
/// techniques it takes first (0 — none).
/// </summary>
public sealed record SkillTechnique(int Number, string English, string Russian, string About, int Needs = 0, int AlsoNeeds = 0)
{
    public string Title => $"{Russian} ({English})";
}

/// <summary>A skill of the game: its place in a record (+0xC0 + 8 · <paramref name="Index"/>) and its techniques; the four the game marks as not there are left out.</summary>
public sealed record SkillInfo(int Index, string English, string Russian, IReadOnlyList<SkillTechnique> Techniques)
{
    public string Title => $"{Russian} ({English})";

    public SkillTechnique? Find(int number) => Techniques.FirstOrDefault(t => t.Number == number);
}

/// <summary>What a character knows of the skills (window K of the game): techniques, five thousand points each, five of a skill at most.</summary>
public static class CharacterSkills
{
    public const int Points = 5000, Most = 5;

    public const int CloseCombat = 0, Armour = 2, Shields = 3, Insight = 4, Concentration = 5;

    /// <summary>The technique without which nobody holds a lasting power (skill <see cref="Concentration"/>).</summary>
    public const int Continuity = 2;

    public static IReadOnlyList<SkillInfo> All { get; } =
    [
        new(CloseCombat, "Close Combat", "Ближний бой",
        [
            new(1, "Remise", "Возврат", "сразу после удара бить в обратную сторону"),
            new(2, "Feint", "Финт", "оборвать ложный удар и тут же ударить снова"),
            new(3, "Fend", "Отвод", "бросить удар и быстро отбить чужой"),
            new(4, "Riposte", "Рипост", "отбить удар и сразу ответить"),
            new(8, "Dual Wield", "Два клинка", "бить и защищаться двумя руками сразу", 1, 4),
        ]),
        new(Armour, "Armour", "Доспехи",
        [
            new(1, "Manoeuvring in Armour I", "Движение в доспехах I", "легче двигаться под тяжестью доспехов"),
            new(2, "Manoeuvring in Armour II", "Движение в доспехах II", "ещё легче двигаться под тяжестью доспехов", 1),
            new(3, "Manoeuvring in Armour III", "Движение в доспехах III", "легче всего двигаться под тяжестью доспехов", 2),
            new(4, "Deflection", "Отклонение", "прикрывать щели и слабые места доспехов"),
            new(5, "Security", "Уверенность", "не прерывать своего удара, когда попадают по доспехам"),
        ]),
        new(Shields, "Shields", "Щиты",
        [
            new(1, "Counter", "Встречный удар", "закрыться щитом и тут же ударить"),
            new(2, "Synchrony", "Согласие", "держать щит, начиная удар", 1),
            new(3, "Ward", "Прикрытие", "бить из-за щита", 2),
            new(4, "Persist", "Стойкость", "не прерывать удара, когда бьют по щиту"),
            new(5, "Endure", "Выносливость", "рука со щитом устаёт медленнее"),
            new(6, "Mobility", "Подвижность", "легче и быстрее управляться с тяжёлым щитом"),
        ]),
        new(Insight, "Insight", "Прозрение",
        [
            new(1, "Inversion", "Обращение", "открывает силы с обратным действием"),
            new(2, "Expansion", "Расширение", "открывает силы, что действуют шире"),
            new(3, "Convergence", "Сужение", "открывает силы, что бьют в одну цель"),
            new(4, "Union", "Единение", "открывает силы из частей разных действий"),
            new(5, "Coherence", "Связность", "открывает силы более цельного вида"),
            new(6, "Iteration", "Повторение", "повторять одно и то же легче"),
            new(7, "Revelation", "Откровение", "узнавать силы из чужих знаний"),
            new(8, "Amalgamation", "Сплав", "соединять силы разных областей"),
        ]),
        new(Concentration, "Concentration", "Сосредоточение",
        [
            new(1, "Sustain", "Поддержание", "удерживаемые силы берут гораздо меньше сосредоточения"),
            new(2, "Continuity", "Непрерывность", "держать одну длительную силу, занимаясь другим"),
            new(3, "Continuity II", "Непрерывность II", "держать две длительные силы", 2),
            new(4, "Continuity III", "Непрерывность III", "держать три длительные силы", 3),
            new(5, "Abstraction", "Отрешённость", "длительные силы берут меньше сосредоточения"),
            new(6, "Clarity", "Ясность", "сосредоточение возвращается быстрее"),
            new(7, "Resolve", "Решимость", "труднее сбить, пока готовится сила"),
            new(8, "Volition", "Воля", "чужому разуму труднее повлиять на него"),
        ]),
    ];

    public static SkillInfo? Find(int skill) => All.FirstOrDefault(s => s.Index == skill);

    public static bool Knows(byte[] record, int skill, int technique) => CharacterRecord.Skills(record)?.FirstOrDefault(s => s.Index == skill)?.Techniques.Contains((byte)technique) == true;

    /// <summary>The techniques of a skill in the order they were learned in.</summary>
    public static IReadOnlyList<int> Of(byte[] record, int skill) =>
        CharacterRecord.Skills(record)?.FirstOrDefault(s => s.Index == skill)?.Techniques.Select(t => (int)t).ToList() ?? [];

    /// <summary>What has to be learned for a technique, itself last: what it takes first and he does not know.</summary>
    public static List<int> WithNeeded(byte[] record, int skill, int technique)
    {
        var known = Of(record, skill);
        var list = new List<int>();
        void Take(int t)
        {
            if (t == 0 || known.Contains(t) || list.Contains(t) || Find(skill)?.Find(t) is not { } info)
                return;
            Take(info.Needs);
            Take(info.AlsoNeeds);
            list.Add(t);
        }
        Take(technique);
        return list;
    }

    /// <summary>Why a technique cannot be learned; null — it can.</summary>
    public static string? WhyNot(byte[] record, int skill, int technique)
    {
        if (CharacterRecord.Skills(record) == null)
            return "запись персонажа не разбирается";
        if (Find(skill)?.Find(technique) == null)
            return "такого приёма в игре нет";
        int all = Of(record, skill).Count + WithNeeded(record, skill, technique).Count;
        return all > Most ? $"в навыке «{Find(skill)!.Russian}» — не больше {Most} приёмов" : null;
    }

    /// <summary>A copy that knows a technique, and those it takes first.</summary>
    public static byte[] With(byte[] record, int skill, int technique)
    {
        if (WhyNot(record, skill, technique) is { } why)
            throw new InvalidOperationException(char.ToUpperInvariant(why[0]) + why[1..]);
        return Put(record, skill, [.. Of(record, skill), .. WithNeeded(record, skill, technique)]);
    }

    /// <summary>A copy that does not know a technique, nor those that take it.</summary>
    public static byte[] Without(byte[] record, int skill, int technique)
    {
        var known = Of(record, skill).ToList();
        var gone = new List<int> { technique };
        for (int k = 0; k < gone.Count; k++)
            gone.AddRange(known.Where(t => !gone.Contains(t) && Find(skill)?.Find(t) is { } i && (i.Needs == gone[k] || i.AlsoNeeds == gone[k])));
        return Put(record, skill, known.Where(t => !gone.Contains(t)).ToList());
    }

    /// <summary>A copy with exactly these techniques of a skill, all learned.</summary>
    public static byte[] Put(byte[] record, int skill, IReadOnlyList<int> techniques)
    {
        var list = (CharacterRecord.Skills(record) ?? throw new InvalidDataException("Запись персонажа не разбирается: навыки менять нельзя")).Where(s => s.Index != skill).ToList();
        if (techniques.Count > 0)
            list.Add(new SkillRow((ushort)skill, (ushort)(Points * Math.Min(techniques.Count, Most)), techniques.Take(Most).Select(t => (byte)t).ToArray()));
        return CharacterRecord.WithSkills(record, list.OrderBy(s => s.Index).ToList());
    }
}
