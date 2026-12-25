using Eck.Core.Abilities;

namespace Eck.Core.Rules;

/// <summary>A ready event to begin with.</summary>
public sealed record RuleTemplate(string Key, string Title, string Help, Func<LevelRule> Make);

public static class RuleTemplates
{
    private static LevelRule Of(LevelRule r, params AbilityNode[] chain)
    {
        for (int i = 0; i < chain.Length; i++)
        {
            chain[i].Id = i + 1;
            (chain[i].X, chain[i].Y) = (40, 40 + 124 * i);
            chain[i].Next = i + 1 < chain.Length ? i + 2 : 0;
        }
        r.Id = LevelRule.NewId();
        r.Nodes = [.. chain];
        r.Start = chain.Length > 0 ? 1 : 0;
        return r;
    }

    private static AbilityNode Block(string kind, bool target = true, params (string Key, object Value)[] values)
    {
        var n = new AbilityNode { Kind = kind, OnTarget = target };
        foreach (var (key, value) in values)
        {
            if (value is string s)
                n.SetText(key, s);
            else
                n[key] = Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        return n;
    }

    private static string Script(string key) => AbilityBlocks.Scripts.First(s => s.Key == key).Make();

    public static IReadOnlyList<RuleTemplate> All { get; } =
    [
        new("words", "Слова в начале уровня", "Рассказчик говорит, когда игрок пришёл.",
            () => Of(new LevelRule { Name = "Начало", Event = "start", Values = { ["after"] = 2 } }, Block("text", values: ("text", "Здесь давно никого не было.")))),
        new("ambush", "Засада", "Игрок подошёл к месту — перед ним появляется враг.",
            () => Of(new LevelRule { Name = "Засада", Event = "near", Values = { ["to"] = 1, ["range"] = 3 } },
                Block("sound", false, ("sound", "doora_slm")), Block("spawn", values: ("who", "opponent01")), Block("script", values: ("script", Script("attack"))))),
        new("gate", "Страж погиб — решётка открылась", "Смерть существа открывает дверь или решётку.",
            () => Of(new LevelRule { Name = "Путь открыт", Event = "died" }, Block("signal"), Block("text", values: ("text", "Где-то лязгнула решётка.")))),
        new("drop", "Страж погиб — выпала вещь", "Ключ или награда падает там, где он лежит.",
            () => Of(new LevelRule { Name = "Выпал ключ", Event = "died" }, Block("item", values: ("at", 1)))),
        new("reward", "Награда за победу", "Врагов не осталось: вещь в сумку, силы возвращаются.",
            () => Of(new LevelRule { Name = "Победа", Event = "alldead" }, Block("give"), Block("heal", false, ("health", 50), ("strength", 100)), Block("text", values: ("text", "Стало тихо.")))),
        new("key", "Вещь открывает дверь", "Игрок подошёл к месту: есть у него вещь — дверь открыта, вещи больше нет.", Key),
        new("lever", "Рычаг будит кого-то", "Рычаг перевели — неподалёку появляется существо.",
            () => Of(new LevelRule { Name = "Рычаг", Event = "switched" }, Block("wait", values: ("seconds", 1)), Block("text", values: ("text", "Что-то откликнулось.")), Block("spawn", values: ("who", "demon a01")))),
        new("exit", "Место ведёт в другой уровень", "Игрок подошёл — и он в другом уровне игры.",
            () => Of(new LevelRule { Name = "Переход", Event = "near", Once = RuleOnce.Never, Values = { ["to"] = 1, ["range"] = 1.5f } }, Block("level", values: ("to", "exanima02")))),
        new("patrol", "Дозор по точкам", "Существо ходит между двумя местами, пока живо; увидит врага — нападёт, а потом вернётся к обходу.", Patrol),
        new("noise", "Идёт на шум", "Вещь упала или в неё попали — сторож идёт посмотреть и возвращается на своё место.", Noise),
        new("helper", "Идёт к рычагу", "Игрок подошёл к существу — оно идёт к рычагу, переводит его и возвращается.", Helper),
        new("flee", "Раненый бежит", "У существа осталось мало здоровья — оно бросает бой и убегает.",
            () => Of(new LevelRule { Name = "Бежит", Event = "hurt", Values = { ["whom"] = 1, ["under"] = 40 } }, Block("scream"), Block("go", values: [("gait", 2), ("way", 1)]))),
        new("boss", "Вожак", "Одно существо живучее, сильнее и устойчивее своей расы.",
            () => new LevelRule { Id = LevelRule.NewId(), Name = "Вожак", Event = RuleEvents.Being, Values = { ["health"] = 3, ["strength"] = 1.3f, ["tempo"] = 1.1f, ["balance"] = 1 } }),
        new("storm", "Надвигается гроза", "Игрок подошёл к месту — небо затягивает, начинается ливень с громом. Уровню нужно небо: «Сцена → Небо и погода…».",
            () => Of(new LevelRule { Name = "Гроза", Event = "near", Values = { ["to"] = 1, ["range"] = 4 } }, Block(AbilityBlocks.Weather, false, ("what", 4), ("seconds", 20)), Block("text", values: ("text", "Небо потемнело.")))),
        new("empty", "Пустое", "Только событие: что случится — ваше.", () => new LevelRule { Id = LevelRule.NewId(), Name = "Новое событие" }),
    ];

    /// <summary>A ring: whether it is alive, there, a rest, back, a rest. Whether it has come or not, the round goes on.</summary>
    private static LevelRule Patrol()
    {
        var r = Of(new LevelRule { Name = "Дозор", Event = "start", Once = RuleOnce.Visit, Values = { ["after"] = 1 } },
            Block("pick"), Block("go", values: ("after", 1)), Block("wait", values: ("seconds", 3)), Block("go", values: ("after", 1)), Block("wait", values: ("seconds", 3)));
        r.Nodes[4].Next = 1;
        (r.Nodes[1].Other, r.Nodes[3].Other) = (3, 5);
        return r;
    }

    private static LevelRule Noise()
    {
        var r = Of(new LevelRule { Name = "Шум", Event = "struck", Once = RuleOnce.Never, Rest = 10, Values = { ["force"] = 2 } },
            Block("pick"), Block("go", values: [("to", 2), ("gait", 1)]), Block("wait", values: ("seconds", 4)), Block("go", values: ("to", 3)));
        r.Nodes[1].Other = 3;
        return r;
    }

    private static LevelRule Helper()
    {
        var r = Of(new LevelRule { Name = "Проводник", Event = "near", Values = { ["to"] = 0, ["range"] = 2 } },
            Block("go", values: [("to", 2), ("after", 1)]), Block("hands", values: ("motion", 5)), Block("wait", values: ("seconds", 0.7f)), Block("lever", values: ("way", 2)), Block("wait", values: ("seconds", 1)),
            Block("go", values: ("to", 3)));
        return r;
    }

    /// <summary>A question with two ways out.</summary>
    private static LevelRule Key()
    {
        var r = Of(new LevelRule { Name = "Дверь с ключом", Event = "near", Once = RuleOnce.Never, Values = { ["to"] = 1, ["range"] = 2 } }, Block("has"), Block("take"), Block("signal"), Block("text", values: ("text", "Заперто.")));
        r.Nodes[2].Next = 0;
        r.Nodes[0].Other = 4;
        (r.Nodes[3].X, r.Nodes[3].Y) = (300, 164);
        return r;
    }
}
