using System.Text;
using System.Text.Json;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Rules;

/// <summary>The events of a level as they go into a copy of the game: the file of the game the level stands in, its number there, and the level as the copy has it.</summary>
public sealed record PlacedRules(AssetPath Target, IReadOnlyList<LevelRule> Rules, uint Locale, byte[] Data);

/// <summary>The events of the project's levels: files, checks, and what the game gets of them.</summary>
public static class RuleEdits
{
    public const string Folder = "rules";
    /// <summary>As many events the module of the game holds (MAX_RULES).</summary>
    public const int NameMax = 60, MaxRules = 256;

    /// <summary>The game's list of actors: the ones an event brings that are like a creature of the level are added to it.</summary>
    public static readonly AssetPath Actors = new("Resource.rpk", "actors.rpk");

    public static string PathOf(EckProject project, string level) => project.ScenePath($"{Folder}/{SafeFiles.SafeFileName(level.Replace('/', '-'))}.json");

    public static LevelRuleSet Load(EckProject project, string level, List<string>? problems = null)
    {
        var path = PathOf(project, level);
        return (File.Exists(path) ? Read($"{Folder}/{Path.GetFileName(path)}", File.ReadAllText(path), problems) : null) ?? new LevelRuleSet { Level = level };
    }

    /// <summary>The sets of all levels of the project that have events.</summary>
    public static List<LevelRuleSet> LoadAll(EckProject project, List<string>? problems = null)
    {
        var folder = project.ScenePath(Folder);
        if (!Directory.Exists(folder))
            return [];
        // (one file a level: a copy of it somebody laid beside is not a second one)
        return Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase).Select(p => (Path: p, Set: Read($"{Folder}/{Path.GetFileName(p)}", File.ReadAllText(p), problems)))
            .Where(x => x.Set is { Rules.Count: > 0 } s && x.Path.Equals(PathOf(project, s.Level), StringComparison.OrdinalIgnoreCase)).Select(x => x.Set!).ToList();
    }

    /// <summary>A set out of a text (a file of a project, a part of a mod), looked at before it is taken.</summary>
    public static LevelRuleSet? Read(string name, string text, List<string>? problems)
    {
        try
        {
            var set = JsonSerializer.Deserialize<LevelRuleSet>(text, EckJson.Options) ?? throw new InvalidDataException("пустой файл");
            if (set.Format > LevelRule.CurrentFormat)
                throw new InvalidDataException($"формат {set.Format} новее, чем знает комплект ({LevelRule.CurrentFormat})");
            if (set.Rules == null || set.Level == null || set.Rules.Any(r => r?.Nodes == null || r.Name == null || r.Event == null || r.Values == null || r.Nodes.Any(n => n?.Kind == null || n.Values == null)))
                throw new InvalidDataException("не хватает частей");
            return set;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            problems?.Add($"{name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Writes the events of a level (the old file goes to backups; without events the file goes too).</summary>
    public static void Save(EckProject project, LevelRuleSet set, string? note = null)
    {
        var path = PathOf(project, set.Level);
        EckJson.Backup(path, project.BackupDirectory, "rules-" + Path.GetFileName(path));
        if (set.Rules.Count == 0)
            File.Delete(path);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SafeFiles.WriteAllText(path, JsonSerializer.Serialize(set, EckJson.Options));
        }
        if (note != null)
            project.Note($"События {LevelName(set.Level)}: {note}");
    }

    /// <summary>«exanima02», «стартовая комната».</summary>
    public static string LevelName(string level) =>
        AssetPath.TryParse(level, out var path) && StartRoomLevel.IsProjectSource(path) ? StartLevels.TitleOf(path) : Path.GetFileNameWithoutExtension(level);

    // ---------------------------------------------------------------- what they speak of

    /// <summary>Whether a field names something that stands in the level; a thing to carry — only one of the level's own templates (<see cref="LevelBit"/>).</summary>
    private static LevelRef InLevel(AbilityField field, string text) => field switch
    {
        AbilityField.Creature or AbilityField.Thing or AbilityField.Driven or AbilityField.Lever or AbilityField.Object => LevelRef.Of(text),
        AbilityField.Item when LevelRef.Of(text) is var item && (item.Id & LevelBit) != 0 => item,
        AbilityField.Actor => LevelActor.Like(text) ?? default,
        _ => default,
    };

    private static bool IsCreature(AbilityField field) => field is AbilityField.Creature or AbilityField.Actor;

    /// <summary>The numbers of the creatures of the level its events speak of, and of its objects.</summary>
    public static (HashSet<uint> Creatures, HashSet<uint> Objects) Refs(IEnumerable<LevelRule> rules)
    {
        var refs = (Creatures: new HashSet<uint>(), Objects: new HashSet<uint>());
        Each(rules, (field, text) =>
        {
            if (InLevel(field, text) is { Id: > 0 } r)
                (IsCreature(field) ? refs.Creatures : refs.Objects).Add(r.Id);
            return text;
        });
        return refs;
    }

    /// <summary>
    /// Creatures and objects of the level got other numbers (an edit of the level gives one a template of its own): the events follow.
    /// Whether anything changed.
    /// </summary>
    public static bool Follow(IEnumerable<LevelRule> rules, IReadOnlyDictionary<uint, uint> creatures, IReadOnlyDictionary<uint, uint> objects)
    {
        bool any = false;
        Each(rules, (field, text) =>
        {
            if (InLevel(field, text) is not { Id: > 0 } r || !(IsCreature(field) ? creatures : objects).TryGetValue(r.Id, out uint now) || now == r.Id)
                return text;
            any = true;
            return (field == AbilityField.Actor ? "@" : "") + new LevelRef(now, r.Name);
        });
        return any;
    }

    /// <summary>An event took another name (null — it is gone): the blocks that call it say so.</summary>
    public static void Renamed(IEnumerable<LevelRule> rules, uint id, string? name) => Each(rules, (field, text) =>
        field == AbilityField.Rule && LevelRef.Of(text).Id == id ? name == null ? "" : new LevelRef(id, name).ToString() : text);

    /// <summary>
    /// Every word an event keeps of the level — of its own and of its blocks; what the function returns is kept in its place.
    /// <paramref name="asked"/>: only those that matter with what the others say.
    /// </summary>
    private static void Each(IEnumerable<LevelRule> rules, Func<AbilityField, string, string> change, bool asked = false)
    {
        void Of(IEnumerable<AbilityParam> all, Func<string, string> get, Action<string, string> set)
        {
            foreach (var p in all)
                if (get(p.Key) is { Length: > 0 } text && change(p.Field, text) is var after && after != text)
                    set(p.Key, after);
        }
        foreach (var r in rules)
        {
            Of(r.Kind.Params.Where(p => !asked || RuleEvents.Asked(r, p)), r.Text, r.SetText);
            foreach (var n in r.Nodes)
                Of(AbilityBlocks.Find(n.Kind)?.Params.Where(p => !asked || AbilityBlocks.Asked(n, p)) ?? [], n.Text, n.SetText);
        }
    }

    // ---------------------------------------------------------------- checks

    /// <summary>What is wrong with an event, the fatal first. <paramref name="set"/> — the events of its level, for the blocks that call them.</summary>
    public static List<AbilityProblem> Problems(LevelRule r, LevelRuleSet? set = null)
    {
        var list = new List<AbilityProblem>();
        if (GameText.Problem(r.Name, NameMax, lines: false) is { } name)
            list.Add(new(true, $"Название: {name}."));
        if (RuleEvents.Find(r.Event) is not { } kind)
        {
            list.Add(new(true, $"Событие «{r.Event}» комплекту не известно."));
            return list;
        }
        foreach (var p in kind.Params.Where(p => RuleEvents.Asked(r, p)))
        {
            float v = r[p.Key];
            string? bad = p.Field switch
            {
                AbilityField.Number when !float.IsFinite(v) || v < p.Min || v > p.Max => $"«{p.Title.ToLowerInvariant()}» — от {AbilityBlocks.Show(p.Min)} до {AbilityBlocks.Show(p.Max)}",
                AbilityField.Choice when !float.IsFinite(v) || v < 0 || v > p.Choices!.Count - 1 => "выбор не из списка",
                AbilityField.Creature when LevelRef.Of(r.Text(p.Key)).Id == 0 => "не выбрано, какое существо",
                AbilityField.Thing or AbilityField.Object or AbilityField.Item when LevelRef.Of(r.Text(p.Key)).Id == 0 => "не выбрано, что",
                AbilityField.Place when LevelPlace.Of(r.Text(p.Key)) == null => "не выбрано место",
                AbilityField.Power when !float.IsFinite(v) || Powers.PowerCatalog.Find((uint)Math.Max(0, v)) == null && !AbilityEdits.IsOwn((uint)Math.Max(0, v)) => "не выбрана сила",
                _ => null,
            };
            if (bad != null)
                list.Add(new(true, $"Событие: {bad}."));
        }
        if (!Enum.IsDefined(r.Once) || !float.IsFinite(r.Rest) || r.Rest is < 0 or > 3600)
            list.Add(new(true, "Не чаще — до часа."));
        if (r.Id == 0)
            list.Add(new(true, "У события нет номера: сделайте его копию."));
        if (r.IsBeing)
        {
            if (r.Nodes.Count > 0)
                list.Add(new(false, "Блоки у «Особого существа» не выполняются: оно такое с самого начала."));
            if (r.Text("who") is var who && LevelRef.Of(who).Id is > 0 and var id && set?.Rules.Any(o => o != r && o.IsBeing && !o.Off && LevelRef.Of(o.Text("who")).Id == id) == true)
                list.Add(new(true, $"«{LevelRef.Of(who).Name}» уже особое в другой записи."));
            return list.OrderByDescending(p => p.Fatal).ToList();
        }
        list.AddRange(AbilityEdits.BlockProblems(r, RuleEvents.HasTarget(r) || AbilityEdits.HasTarget(r) || r.Nodes.Any(n => n.Kind is AbilityBlocks.Target or "pick" or "spawn"), level: true));
        foreach (var n in r.Nodes.Where(n => n.Kind == "call"))
        {
            uint id = LevelRef.Of(n.Text("which")).Id;
            if (id != 0 && id == r.Id)
                list.Add(new(true, "«Другое событие» вызывает само это событие: повтор делает блок «Повторить».", n));
            else if (id != 0 && set != null && set.Rules.All(o => o.Id != id))
                list.Add(new(true, "«Другое событие»: такого события в уровне больше нет.", n));
            else if (id != 0 && set?.Rules.FirstOrDefault(o => o.Id == id) is { Off: true } off)
                list.Add(new(false, $"«{off.Name}» выключено: вызванное, оно не случится.", n));
        }
        if (r.Event == "called" && set != null && !set.Rules.Any(o => o.Nodes.Any(n => n.Kind == "call" && LevelRef.Of(n.Text("which")).Id == r.Id)))
            list.Add(new(false, "Ни одно событие уровня его не вызывает."));
        return list.OrderByDescending(p => p.Fatal).ToList();
    }

    /// <summary>
    /// The records «Особое существо» of creatures the level has not. Their numbers are written at once, the level with the creature only when it is saved: whoever leaves it without saving leaves such a record behind (the
    /// user's point 87). Nobody is meant by it and nothing is wrong. But a creature that is put into the level later may get the same number, so the editor takes them out when it opens the level.
    /// </summary>
    public static List<LevelRule> Idle(LevelRuleSet set, IReadOnlySet<uint> creatures) =>
        set.Rules.Where(r => r.IsBeing && LevelRef.Of(r.Text("who")) is { Id: > 0 } who && !creatures.Contains(who.Id)).ToList();

    /// <summary>What the events of a level speak of and the level has not (any more): «Засада»: в уровне нет «Zombie01». (Not the records of special creatures: <see cref="Idle"/>.)</summary>
    public static List<string> Missing(LevelRuleSet set, RfcFile level)
    {
        var creatures = LevelCreatures.Records(level).Select(NumberOf).ToHashSet();
        var objects = level.ObjectDb?.Instances.Select(i => i.Ref).ToHashSet() ?? [];
        var list = new List<string>();
        foreach (var r in set.Rules.Where(r => !r.Off && !r.IsBeing))
            Each([r], (field, text) =>
            {
                // (a thing to carry may be in a chest or on somebody: only what stands in the level is looked for)
                if (field != AbilityField.Item && InLevel(field, text) is { Id: > 0 } it && !(IsCreature(field) ? creatures : objects).Contains(it.Id))
                    list.Add($"«{r.Name}»: в уровне нет «{it.Name}» — выберите заново");
                return text;
            }, asked: true);
        return list.Distinct().ToList();
    }

    /// <summary>The level as the project has it now, else as the game has it; null — neither.</summary>
    public static byte[]? LevelOf(GameData game, EckProject project, string level)
    {
        if (!AssetPath.TryParse(level, out var path))
            return null;
        if (project.FindLevel(path) is { } entry && File.Exists(project.LevelPath(entry)))
            return File.ReadAllBytes(project.LevelPath(entry));
        if (StartLevels.IsIsland(path))
            return Levels.Island.IslandStore.File(game, LevelObjects.Globals.Load(game));
        if (StartRoomLevel.IsProjectSource(path))
            return StartRoomLevel.Build(game, LevelObjects.Globals.Load(game), new StartRoomOptions(Opponent: false)).Write();
        return game.FindEntry(path) != null ? game.Read(path) : null;
    }

    /// <summary>The events of a set that can go into the game; the others are named in <paramref name="problems"/>.</summary>
    public static List<LevelRule> Ready(LevelRuleSet set, List<string>? problems = null)
    {
        var ready = new List<LevelRule>();
        foreach (var r in set.Rules.Where(r => !r.Off))
        {
            if (Problems(r, set).FirstOrDefault(p => p.Fatal) is { } bad)
                problems?.Add($"«{r.Name}» ({LevelName(set.Level)}) в игру не идёт. {bad.Text}");
            else
                ready.Add(r);
        }
        return ready;
    }

    // ---------------------------------------------------------------- into the game

    /// <summary>
    /// What a copy of the game gets of the project's events: the lines for the module's file (<see cref="AbilityEdits.Files"/>), and in
    /// <paramref name="levels"/> — the levels in which every creature an event speaks of has a number only it has, and the game's list of actors
    /// with those that are like creatures of the level. Called last: the levels are in <paramref name="levels"/> by then.
    /// </summary>
    public static string AddTo(GameData game, EckProject project, List<BuiltLevel> levels, List<string> problems)
    {
        var (lines, actors) = Compose(Place(game, project, levels, problems), problems);
        if (actors.Count > 0)
            levels.Add(new BuiltLevel(Folder, Actors, WithActors(game.Read(Actors), actors), actors.Count) { Title = $"Кто появляется по событиям уровней ({actors.Count})" });
        return lines;
    }

    /// <summary>The events of the project where their levels are in the copy: put in place of another one, or in their own, changed or not.</summary>
    public static List<PlacedRules> Place(GameData game, EckProject project, List<BuiltLevel> levels, List<string> problems)
    {
        var placed = new List<PlacedRules>();
        foreach (var set in LoadAll(project, problems))
        {
            var ready = Ready(set, problems);
            if (ready.Count == 0)
                continue;
            bool there = false;
            for (int i = 0; i < levels.Count; i++)
            {
                var l = levels[i];
                if (!l.IsLevel || !(l.From ?? l.Target).ToString().Equals(set.Level, StringComparison.OrdinalIgnoreCase))
                    continue;
                there = true;
                if (TriggerTemplates.LocaleOfLevel(l.Target.Entry) is not { } at)
                {
                    problems.Add($"{LevelName(set.Level)}: у этого уровня в игре нет номера — его события работают только при запуске из редактора");
                    continue;
                }
                var data = Separate(l.Data, ready);
                if (!ReferenceEquals(data, l.Data))
                    levels[i] = l with { Data = data };
                placed.Add(new(l.Target, ready, at.Id, data));
            }
            // a level nobody has changed: as in the game, unless another stands in its place
            if (!there && AssetPath.TryParse(set.Level, out var path) && !StartRoomLevel.IsProjectSource(path) && !levels.Any(l => l.Target.Equals(path)) && game.FindEntry(path) != null)
            {
                if (TriggerTemplates.LocaleOfLevel(path.Entry) is { } own)
                    placed.Add(new(path, ready, own.Id, game.Read(path)));
                else
                    problems.Add($"{LevelName(set.Level)}: у этого уровня в игре нет номера — его события работают только при запуске из редактора");
            }
        }
        if (placed.Sum(p => p.Rules.Count) is > MaxRules and var all)
            problems.Add($"Событий {all}: больше {MaxRules} игра не получит");
        return placed;
    }

    /// <summary>The lines of the module's file for these events, and the actors they bring that are like creatures of their levels: name in actors.rpk and the record.</summary>
    public static (string Lines, Dictionary<string, byte[]> Actors) Compose(IEnumerable<PlacedRules> placed, List<string> problems)
    {
        var lines = new StringBuilder();
        var actors = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var p in placed)
        {
            lines.Append(Lines(p.Rules, p.Locale));
            foreach (var (name, record) in LikeCreatures(p.Rules, p.Locale, p.Data, problems))
                actors[name] = record;
        }
        return (lines.ToString(), actors);
    }

    /// <summary>
    /// The lines of the module's file for the events of a level that the game knows by the number <paramref name="locale"/> (2 — exanima01: there the
    /// kit's test copy puts the open level too).
    /// </summary>
    public static string Lines(IReadOnlyList<LevelRule> rules, uint locale)
    {
        var text = new StringBuilder();
        foreach (var r in rules)
        {
            var line = r.Kind.Make(r);
            string N(float v) => AbilityEdits.N(v);
            if (r.IsBeing)
            {
                text.Append($"being locale {locale} id {line.Id:x} health {N(r["health"])} speed {N(r["speed"])} tempo {N(r["tempo"])} strength {N(r["strength"])} balance {N(r["balance"])} reach {N(r["reach"])}\n");
                continue;
            }
            int once = r.Once switch { RuleOnce.Game => 2, RuleOnce.Visit => 1, _ => 0 };
            text.Append($"event {r.Kind.Code} locale {locale} once {once} key {r.Id:x} rest {(int)MathF.Round((once > 0 ? 0 : r.Rest) * 1000)} id {line.Id:x} a {N(line.A)} ")
                .Append($"at {N(line.At?.X ?? 0)} {N(line.At?.Y ?? 0)} {N(line.At?.Z ?? 0)}\n")
                .Append(AbilityEdits.Steps(r, (op, words) => op == 35 ? LevelActor.Entry(words, locale) : words));
        }
        return text.ToString();
    }

    private const uint LevelBit = 0x80000000;

    /// <summary>The number the game has for a creature of the level: its template in the level's base; 0 — it has no record there.</summary>
    public static uint NumberOf(RfcCreature c) => c.FromLevelBase ? LevelBit | c.Template : 0;

    /// <summary>
    /// The level with a number of its own for every creature the events speak of: copies made of it share its template, and the first of them in the
    /// level is the one meant. The same bytes when there are none.
    /// </summary>
    private static byte[] Separate(byte[] level, IReadOnlyList<LevelRule> rules)
    {
        var refs = Refs(rules).Creatures;
        if (refs.Count == 0)
            return level;
        var doc = new LevelDocument(new AssetPath("Resource.rpk", "level.rfc"), level);
        var others = doc.Creatures.Where(c => refs.Contains(NumberOf(c))).GroupBy(NumberOf).SelectMany(g => g.Skip(1)).ToList();
        foreach (var c in others)
            doc.OwnTemplate(c);
        return others.Count > 0 ? doc.Write() : level;
    }

    private static Dictionary<string, byte[]> LikeCreatures(IReadOnlyList<LevelRule> rules, uint locale, byte[] level, List<string> problems)
    {
        var made = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        CreatureBase? people = null;
        foreach (var n in rules.SelectMany(r => r.Nodes).Where(n => n.Kind == "spawn"))
        {
            var who = n.Text("who");
            if (LevelActor.Like(who) is not { } like || made.ContainsKey(LevelActor.Entry(who, locale)))
                continue;
            people ??= LevelCreatures.BaseChunk(RfcReader.Parse(level)) is { } head ? CreatureBase.Parse(head) : null;
            if (people?.Record(like.Id & ~LevelBit) is { } record)
                made[LevelActor.Entry(who, locale)] = record;
            else
                problems.Add($"«{like.Name}» в уровне больше нет: появляться некому");
        }
        return made;
    }

    /// <summary>The game's list of actors with these among them.</summary>
    public static byte[] WithActors(byte[] list, IReadOnlyDictionary<string, byte[]> actors)
    {
        using var archive = RpkArchive.FromMemory(list, "actors.rpk");
        return RpkWriter.Build(RpkWriter.Rebuild(archive, actors.ToDictionary(a => a.Key, a => a.Value, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>The abilities of a mod got other numbers at a player's: the events that wait for them follow.</summary>
    public static void Rekey(IEnumerable<LevelRule> rules, IReadOnlyDictionary<uint, uint> keys)
    {
        foreach (var r in rules.Where(r => r.Event == "used"))
            if (keys.TryGetValue((uint)Math.Max(0, r["power"]) & 0xFFFF, out uint now))
                r["power"] = now;
    }

    /// <summary>«Свои события уровней: exanima02 — 3, особых существ 1» — for lists of changes.</summary>
    public static string Title(IEnumerable<LevelRuleSet> sets) => $"Свои события уровней: {string.Join("; ", sets.Select(s => $"{LevelName(s.Level)} — {Count(s.Rules.Where(r => !r.Off))}"))}";

    /// <summary>«3», «3, особых существ 1»: events and creatures with numbers of their own are counted apart.</summary>
    public static string Count(IEnumerable<LevelRule> rules)
    {
        var all = rules.ToList();
        int beings = all.Count(r => r.IsBeing);
        return beings == 0 ? $"{all.Count}" : $"{all.Count - beings}, особых существ {beings}";
    }

    /// <summary>
    /// It needs a module that sends creatures, turns levers, knows their wounds or gives one numbers of its own (0.9.54): a mod with it is refused by an
    /// older installer, which would leave it out.
    /// </summary>
    public static bool IsNewer(LevelRule r) => r.IsBeing || r.Event == "reached" || r.Event == "hurt" && r.Int("whom") != 0 || r.Nodes.Any(n => n.Kind is "go" or "lever");
}
