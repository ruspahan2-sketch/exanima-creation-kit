using System.Globalization;
using Eck.Core.Powers;

namespace Eck.Core.Abilities;

/// <summary>What a block of an ability does: asks (two ways out), acts, or leads the course.</summary>
public enum AbilityGroup
{
    Ask,
    Act,
    Flow,
}

public enum AbilityField
{
    Number,
    /// <summary>One of <see cref="AbilityParam.Choices"/>, kept as its place in the list.</summary>
    Choice,
    /// <summary>Words for the screen.</summary>
    Text,
    /// <summary>A power of the game, kept as its number.</summary>
    Power,
    /// <summary>A set of sounds of Sound.rpk («thmfrc_blt»: thmfrc_blt01, 02…).</summary>
    Sound,
    /// <summary>A script of the game: <c>Actor[0]</c> — the target (or the one who uses it), <c>Actor[1]</c> — who uses it.</summary>
    Script,
    /// <summary>A creature of the level (<see cref="LevelRef"/>).</summary>
    Creature,
    /// <summary>A door, a gate, a lever, a button, a plate of the level: what opens or is switched (<see cref="LevelRef"/>).</summary>
    Thing,
    /// <summary>What a signal moves: a door, a gate, a fire, a button of the level (<see cref="LevelRef"/>).</summary>
    Driven,
    /// <summary>A lever of the level (<see cref="LevelRef"/>).</summary>
    Lever,
    /// <summary>Anything that stands or lies in the level (<see cref="LevelRef"/>).</summary>
    Object,
    /// <summary>A thing a character can carry: the game's by its number, or one the level has a template of its own for (<see cref="LevelRef"/>).</summary>
    Item,
    /// <summary>A place of the level (<see cref="LevelPlace"/>).</summary>
    Place,
    /// <summary>Who appears (<see cref="LevelActor"/>).</summary>
    Actor,
    /// <summary>Another event of the same level (<see cref="LevelRef"/>: its number and name).</summary>
    Rule,
    /// <summary>A level of the game that has a number («exanima02»).</summary>
    Level,
    /// <summary>A movement of the project's own (<see cref="LevelRef"/>: its number and name; <see cref="Motions.OwnMotion"/>).</summary>
    Motion,
}

/// <param name="Unit">«м», «%», «с».</param>
/// <param name="ForLevel">So many of the last choices are only for events of a level.</param>
public sealed record AbilityParam(string Key, string Title, AbilityField Field = AbilityField.Number, string Unit = "", float Min = 0, float Max = 100, float Default = 0,
    float Step = 1, IReadOnlyList<string>? Choices = null, string Help = "", string DefaultText = "", int ForLevel = 0);

/// <summary>One step as the module of the game reads it (src/Eck.Runtime/eck_abilities.c).</summary>
public readonly record struct AbilityStep(int Op, int Who = 0, float A = 0, float B = 0, float C = 0, float D = 0, float E = 0, float F = 0, string? Text = null);

/// <summary>A kind of block: the words of the user and the step it becomes.</summary>
/// <param name="OnWhom">It has «на кого»: the one who uses the ability or the target.</param>
public sealed record AbilityBlock(string Key, AbilityGroup Group, string Title, string Help, bool OnWhom, IReadOnlyList<AbilityParam> Params, Func<AbilityNode, AbilityStep> Make)
{
    /// <summary>The words on its two ways out: «да» and «нет», or null — one way out.</summary>
    public (string Yes, string No)? Ways { get; init; }

    /// <summary>It speaks of what stands in a level: only for the events of a level (0.9.53).</summary>
    public bool OfLevel { get; init; }

    public AbilityParam? Param(string key) => Params.FirstOrDefault(p => p.Key == key);
}

/// <summary>
/// The blocks the abilities of a project are built of (ТЗ §8.3). Every one is a function of the game's own code called by the kit's module, and each
/// was seen to work in the game (research/evidence/abilities_report.md).
/// </summary>
public static class AbilityBlocks
{
    public const string Target = "target", Self = "self", Slow = "slow", Weather = "weather", Hour = "hour";

    /// <summary>What the block «Погода» can bring: clouds, rain, how far one sees through the fog (metres), wind.</summary>
    public static readonly (string Name, float Clouds, float Rain, float Fog, float Wind)[] Weathers =
        [("ясно", 0.2f, 0, 450, 0.3f), ("облачно", 0.55f, 0, 350, 0.4f), ("пасмурно", 0.95f, 0, 200, 0.5f), ("дождь", 0.8f, 0.55f, 170, 0.5f), ("гроза", 1, 1, 110, 0.9f), ("туман", 0.6f, 0, 45, 0.1f)];

    private static AbilityParam Percent(string key, string title, float def, string help = "", float max = 100) => new(key, title, Unit: "%", Max: max, Default: def, Step: 5, Help: help);

    private static AbilityParam Metres(string key, string title, float def, float max, string help = "") => new(key, title, Unit: "м", Min: 0.5f, Max: max, Default: def, Step: 0.5f, Help: help);

    /// <summary>How the hands move while the ability is made ready: the number in the game's motions and what is seen.</summary>
    public static IReadOnlyList<(int Motion, string Title, float Seconds)> Hands { get; } =
    [
        (0, "не двигаются", 0), (34, "бросает вперёд, как «Болт»", 1.6f), (35, "держит обе перед собой, как «Барьер»", 0), (36, "вскидывает обе, как «Пузырь»", 0.9f),
        (37, "поднимает одну вверх, как «Удары»", 0.8f), (38, "вытягивает одну вперёд", 0), (39, "проводит рукой в сторону", 1.6f), (40, "разводит широко и медленно", 3.4f),
        (41, "складывает над головой, долго", 4),
    ];

    /// <summary>The ready actions of the talks that make sense for an ability (the others speak of topics and lines): there they are about the player.</summary>
    public static IReadOnlyList<Talk.TalkScript> Scripts { get; } =
        new[]
        {
            ("join", "Становится его спутником: идёт следом, дерётся на его стороне."), ("wait", "Спутник останавливается и ждёт."), ("follow", "Спутник, который ждал, идёт дальше."),
            ("part", "Спутник уходит своей дорогой."), ("attack", "Становится врагом того, кто применил."), ("wary", "Держится настороже, не нападает."),
            ("truce", "Вражда, которая началась с удара или способности, кончается. Существ, злых по своей природе, не мирит."), ("calm", "Тревога о нём падает на столько."),
            ("alarm", "Тревога о нём растёт на столько: от 10 — насторожится, больше — может напасть."),
        }.Select(s => Talk.TalkScripts.Actions.First(a => a.Key == s.Item1) with { Title = s.Item1 == "join" ? "Становится спутником" : Talk.TalkScripts.Actions.First(a => a.Key == s.Item1).Title, Help = s.Item2 }).ToList();

    public static IReadOnlyList<AbilityBlock> All { get; } =
    [
        // --- asks
        new(Target, AbilityGroup.Ask, "Найти цель", "Кто станет целью для следующих блоков. Игра даёт только тех, кого персонаж видит или замечает.", false,
            [
                new("whom", "Кто", AbilityField.Choice, Choices: ["ближайший враг", "ближайший к курсору", "ближайший, кто угодно", "сам"]),
                Metres("range", "Не дальше", 8, 40), Metres("around", "От курсора не дальше", 2.5f, 10, "Только для «ближайший к курсору»."),
            ], n => new(1, 0, n.Int("whom") switch { 0 => 1, 1 => 0, var k => k }, n["range"] * 100, n["around"] * 100)) { Ways = ("есть", "нет никого") },
        new("near", AbilityGroup.Ask, "Цель близко", "Далеко ли до цели.", false, [Metres("range", "Ближе", 2, 40)], n => new(2, 0, n["range"] * 100)) { Ways = ("да", "нет") },
        new("health", AbilityGroup.Ask, "Мало здоровья", "Сколько здоровья осталось.", true, [Percent("under", "Меньше", 50)], n => new(3, n.Who, n["under"])) { Ways = ("да", "нет") },
        new("focus", AbilityGroup.Ask, "Хватает фокуса", "Сколько фокуса у того, кто применяет.", false, [Percent("over", "Не меньше", 30)], n => new(4, 0, n["over"])) { Ways = ("да", "нет") },
        new("down", AbilityGroup.Ask, "Лежит", "Сбит с ног.", true, [], n => new(5, n.Who)) { Ways = ("да", "нет") },
        new("enemy", AbilityGroup.Ask, "Цель — враг", "Кто-то из двоих не любит другого.", false, [], _ => new(6)) { Ways = ("да", "нет") },
        new("armed", AbilityGroup.Ask, "В руке оружие", "У того, кто применяет.", false, [], _ => new(8)) { Ways = ("да", "нет") },
        new("chance", AbilityGroup.Ask, "Случай", "Повезёт или нет.", false, [Percent("percent", "Удача", 50)], n => new(7, 0, n["percent"])) { Ways = ("повезло", "нет") },

        new("pick", AbilityGroup.Ask, "Существо уровня", "Выбирает существо этого уровня целью для следующих блоков.", false, [new("who", "Кто", AbilityField.Creature)],
            n => Of(9, LevelRef.Of(n.Text("who")).Id)) { Ways = ("живо", "мертво"), OfLevel = true },
        new("switched", AbilityGroup.Ask, "Открыто, включено", "Дверь или решётка открыта; рычаг во «вкл»; на плиту наступили.", false, [new("what", "Что", AbilityField.Thing)],
            n => Of(10, LevelRef.Of(n.Text("what")).Id)) { Ways = ("да", "нет"), OfLevel = true },
        new("has", AbilityGroup.Ask, "Есть вещь", "Лежит ли она в сумке — или в сумке внутри неё.", false, [new("what", "Что", AbilityField.Item)], n => Of(11, LevelRef.Of(n.Text("what")).Id)) { Ways = ("есть", "нет") },

        // --- acts
        new("hurt", AbilityGroup.Act, "Урон", "Доли от полной полосы того, кого бьёт. У существ, у которых здоровье не считается отдельно, обе доли снимаются с сил.", true,
            [
                Percent("strength", "Силы (жёлтая)", 20, "Без сил падает без чувств."), Percent("health", "Здоровье (красная)", 10),
                new("kill", "Насмерть", AbilityField.Choice, Choices: ["может убить", "только лишает чувств"]),
            ], n => new(22, n.Who, n["strength"], n["health"], n.Int("kill") == 0 ? 1 : 0)),
        new("heal", AbilityGroup.Act, "Лечение", "Доли от полной полосы.", true, [Percent("health", "Здоровье (красная)", 25), Percent("strength", "Силы (жёлтая)", 25)],
            n => new(23, n.Who, n["health"], n["strength"])),
        new("focusadd", AbilityGroup.Act, "Фокус", "Прибавить или отнять.", true, [new("percent", "Изменить на", Unit: "%", Min: -100, Max: 100, Default: 20, Step: 5)], n => new(24, n.Who, n["percent"])),
        new("push", AbilityGroup.Act, "Толчок", "Отшатнётся на шаг: полный толчок — около 70 см у человека.", true,
            [Percent("force", "Сила", 100), new("way", "Куда", AbilityField.Choice, Choices: ["от себя", "к себе"])], n => new(20, n.Who, n.Int("way") == 0 ? n["force"] : -n["force"])),
        new("knock", AbilityGroup.Act, "Сбить с ног", "Отлетает и падает, крича: человек — на два-три метра. Не чаще раза в полсекунды.", true, [Percent("strength", "Отнимает сил", 10)],
            n => new(21, n.Who, n["strength"])),
        new("bolt", AbilityGroup.Act, "Снаряд силы", "Летит туда, куда смотрит персонаж; рука бросает его сама. Толкает людей и вещи.", false,
            [
                new("life", "Летит", Unit: "с", Min: 0.2f, Max: 5, Default: 1, Step: 0.2f, Help: "У «Болта» игры — 1."),
                new("people", "Толкает людей", Unit: "×", Min: 0, Max: 10, Default: 1, Step: 0.5f), new("things", "Толкает вещи", Unit: "×", Min: 0, Max: 10, Default: 1, Step: 0.5f),
                new("tight", "Кучность", Unit: "×", Min: 0.1f, Max: 5, Default: 1, Step: 0.1f, Help: "Меньше — рассыпается веером."),
                new("slow", "Тормозит", Unit: "%", Min: 0, Max: 15, Default: 1, Step: 1, Help: "Сколько скорости теряет за шаг мира: от 10 повисает облаком."),
            ], n => new(25, 0, n["life"], 80 * n["tight"], 0.5f * n["people"], 1 - n["slow"] / 100, 0.5f * n["things"], 0.01f)),
        new("power", AbilityGroup.Act, "Сила игры", "Любая из 33 сил игры — без её стоимости. Длительную второй такой блок заканчивает.", false,
            [new("power", "Сила", AbilityField.Power, Default: 0x201)], n => new(26, 0, (uint)n["power"] & 0xFFFF, (uint)n["power"] >> 16)),
        new("dash", AbilityGroup.Act, "Рывок к цели", "Оказывается рядом с целью в тот же миг — там, где есть место.", false,
            [new("gap", "Встаёт в", Unit: "м", Min: 0.8f, Max: 5, Default: 1.1f, Step: 0.1f, Help: "Расстояние до цели.")], n => new(30, 0, n["gap"] * 100)),
        new("boost", AbilityGroup.Act, "Усиление", "Меняет одно число тела на время, потом возвращает.", true,
            [
                new("what", "Что", AbilityField.Choice, Choices: ["скорость", "быстрота ударов", "сила рук", "твёрдость тела"]),
                new("times", "Во сколько раз", Unit: "×", Min: 0.3f, Max: 3, Default: 1.5f, Step: 0.1f), new("seconds", "На", Unit: "с", Min: 1, Max: 300, Default: 10, Step: 1),
            ], n => new(33, n.Who, n.Int("what"), n["times"], n["seconds"])),
        new(Slow, AbilityGroup.Act, "Замедлить время", "Всё вокруг идёт медленнее, и сам персонаж тоже: видно каждый удар и есть время ответить. Дайте ему заодно «Усиление» — и он быстрее остальных. Начинается и кончается плавно.", false,
            [
                new("times", "Медленнее", Unit: "×", Min: 1.5f, Max: 10, Default: 3, Step: 0.5f, Help: "3 — втрое."),
                new("seconds", "На", Unit: "с", Min: 1, Max: 60, Default: 6, Step: 1, Help: "Ваших секунд. «Усиление» и «Подождать» считают время игры: их 2 с при «втрое» — это 6 ваших."),
                new("look", "Вид", AbilityField.Choice, Choices: ["стучит сердце, края экрана краснеют", "как обычно"], Help: "Сердце — как в игре при тяжёлой ране."),
            ], n => new(57, 0, n["times"], n["seconds"], n.Int("look") == 0 ? 1 : 0)),
        new(Weather, AbilityGroup.Act, "Погода", "Меняется над всем уровнем. Только там, где есть небо: «Сцена → Небо и погода…».", false,
            [
                new("what", "Какая", AbilityField.Choice, Choices: Weathers.Select(w => w.Name).ToList()),
                new("seconds", "Приходит за", Unit: "с", Min: 0, Max: 600, Default: 10, Step: 5, Help: "0 — сразу. Дождь в игре начинается и кончается за десять секунд сам."),
            ], n => Weathers[Math.Clamp(n.Int("what"), 0, Weathers.Length - 1)] is var w ? new(58, 0, w.Clouds, w.Rain, w.Fog, w.Wind, n["seconds"]) : throw new InvalidOperationException()),
        new(Hour, AbilityGroup.Act, "Время суток", "Солнце уходит туда, где оно в этот час. Только там, где есть небо: «Сцена → Небо и погода…».", false,
            [
                new("hour", "Который час", Unit: "ч", Min: 0, Max: 23.5f, Default: 20, Step: 0.5f), new("seconds", "Наступает за", Unit: "с", Min: 0, Max: 600, Default: 10, Step: 5, Help: "0 — сразу."),
            ], n => new(59, 0, n["hour"] / 24, n["seconds"])),
        new("hands", AbilityGroup.Act, "Движение рук", "Ещё одно движение посреди способности.", true,
            [new("motion", "Руки", AbilityField.Choice, Choices: Hands.Skip(1).Select(h => h.Title).ToList())], n => new(31, n.Who, Hands[Math.Clamp(n.Int("motion") + 1, 1, Hands.Count - 1)].Motion)),
        new(Motions.MotionEdits.Block, AbilityGroup.Act, "Своё движение",
            "Двигается так, как вы сделали в Блендере или взяли с Mixamo. Кого заденет рука или нога, которая бьёт, — для каждого свой путь «задел», и цель в нём — он. «Закончил» — когда движение прошло; если его сбили — нет.",
            true, [new(Motions.MotionEdits.Param, "Движение", AbilityField.Motion), new("speed", "Быстрота", Unit: "%", Min: 30, Max: 300, Default: 100, Step: 10, Help: "100 — как в файле."),
                new("mirror", "Сторона", AbilityField.Choice, Choices: ["как в файле", "зеркально", "по клавише: A — как в файле, D — зеркально"], Help: "Зеркально — левой вместо правой. «По клавише» — для переката лёжа.")],
            n => Of(Motions.MotionEdits.Op, LevelRef.Of(n.Text(Motions.MotionEdits.Param)).Id) with { Who = n.Who, C = n["speed"], D = n.Int("mirror") }) { Ways = ("закончил", "задел") },
        new(Motions.MotionEdits.GuardBlock, AbilityGroup.Act, "Закрыться руками",
            "Держит руки перед собой, как в движении, пока идёт чужой удар; ноги свободны. Удар по нему слабее. Только для способности «сама, когда бьют».", false,
            [
                new(Motions.MotionEdits.Param, "Движение", AbilityField.Motion), Percent("fists", "Проходит от кулака и ноги", 25, "Сколько удара доходит, хотя руки закрыты."), Percent("weapons", "Проходит от оружия", 60),
            ], n => Of(Motions.MotionEdits.GuardOp, LevelRef.Of(n.Text(Motions.MotionEdits.Param)).Id) with { C = n["fists"], D = n["weapons"] }),
        new("scream", AbilityGroup.Act, "Вскрик", "Кричит своим голосом, как от удара.", true, [Percent("loud", "Громкость", 80)], n => new(32, n.Who, 2, n["loud"] / 100, 1)),
        new("sound", AbilityGroup.Act, "Звук", "Звук игры там, где стоит тот, на кого.", true,
            [new("sound", "Звук", AbilityField.Sound, DefaultText: "thmfrc_blt"), Percent("loud", "Громкость", 100), new("pitch", "Высота", Unit: "×", Min: 0.3f, Max: 3, Default: 1, Step: 0.1f)],
            n => new(27, n.Who, n["loud"] / 100, n["pitch"], Text: n.Text("sound"))),
        new("text", AbilityGroup.Act, "Надпись", "Строка внизу экрана, как у рассказчика.", false,
            [new("text", "Слова", AbilityField.Text, DefaultText: "It works")], n => new(28, Text: n.Text("text"))),
        new("script", AbilityGroup.Act, "Отношения", "Как цель относится к тому, кто применил: станет спутником, врагом, помирится, успокоится. Без цели — о нём самом.", false,
            [new("script", "Действие", AbilityField.Script, DefaultText: Scripts[0].Make())], n => new(29, Text: n.Text("script"))),

        new("signal", AbilityGroup.Act, "Открыть, зажечь", "Сигнал двери, решётке или огню, как от рычага: дверь отпирается и открывается мотором (без мотора — только отпирается), огонь разгорается.", false,
            [new("what", "Что", AbilityField.Driven), new("way", "Сделать", AbilityField.Choice, Choices: ["открыть, зажечь", "закрыть, погасить", "наоборот"])],
            n => Of(34, LevelRef.Of(n.Text("what")).Id) with { C = n.Int("way") switch { 0 => 1, 1 => 0, _ => -1 } }) { OfLevel = true },
        new("lever", AbilityGroup.Act, "Перевести рычаг", "Ручка сама идёт к другому концу, и рычаг срабатывает, как от руки игрока. Пошлите к нему существо блоком «Цель идёт» — будет видно, кто его перевёл.", false,
            [new("what", "Какой", AbilityField.Lever), new("way", "Куда", AbilityField.Choice, Choices: ["во «вкл»", "в «выкл»", "в другую сторону"])],
            n => Of(55, LevelRef.Of(n.Text("what")).Id) with { C = n.Int("way") switch { 0 => 1, 1 => 0, _ => -1 } }) { OfLevel = true },
        new("trade", AbilityGroup.Act, "Открыть торговлю", "Открывается окно торговли цели, если она торгует («Торговля» в свойствах существа), стоит рядом и не дерётся. Торговца выбирает блок «Существо уровня».", false,
            [], _ => new(60, 1)) { OfLevel = true },
        new("spawn", AbilityGroup.Act, "Появляется", "Новое существо. Оно становится целью для следующих блоков: «Отношения» — и оно друг или враг.", false,
            [new("who", "Кто", AbilityField.Actor, DefaultText: "opponent01"), .. Where(4)], n => At(n, new(35, Text: n.Text("who")))) { OfLevel = true },
        new("item", AbilityGroup.Act, "Появляется вещь", "Падает на пол с высоты ладони. Вещь игры или своя вещь проекта.", false,
            [new("what", "Что", AbilityField.Item), .. Where(1.5f)], n => At(n, Of(52, LevelRef.Of(n.Text("what")).Id))),
        new("remove", AbilityGroup.Act, "Убрать вещь", "Вещь или обстановка уровня пропадает. То, что игрок уже взял, не убирает: для этого — «Забрать вещь».", false,
            [new("what", "Что", AbilityField.Object)], n => Of(53, LevelRef.Of(n.Text("what")).Id)) { OfLevel = true },
        new("give", AbilityGroup.Act, "Дать вещь", "Вещь оказывается в сумке игрока.", false, [new("what", "Что", AbilityField.Item)], n => Of(37, LevelRef.Of(n.Text("what")).Id)) { OfLevel = true },
        new("take", AbilityGroup.Act, "Забрать вещь", "Вещь пропадает из сумки игрока. Ту, что в руках или в сумке внутри сумки, не берёт. Есть ли она — спросит блок «Есть вещь».", false,
            [new("what", "Что", AbilityField.Item)], n => Of(38, LevelRef.Of(n.Text("what")).Id)) { OfLevel = true },
        new("move", AbilityGroup.Act, "Перенести", "Оказывается в другом месте уровня в тот же миг; место занято или в стене — встаёт рядом.", true, [new("where", "Куда", AbilityField.Place)],
            n => LevelPlace.Of(n.Text("where")) is { } at ? new(39, n.Who, C: at.X, D: at.Y, E: at.Z) : new(39, n.Who)) { OfLevel = true },
        new("go", AbilityGroup.Act, "Цель идёт", "Своими ногами, через комнаты и двери: незапертую откроет сама, запертую обойдёт. Увидит врага — дерётся, а потом идёт дальше. «Не дошла» — нет дороги, погибла или послана в другое место.", false,
            [
                new("to", "Куда", AbilityField.Choice, Choices: ["в место уровня", "к игроку", "к вещи, двери", "на своё место"], Help: "«Своё место» — где она стояла, когда игрок пришёл в уровень."),
                new("where", "Место", AbilityField.Place), new("what", "Что", AbilityField.Object),
                new("gait", "Как", AbilityField.Choice, Choices: ["шагом", "трусцой", "бегом"]),
                new("way", "По пути", AbilityField.Choice, Choices: ["дерётся с врагами", "никого не замечает"], Help: "«Никого не замечает» — бросит и начатый бой: так убегают. Дойдя, снова видит всех."),
                new("then", "Следующий блок", AbilityField.Choice, Choices: ["когда дойдёт", "сразу"]),
                new("after", "Дойдя", AbilityField.Choice, Choices: ["занимается своим", "остаётся там"]),
            ], Go) { Ways = ("дошла", "не дошла"), OfLevel = true },
        new("call", AbilityGroup.Act, "Другое событие", "Делается то, что описано в другом событии этого уровня, хотя само оно не случилось. Цель переходит к нему.", false,
            [new("which", "Какое", AbilityField.Rule)], n => Of(36, LevelRef.Of(n.Text("which")).Id)) { OfLevel = true },
        new("level", AbilityGroup.Act, "Перейти в уровень", "Как через выход: игрок оказывается у точки прибытия того уровня. Нет в нём прибытия отсюда — окажется в его начале координат.", false,
            [new("to", "Куда", AbilityField.Level), new("gate", "Проход", Max: 255, Help: "Номер прохода: у точки прибытия — тот же. Обычно 0.")],
            n => new(50, 0, Levels.TriggerTemplates.LocaleOfLevel(n.Text("to"))?.Id ?? 0, n["gate"])) { OfLevel = true },
        new("save", AbilityGroup.Act, "Сохранить игру", "Как контрольная точка. Ставьте последним: что идёт после, загруженное сохранение не доделает.", false, [], _ => new(51, Text: "CheckpointSave(1);")) { OfLevel = true },

        // --- the course
        new("wait", AbilityGroup.Flow, "Подождать", "Следующий блок — через столько.", false, [new("seconds", "Ждать", Unit: "с", Min: 0.1f, Max: 60, Default: 1, Step: 0.1f)], n => new(40, 0, n["seconds"])),
        new("repeat", AbilityGroup.Flow, "Повторить", "Столько раз в сумме пройти путь от блока, к которому ведёт «ещё раз».", false,
            [new("times", "Раз", Min: 2, Max: 50, Default: 3)], n => new(41, 0, n["times"])) { Ways = ("дальше", "ещё раз") },
    ];

    /// <summary>Where somebody or something appears.</summary>
    private static AbilityParam[] Where(float far) =>
    [
        new("at", "Где", AbilityField.Choice, Choices: ["впереди", "у цели", "в месте уровня"], ForLevel: 1), new("far", "Впереди, в", Unit: "м", Min: 1, Max: 20, Default: far, Step: 0.5f),
        new("where", "Место", AbilityField.Place),
    ];

    private static AbilityStep At(AbilityNode n, AbilityStep s) => n.Int("at") switch
    {
        1 => s with { F = -1 },
        2 when LevelPlace.Of(n.Text("where")) is { } at => s with { C = at.X, D = at.Y, E = at.Z },
        _ => s with { F = n["far"] * 100 },
    };

    /// <summary>The module's OP_GO: how, what is after it, the place (or the number of the thing as two halves), whereto.</summary>
    private static AbilityStep Go(AbilityNode n)
    {
        var s = new AbilityStep(54, 1, n.Int("gait"), n.Int("after") + 2 * n.Int("then") + 4 * n.Int("way"), F: n.Int("to"));
        uint thing = n.Int("to") == 2 ? LevelRef.Of(n.Text("what")).Id : 0;
        return n.Int("to") == 0 && LevelPlace.Of(n.Text("where")) is { } at ? s with { C = at.X, D = at.Y, E = at.Z } : s with { C = thing & 0xFFFF, D = thing >> 16 };
    }

    /// <summary>A number of 32 bits as two halves: a fraction does not hold them all.</summary>
    private static AbilityStep Of(int op, uint id) => new(op, 0, id & 0xFFFF, id >> 16);

    public static AbilityBlock? Find(string key) => All.FirstOrDefault(b => b.Key == key);

    /// <summary>What a node says under its title: «ближайший враг, 8 м». <paramref name="self"/> — <see cref="BlockScript.Self"/>.</summary>
    public static string Say(AbilityNode node, string self = "себя")
    {
        if (Find(node.Kind) is not { } block)
            return "неизвестный блок";
        var parts = new List<string>();
        if (block.OnWhom)
            parts.Add(node.OnTarget ? "цель" : self);
        foreach (var p in block.Params)
        {
            if (!Asked(node, p))
                continue;
            switch (p.Field)
            {
                case AbilityField.Choice when p.Key == "at" && node.Int("at") != 1 || node.Kind == "go" && (p.Key == "to" && node.Int("to") is 0 or 2 || p.Key is "then" or "after" or "way" && node.Int(p.Key) == 0):
                    // (how far, or the place itself, says it; what is as usual is not said)
                    break;
                case AbilityField.Choice when node.Kind == "go" && p.Key == "then":
                    parts.Add("дальше — сразу");
                    break;
                case AbilityField.Choice:
                    parts.Add(p.Choices![Math.Clamp(node.Int(p.Key), 0, p.Choices.Count - 1)]);
                    break;
                case AbilityField.Power:
                    parts.Add(PowerCatalog.Find((uint)node[p.Key])?.Russian ?? "?");
                    break;
                case AbilityField.Number:
                    if (node[p.Key] != p.Default || block.Params.Count <= 3 || p.Key == "far")
                        parts.Add($"{Lower(p.Title)} {Show(node[p.Key])}{(p.Unit is "" or "×" ? "" : " ")}{p.Unit}");
                    break;
                case AbilityField.Script:
                    parts.Add(node.Text(p.Key) is { Length: > 0 } s ? Lower(Talk.TalkScripts.Say(Scripts, s)) : "не выбрано");
                    break;
                case AbilityField.Creature:
                case AbilityField.Thing:
                case AbilityField.Driven:
                case AbilityField.Lever:
                case AbilityField.Object:
                case AbilityField.Item:
                case AbilityField.Rule:
                case AbilityField.Motion:
                    parts.Add(LevelRef.Of(node.Text(p.Key)) is { Id: > 0 } r ? $"«{r.Name}»" : "не выбрано");
                    break;
                case AbilityField.Level:
                    parts.Add(node.Text(p.Key) is { Length: > 0 } level ? level : "не выбрано");
                    break;
                case AbilityField.Place when LevelPlace.Of(node.Text(p.Key)) is { } at:
                    parts.Add(at.Name.StartsWith("точка", StringComparison.Ordinal) ? at.Name : $"у «{at.Name}»");
                    break;
                case AbilityField.Place:
                    parts.Add("не выбрано");
                    break;
                case AbilityField.Actor:
                    parts.Add($"«{LevelActor.Title(node.Text(p.Key))}»");
                    break;
                case AbilityField.Sound:
                    parts.Add($"«{AbilitySounds.Title(node.Text(p.Key))}»");
                    break;
                default:
                    parts.Add($"«{node.Text(p.Key)}»");
                    break;
            }
        }
        return string.Join(", ", parts);
    }

    /// <summary>Whether a parameter matters with what the others say now: what does not is not asked.</summary>
    public static bool Asked(AbilityNode node, AbilityParam p) => (node.Kind, p.Key) switch
    {
        (Target, "around") => node.Int("whom") == 1,
        (Target, "range") => node.Int("whom") != 3,
        ("spawn" or "item", "far") => node.Int("at") == 0,
        ("spawn" or "item", "where") => node.Int("at") == 2,
        ("go", "where") => node.Int("to") == 0,
        ("go", "what") => node.Int("to") == 2,
        _ => true,
    };

    public static string Show(float v) => v.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private static string Lower(string s) => s.Length > 1 && !char.IsUpper(s[1]) ? char.ToLower(s[0], CultureInfo.CurrentCulture) + s[1..] : s;
}
