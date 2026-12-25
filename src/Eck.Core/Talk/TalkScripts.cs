using System.Globalization;
using System.Text.RegularExpressions;

namespace Eck.Core.Talk;

/// <summary>What a ready action or condition asks for.</summary>
public enum TalkParam
{
    None,
    Number,
    /// <summary>A thing of objdb.rdb: its number, in the script hexadecimal.</summary>
    Thing,
    /// <summary>A topic of the same talk, by its name.</summary>
    Topic,
    /// <summary>A name of the talk's memory and a number: «Role.Name = 1».</summary>
    Memory,
    /// <summary>The number of a zone of the level (<c>ZoneID</c>) and the level's.</summary>
    Zone,
}

/// <summary>
/// A ready condition or action of a talk: the words of the user and the script of the game. Every script is one the game's own
/// talks have, or the same function with another number.
/// </summary>
/// <param name="Script">{0}, {1} — the parameters.</param>
public sealed record TalkScript(string Key, string Title, TalkParam Param, string Script, string Help, string Default = "", string Unit = "")
{
    private Regex? _pattern;

    /// <summary>The script with its parameters.</summary>
    public string Make(string value = "", string second = "") => string.Format(CultureInfo.InvariantCulture, Script.Replace("{", "{{").Replace("}", "}}")
        .Replace("{{0}}", "{0}").Replace("{{1}}", "{1}"), value, second);

    /// <summary>The parameters when a script is this one, null when it is another.</summary>
    public (string Value, string Second)? Match(string script)
    {
        _pattern ??= new Regex("^" + Regex.Replace(Regex.Escape(Flat(Script)), @"\\\{(\d)}", m => m.Groups[1].Value == "0" ? "(?<a>[^;]*?)" : "(?<b>[^;]*?)") + "$",
                               RegexOptions.CultureInvariant);
        var m = _pattern.Match(Flat(script));
        return m.Success ? (m.Groups["a"].Value.Trim(), m.Groups["b"].Value.Trim()) : null;
    }

    private static string Flat(string s) => Regex.Replace(s.Trim(), @"\s+", " ");
}

/// <summary>
/// The ready conditions and actions of the talk window. In a talk <c>Actor[0]</c> is the creature, <c>Actor[1]</c> — the player,
/// <c>Role</c> — the talk's own memory for this creature (research talk §4).
/// </summary>
public static class TalkScripts
{
    /// <summary>The companion of the game's own: roles Explorer both, Leader and Subordinate between them, activity 4 — follow (XA_Derrin).</summary>
    private const string Join = "Actor[0].AddRole($1F);\r\nActor[1].AddRole($1F);\r\nActor[0].AddRelation(Actor[1], $1E);\r\nActor[1].AddRelation(Actor[0], $1D);\r\nActor[0].Role($1F).Activity = 4;";

    public static IReadOnlyList<TalkScript> Actions { get; } =
    [
        new("join", "Идёт с игроком", TalkParam.None, Join,
            "Становится спутником, как Деррин: идёт следом, дерётся на вашей стороне, слушается «Жди здесь», «Иди за мной», «Покажи снаряжение»."),
        new("wait", "Ждёт на месте", TalkParam.None, "Actor[0].Role($1F).Activity = 2;", "Спутник останавливается и ждёт."),
        new("follow", "Снова идёт следом", TalkParam.None, "Actor[0].Role($1F).Activity = 4;", "Спутник, который ждал, идёт дальше."),
        new("part", "Уходит своей дорогой", TalkParam.None,
            "Actor[0].LeaveDialogue;\r\nActor[0].RemRelation(Actor[1], $1E);\r\nActor[1].RemRelation(Actor[0], $1D);\r\nActor[0].Role($1F).Activity = 1;\r\nActor[0].AddRelation(Actor[1], $28);",
            "Спутник больше не идёт с вами: бродит сам."),
        new("attack", "Нападает", TalkParam.None, "Actor[0].LeaveDialogue;\r\nActor[0].AddRelation(Actor[1], $27);", "Становится врагом игроку («Assailant», −100)."),
        new("wary", "Настораживается", TalkParam.None, "Actor[0].AddRelation(Actor[1], $25);", "Держится настороже («Wary»), не нападает."),
        new("truce", "Мирится", TalkParam.None, "Actor[0].RemRelation(Actor[1], $27);\r\nActor[0].AddRelation(Actor[1], $15);", "Перестаёт быть врагом («Truce»)."),
        new("trade", "Открывает торговлю", TalkParam.None, Trade.TradeEdits.Script, "Открывается окно торговли этого существа: купить, продать. Торговать оно должно уметь — «Торговля» в его свойствах."),
        new("inventory", "Показывает свои вещи", TalkParam.None, "Actor[0].ShowInventory;", "Открывается его сумка: можно взять и положить."),
        new("calm", "Успокаивается", TalkParam.Number, "Actor[0].AddConcern(Actor[1], -{0});", "Тревога о вас падает на столько.", "100"),
        new("alarm", "Тревожится", TalkParam.Number, "Actor[0].AddConcern(Actor[1], {0});", "Тревога о вас растёт на столько: от 10 — насторожится, больше — может напасть.", "10"),
        new("topic", "Потом заговорит о…", TalkParam.Topic, "ActivateTopic({0});", "Тема этого разговора ждёт своего часа (у неё должно стоять «ждёт вызова»)."),
        new("remember", "Запоминает", TalkParam.Memory, "Role.{0} = {1};", "Число в памяти разговора: его можно проверить в условии. Сохраняется с игрой."),
        new("save", "Игра сохраняется", TalkParam.None, "CheckpointSave(1);", "Контрольная точка (если игрок их не выключил)."),
        new("end", "Разговор кончается", TalkParam.None, "Actor[0].LeaveDialogue;", "Больше ничего не скажет."),
    ];

    public static IReadOnlyList<TalkScript> Conditions { get; } =
    [
        new("fresh", "Об этом ещё не говорили", TalkParam.Topic, "result = (TopicUsed({0}) = 0);", "Тема ещё ни разу не звучала с этим игроком."),
        new("used", "Об этом уже говорили", TalkParam.Topic, "result = TopicUsed({0});", "Тема уже звучала."),
        new("has", "У игрока есть вещь", TalkParam.Thing, "result = Actor[1].HasItem(${0});", "Вещь лежит в сумке игрока (так у игры узнают хозяина големы)."),
        new("memory", "В памяти", TalkParam.Memory, "result = (Role.{0} = {1});", "Число, которое записало «Запоминает»; сначала там 0."),
        new("hurt", "Игрок ранен: здоровья меньше", TalkParam.Number, "result = (Actor[1].Health < {0});", "Здоровье игрока, % (Деррин спрашивает так, когда меньше 40).", "40", "%"),
        new("selfhurt", "Сам ранен: здоровья меньше", TalkParam.Number, "result = (Actor[0].Health < {0});", "Здоровье того, кто говорит, %.", "40", "%"),
        new("trust", "Доверие больше", TalkParam.Number, "result = (Actor[0].Trust(Actor[1]) > {0});", "Как он относится к игроку, −100…100.", "50"),
        new("alone", "Не спутник", TalkParam.None, "result = ! Actor[0].HasRole($1F);", "Ещё не идёт ни с кем."),
        new("level", "Игрок в уровне", TalkParam.Number, "result = Actor[1].InLocale({0});", "Номер места: 2 — exanima01, 3 — exanima02 … 14 — крипта.", "2"),
    ];

    /// <summary>The ready action or condition a script is, null — a script of one's own.</summary>
    public static (TalkScript Kind, string Value, string Second)? Find(IEnumerable<TalkScript> among, string script)
    {
        foreach (var k in among)
            if (k.Match(script) is { } m)
                return (k, m.Value, m.Second);
        return null;
    }

    /// <summary>A script in the user's words: «Идёт с игроком», or its text.</summary>
    public static string Say(IEnumerable<TalkScript> among, string script, Func<uint, string>? thing = null)
    {
        if (script.Trim().Length == 0)
            return "";
        if (Find(among, script) is not { } f)
            return script.Replace("\r\n", " ").Trim();
        return f.Kind.Param switch
        {
            TalkParam.None => f.Kind.Title,
            TalkParam.Memory => $"{f.Kind.Title} {f.Value} = {f.Second}",
            TalkParam.Thing => $"{f.Kind.Title} {(uint.TryParse(f.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id) ? thing?.Invoke(id) ?? $"G{id}" : f.Value)}",
            TalkParam.Topic => $"{f.Kind.Title} «{f.Value}»",
            _ => $"{f.Kind.Title} {f.Value}{(f.Kind.Unit.Length > 0 ? " " + f.Kind.Unit : "")}",
        };
    }
}

/// <summary>What the game tells the creature about: the names of topics it looks for (research talk §5).</summary>
/// <param name="Name">The name in the game's code.</param>
/// <param name="Speaks">True — the topic is a talk that the event calls for (it waits for a call); false — it runs at once, without words.</param>
public sealed record TalkEvent(string Name, string Title, bool Speaks, string Help);

public static class TalkEvents
{
    public static IReadOnlyList<TalkEvent> All { get; } =
    [
        new("DamageTaken", "Игрока ранили у него на глазах", true, "Видит, как другой получил рану."),
        new("BadFall", "Игрок сильно упал", true, "Видит, как другой тяжело упал."),
        new("Awaken", "Игрок очнулся", true, "Видит, как другой пришёл в себя."),
        new("PowerUsed", "Игрок применил силу", true, "Видит, как другой применил силу: взрыв, болт, поток или барьер."),
        new("Aggressor", "На него напали", false, "Другой ударил его."),
        new("Engage", "Вступает в бой", false, "Решил драться с другим."),
        new("Intimidated", "Испугался", false, "Другой его напугал."),
        new("Threatened", "Ему угрожают", false, "Другой угрожает ему оружием."),
    ];

    public static TalkEvent? Find(string name) => All.FirstOrDefault(e => e.Name == name);
}
