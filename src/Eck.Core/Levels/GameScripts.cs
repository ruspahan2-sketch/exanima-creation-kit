using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Eck.Core.Levels;

/// <summary>
/// The words of the game's script language (module <c>RFG_Scripts</c>; <c>GAMEPLAY_LOGIC.md</c> §7.3). The names are
/// the ones the game's modules register (strings of <c>Exanima.exe</c> 0.9.5.2g: <c>FG_AIFunctions</c> at 0x328538…,
/// <c>RFG_Dialogue</c> at 0x324fb0 and 0x325458, the game's <c>GameEvent</c> at 0x3122f0, the save manager's
/// <c>CheckpointSave</c>) — VERIFIED as names; what each does beyond its name is in the document.
/// </summary>
public static class GameScriptWords
{
    /// <summary>Functions called without an object.</summary>
    public static readonly IReadOnlySet<string> Globals = new HashSet<string>(StringComparer.Ordinal)
    {
        "GameEvent", "CheckpointSave", "StartDialogue", "EndDialogue", "ChangeRole", "TopicUsed", "WorldTime",
        "ActivateTopic", "WitnessRole",
    };

    /// <summary>Methods and properties of <c>Actor</c> (the one the script runs for: who entered a trigger, who talks).</summary>
    public static readonly IReadOnlySet<string> Actor = new HashSet<string>(StringComparer.Ordinal)
    {
        "Role", "LeaveDialogue", "InZone", "ActivateTopicN", "ShowInventory", "ChangeRole", "Health", "LastEnc",
        "SkillTecs", "InLocale", "HasRole", "AddAction", "AddRole", "RemoveRole", "AddRelation", "RemRelation",
        "ActivateTopic", "Trust", "Concern", "AddConcern", "Awake", "HasItem",
        "Name", "ContextPhrase", "ContextObj", "Activity", "IdleActivity",
    };

    /// <summary>Objects a script names before a dot. <c>Role</c>'s members are not listed by the game's strings — not checked.</summary>
    public static readonly IReadOnlySet<string> Objects = new HashSet<string>(StringComparer.Ordinal) { "Actor", "Role" };
}

public enum ScriptProblemLevel
{
    Warning,
    Error,
}

/// <summary>Something wrong or doubtful in a script.</summary>
public sealed record ScriptProblem(ScriptProblemLevel Level, string Text);

/// <summary>
/// Checks a script the way the kit can without the game: only characters the game reads, brackets that close, the
/// end of the last statement, and the names of functions and of <c>Actor</c>'s members against
/// <see cref="GameScriptWords"/>. The game's own parser is not repeated; a script that passes may still do nothing.
/// </summary>
public static class ScriptCheck
{
    private static readonly Regex Calls = new(@"(?<![A-Za-z0-9_.\]$])([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex Members = new(@"(?<![A-Za-z0-9_])([A-Za-z_][A-Za-z0-9_]*)\s*(?:\[[^\]]*\])?\s*\.\s*([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant);

    public static List<ScriptProblem> Check(string? script)
    {
        var list = new List<ScriptProblem>();
        var s = (script ?? "").Trim();
        if (s.Length == 0)
            return list;
        var bad = s.Where(c => !Readable(c)).Distinct().ToList();
        if (bad.Count > 0)
            list.Add(new ScriptProblem(ScriptProblemLevel.Error,
                $"знаки, которых игра в скриптах не читает: {string.Join(" ", bad.Take(5).Select(c => $"«{c}»"))} — только латиница, цифры и знаки"));
        var stack = new Stack<char>();
        foreach (var c in s)
        {
            if (c is '(' or '[' or '{')
            {
                stack.Push(c);
            }
            else if (c is ')' or ']' or '}')
            {
                char open = c == ')' ? '(' : c == ']' ? '[' : '{';
                if (stack.Count == 0 || stack.Pop() != open)
                {
                    list.Add(new ScriptProblem(ScriptProblemLevel.Error, $"лишняя или не та скобка «{c}»"));
                    stack.Clear();
                    break;
                }
            }
        }
        if (stack.Count > 0)
            list.Add(new ScriptProblem(ScriptProblemLevel.Error, $"не закрыта скобка «{stack.Peek()}»"));
        if (s[^1] is not (';' or '}'))
            list.Add(new ScriptProblem(ScriptProblemLevel.Warning, "в конце нет «;»: игра читает оператор до «;» (так кончаются все скрипты игры)"));
        foreach (Match m in Calls.Matches(s))
        {
            var name = m.Groups[1].Value;
            if (!GameScriptWords.Globals.Contains(name) && !GameScriptWords.Objects.Contains(name))
                list.Add(new ScriptProblem(ScriptProblemLevel.Warning, $"функции «{name}» в игре нет (есть: {string.Join(", ", GameScriptWords.Globals.Order())})"));
        }
        foreach (Match m in Members.Matches(s))
        {
            var owner = m.Groups[1].Value;
            var member = m.Groups[2].Value;
            if (owner == "Actor" && !GameScriptWords.Actor.Contains(member))
                list.Add(new ScriptProblem(ScriptProblemLevel.Warning, $"у Actor нет «{member}» (есть: {string.Join(", ", GameScriptWords.Actor.Order())})"));
            else if (!GameScriptWords.Objects.Contains(owner) && !double.TryParse(owner, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                list.Add(new ScriptProblem(ScriptProblemLevel.Warning, $"объекта «{owner}» в скриптах игры нет (есть Actor и Role)"));
        }
        return list.DistinctBy(p => p.Text).ToList();
    }

    /// <summary>
    /// A character the game's scripts hold: printable ASCII, and line breaks and tabs (the roles' scripts in
    /// charroles.rdb are two lines: «Actor.Activity = Role.Activity;\r\nActor.IdleActivity = 6;»).
    /// </summary>
    public static bool Readable(char c) => c is >= ' ' and <= '~' or '\r' or '\n' or '\t';

    /// <summary>The problems as one line for a status bar; empty — none.</summary>
    public static string Describe(IEnumerable<ScriptProblem> problems) =>
        string.Join("; ", problems.Select(p => (p.Level == ScriptProblemLevel.Error ? "ошибка: " : "") + p.Text));
}

public enum ScriptParamKind
{
    /// <summary>Bare text of the script language: letters, digits, spaces, <c>_ . $ -</c>.</summary>
    Text,
    /// <summary>An integer.</summary>
    Number,
    /// <summary>Hexadecimal digits.</summary>
    Hex,
    /// <summary>One of <see cref="ScriptParam.Choices"/> (the text before « — » goes into the script).</summary>
    Choice,
    /// <summary>Any characters the game reads (the «own text» block).</summary>
    Raw,
}

/// <summary>A parameter of a block type.</summary>
public sealed record ScriptParam(string Name, string Title, ScriptParamKind Kind, string Default, IReadOnlyList<string>? Choices = null, string? Help = null)
{
    /// <summary>What goes into the script for a value (for a choice — its part before « — »).</summary>
    public string ValueOf(string? value)
    {
        var v = (value ?? "").Trim();
        if (Kind == ScriptParamKind.Choice)
        {
            int dash = v.IndexOf(" — ", StringComparison.Ordinal);
            return dash >= 0 ? v[..dash].Trim() : v;
        }
        return v;
    }

    /// <summary>Why a value does not fit; null — it fits.</summary>
    public string? Problem(string? value)
    {
        var v = ValueOf(value);
        switch (Kind)
        {
            case ScriptParamKind.Text:
                if (v.Length == 0)
                    return $"«{Title}»: пусто";
                return v.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or '$' or '-') ? null
                    : $"«{Title}»: только латинские буквы, цифры, пробел и _ . $ -";
            case ScriptParamKind.Number:
                return int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) ? null : $"«{Title}»: нужно целое число";
            case ScriptParamKind.Hex:
                return v.Length is > 0 and <= 8 && v.All(char.IsAsciiHexDigit) ? null : $"«{Title}»: нужно шестнадцатеричное число (0–9, A–F)";
            case ScriptParamKind.Choice:
                return Choices == null || Choices.Any(c => ValueOfChoice(c) == v) ? null : $"«{Title}»: выберите из списка";
            default:
                return v.All(ScriptCheck.Readable) ? null : $"«{Title}»: только латиница, цифры и знаки";
        }
    }

    private string ValueOfChoice(string choice) => ValueOf(choice);
}

/// <summary>
/// A type of block for «Собрать скрипт из блоков»: an action (one statement) or a condition (it guards the next
/// action: <c>?условие: действие;</c>). <see cref="Build"/> gets the values by parameter name and gives the statement
/// (with its «;») or, for a condition, the expression. <see cref="Parse"/> (optional) recognises one statement of an
/// existing script and gives the values back, so a script opens as blocks. Plugins add their own types (API 3).
/// </summary>
public sealed record ScriptBlockType(
    string Id,
    string Title,
    IReadOnlyList<ScriptParam> Params,
    Func<IReadOnlyDictionary<string, string>, string> Build,
    string Help,
    bool IsCondition = false,
    Func<string, IReadOnlyDictionary<string, string>?>? Parse = null)
{
    /// <summary>Who added the type: null — the kit; otherwise the plugin («Пример плагина 1.2.0»).</summary>
    public string? Source { get; init; }
    /// <summary>How sure the kit is of what the block does in the game (VERIFIED, PARTIALLY VERIFIED, UNKNOWN).</summary>
    public string Status { get; init; } = "UNKNOWN";
}

/// <summary>A block in a chain: its type and the values of its parameters.</summary>
public sealed class ScriptBlock
{
    public ScriptBlock(ScriptBlockType type, IReadOnlyDictionary<string, string>? values = null)
    {
        Type = type;
        foreach (var p in type.Params)
            Values[p.Name] = values != null && values.TryGetValue(p.Name, out var v) ? v : p.Default;
    }

    public ScriptBlockType Type { get; }
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>The values as the script gets them (choices cut to their value).</summary>
    public Dictionary<string, string> ScriptValues() =>
        Type.Params.ToDictionary(p => p.Name, p => p.ValueOf(Values.GetValueOrDefault(p.Name)), StringComparer.Ordinal);
}

/// <summary>The result of putting blocks together: the script and what is wrong (blocks by their number from 1).</summary>
public sealed record ScriptBuild(string Script, IReadOnlyList<ScriptProblem> Problems)
{
    public bool HasErrors => Problems.Any(p => p.Level == ScriptProblemLevel.Error);
}

/// <summary>The kit's block types and putting a chain of blocks together into a script of the game.</summary>
public static class ScriptBlocks
{
    private static readonly Regex Memory = new(@"^GameEvent\(C0([0-9A-Fa-f]{4})\);$", RegexOptions.CultureInvariant);
    private static readonly Regex Topic = new(@"^Actor\.ActivateTopicN\((-?\d+), (-?\d+), ([A-Za-z0-9 _.$-]+?)(, ZoneID)?\);$", RegexOptions.CultureInvariant);
    private static readonly Regex Activity = new(@"^Actor\.Activity = (\d+);$", RegexOptions.CultureInvariant);
    private static readonly Regex Witness = new(@"^WitnessRole\(([A-Za-z0-9 _.-]+), \$([0-9A-Fa-f]{1,8})\);$", RegexOptions.CultureInvariant);

    private static Func<string, IReadOnlyDictionary<string, string>?> One(string pattern, params string[] names)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);
        return s =>
        {
            var m = regex.Match(s);
            if (!m.Success)
                return null;
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length; i++)
                d[names[i]] = m.Groups[i + 1].Value;
            return d;
        };
    }

    private static readonly string[] YesNo = ["да — когда верно", "нет — когда неверно"];

    /// <summary>A parser of a condition «[!]Call(arg)»: the argument and «да»/«нет».</summary>
    private static Func<string, IReadOnlyDictionary<string, string>?> Condition(string call, string name)
    {
        var regex = new Regex($@"^(!?){call}\(([A-Za-z0-9 _.$-]+)\)$", RegexOptions.CultureInvariant);
        return s => regex.Match(s) is { Success: true } m
            ? new Dictionary<string, string> { [name] = m.Groups[2].Value, ["when"] = m.Groups[1].Value == "!" ? "нет" : "да" }
            : null;
    }

    private static string Not(IReadOnlyDictionary<string, string> v) => v.GetValueOrDefault("when") == "нет" ? "!" : "";

    private static readonly ScriptParam When = new("when", "Выполнять, когда", ScriptParamKind.Choice, YesNo[0], YesNo);

    /// <summary>Activities the game's roles set (charroles.rdb scripts «Actor.Activity = n;»).</summary>
    public static readonly IReadOnlyList<string> Activities =
    [
        "2 — стоит на месте (Activity Wait)",
        "3 — спит (Activity Sleep)",
        "7 — ходит дозором (Activity Patrol)",
        "5 — сторожит (Golem Sentry)",
        "1 — нападает (XA_Derrin_Assail)",
    ];

    /// <summary>The kit's own block types (in the order the window lists them).</summary>
    public static readonly IReadOnlyList<ScriptBlockType> BuiltIn =
    [
        new("memory", "Воспоминание (один раз)",
            [new ScriptParam("bit", "Бит", ScriptParamKind.Hex, "80", Help: "80, 100, 200 … 8000; биты 1–40 — воспоминания самой игры")],
            v => uint.Parse(v["bit"], NumberStyles.HexNumber, CultureInfo.InvariantCulture) is var bit && TriggerTemplates.IsMemoryBit(bit)
                ? TriggerTemplates.MemoryScript(bit)
                : throw new ArgumentException("бит воспоминания — одно из 1, 2, 4 … 8000 (модам — от 80)"),
            "GameEvent(C0xxxx): если у героя черта воспоминаний и этот бит ещё не стоял — надпись и рост характеристики, один раз за игру. Ставьте в зону «пока внутри» (как XAU_Memory игры).",
            Parse: s => Memory.Match(s) is { Success: true } m && TriggerTemplates.IsMemoryBit(uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                ? new Dictionary<string, string> { ["bit"] = uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString("X", CultureInfo.InvariantCulture) }
                : null) { Status = "VERIFIED" },
        new("checkpoint", "Сохранить игру", [], _ => "CheckpointSave(1);",
            "CheckpointSave(1): сохраняет игру, только для героя и только если в настройках игры включены контрольные точки.",
            Parse: s => s == "CheckpointSave(1);" ? new Dictionary<string, string>() : null) { Status = "VERIFIED" },
        new("topic", "Тема разговора",
            [
                new ScriptParam("name", "Тема", ScriptParamKind.Text, "Deeper", Help: "имя темы из диалогов игры (Deeper, Portals, Magic Lamps, Sewer Smell, Scary Lair)"),
                new ScriptParam("group", "Группа", ScriptParamKind.Number, "19"),
                new ScriptParam("type", "Вид", ScriptParamKind.Number, "7"),
                new ScriptParam("zone", "С номером зоны", ScriptParamKind.Choice, "нет — без ZoneID", ["нет — без ZoneID", "да — с ZoneID (как Magic Lamps)"]),
            ],
            v => $"Actor.ActivateTopicN({v["group"]}, {v["type"]}, {v["name"]}{(v["zone"] == "да" ? ", ZoneID" : "")});",
            "Actor.ActivateTopicN(19, 7, тема): открывает герою тему разговора — так зоны exanima01 и других уровней дают темы. Список тем диалогов не разобран: берите имена из игры.",
            Parse: s => Topic.Match(s) is { Success: true } m
                ? new Dictionary<string, string> { ["group"] = m.Groups[1].Value, ["type"] = m.Groups[2].Value, ["name"] = m.Groups[3].Value, ["zone"] = m.Groups[4].Success ? "да" : "нет" }
                : null) { Status = "PARTIALLY VERIFIED" },
        new("activity", "Занятие актёра",
            [new ScriptParam("value", "Занятие", ScriptParamKind.Choice, Activities[0], Activities)],
            v => $"Actor.Activity = {v["value"]};",
            "Actor.Activity = n: так роли игры задают занятие существа (числа — из скриптов charroles.rdb). Что оно делает из триггера (актёр — вошедший) — не проверено.",
            Parse: s => Activity.Match(s) is { Success: true } m ? new Dictionary<string, string> { ["value"] = m.Groups[1].Value } : null) { Status = "PARTIALLY VERIFIED" },
        new("addRole", "Дать роль", [new ScriptParam("role", "Роль", ScriptParamKind.Text, "Operative", Help: "имя или номер роли charroles.rdb")],
            v => $"Actor.AddRole({v["role"]});",
            "Actor.AddRole(роль): даёт актёру роль (отношения к другим, занятие). Имя или номер — как ждёт игра, не проверено.",
            Parse: One(@"^Actor\.AddRole\(([A-Za-z0-9 _.$-]+)\);$", "role")) { Status = "PARTIALLY VERIFIED" },
        new("removeRole", "Снять роль", [new ScriptParam("role", "Роль", ScriptParamKind.Text, "Operative")],
            v => $"Actor.RemoveRole({v["role"]});",
            "Actor.RemoveRole(роль): снимает роль.",
            Parse: One(@"^Actor\.RemoveRole\(([A-Za-z0-9 _.$-]+)\);$", "role")) { Status = "PARTIALLY VERIFIED" },
        new("witness", "Свидетелям — роль",
            [new ScriptParam("role", "Роль", ScriptParamKind.Text, "Operative"), new ScriptParam("flag", "Флаг", ScriptParamKind.Hex, "E1D1")],
            v => $"WitnessRole({v["role"]}, ${v["flag"]});",
            "WitnessRole(роль, $флаг): всем, кто видит актёра в радиусе, — роль или флаг (так пьедестал exanima67).",
            Parse: s => Witness.Match(s) is { Success: true } m ? new Dictionary<string, string> { ["role"] = m.Groups[1].Value, ["flag"] = m.Groups[2].Value } : null)
            { Status = "PARTIALLY VERIFIED" },
        new("hasItem", "Если у актёра есть предмет",
            [new ScriptParam("item", "Предмет", ScriptParamKind.Text, "Key01", Help: "как игра называет предмет — не проверено"), When],
            v => $"{Not(v)}Actor.HasItem({v["item"]})",
            "Условие: следующий блок выполняется, только если у актёра есть предмет. Как игра называет предмет в скрипте — не проверено.",
            IsCondition: true, Parse: Condition(@"Actor\.HasItem", "item")) { Status = "PARTIALLY VERIFIED" },
        new("hasRole", "Если у актёра роль",
            [new ScriptParam("role", "Роль", ScriptParamKind.Text, "Operative"), When],
            v => $"{Not(v)}Actor.HasRole({v["role"]})",
            "Условие: следующий блок выполняется, только если у актёра есть роль.",
            IsCondition: true, Parse: Condition(@"Actor\.HasRole", "role")) { Status = "PARTIALLY VERIFIED" },
        new("topicUsed", "Если тема уже была",
            [new ScriptParam("name", "Тема", ScriptParamKind.Text, "Deeper"), When],
            v => $"{Not(v)}TopicUsed({v["name"]})",
            "Условие: следующий блок выполняется, только если тема разговора уже звучала.",
            IsCondition: true, Parse: Condition("TopicUsed", "name")) { Status = "PARTIALLY VERIFIED" },
        new("raw", "Свой текст", [new ScriptParam("text", "Текст", ScriptParamKind.Raw, "CheckpointSave(1);")],
            v => v["text"],
            "Любой оператор языка игры как есть — комплект проверит только знаки, скобки и имена функций.",
            Parse: s => new Dictionary<string, string> { ["text"] = s }) { Status = "UNKNOWN" },
    ];

    /// <summary>The «own text» type (the last one: it takes any statement).</summary>
    public static ScriptBlockType Raw => BuiltIn[^1];

    /// <summary>
    /// The blocks of a script: statements split at «;» outside brackets, each taken by the first type whose
    /// <see cref="ScriptBlockType.Parse"/> knows it (the kit's types first, then the plugins', «Свой текст» last). A
    /// statement «?условие & условие: действие;» becomes its condition blocks and its action when every condition is
    /// known; a script with braces or line breaks becomes one «Свой текст» block (so it comes back as it was).
    /// </summary>
    public static List<ScriptBlock> Split(string? script, IEnumerable<ScriptBlockType>? extra = null)
    {
        var list = new List<ScriptBlock>();
        var s = (script ?? "").Trim();
        if (s.Length == 0)
            return list;
        var types = BuiltIn.Where(t => t != Raw).Concat(extra ?? []).ToList();
        if (s.Contains('{') || s.Contains('\n') || s.Contains('\r'))
        {
            list.Add(new ScriptBlock(Raw, new Dictionary<string, string> { ["text"] = s }));
            return list;
        }
        foreach (var statement in Statements(s))
        {
            if (statement.StartsWith('?'))
                list.AddRange(Guarded(statement, types) ?? [new ScriptBlock(Raw, new Dictionary<string, string> { ["text"] = statement })]);
            else
                list.Add(Recognise(statement, types.Where(t => !t.IsCondition)) ?? new ScriptBlock(Raw, new Dictionary<string, string> { ["text"] = statement }));
        }
        return list;
    }

    /// <summary>«?усл & усл: действие;» as condition blocks and the action's block; null — a part is not known.</summary>
    private static List<ScriptBlock>? Guarded(string statement, List<ScriptBlockType> types)
    {
        int colon = TopLevel(statement, ':').FirstOrDefault(-1);
        if (colon < 0)
            return null;
        var condText = statement[1..colon];
        var cuts = TopLevel(condText, '&').Append(condText.Length).ToList();
        var blocks = new List<ScriptBlock>();
        int from = 0;
        foreach (var cut in cuts)
        {
            var cond = condText[from..cut].Trim();
            from = cut + 1;
            if (Recognise(cond, types.Where(t => t.IsCondition)) is not { } c)
                return null;
            blocks.Add(c);
        }
        var action = statement[(colon + 1)..].Trim();
        blocks.Add(Recognise(action, types.Where(t => !t.IsCondition)) ?? new ScriptBlock(Raw, new Dictionary<string, string> { ["text"] = action }));
        return Build(blocks).Script == statement ? blocks : null;
    }

    /// <summary>Positions of a character outside brackets.</summary>
    private static IEnumerable<int> TopLevel(string text, char what)
    {
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
                depth = Math.Max(0, depth - 1);
            else if (c == what && depth == 0)
                yield return i;
        }
    }

    /// <summary>The first type whose parser knows the text and gives it back unchanged; null — none.</summary>
    private static ScriptBlock? Recognise(string text, IEnumerable<ScriptBlockType> types)
    {
        foreach (var type in types.Where(t => t.Parse != null))
        {
            IReadOnlyDictionary<string, string>? values;
            try
            {
                values = type.Parse!(text);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or InvalidOperationException or KeyNotFoundException)
            {
                values = null;
            }
            if (values == null)
                continue;
            var candidate = new ScriptBlock(type, values);
            foreach (var p in type.Params.Where(p => p.Kind == ScriptParamKind.Choice && p.Choices != null))
            {
                var stored = candidate.Values[p.Name];
                candidate.Values[p.Name] = p.Choices!.FirstOrDefault(c => p.ValueOf(c) == stored) ?? stored;
            }
            // a block counts only when it gives the text back unchanged
            string back;
            try
            {
                back = type.IsCondition ? type.Build(candidate.ScriptValues()).Trim() : Build([candidate]).Script;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or KeyNotFoundException or InvalidOperationException)
            {
                continue;
            }
            if (back == text && type.Params.All(p => p.Problem(candidate.Values.GetValueOrDefault(p.Name)) == null))
                return candidate;
        }
        return null;
    }

    /// <summary>The statements of a script (each with its «;»), split outside brackets.</summary>
    public static List<string> Statements(string script)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        int depth = 0;
        foreach (var c in script)
        {
            sb.Append(c);
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
                depth = Math.Max(0, depth - 1);
            else if (c == ';' && depth == 0)
            {
                var st = sb.ToString().Trim();
                if (st.Length > 0)
                    list.Add(st);
                sb.Clear();
            }
        }
        var rest = sb.ToString().Trim();
        if (rest.Length > 0)
            list.Add(rest);
        return list;
    }

    /// <summary>
    /// Puts blocks together: each action is a statement; conditions before an action guard it
    /// (<c>?a &amp; b: действие;</c>); statements are joined by a space. Problems name the block by its number.
    /// </summary>
    public static ScriptBuild Build(IReadOnlyList<ScriptBlock> blocks)
    {
        var problems = new List<ScriptProblem>();
        var parts = new List<string>();
        var pending = new List<string>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var bad = block.Type.Params.Select(p => p.Problem(block.Values.GetValueOrDefault(p.Name))).Where(x => x != null).ToList();
            if (bad.Count > 0)
            {
                problems.AddRange(bad.Select(b => new ScriptProblem(ScriptProblemLevel.Error, $"блок {i + 1} «{block.Type.Title}»: {b}")));
                continue;
            }
            string text;
            try
            {
                text = block.Type.Build(block.ScriptValues()).Trim();
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or KeyNotFoundException or InvalidOperationException)
            {
                problems.Add(new ScriptProblem(ScriptProblemLevel.Error, $"блок {i + 1} «{block.Type.Title}» не собрался: {ex.Message}"));
                continue;
            }
            if (text.Length == 0)
            {
                problems.Add(new ScriptProblem(ScriptProblemLevel.Warning, $"блок {i + 1} «{block.Type.Title}» пустой — в скрипт не вошёл"));
                continue;
            }
            if (block.Type.IsCondition)
            {
                pending.Add(text);
                continue;
            }
            if (text.Length > 0 && text[^1] is not (';' or '}'))
                text += ";";
            parts.Add(pending.Count > 0 ? $"?{string.Join(" & ", pending)}: {text}" : text);
            pending.Clear();
        }
        if (pending.Count > 0)
            problems.Add(new ScriptProblem(ScriptProblemLevel.Warning, "условие в конце ничего не охраняет — после него нужен блок-действие; в скрипт оно не вошло"));
        var script = string.Join(" ", parts);
        problems.AddRange(ScriptCheck.Check(script));
        return new ScriptBuild(script, problems);
    }
}
