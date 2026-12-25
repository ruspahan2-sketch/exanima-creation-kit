using Eck.Core.Motions;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Core.Abilities;

/// <summary>A move of the kit's close combat.</summary>
/// <param name="Key">What the project calls it by (<see cref="EckProject.MovesOff"/>).</param>
/// <param name="Motion">The kit's movement it plays (<see cref="MotionEdits.Ready"/>).</param>
/// <param name="English">Its name in a game that speaks English.</param>
/// <param name="AboutEnglish">And what it does.</param>
public sealed record KitMove(string Key, string Motion, string English, string AboutEnglish, OwnAbility Ability)
{
    public uint MotionId => MotionEdits.Ready.First(r => r.Key == Motion).Id;
}

/// <summary>
/// The close combat the kit brings to every project (0.9.77, the user's points 76, 77): moves of the fists and the legs, a guard, a step out of the way, a roll — learned in the game's window of skills
/// (the key K, Close Combat), not in the tree of powers. There are no files of them in a project: they are in its game from the beginning. One the author has changed is an ability of his own under
/// the same number (<c>abilities/force-42.json</c>); one he does not want stands in <see cref="EckProject.MovesOff"/>.
/// </summary>
public static class KitMoves
{
    /// <summary>The numbers of the kit's moves in the tree of force: after those a project gives by itself.</summary>
    public const int FirstNumber = OwnAbility.LastNumber + 1, LastNumber = FirstNumber + 19;

    /// <summary>Those whose movement the kit has (<see cref="MotionEdits.Has"/>).</summary>
    public static IReadOnlyList<KitMove> All { get; }

    private static readonly KitMove[] Made =
    [
        Make("kick", "kick", AbilityStart.AltClick, "Удар с разворота", "Разворот и нога в голову. Попал — противник падает. С двуручным оружием не выйдет.",
            "Spinning Kick", "Turn and strike the head with the leg. Whoever is hit goes down. Not with a two-handed weapon.", 1, 25, 8),
        Make("flykick", "flykick", AbilityStart.AltClick, "Удар в прыжке", "Прыжок и удар левой ногой: достаёт дальше любого другого приёма и валит с ног.",
            "Flying Kick", "Leap and strike with the left leg: it reaches farther than any other move and knocks down.", 1.5f, 30, 10),
        // (the user's point 77)
        Make("backfist", "backfist", AbilityStart.AltClick, "Тыльной с разворота", "Полный разворот и тыльная сторона правого кулака в голову: быстрее удара ногой. Пустыми руками.",
            "Spinning Backfist", "A full turn and the back of the right fist to the head: quicker than a kick. With empty hands.", 1, 24, 8, fists: true),
        Make("sweep", "sweep", AbilityStart.AltCrouchClick, "Подсечка", "Присев, разворот и нога под ноги: противник падает, даже если закрылся руками.",
            "Leg Sweep", "Crouch, turn and take the legs from under him: he falls even behind his guard.", 1.2f, 8, 2),
        Make("synced", "synced", AbilityStart.DoubleClick, "Связка с выпадом", "Выпад: левой по корпусу и апперкот правой. Пустыми руками.",
            "Lunging Combo", "A lunge: the left to the body and an uppercut with the right. With empty hands.", 0.8f, 20, 6),
        Make("hook", "hook", AbilityStart.DoubleClick, "Левый по корпусу", "Выпад и левый боковой по рёбрам: сбивает дыхание. Пустыми руками.",
            "Left Hook", "A lunge and a left hook to the ribs: it takes the breath away. With empty hands.", 0.8f, 20, 5),
        Make("uppercut", "uppercut", AbilityStart.Blow, "Левой и апперкот", "Вплотную к противнику обычный удар порой становится связкой: левой и апперкот правой. Пустыми руками.",
            "Uppercut Combo", "Close to a foe a plain blow now and then becomes a series: the left and an uppercut with the right. With empty hands.", 0.6f, 16, 5),
        Make("counter", "counter", AbilityStart.Counter, "Встречный левой", "Пока противник бьёт — шаг в сторону и левой ему сбоку. Пустыми руками.",
            "Counter Hook", "While a foe strikes: a step aside and a left hook from his flank. With empty hands.", 1, 24, 7),
        Make("guard", "guard", AbilityStart.Guard, "Блок", "Руки сами закрывают голову, когда противник бьёт, а вы нет: от удара доходит малая часть. Пустыми руками.",
            "Guard", "The hands cover the head by themselves when a foe strikes and you do not: little of the blow gets through. With empty hands.", 0, 0, 0),
        Make("evade", "evade", AbilityStart.Kicked, "Уклон от ноги", "Видя летящую в голову ногу, приседает под неё и уходит в сторону. От подсечки не спасает.",
            "Kick Evasion", "Seeing a leg fly at the head, duck under it and slip aside. No help against a sweep.", 4, 0, 0),
        Make("roll", "roll", AbilityStart.Prone, "Перекат", "Лёжа на животе: A — перекатиться влево, D — вправо.",
            "Prone Roll", "Lying face down: A rolls to the left, D to the right.", 0.05f, 0, 0),
        Make("kipup", "kipup", AbilityStart.Fallen, "Подъём прыжком", "Сбитый с ног и упавший на спину, вскакивает сам.",
            "Kip-Up", "Knocked down on the back, spring to the feet at once.", 3, 0, 0),
    ];

    /// <summary>What begins it, for the game's window of skills: the heading it stands under there, Russian and English. Short: several stand in a row.</summary>
    public static (string Russian, string English) Keys(OwnAbility a) => a.Kind == AbilityKind.Passive ? ("Сами", "By themselves") : a.By switch
    {
        AbilityStart.AltClick or AbilityStart.AltClickUnarmed => ("Alt + ЛКМ", "Alt + LMB"),
        AbilityStart.AltCrouchClick => ("Alt + X + ЛКМ", "Alt + X + LMB"),
        AbilityStart.DoubleClick or AbilityStart.Counter => ("Двойной щелчок", "Double click"),
        AbilityStart.Blow => ("ЛКМ", "LMB"),
        AbilityStart.Prone => ("Лёжа: A, D", "Lying: A, D"),
        AbilityStart.Bar => ("C и цифра", "C and a digit"),
        _ => ("Сами", "By themselves"),
    };

    /// <summary>Those the game of a project has besides the abilities of its own (<paramref name="own"/>): not one it has a version of, whose movement something of its own plays, that is off.</summary>
    public static List<OwnAbility> Of(EckProject? project, IReadOnlyList<OwnAbility> own) => Of(project?.MovesOff, own);

    public static List<OwnAbility> Of(IReadOnlyCollection<string>? off, IReadOnlyList<OwnAbility> own)
    {
        var played = MotionEdits.UsedBy(own);
        return All.Where(m => off?.Contains(m.Key) != true && !played.Contains(m.MotionId) && !own.Any(a => a.Domain == m.Ability.Domain && a.Number == m.Ability.Number)).Select(m => m.Ability.Clone()).ToList();
    }

    /// <summary>The kit's move an ability is, or was made of; null — it is the author's own.</summary>
    public static KitMove? Find(OwnAbility a) => All.FirstOrDefault(m => m.Ability.Domain == a.Domain && m.Ability.Number == a.Number);

    /// <summary>An ability that is as the kit has it, letter for letter.</summary>
    public static bool IsAsKit(OwnAbility a) => Find(a) is { } m && EckJson.Write(m.Ability) == EckJson.Write(a);

    private static KitMove Make(string key, string motion, AbilityStart by, string name, string about, string english, string aboutEnglish, float cooldown, float strength, float health,
        bool fists = false)
    {
        fists |= by is AbilityStart.DoubleClick or AbilityStart.Blow or AbilityStart.Counter;
        uint id = MotionEdits.Ready.First(r => r.Key == motion).Id;
        string title = MotionEdits.Ready.First(r => r.Key == motion).Name;
        var a = new OwnAbility
        {
            Domain = PowerDomain.Force, Name = name, Description = about, By = by, Cost = 0, Windup = 0, Hands = 0, Cooldown = cooldown, Creatures = AbilityUse.Always, Icon = $"motion:{motion}",
            // (the user calls it «the basic skill»: he has it from the beginning)
            Slot = by == AbilityStart.Kicked ? 1 : 0, BareHands = by == AbilityStart.AltClick && fists ? true : null,
        };
        AbilityNode Node(string kind, bool target, int next, params (string Key, float Value)[] values)
        {
            var n = new AbilityNode { Id = a.Nodes.Count + 1, Kind = kind, OnTarget = target, Next = next, X = a.Nodes.Count == 0 ? 40 : 100, Y = 40 + 130 * a.Nodes.Count };
            foreach (var (k, v) in values)
                n[k] = v;
            a.Nodes.Add(n);
            return n;
        }
        if (by == AbilityStart.Guard)
            Node(MotionEdits.GuardBlock, false, 0).SetText(MotionEdits.Param, new LevelRef(id, title).ToString());
        else
        {
            var film = Node(MotionEdits.Block, false, 0);
            film.SetText(MotionEdits.Param, new LevelRef(id, title).ToString());
            if (by == AbilityStart.Prone)
                film["mirror"] = 2;
            if (strength > 0)
            {
                film.Other = 2;
                var sound = Node("sound", true, 3);
                sound.SetText("sound", "hithbr");
                if (fists)
                    (sound["loud"], sound["pitch"]) = (80, 1.2f);
                Node("hurt", true, by == AbilityStart.AltCrouchClick ? 0 : 4, ("strength", strength), ("health", health));
                if (by != AbilityStart.AltCrouchClick)
                    Node("push", true, 0, ("force", fists ? 60 : 100));
            }
        }
        a.Start = 1;
        a.Number = 0;
        return new KitMove(key, motion, english, aboutEnglish, a);
    }

    static KitMoves()
    {
        // their numbers are their places: once given they stay (a creature of a level knows a move by it), new ones go to the end
        for (int i = 0; i < Made.Length; i++)
            Made[i].Ability.Number = FirstNumber + i;
        All = Made.Where(m => MotionEdits.Has(m.Motion)).ToArray();
    }
}
