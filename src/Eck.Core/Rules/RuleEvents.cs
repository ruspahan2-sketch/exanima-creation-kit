using Eck.Core.Abilities;

namespace Eck.Core.Rules;

/// <summary>What the module of the game needs of an event: whom or what it is about, a number, a place.</summary>
public readonly record struct RuleLine(uint Id = 0, float A = 0, LevelPlace? At = null);

/// <param name="Code">Its number in src/Eck.Runtime/eck_abilities.c; 0 — nothing is waited for (<see cref="RuleEvents.Being"/>).</param>
/// <param name="About">Who is the target in its blocks: «погибший»; empty — nobody.</param>
public sealed record RuleEvent(string Key, int Code, string Title, string Help, string About, IReadOnlyList<AbilityParam> Params, Func<LevelRule, RuleLine> Make);

/// <summary>What an event of a level can wait for. Each was seen to happen in the game (research/evidence/level_events_report.md).</summary>
public static class RuleEvents
{
    private static AbilityParam Whose(string title) => new("whose", title, AbilityField.Choice, Choices: ["одно существо", "любое существо"]);

    private static readonly AbilityParam Who = new("who", "Кто", AbilityField.Creature);

    /// <summary>Not an event but what a creature of the level is from the beginning: stronger, quicker than its race (ТЗ §6.2, 0.9.54). It has no blocks.</summary>
    public const string Being = "being";

    private static AbilityParam Times(string key, string title, float min, float max, string help) => new(key, title, Unit: "×", Min: min, Max: max, Default: 1, Step: 0.1f, Help: help);

    private static uint One(LevelRule r) => r.Int("whose") == 0 ? LevelRef.Of(r.Text("who")).Id : 0;

    public static IReadOnlyList<RuleEvent> All { get; } =
    [
        new("start", 1, "Игрок пришёл в уровень", "Когда игрок оказался в уровне, через столько секунд.", "", [new("after", "Через", Unit: "с", Max: 3600, Default: 1)], r => new(A: r["after"])),
        new("near", 6, "Игрок подошёл", "Оказался ближе, чем был.", "тот, к кому подошли",
            [new("to", "К чему", AbilityField.Choice, Choices: ["к существу", "к месту"]), Who, new("where", "Где", AbilityField.Place), new("range", "Ближе", Unit: "м", Min: 0.5f, Max: 50, Default: 3, Step: 0.5f)],
            r => r.Int("to") == 0 ? new(LevelRef.Of(r.Text("who")).Id, r["range"] * 100) : new(0, r["range"] * 100, LevelPlace.Of(r.Text("where")))),
        new("reached", 14, "Существо подошло к месту", "Оно оказалось у места: пришло само или его послал блок «Цель идёт». Кто стоял там с самого начала — не в счёт.", "тот, кто подошёл",
            [Whose("Кто подошёл"), Who, new("where", "Куда", AbilityField.Place), new("range", "Ближе", Unit: "м", Min: 0.5f, Max: 50, Default: 1.5f, Step: 0.5f)],
            r => new(One(r), r["range"] * 100, LevelPlace.Of(r.Text("where")))),
        new("died", 2, "Погибло существо", "Умерло, а не лишилось чувств. Кто мёртв с самого начала — не в счёт.", "погибший", [Whose("Чья смерть"), Who], r => new(One(r))),
        new("alldead", 3, "Врагов не осталось", "Погиб последний, кто враждебен игроку. Если врагов не было с начала — не случится.", "", [], _ => new()),
        new("came", 12, "Появилось существо", "В уровне стало больше на одного: его вызвало событие или сила — «Призыв демона».", "тот, кто появился", [], _ => new()),
        new("fight", 11, "Существо вступило в бой", "Оно дерётся с игроком: увидело врага, ответило на удар.", "тот, кто дерётся", [Whose("Кто напал"), Who], r => new(One(r))),
        new("hurt", 4, "Игрок или существо ранены", "Здоровье (красная полоса) стало меньше. С 99 % — первая же рана.", "раненое существо",
            [new("whom", "Кто", AbilityField.Choice, Choices: ["игрок", "одно существо", "любое существо"]), Who, new("under", "Меньше", Unit: "%", Max: 100, Default: 50, Step: 5)],
            r => new(r.Int("whom") switch { 0 => 0, 1 => LevelRef.Of(r.Text("who")).Id, _ => uint.MaxValue }, r["under"])),
        new("took", 5, "Игрок взял вещь", "Вещь попала в сумку: ключ, флакон, книга. Оружие в руке — ещё не в сумке.", "", [new("what", "Что", AbilityField.Item)], r => new(LevelRef.Of(r.Text("what")).Id)),
        new("moved", 10, "Вещь сдвинули или взяли", "Вещь уровня оказалась не там, где лежала: её толкнули, уронили, унесли.", "",
            [new("what", "Что", AbilityField.Object), new("far", "Дальше", Unit: "м", Min: 0.1f, Max: 20, Default: 0.5f, Step: 0.1f)], r => new(LevelRef.Of(r.Text("what")).Id, r["far"] * 100)),
        new("struck", 13, "Вещь ударилась", "Вещь уровня столкнулась с чем-то: упала, в неё попали, её швырнули в стену. Пока её держит мышь, удары не в счёт.", "",
            [new("what", "Что", AbilityField.Object), new("force", "Сильнее", Unit: "м/с", Min: 0.5f, Max: 30, Default: 2, Step: 0.5f, Help: "На сколько удар изменил скорость. Упала с полуметра — около 3.")],
            r => new(LevelRef.Of(r.Text("what")).Id, r["force"] * 100)),
        new("switched", 7, "Дверь, рычаг, плита", "Дверь или решётка открылась или закрылась, рычаг перевели, на плиту наступили или сошли.", "",
            [new("what", "Что", AbilityField.Thing), new("way", "Что случилось", AbilityField.Choice, Choices: ["открылось, включилось", "закрылось, выключилось"])],
            r => new(LevelRef.Of(r.Text("what")).Id, r.Int("way") == 0 ? 1 : 0)),
        new("used", 8, "Игрок применил силу", "Сила игры или своя способность проекта сработала.", "", [new("power", "Какую", AbilityField.Power, Default: 0x201)], r => new((uint)Math.Max(0, r["power"]))),
        new(Being, 0, "Особое существо", "Не событие, а каким существо будет с самого начала: сильнее, живучее, быстрее своей расы — вожак, чемпион. Блоков у него нет. Отметьте только то, что должно отличаться.", "",
            [
                Who, Times("health", "Здоровье", 0.1f, 20, "Обе полосы: раны и силы."),
                Times("speed", "Скорость шага", 0.5f, 2, "При ×2 идёт примерно в полтора раза быстрее; бег почти не меняется."),
                Times("tempo", "Быстрота ударов", 0.3f, 2.5f, "Как быстро идут удары и другие движения боя."),
                Times("strength", "Сила", 0.3f, 3, "Крепче ведёт оружие, твёрже стоит."),
                new("balance", "Равновесие", Min: -1, Max: 5, Default: 0, Step: 0.5f, Help: "Чем больше, тем труднее повалить; у человека 0, у огра больше, у хилого меньше нуля."),
                Times("reach", "Дистанция удара", 0.5f, 2, "С какого расстояния бьёт и на каком держится в бою. Оружие длиннее не станет."),
            ], r => new(LevelRef.Of(r.Text("who")).Id)),
        new("called", 9, "Вызвано другим событием", "Само не случается: его начинает блок «Другое событие». Так один и тот же ряд блоков служит нескольким событиям.", "цель того события", [], _ => new()),
    ];

    public static RuleEvent? Find(string key) => All.FirstOrDefault(e => e.Key == key);

    /// <summary>Whether a parameter matters with what the others say.</summary>
    public static bool Asked(LevelRule r, AbilityParam p) => (r.Event, p.Key) switch
    {
        ("died" or "fight" or "reached", "who") => r.Int("whose") == 0,
        ("hurt", "who") => r.Int("whom") == 1,
        ("near", "who") => r.Int("to") == 0,
        ("near", "where") => r.Int("to") == 1,
        _ => true,
    };

    /// <summary>Whether the blocks of an event have somebody as a target from the beginning.</summary>
    public static bool HasTarget(LevelRule r) => r.Event is "died" or "fight" or "came" or "called" or "reached" || r.Event == "near" && r.Int("to") == 0 || r.Event == "hurt" && r.Int("whom") != 0;

    /// <summary>«Погибло «Zombie01»», «Игрок ближе 3 м: «Дверь»» — the event in a few words.</summary>
    public static string Say(LevelRule r)
    {
        string Name(string key) => LevelRef.Of(r.Text(key)) is { Id: > 0 } x ? $"«{x.Name}»" : "…";
        return r.Event switch
        {
            "start" => r["after"] <= 0 ? "Игрок пришёл в уровень" : $"Игрок в уровне {AbilityBlocks.Show(r["after"])} с",
            "died" => r.Int("whose") == 0 ? $"Погибло {Name("who")}" : "Погибло любое существо",
            "fight" => r.Int("whose") == 0 ? $"{Name("who")} вступило в бой" : "Кто-то вступил в бой с игроком",
            "hurt" => $"{r.Int("whom") switch { 0 => "У игрока", 1 => $"У {Name("who")}", _ => "У кого-то из существ" }} меньше {AbilityBlocks.Show(r["under"])} % здоровья",
            "took" => $"Игрок взял {Name("what")}",
            "moved" => $"Сдвинули или взяли {Name("what")}",
            "struck" => $"{Name("what")}: удар сильнее {AbilityBlocks.Show(r["force"])} м/с",
            "near" => $"Игрок ближе {AbilityBlocks.Show(r["range"])} м: {(r.Int("to") == 0 ? Name("who") : $"«{LevelPlace.Of(r.Text("where"))?.Name ?? "…"}»")}",
            Being => $"{Name("who")}: {Different(r)}",
            "reached" => $"{(r.Int("whose") == 0 ? Name("who") : "Кто-то")} ближе {AbilityBlocks.Show(r["range"])} м: «{LevelPlace.Of(r.Text("where"))?.Name ?? "…"}»",
            "switched" => $"{Name("what")} — {(r.Int("way") == 0 ? "открылось, включилось" : "закрылось, выключилось")}",
            "used" => $"Игрок применил «{Powers.PowerCatalog.Find((uint)Math.Max(0, r["power"]))?.Russian ?? "свою способность"}»",
            _ => r.Kind.Title,
        };
    }

    /// <summary>What of a <see cref="Being"/> is not as its race has it: «здоровье ×3, сила ×1,4».</summary>
    public static string Different(LevelRule r) => string.Join(", ", r.Kind.Params.Where(p => p.Field == AbilityField.Number && r[p.Key] != p.Default)
        .Select(p => $"{p.Title.ToLowerInvariant()} {(p.Unit == "×" ? "×" : r[p.Key] < 0 ? "−" : "+")}{AbilityBlocks.Show(p.Unit == "×" ? r[p.Key] : MathF.Abs(r[p.Key]))}")) is { Length: > 0 } s ? s : "как вся его раса";

    /// <summary>«Рычаг — вкл, один раз за игру»; what a creature is has no «how often».</summary>
    public static string SayWhole(LevelRule r) => r.IsBeing ? r.Beginning : $"{r.Beginning}, {Say(r.Once, r.Rest)}";

    /// <summary>How often it happens, in words.</summary>
    public static string Say(RuleOnce once, float rest) => once switch
    {
        RuleOnce.Game => "один раз за игру",
        RuleOnce.Visit => "один раз за приход в уровень",
        _ => rest > 0 ? $"каждый раз, не чаще чем раз в {AbilityBlocks.Show(rest)} с" : "каждый раз",
    };
}
