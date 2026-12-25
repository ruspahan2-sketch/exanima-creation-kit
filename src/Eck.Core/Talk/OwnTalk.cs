using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Talk;

/// <summary>
/// A talk of the project's own: a role of its own number that a creature gets (<c>talks/&lt;number&gt;.json</c>, one file each, so that
/// two people can write two talks). In the game it is a role record of charroles.rdb with one entry about the other side.
/// </summary>
public sealed class OwnTalk
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    /// <summary>The role's number in charroles.rdb.</summary>
    public uint Id { get; set; }
    /// <summary>What the editor calls it.</summary>
    public string Name { get; set; } = "";
    /// <summary>Whom it is with: a role (7 — the player, 0 — anyone).</summary>
    public uint With { get; set; } = CharacterRoles.PlayerRole;
    /// <summary>What the creature thinks of the other: −100…100; null — by its other roles.</summary>
    public int? Feeling { get; set; }
    /// <summary>The topic the creature begins with when it first sees the other (null — it does not).</summary>
    public string? Greeting { get; set; }
    /// <summary>What the script keeps for each creature: Role.Name.</summary>
    public List<string> Variables { get; set; } = [];
    public List<TalkTopic> Topics { get; set; } = [];

    [JsonIgnore]
    public string FileName => $"{Id}.json";

    /// <summary>How many lines were put after the ones they follow when the file was read (<see cref="TalkOrder.Straighten(OwnTalk)"/>).</summary>
    [JsonIgnore]
    public int Straightened { get; set; }

    /// <summary>Whether another topic goes on with this one (then the player cannot begin with it: FUN_1001c1300).</summary>
    public bool IsLinkedIn(int topic) => Topics.Any(t => t.LinkedTopics.Contains(topic));

    /// <summary>The names scripts keep in the talk's memory (<c>Role.Name</c>): given ones first, then those the scripts use.</summary>
    public List<string> Memory()
    {
        var used = Topics.SelectMany(t => t.AllLines()).SelectMany(l => new[] { l.If, l.Do })
            .SelectMany(s => System.Text.RegularExpressions.Regex.Matches(s, @"(?<![A-Za-z0-9_.\]])Role\.([A-Za-z_][A-Za-z0-9_]*)").Select(m => m.Groups[1].Value));
        return Variables.Concat(used).Distinct(StringComparer.Ordinal).ToList();
    }

    public OwnTalk Clone() => new()
    {
        Id = Id, Name = Name, With = With, Feeling = Feeling, Greeting = Greeting, Variables = [.. Variables], Topics = Topics.Select(t => t.Clone()).ToList(),
    };

    /// <summary>The role's record as the game keeps it.</summary>
    public RoleRecord ToRole()
    {
        var entry = new RoleRelationEntry
        {
            Target = With,
            Talk = new TalkGraph { Target = With, Actors = TalkGraph.TwoActors(), Topics = Topics.Select(t => t.Clone()).ToList() },
        };
        // the game's own topics that begin with the player's words have the same mark as those the creature begins; it changes nothing
        // for them (a line of the player's is never said by itself), and all of them have it
        for (int i = 0; i < Topics.Count; i++)
            if (Topics[i].Kind == TalkTopicKind.Open && !IsLinkedIn(i) && Topics[i].Lines.All(l => l.Texts.All(x => x.Who == 2)))
                entry.Talk.Topics[i].Flags |= TalkTopic.CreatureStartsBit;
        // StartDialogue does not look at how often a topic may be had (FUN_1001c1170 by name): the game's own greetings ask it themselves
        if (entry.Talk.Topics.FirstOrDefault(t => t.Name == Greeting) is { } greeting && TalkTimes.Again[greeting.Again] is > 0 and var seconds)
        {
            var once = $"(TopicUsed({greeting.Name}) = 0)";
            foreach (var line in greeting.Lines.Where(l => l.If.Trim().Length == 0))
                line.If = seconds == uint.MaxValue ? $"result = {once};" : $"result = {once} | (WorldTime - TopicUsed({greeting.Name}) > {seconds});";
        }
        if (Feeling is { } v)
        {
            entry.Flags |= RoleRelationEntry.RelationBit;
            entry.Value = (sbyte)Math.Clamp(v, -100, 100);
            // the game's own peaceful talkers have 50: it takes more to make them fight (engage threshold 2 + c + 7c²)
            entry.Restraint = v >= 0 ? (byte)50 : (byte)0;
        }
        if (!string.IsNullOrWhiteSpace(Greeting))
            entry.Meet = $"StartDialogue({Greeting});";
        return new RoleRecord
        {
            Name = $"ECK {Id}", Weight = 100, Variables = Memory().Select(n => new RoleVariable(n, 0)).ToList(), Entries = [entry],
        };
    }

    public static OwnTalk From(uint id, string name, RoleRecord role, RoleRelationEntry entry)
    {
        var talk = new OwnTalk
        {
            Id = id, Name = name, With = entry.Target, Variables = role.Variables.Select(v => v.Name).ToList(),
            Feeling = (entry.Flags & RoleRelationEntry.RelationBit) != 0 ? entry.Value : null,
            Topics = entry.Talk!.Clone().Topics,
        };
        if (entry.Meet is { } meet && meet.Trim() is var m && m.StartsWith("StartDialogue(", StringComparison.Ordinal) && m.EndsWith(");", StringComparison.Ordinal))
            talk.Greeting = m["StartDialogue(".Length..^2].Trim();
        return talk;
    }
}

/// <summary>Something wrong with a talk: it cannot go into the game (<see cref="Fatal"/>) or will not work as meant.</summary>
public sealed record TalkProblem(bool Fatal, string Text, string? Topic = null);

/// <summary>The project's talks: files, checks and the file of roles made of them for the test copy and the mod.</summary>
public static class TalkEdits
{
    public const string Folder = "talks";
    /// <summary>Numbers of own roles: the game's are 1…46, 194, 57022 and 57809.</summary>
    public const uint FirstId = 40_000, LastId = 56_999;
    /// <summary>The longest text of a line (the game wraps it at 80 letters over the head; its own longest is 377).</summary>
    public const int TextMax = 600;

    public static AssetPath Target => CharacterRoles.File;

    public static string PathOf(EckProject project, uint id) => Path.Combine(project.ScenePath(Folder), $"{id}.json");

    /// <summary>All talks of the project, by number; a file that does not read is left out with a problem.</summary>
    public static List<OwnTalk> Load(EckProject project, List<string>? problems = null)
    {
        var list = new List<OwnTalk>();
        var folder = project.ScenePath(Folder);
        if (!Directory.Exists(folder))
            return list;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var talk = JsonSerializer.Deserialize<OwnTalk>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("пустой файл");
                if (talk.Format > OwnTalk.CurrentFormat)
                    throw new InvalidDataException($"формат {talk.Format} новее, чем знает комплект ({OwnTalk.CurrentFormat})");
                if (talk.Id is < FirstId or > LastId || talk.Topics == null || talk.Variables == null)
                    throw new InvalidDataException($"номер {talk.Id} не из чисел комплекта ({FirstId}–{LastId})");
                if (list.Any(t => t.Id == talk.Id))
                    throw new InvalidDataException($"номер {talk.Id} уже есть у «{list.First(t => t.Id == talk.Id).Name}»");
                // lines written one after another go one after another (0.9.61): the game would only have the first of them
                if ((talk.Straightened = TalkOrder.Straighten(talk)) > 0)
                    Log.Info("talk", $"Разговор «{talk.Name}»: фраз поставлено одна за другой — {talk.Straightened}");
                list.Add(talk);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
                problems?.Add($"{Folder}/{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return list.OrderBy(t => t.Id).ToList();
    }

    /// <summary>Whether the project has any talk (without reading them).</summary>
    public static bool Any(EckProject project) =>
        project.ScenePath(Folder) is var f && Directory.Exists(f) && Directory.EnumerateFiles(f, "*.json").Any();

    public static readonly JsonSerializerOptions Json = new(EckJson.Options) { Converters = { new FlagsConverter() } };

    /// <summary>Writes a talk (the old file goes to backups). Refuses one the game would choke on.</summary>
    public static void Save(EckProject project, OwnTalk talk)
    {
        if (Problems(talk, null).FirstOrDefault(p => p.Fatal) is { } bad)
            throw new InvalidDataException(bad.Text);
        var path = PathOf(project, talk.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        EckJson.Backup(path, project.BackupDirectory, "talk-" + Path.GetFileName(path));
        SafeFiles.WriteAllText(path, JsonSerializer.Serialize(talk, Json));
        Log.Info("talk", $"Разговор «{talk.Name}» сохранён в проект «{project.Name}»: {Describe(talk)}");
        project.Note($"Разговор «{talk.Name}»: {Describe(talk)}");
    }

    /// <summary>Takes a talk out of the project (the file goes to backups). Creatures keep the role's number: see <see cref="Problems"/> of levels.</summary>
    public static bool Remove(EckProject project, uint id)
    {
        var path = PathOf(project, id);
        if (!File.Exists(path))
            return false;
        Directory.CreateDirectory(project.BackupDirectory);
        EckJson.Backup(path, project.BackupDirectory, "removed-talk-" + Path.GetFileName(path));
        File.Delete(path);
        project.Note($"Разговор {id} убран из проекта");
        return true;
    }

    /// <summary>A free number: projects begin in different places, so that two mods of one player rarely meet.</summary>
    public static uint NextId(EckProject project, IEnumerable<OwnTalk>? talks = null)
    {
        var used = (talks ?? Load(project)).Select(t => t.Id).ToHashSet();
        uint seed = 0;
        foreach (char c in project.Id)
            seed = seed * 31 + c;
        uint start = FirstId + seed % ((LastId - FirstId) / 100) * 100;
        for (uint i = 0; i <= LastId - FirstId; i++)
        {
            uint id = FirstId + (start - FirstId + i) % (LastId - FirstId + 1);
            if (!used.Contains(id))
                return id;
        }
        throw new InvalidOperationException("В проекте не осталось номеров для разговоров");
    }

    public static string Describe(OwnTalk talk)
    {
        int lines = talk.Topics.Sum(t => t.AllLines().Count());
        return $"тем {talk.Topics.Count}, реплик {lines}";
    }

    /// <summary>
    /// What is wrong with a talk, the fatal first. <paramref name="roles"/> — the game's roles (the other side has to be one).
    /// </summary>
    public static List<TalkProblem> Problems(OwnTalk talk, CharacterRoles? roles)
    {
        var list = new List<TalkProblem>();
        if (talk.Topics.Count == 0)
            list.Add(new TalkProblem(false, "В разговоре нет ни одной темы."));
        if (talk.Topics.Count > 200)
            list.Add(new TalkProblem(true, $"Тем {talk.Topics.Count}, больше 200 комплект не пишет."));
        if (roles != null && talk.With != 0 && !roles.Has(talk.With))
            list.Add(new TalkProblem(true, $"Роли {talk.With} (с кем разговор) в игре нет."));
        foreach (var v in talk.Memory().Where(v => v.Length is 0 or > TalkTopic.NameMax || !v.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
            list.Add(new TalkProblem(true, $"Память «{v}»: имя — до 15 латинских букв и цифр."));
        foreach (var g in talk.Topics.GroupBy(t => t.Name).Where(g => g.Count() > 1))
            list.Add(new TalkProblem(true, $"Тем с названием «{g.Key}» — {g.Count()}: игра находит тему по названию.", g.Key));
        if (!string.IsNullOrWhiteSpace(talk.Greeting) && talk.Topics.All(t => t.Name != talk.Greeting))
            list.Add(new TalkProblem(true, $"При встрече начинает с темы «{talk.Greeting}», а её нет."));
        var called = CalledTopics(talk);
        for (int i = 0; i < talk.Topics.Count; i++)
        {
            var t = talk.Topics[i];
            void Add(bool fatal, string text) => list.Add(new TalkProblem(fatal, $"Тема «{t.Name}»: {text}", t.Name));
            if (NameProblem(t.Name) is { } bad)
                Add(true, bad);
            if (t.Links.Count > 7)
                Add(true, $"продолжений {t.Links.Count}, у реплики их не больше семи.");
            if (t.LinkedTopics.Any(k => k >= talk.Topics.Count))
                Add(true, "продолжение ведёт к теме, которой нет.");
            bool linked = talk.Topics.Any(o => o.LinkedTopics.Contains(i));
            if (t.Lines.Count == 0)
                Add(false, t.Kind == TalkTopicKind.Event ? "нет действия." : "нет реплик.");
            var first = t.Lines.SelectMany(l => l.Texts).Select(x => x.Who).Distinct().ToList();
            if (t.Kind == TalkTopicKind.CreatureStarts && !linked && first.Count > 0 && !first.Contains(1))
                Add(false, "начинает существо, а первая реплика — игрока: само оно её не скажет.");
            if (t.Kind == TalkTopicKind.Open && !linked && first.Count > 0 && !first.Contains(2) && t.Name != talk.Greeting && !called.Contains(t.Name))
                Add(false, "к ней ничего не ведёт: первая реплика не игрока, другие темы сюда не переходят и она не при встрече.");
            if (t.Kind != TalkTopicKind.Event)
                foreach (var place in t.AllLines().Select(l => l.Then).Prepend(t.Lines))
                    if (TalkOrder.LostFrom(place) is > 0 and var lost)
                        Add(false, TalkOrder.Speaker(place[lost - 1]) == 2
                            ? $"«{Short(Words(place[lost]))}» он скажет, не дождавшись ответа игрока: поставьте эту фразу под ответ."
                            : $"«{Short(Words(place[lost]))}» не прозвучит: из стоящих рядом он говорит «{Short(Words(place[lost - 1]))}», и разговор идёт под ней.");
            // a phrase that is had once lets the player buy once
            if (t.Again < 13 && t.AllLines().Any(Trade.TradeEdits.Opens))
                Add(false, $"торговля откроется {(t.Again == 0 ? "только один раз" : TalkTimes.AgainText(t.Again))}: чтобы покупать можно было всегда, поставьте теме «сколько угодно».");
            foreach (var line in t.AllLines())
            {
                if (line.Next > t.Links.Count)
                    Add(true, "реплика продолжается темой, которой нет в списке продолжений.");
                if (line.Texts.Count == 0)
                    Add(true, "реплика без текста.");
                foreach (var x in line.Texts)
                {
                    if (x.Who is not (1 or 2))
                        Add(true, $"реплику говорит {x.Who}, а бывает 1 (существо) или 2 (игрок).");
                    if (t.Kind == TalkTopicKind.Event)
                        continue;
                    if (string.IsNullOrWhiteSpace(x.Text))
                        Add(true, "пустая реплика.");
                    else if (x.Text.Length > TextMax)
                        Add(true, $"реплика длиннее {TextMax} знаков: «{Short(x.Text)}».");
                    else if (GameText.Encode(GameText.Normalize(x.Text)) == null)
                        Add(true, $"в реплике есть знаки, которых нет в шрифте игры: «{Short(x.Text)}».");
                }
                foreach (var (what, script) in new[] { ("условие", line.If), ("действие", line.Do) })
                {
                    foreach (var p in ScriptCheck.Check(LatinPart(script, talk)))
                        Add(p.Level == ScriptProblemLevel.Error, $"{what}: {p.Text}.");
                }
                if (line.If.Trim().Length > 0 && !line.If.Contains("result", StringComparison.Ordinal))
                    Add(false, "условие ничего не решает: в нём нет «result = …».");
            }
        }
        return list.OrderByDescending(p => p.Fatal).DistinctBy(p => p.Text).ToList();
    }

    /// <summary>The script with the names of topics made Latin: they may be Russian, the rest of a script may not.</summary>
    private static string LatinPart(string script, OwnTalk talk)
    {
        foreach (var t in talk.Topics.Where(t => t.Name.Length > 0).OrderByDescending(t => t.Name.Length))
            script = script.Replace(t.Name, "Topic", StringComparison.Ordinal);
        return script;
    }

    /// <summary>Topics that scripts of the talk call for (ActivateTopic).</summary>
    private static HashSet<string> CalledTopics(OwnTalk talk)
    {
        var scripts = talk.Topics.SelectMany(t => t.AllLines()).Select(l => l.Do).Where(s => s.Contains("ActivateTopic", StringComparison.Ordinal)).ToList();
        return talk.Topics.Where(t => t.Name.Length > 0 && scripts.Any(s => s.Contains(t.Name, StringComparison.Ordinal))).Select(t => t.Name).ToHashSet();
    }

    private static string Short(string text) => text.Length > 40 ? text[..40] + "…" : text;

    private static string Words(TalkLine line) => line.Texts.FirstOrDefault()?.Text.Replace("\r\n", " ").Replace('\n', ' ') ?? "";

    /// <summary>Why a topic cannot be called so (null — it can): the name goes into scripts bare, up to a comma or a bracket.</summary>
    public static string? NameProblem(string name)
    {
        if (name.Length == 0 || name.Trim() != name)
            return "нужно название без пробелов по краям.";
        if (GameText.Encode(name) is not { } b)
            return "в названии есть знаки, которых нет в шрифте игры.";
        if (b.Length > TalkTopic.NameMax)
            return $"название длиннее {TalkTopic.NameMax} знаков.";
        return name.IndexOfAny([',', ';', '(', ')', '{', '}', '[', ']', '"', '\r', '\n', '=', '!', '&', '|', '<', '>', ':', '/']) >= 0
            ? "в названии знаки, которые нужны скриптам игры (запятая, скобки, ; = ! & | < > : /)." : null;
    }

    // ---------------------------------------------------------------- into the game

    /// <summary>The game's bytes of a text (throws when its font has no such letters).</summary>
    public static byte[] Encode(string text) =>
        GameText.Encode(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n")) ??
        throw new InvalidDataException($"Знаков из «{Short(text)}» нет в шрифте игры");

    /// <summary>The file of roles with the project's talks in it and, when a creature has one, the ties to the player (<see cref="PlayerTies"/>).</summary>
    public static byte[] Apply(byte[] charroles, IEnumerable<OwnTalk> talks, bool ties = false)
    {
        var file = RoleFile.Parse(charroles);
        if (ties)
            foreach (var kind in PlayerTies.All)
                file.Put(kind.Id, PlayerTies.ToRole(kind).Write(Encode));
        foreach (var t in talks)
        {
            var bytes = t.ToRole().Write(Encode);
            // read back the way the game goes through it
            if (RoleRecord.Read(bytes, Encoding.Latin1).Entries.Single().Talk!.Topics.Count != t.Topics.Count)
                throw new InvalidDataException($"Разговор «{t.Name}» не читается обратно");
            file.Put(t.Id, bytes);
        }
        return file.Write();
    }

    /// <summary>
    /// The changed charroles.rdb for a test copy or a mod (none — the project has no talks and nobody in <paramref name="levels"/> is somebody
    /// to the player by the editor's word).
    /// </summary>
    public static List<BuiltLevel> Build(GameData game, EckProject project, List<string>? problems = null, IEnumerable<BuiltLevel>? levels = null)
    {
        var talks = new List<OwnTalk>();
        foreach (var t in Load(project, problems))
        {
            if (Problems(t, null).FirstOrDefault(p => p.Fatal) is { } bad)
                problems?.Add($"разговор «{t.Name}» не взят: {bad.Text}");
            else
                talks.Add(t);
        }
        bool ties = levels?.Any(l => l.Target.Entry.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) && PlayerTies.UsedIn(l.Data)) == true;
        if (talks.Count == 0 && !ties)
            return [];
        return [new BuiltLevel(Folder, Target, Apply(game.Read(Target), talks, ties), talks.Count)
        {
            Title = (talks.Count > 0 ? $"Разговоры ({string.Join(", ", talks.Select(t => t.Name))})" : "") + (talks.Count > 0 && ties ? "; " : "") +
                    (ties ? "Отношение существ к игроку" : ""),
        }];
    }

    /// <summary>The game's own talks: the role, the entry about the other side.</summary>
    public static List<(uint Id, RoleRecord Role, RoleRelationEntry Entry)> GameTalks(GameData game)
    {
        var file = RoleFile.Parse(game.Read(Target));
        var list = new List<(uint, RoleRecord, RoleRelationEntry)>();
        foreach (uint id in file.Ids)
        {
            var bytes = file.Record(id)!;
            var role = RoleRecord.Read(bytes, GameText.PageOf(bytes));
            list.AddRange(role.Entries.Where(e => e.Talk is { Topics.Count: > 0 }).Select(e => (id, role, e)));
        }
        return list;
    }

    /// <summary>The game's roles with the project's talks and the ties to the player among them: what a creature may be given.</summary>
    public static CharacterRoles Roles(GameData game, EckProject? project)
    {
        var talks = project == null || !Any(project) ? [] : Load(project).Where(t => Problems(t, null).All(p => !p.Fatal)).ToList();
        return CharacterRoles.Parse(Apply(game.Read(Target), talks, ties: true));
    }

    /// <summary>The project's level files (saved ones) whose creatures have a talk: level and how many creatures.</summary>
    public static List<(string Level, int Creatures)> UsedIn(EckProject project, uint id)
    {
        var list = new List<(string, int)>();
        foreach (var entry in project.Levels)
        {
            var path = project.LevelPath(entry);
            if (!File.Exists(path))
                continue;
            try
            {
                var level = Formats.Rfc.RfcReader.Parse(File.ReadAllBytes(path));
                if (LevelCreatures.BaseChunk(level) is not { } head || CreatureBase.Parse(head) is not { } people)
                    continue;
                int n = LevelCreatures.Records(level).Count(c => c.FromLevelBase && people.Record(c.Template) is { } r && CharacterRecord.Roles(r)?.Any(x => x.Id == id) == true);
                if (n > 0)
                    list.Add((entry.Source, n));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or ArgumentException)
            {
                Log.Warn("talk", $"{entry.File}: {ex.Message}");
            }
        }
        return list;
    }

    /// <summary>The list of roles with this talk in place of any other talk of the project's (0 — without a talk).</summary>
    public static List<RoleEntry> With(CharacterRoles roles, IReadOnlyList<RoleEntry> list, uint id)
    {
        var result = list.ToList();
        foreach (uint old in list.Where(e => e.Direct && e.Id is >= FirstId and <= LastId).Select(e => e.Id).Distinct().ToList())
            result = roles.Remove(result, old);
        return id == 0 ? result : roles.Add(result, id);
    }

    /// <summary>The talk a list of roles has, 0 — none.</summary>
    public static uint TalkOf(IReadOnlyList<RoleEntry> list) => list.FirstOrDefault(e => e.Direct && e.Id is >= FirstId and <= LastId)?.Id ?? 0;

    /// <summary>The flags of topics and lines as hexadecimal text: their bits are what a person reads in the file.</summary>
    private sealed class FlagsConverter : JsonConverter<uint>
    {
        public override uint Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
        {
            JsonTokenType.String when reader.GetString() is { } s && s.StartsWith("0x", StringComparison.Ordinal) => Convert.ToUInt32(s[2..], 16),
            JsonTokenType.String => uint.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            _ => reader.GetUInt32(),
        };

        public override void Write(Utf8JsonWriter writer, uint value, JsonSerializerOptions options)
        {
            if (value < 100_000)
                writer.WriteNumberValue(value);
            else
                writer.WriteStringValue($"0x{value:X8}");
        }
    }
}
