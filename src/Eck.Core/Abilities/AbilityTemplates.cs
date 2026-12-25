using Eck.Core.Powers;

namespace Eck.Core.Abilities;

/// <summary>A ready ability to begin with.</summary>
/// <param name="Motion">The movement of the kit it plays (<see cref="Motions.MotionEdits.Ready"/>): it is put into the project with it.</param>
public sealed record AbilityTemplate(string Key, string Title, string Help, Func<OwnAbility> Make, string? Motion = null);

public static class AbilityTemplates
{
    /// <summary>Blocks laid one under another; <paramref name="chain"/> — each leads to the next.</summary>
    private static OwnAbility Of(OwnAbility a, params AbilityNode[] chain)
    {
        for (int i = 0; i < chain.Length; i++)
        {
            chain[i].Id = i + 1;
            if (chain[i].X == 0 && chain[i].Y == 0)
                (chain[i].X, chain[i].Y) = (40, 40 + 130 * i);
            if (chain[i].Next == 0 && i + 1 < chain.Length)
                chain[i].Next = i + 2;
            else if (chain[i].Next < 0)
                chain[i].Next = 0;
        }
        a.Nodes = [.. chain];
        a.Start = chain.Length > 0 ? 1 : 0;
        return a;
    }

    private static OwnAbility Ready(string key, bool lies) => Motions.MotionEdits.Ready.First(r => r.Key == key) is var (_, name, id) ? Technique(id, name, lies, !lies) : new OwnAbility();

    private static AbilityNode Block(string kind, bool target = true, params (string Key, float Value)[] values)
    {
        var n = new AbilityNode { Kind = kind, OnTarget = target };
        foreach (var (key, value) in values)
            n[key] = value;
        return n;
    }

    private static AbilityNode With(AbilityNode n, string key, string text)
    {
        n.SetText(key, text);
        return n;
    }

    /// <summary>
    /// A technique of a movement of the project's own, by what is known of it: one who lies rises with it, one that strikes is Alt with the left button and hurts whom it
    /// touches, any other is put on the bar.
    /// </summary>
    public static OwnAbility Technique(uint id, string name, bool lies, bool strikes)
    {
        var film = With(Block(Motions.MotionEdits.Block, false), Motions.MotionEdits.Param, new LevelRef(id, name).ToString());
        if (!strikes)
            return Of(new OwnAbility
                {
                    Name = name, Description = lies ? "Сбитый с ног и упавший на спину, он сам вскакивает на ноги." : "Своё движение.", By = lies ? AbilityStart.Fallen : AbilityStart.Bar, Cost = lies ? 0 : 5, Windup = 0, Hands = 0,
                    Cooldown = lies ? 3 : 1, Creatures = lies ? 3 : 0, Slot = lies ? 0 : 3, Icon = "power:209",
                }, film);
        film.Next = -1;
        film.Other = 2;
        var a = Of(new OwnAbility
            {
                Name = name, Description = "Удар в ближнем бою: Alt и левая кнопка мыши.", By = AbilityStart.AltClick, Cost = 0, Windup = 0, Hands = 0, Cooldown = 1, Creatures = 6, Slot = 0, Icon = "power:209",
            },
            film, With(Block("sound"), "sound", "hithbr"), Block("hurt", values: [("strength", 25), ("health", 8)]), Block("push"));
        // the blocks of a blow stand under the way they are on
        foreach (var n in a.Nodes.Skip(1))
            n.X += 60;
        return a;
    }

    /// <summary>Without those whose movement the kit has not (<see cref="Motions.MotionEdits.Has"/>).</summary>
    public static IReadOnlyList<AbilityTemplate> All => _all ??= Made.Where(t => t.Motion == null || Motions.MotionEdits.Has(t.Motion)).ToArray();

    private static IReadOnlyList<AbilityTemplate>? _all;

    private static readonly AbilityTemplate[] Made =
    [
        new("kick", "Удар ногой (Alt + ЛКМ)", "Приём: разворот и удар ногой в голову. Попал — противник падает на землю. С оружием в одной руке — вместо укола. С двуручным не работает (это можно изменить).", () => Ready("kick", lies: false), "kick"),
        new("kipup", "Подъём прыжком (упал на спину)", "Приём: сбитый с ног и упавший на спину, вскакивает сам.", () => Ready("kipup", lies: true), "kipup"),
        new("dash", "Рывок с ударом", "Мгновенно оказывается рядом с тем, на кого указывает курсор, бьёт и толкает.", () => Of(new OwnAbility
            {
                Name = "Рывок", Description = "Мгновенно сближается с врагом и бьёт его.", Cost = 15, Windup = 0.3f, Hands = 0, Cooldown = 3, Icon = "power:602", Creatures = 7,
            },
            Block("target", values: [("whom", 1), ("range", 9), ("around", 3)]), Block("dash", values: ("gap", 1.1f)), With(Block("sound"), "sound", "thmfrc_blt"),
            Block("hurt", values: [("strength", 15), ("health", 5)]), Block("push"))),
        new("breath", "Второе дыхание", "Лечит и на время ускоряет самого персонажа.", () => Of(new OwnAbility
            {
                Name = "Второе дыхание", Description = "Возвращает силы и ускоряет шаг.", Cost = 25, Windup = 0.9f, Hands = 41, Cooldown = 20, Icon = "power:108", Creatures = 0, Slot = 4,
            },
            Block("heal", false, ("health", 20), ("strength", 60)), Block("boost", false, ("what", 0), ("times", 1.4f), ("seconds", 8)))),
        new("adrenaline", "Адреналин (замедление)", "Время вокруг замедляется втрое на 6 секунд, а ваш персонаж быстрее остальных. «Когда» → «сама, когда ранят» — и он срабатывает без клавиши.", () => Of(new OwnAbility
            {
                Name = "Адреналин", Description = "Сердце колотится, время тянется: видно каждый удар.", Cost = 20, Windup = 0, Hands = 0, Cooldown = 20, Icon = "power:104", Creatures = 0, Slot = 5,
            },
            Block(AbilityBlocks.Slow, false), Block("boost", false, ("what", 1), ("times", 1.5f), ("seconds", 3)), Block("boost", false, ("what", 0), ("times", 1.3f), ("seconds", 3)))),
        new("chain", "Цепь ударов", "Три сгустка силы подряд с паузой: пример «Повторить».", () =>
            {
                var a = Of(new OwnAbility
                    {
                        Name = "Цепь ударов", Description = "Три раза подряд бьёт ближайшего врага.", Cost = 20, Windup = 0.8f, Hands = 36, Cooldown = 5, Icon = "power:204",
                    },
                    Block("target", values: ("range", 6)), Block("hurt", values: [("strength", 12), ("health", 4)]), Block("push", values: ("force", 60)), Block("wait", values: ("seconds", 0.4f)),
                    Block("repeat", values: ("times", 3)));
                a.Nodes[4].Other = 1;
                return a;
            }),
        new("aura", "Аура (длительная)", "Пока включена, раз в секунду отшвыривает врага, который подошёл вплотную.", () => Of(new OwnAbility
            {
                Name = "Аура отпора", Description = "Отшвыривает врагов, которые подошли вплотную.", Kind = AbilityKind.Lasting, Cost = 10, Upkeep = 25, Windup = 0.9f, Hands = 36, Period = 1,
                Icon = "power:20207", Creatures = 15,
            },
            Block("target", values: ("range", 2)), Block("knock", values: ("strength", 5)))),
        new("tough", "Живучесть (пассивная)", "Работает сама: когда сил мало, понемногу возвращает их.", () => Of(new OwnAbility
            {
                Name = "Живучесть", Description = "Когда здоровья мало, раны затягиваются сами.", Kind = AbilityKind.Passive, Period = 1, Icon = "power:20208", Slot = 1,
            },
            Block("health", false, ("under", 50)), Block("heal", false, ("health", 1), ("strength", 2)))),
        new("bolt", "Тяжёлый болт", "Снаряд силы, который сбивает с ног сильнее игрового.", () => Of(new OwnAbility
            {
                Name = "Тяжёлый болт", Description = "Летит дальше обычного и толкает сильнее.", Cost = 20, Windup = 0, Hands = 0, Cooldown = 2, Icon = "power:202",
            },
            Block("bolt", values: [("life", 1.6f), ("people", 4), ("things", 4), ("tight", 2)]))),
        new("tame", "Приручить", "С удачей 60 % ближайший становится спутником.", () => Of(new OwnAbility
            {
                Domain = PowerDomain.Mind, Name = "Приручить", Description = "Подчиняет чужую волю: удаётся не всегда.", Cost = 40, Windup = 0.9f, Hands = 38, Cooldown = 10, Icon = "power:2010A", Creatures = 0,
            },
            Block("target", values: [("whom", 1), ("range", 6)]), Block("chance", values: ("percent", 60)),
            With(Block("script"), "script", Talk.TalkScripts.Actions.First(t => t.Key == "join").Make()), With(Block("text"), "text", "Он пойдёт за вами."))),
        new("empty", "Пустая", "Только название и стоимость: блоки — ваши.", () => new OwnAbility { Name = "Новая способность", Description = "" }),
    ];
}
