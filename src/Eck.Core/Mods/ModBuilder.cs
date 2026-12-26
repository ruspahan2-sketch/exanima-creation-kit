using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Items;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Physics;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;

namespace Eck.Core.Mods;

/// <summary>What the player sees about a mod, and the mods it is built on (<see cref="ModManifest.Requires"/>).</summary>
public sealed record ModInfo(string Name, string Author = "", string Version = "1.0", string Description = "",
    IReadOnlyList<ModRequirement>? Requires = null)
{
    /// <summary>The name in English (<see cref="ModManifest.NameEn"/>); null — the same.</summary>
    public string? NameEn { get; init; }
}

/// <summary>What goes into a mod: whole new files of game entries (levels), entries to leave out, item changes.</summary>
public sealed record ModContent(IReadOnlyList<BuiltLevel> Levels, ItemEdits? Items)
{
    public List<string> Notes { get; } = new();
    /// <summary>How the new game begins in the first level of the mod; null — as in the game.</summary>
    public ModStart? Start { get; init; }
    /// <summary>The numbers of the game's code; null — none is changed (0.9.51).</summary>
    public ModNumbers? Numbers { get; init; }
    /// <summary>The abilities of the project's own (0.9.52), and the author's pictures for their icons by name.</summary>
    public IReadOnlyList<Abilities.OwnAbility> Abilities { get; init; } = [];
    public IReadOnlyDictionary<string, byte[]> Icons { get; init; } = new Dictionary<string, byte[]>();
    /// <summary>The events of the levels (0.9.53): each set names the file of the game its level stands in.</summary>
    public IReadOnlyList<Rules.LevelRuleSet> Rules { get; init; } = [];
    /// <summary>The movements of the author's own that they play (0.9.63).</summary>
    public IReadOnlyList<Motions.LoadedMotion> Motions { get; init; } = [];
    /// <summary>The author's texts are Russian (0.9.52).</summary>
    public bool Russian { get; init; }
    /// <summary>Bars of health over everybody (0.9.55), as the project remembers the author's wish.</summary>
    public bool Bars { get; init; }
    /// <summary>There are talks of the author's own among the changes (0.9.55): a double click begins them.</summary>
    public bool Talk { get; init; }
    /// <summary>The game speaks Russian or English, as the player chooses (0.9.59), as the project remembers the author's wish.</summary>
    public bool Words { get; init; }
    /// <summary>What the player's character begins with (0.9.62), a record of the project's; null — as in the game.</summary>
    public byte[]? Hero { get; init; }
    /// <summary>How the body of the player's character grows (0.9.64), as the project remembers the author's wish; null — it does not.</summary>
    public Characters.BodyRules? Body { get; init; }
    /// <summary>The sky and the weather over the levels of the mod (0.9.69).</summary>
    public IReadOnlyList<LevelSkies.Entry> Skies { get; init; } = [];
    /// <summary>Who trades in the levels of the mod (0.9.72), each set under the file of the game its level stands in; null — nobody.</summary>
    public Trade.TradeFile? Trade { get; init; }
    /// <summary>The kit's moves of close combat (0.9.77), as the project remembers the author's wish; null — without them.</summary>
    public ModMoves? Moves { get; init; }
    public bool IsEmpty => Moves == null && Levels.Count == 0 && (Items == null || Items.Count == 0) && Numbers is not { IsEmpty: false } && Abilities.Count == 0 && Rules.Count == 0 && !Bars && !Words && Hero == null && Body == null && Skies.Count == 0 && Trade == null;
}

public sealed record ModBuildResult(string File, ModManifest Manifest, long Bytes, IReadOnlyList<string> Notes);

/// <summary>
/// Makes a mod file of a project (<see cref="ModManifest"/>): each changed level becomes a bsdiff patch against the
/// game's own level, checked by applying it back; item changes go as numbers. The mod file holds no game files, so it
/// can be shared; the player's installer builds the changed files from their own game (<see cref="ModInstaller"/>).
/// </summary>
public static class ModBuilder
{
    public const string StartRoomTitle = "Стартовая комната";

    /// <summary>
    /// The project's changes: level scenes, edited game levels (<c>levels/</c>), item changes, and, when asked, the
    /// project's start room in place of the first level (the new game starts in it).
    /// </summary>
    public static ModContent Collect(GameData game, EckProject project, bool startRoom = false, bool opponent = false)
    {
        // the island is laid into a project that begins with it and has not opened it yet
        var first = StartLevels.Of(project);
        if (startRoom && StartLevels.IsIsland(first))
            Levels.Island.IslandStore.Lay(game, LevelObjects.Globals.Load(game), project);
        var levels = LevelPlaytest.Build(game, project, project.Scenes);
        LevelPlaytest.AddProjectLevels(project, levels);
        var notes = new List<string>();
        // where the author put the character (0.9.50): in the start room, or in the first level itself
        ModStart? start = null;
        if (!startRoom && levels.Any(l => l.Target.Equals(StoryStart.Level)) && LevelStarts.Find(project, StoryStart.Level) is { } moved)
            start = ModStart.Of(moved, ownLevel: false);
        if (startRoom)
        {
            start = ModStart.Of(LevelStarts.Find(project, first), ownLevel: true);
            // (the first level of the game has one place: whoever asks for the project's own gets it)
            if (levels.RemoveAll(l => l.Target.Equals(StoryStart.Level)) > 0)
                notes.Add($"Правки уровня {Path.GetFileNameWithoutExtension(StoryStart.Level.Entry)} не вошли: на его месте начальный уровень проекта.");
            var room = LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent, source: first);
            levels.Add(room.ToBuiltLevel());
            notes.AddRange(room.Notes);
        }
        // the project's physics changes (physics/edits.json): changed copies of the game's model files
        var physicsProblems = new List<string>();
        levels.AddRange(PhysicsEdits.BuildModels(game, project, physicsProblems));
        notes.AddRange(physicsProblems.Select(p => "Физика: " + p));
        // the project's own pictures in place of game textures (textures/edits.json)
        var textureProblems = new List<string>();
        levels.AddRange(TextureEdits.BuildTextures(game, project, textureProblems));
        notes.AddRange(textureProblems.Select(p => "Текстуры: " + p));
        // the project's own sounds in place of the game's (sounds/edits.json)
        var soundProblems = new List<string>();
        levels.AddRange(SoundEdits.BuildSounds(game, project, soundProblems));
        notes.AddRange(soundProblems.Select(p => "Звуки: " + p));
        // the project's own models and their pictures (models/models.json): whole files of the author's
        var modelProblems = new List<string>();
        levels.AddRange(OwnModels.BuildModels(game, project, modelProblems));
        notes.AddRange(modelProblems.Select(p => "Свои модели: " + p));
        // the grounds of the levels and the water in them (0.9.70): the file of the ground goes as a patch of the game's, like a level
        var groundProblems = new List<string>();
        LevelGrounds.AddTo(game, project, levels, groundProblems);
        notes.AddRange(groundProblems.Select(p => "Земля: " + p));
        // floors of one's own higher than the level lets people walk: the level is made higher (0.9.48)
        notes.AddRange(LevelHeights.Fit(game, levels));
        // a doorway cut in the start room's walls leads into the next cells, not into the black (0.9.57)
        notes.AddRange(DoorwayPieces.Open(game, levels));
        // the project's characteristics of races (characters/races.json)
        var raceProblems = new List<string>();
        levels.AddRange(RaceStats.Build(game, project, withExe: true, raceProblems));
        notes.AddRange(raceProblems.Select(p => "Расы: " + p));
        // the project's talks (talks/*.json) and who is a foe or a friend to the player
        var talkProblems = new List<string>();
        levels.AddRange(TalkEdits.Build(game, project, talkProblems, levels));
        notes.AddRange(talkProblems.Select(p => "Разговоры: " + p));
        // the project's power trees (powers/*.pwr) go as patches of the game's files, like levels
        levels.AddRange(PowerEdits.BuildTrees(project));
        // its own abilities (abilities/*.json) go by what they do: the player's installer puts them into the trees and their icons into the sheets,
        // both made of the player's own files (a sheet with them would hold pictures of the game's)
        var abilityProblems = new List<string>();
        var abilities = AbilityEdits.Ready(AbilityEdits.Load(project, abilityProblems), abilityProblems);
        abilityProblems.AddRange(AbilityEdits.NoPicture(project, abilities));
        notes.AddRange(abilityProblems.Select(p => "Способности: " + p));
        var icons = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var a in abilities)
            if (AbilityEdits.Picture(project, a) is { } picture)
                icons[a.Icon] = picture;
        // events of the levels (rules/*.json, 0.9.53) go by blocks too; a creature they speak of has a number of its own in the level then
        var ruleProblems = new List<string>();
        var rules = RuleEdits.Place(game, project, levels, ruleProblems).Select(p => new LevelRuleSet { Level = p.Target.ToString(), Rules = p.Rules.ToList() }).ToList();
        notes.AddRange(ruleProblems.Select(p => "События: " + p));
        // who trades (trade/traders.json, 0.9.72): what they sell is reckoned at a player's
        var tradeProblems = new List<string>();
        var traders = Trade.TradeEdits.Place(game, project, levels, tradeProblems);
        notes.AddRange(tradeProblems.Select(p => "Торговцы: " + p));
        var trade = traders.Count == 0 ? null : new Trade.TradeFile
        {
            Start = Trade.TradeEdits.Load(project).Start,
            Levels = traders.Select(p => new Trade.LevelTraders { Level = p.Target.ToString(), Traders = p.Traders.ToList() }).ToList(),
        };
        // the movements of one's own they play (motions/*.emc, 0.9.63)
        var motionProblems = new List<string>();
        var played = Motions.MotionEdits.UsedBy(abilities.Cast<BlockScript>().Concat(rules.SelectMany(s => s.Rules)));
        var motions = played.Count == 0 ? [] : Motions.MotionEdits.Load(project, motionProblems).Where(l => played.Contains(l.Motion.Id)).ToList();
        motionProblems.AddRange(motions.Where(l => Motions.MotionEdits.Problem(l) != null).Select(l => $"«{l.Motion.Name}»: {Motions.MotionEdits.Problem(l)}"));
        motionProblems.AddRange(Motions.MotionEdits.Missing(abilities.Cast<BlockScript>().Concat(rules.SelectMany(s => s.Rules)), motions.Select(l => l.Motion.Id).ToHashSet()));
        notes.AddRange(motionProblems.Select(p => "Движения: " + p));
        // the numbers of the game's code (0.9.51): named values, the player's installer puts them into the exe of the copy
        var numberProblems = new List<string>();
        var numbers = ModNumbers.Of(project, numberProblems);
        notes.AddRange(numberProblems);
        var hero = project.ModHero != false && Characters.Hero.Load(project) is { } dressed && !Characters.Hero.IsPlain(dressed) ? dressed : null;
        var body = project.ModBody == true && Characters.BodyRules.Load(project) is { Grows: true } growing ? growing : null;
        var items = ItemEdits.Load(project);
        // the base goes as changes, applied to the player's own; the models of own items go whole
        levels.AddRange(ItemEdits.Build(game, project).Where(b => b.Adds));
        // the kit's moves of close combat (0.9.77): with whatever has levels or abilities, unless the author will not have it; alone — when he says so
        var moves = project.ModMoves ?? (levels.Count > 0 && project.Levels.Count + project.Scenes.Count > 0 || abilities.Count > 0) ? new ModMoves { Off = project.MovesOff is { Count: > 0 } off ? off.ToList() : null } : null;
        var content = new ModContent(levels, items.Count > 0 ? items : null) { Moves = moves, Start = start, Numbers = numbers, Abilities = abilities, Icons = icons, Rules = rules, Motions = motions.Where(l => Motions.MotionEdits.Problem(l) == null).ToList(), Russian = Fonts.RussianLetters.Wanted(project), Bars = project.ModBars, Words = project.ModWords == true, Talk = TalkEdits.Load(project).Count > 0, Hero = hero, Body = body, Skies = LevelSkies.ForGame(project, startRoom, startRoom ? LevelSkies.Find(project, first) : null), Trade = trade };
        if (body == null && items.FoodCount > 0)
            content.Notes.Add("Еда и питьё: в моде без развития тела (галочка при сборке) это обычные вещи — съесть их нельзя.");
        content.Notes.AddRange(notes);
        return content;
    }

    /// <summary>A movement without where the author's file of it lies: that is nobody's business.</summary>
    private static Motions.OwnMotion ForMod(Motions.OwnMotion m)
    {
        var c = m.Clone();
        c.Source = Path.GetFileName(m.Source);
        return c;
    }

    public static string DefaultFileName(ModInfo info) =>
        SafeFiles.SafeFileName(string.IsNullOrWhiteSpace(info.Version) ? info.Name.Trim() : $"{info.Name.Trim()} {info.Version.Trim()}") + ModManifest.Extension;

    public static ModBuildResult Build(GameData game, string id, ModInfo info, ModContent content, string outFile)
    {
        if (string.IsNullOrWhiteSpace(info.Name))
            throw new ArgumentException("У мода должно быть название");
        if (content.IsEmpty)
            throw new InvalidOperationException("В проекте нет правок для мода: ни уровней, ни предметов, ни деревьев сил, ни физики, ни текстур, ни звуков, ни своих моделей, ни рас, ни разговоров, ни способностей, ни событий, ни чисел игры, ни развития тела, ни торговцев. Сохраните правки (Ctrl+S) и повторите.");
        var notes = new List<string>(content.Notes);
        if (ReferenceEquals(game.Install.Version.Known, Game.KnownBuilds.Translated) && content.Levels.Any(l => !l.IsNew))
            notes.Add("Мод сделан на игре с переводом: то, что он меняет в её файлах, встанет только в игру с тем же переводом. Для всех — соберите его на игре без перевода.");
        // what the kit itself makes of the game for the island (0.9.75): the mod says only what its author has changed of it
        var made = content.Levels.Any(l => l.From is { } from && StartLevels.IsIsland(from)) ? Levels.Island.IslandStore.Made(game, LevelObjects.Globals.Load(game), keep: true) : null;
        var requires = Requirements(id, info.Requires);
        var manifest = new ModManifest
        {
            // what a garment covers is new too: an older installer would leave those numbers out
            Format = content.Moves != null || content.Abilities.Any(a => AbilityEdits.IsMoveOnly(a, content.Motions)) ? ModManifest.MovesFormat : made != null ? ModManifest.IslandFormat : content.Trade != null ? ModManifest.TradeFormat : content.Skies.Count > 0 || content.Abilities.Any(AbilityEdits.ChangesSky) || content.Rules.Any(s => s.Rules.Any(AbilityEdits.ChangesSky)) ? ModManifest.SkyFormat : content.Abilities.Any(AbilityEdits.IsNewer) || content.Rules.Any(s => s.Rules.Any(AbilityEdits.Slows)) ? ModManifest.TimeFormat : content.Body != null || content.Items is { FoodCount: > 0 } ? ModManifest.BodyFormat : content.Motions.Count > 0 || content.Abilities.Any(a => a.By != AbilityStart.Bar) ? ModManifest.MotionsFormat : content.Hero != null ? ModManifest.HeroFormat : content.Bars ? ModManifest.BarsFormat : content.Rules.Any(s => s.Rules.Any(RuleEdits.IsNewer)) ? ModManifest.CreaturesFormat : content.Rules.Count > 0 ? ModManifest.RulesFormat : content.Abilities.Count > 0 ? ModManifest.AbilitiesFormat : content.Numbers is { IsEmpty: false } ? ModManifest.NumbersFormat : content.Start != null ? ModManifest.StartFormat : content.Items is { OwnCount: > 0 } || content.Levels.Any(l => l.Adds) ||
                     content.Items?.Items.Any(i => i.Stats.Keys.Any(k => Items.ItemStats.Find(k)?.IsBodyPart == true)) == true ? ModManifest.ItemsFormat
                : content.Levels.Any(l => l.IsNew) ? ModManifest.OwnFormat : requires.Count > 0 ? ModManifest.RequiresFormat : ModManifest.BaseFormat,
            Requires = requires.Count > 0 ? requires : null,
            Start = content.Start,
            Numbers = content.Numbers is { IsEmpty: false } ? content.Numbers : null,
            Abilities = content.Abilities.Count > 0 ? content.Abilities.ToList() : null,
            Rules = content.Rules.Count > 0 ? content.Rules.ToList() : null,
            Motions = content.Motions.Count > 0 ? content.Motions.Select(l => ForMod(l.Motion)).ToList() : null,
            Russian = content.Russian ? true : null,
            Bars = content.Bars ? true : null,
            Talk = content.Talk ? true : null,
            Words = content.Words ? true : null,
            Hero = content.Hero is { } hero ? new ModHero
            {
                Record = Convert.ToBase64String(hero),
                About = Characters.Hero.Describe(hero, Formats.Rdb.RdbDatabase.Parse(content.Items?.Apply(game.Read(ItemEdits.Target)) ?? game.Read(ItemEdits.Target)), body: false),
            } : null,
            Body = content.Body,
            Skies = content.Skies.Count > 0 ? content.Skies.ToList() : null,
            Trade = content.Trade,
            Moves = content.Moves,
            Id = id,
            Name = info.Name.Trim(),
            NameEn = string.IsNullOrWhiteSpace(info.NameEn) ? null : info.NameEn.Trim(),
            Author = info.Author.Trim(),
            Version = info.Version.Trim(),
            Description = info.Description.Trim(),
            BuiltUtc = DateTime.UtcNow,
            Game = new ModGameInfo { Version = game.Install.Version.Label, ExeSha256 = game.Install.Version.Sha256.ToLowerInvariant() },
        };
        var files = new List<(string Name, byte[] Data, bool Compress)>();
        files.AddRange(content.Icons.Select(i => (i.Key, i.Value, false)));
        files.AddRange(content.Motions.Select(l => ($"{Motions.MotionEdits.Folder}/{l.Motion.ClipName}", l.Clip.Write(), true)));
        foreach (var level in content.Levels)
        {
            var target = level.Target;
            if (target.Inner != null)
                throw new InvalidDataException($"{target}: запись во вложенном пакете — в мод не входит");
            var ours = made?.GetValueOrDefault($"{target.Package}/{target.Entry}".ToLowerInvariant());
            if (level.IsNew && ours == null)
            {
                var own = $"files/{target.Package}/{target.Entry}".ToLowerInvariant();
                files.Add((own, level.Data, true));
                manifest.Changes.Add(new ModChange
                {
                    Kind = ModChangeKind.Add, Package = target.Package, Entry = target.Entry.ToLowerInvariant(), File = own,
                    ResultSha256 = Hashes.Sha256(level.Data), ResultSize = level.Data.Length, Title = level.Title ?? target.Entry,
                });
                continue;
            }
            var original = ours ?? game.Read(target);
            var patch = Delta.Create(original, level.Data);
            // read back: the patch must give exactly the level the project has
            if (!Delta.Apply(original, patch, level.Data.Length).AsSpan().SequenceEqual(level.Data))
                throw new InvalidDataException($"{target}: разница не сошлась при проверке — мод не собран");
            var file = $"patches/{target.Package}/{target.Entry}.bsdiff".ToLowerInvariant();
            files.Add((file, patch, false));
            bool room = level.SceneFile == StartRoomTitle;
            manifest.Changes.Add(new ModChange
            {
                Kind = ModChangeKind.Patch,
                Package = target.Package,
                Entry = target.Entry.ToLowerInvariant(),
                File = file,
                Made = ours != null ? ModChange.MadeIsland : null,
                SourceSha256 = Hashes.Sha256(original),
                SourceSize = original.Length,
                ResultSha256 = Hashes.Sha256(level.Data),
                ResultSize = level.Data.Length,
                Title = level.Title ?? (level.From is { } source && StartLevels.IsIsland(source) ? $"Остров вместо первого уровня ({Path.GetFileNameWithoutExtension(target.Entry)})"
                    : room ? $"{StartRoomTitle} вместо первого уровня ({Path.GetFileNameWithoutExtension(target.Entry)})"
                    : $"Уровень {Path.GetFileNameWithoutExtension(target.Entry)}"),
            });
            Log.Info("mod", $"{target}: разница {patch.Length:N0} байт (файл {level.Data.Length:N0} байт)");
            foreach (var remove in level.RemoveEntries)
            {
                var path = new AssetPath(target.Package, remove);
                // (what the mod has a file of its own for is not taken out: the ground of the start room)
                if (game.FindEntry(path) == null || content.Levels.Any(l => l.Target.Equals(path)))
                    continue;
                var data = game.Read(path);
                manifest.Changes.Add(new ModChange
                {
                    Kind = ModChangeKind.Remove,
                    Package = target.Package,
                    Entry = remove.ToLowerInvariant(),
                    SourceSha256 = Hashes.Sha256(data),
                    SourceSize = data.Length,
                    Title = $"Убран {remove} (рельеф прежнего уровня)",
                });
            }
        }
        if (content.Items is { Count: > 0 } items)
        {
            var skipped = new List<string>();
            items.ApplyAll(game.Read(ItemEdits.Target), game.Read(ItemEdits.StringsTarget), skipped);
            notes.AddRange(skipped.Select(s => "Правка предмета не войдёт в игру: " + s));
            var json = JsonSerializer.SerializeToUtf8Bytes(items, EckJson.Options);
            files.Add(("items.json", json, true));
            manifest.Changes.Add(new ModChange
            {
                Kind = ModChangeKind.Items,
                Package = ItemEdits.Target.Package,
                Entry = ItemEdits.Target.Entry,
                File = "items.json",
                Title = ItemsTitle(items),
            });
        }
        var full = Path.GetFullPath(outFile);
        var check = Pack(full, manifest, files);
        Log.Info("mod", $"Мод {manifest.Title} собран: {full}, {check.Size:N0} байт, изменений {manifest.Changes.Count}");
        return new ModBuildResult(full, manifest, check.Size, notes);
    }

    /// <summary>The file of a mod: what it is, a note for people, its files; it is read back at once.</summary>
    internal static ModPackage Pack(string full, ModManifest manifest, IReadOnlyList<(string Name, byte[] Data, bool Compress)> files)
    {
        SafeFiles.Write(full, s =>
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
            Add(zip, ModManifest.FileName, JsonSerializer.SerializeToUtf8Bytes(manifest, EckJson.Options), true);
            Add(zip, ModManifest.ReadmeName, Encoding.UTF8.GetBytes(Readme(manifest)), true);
            foreach (var (name, data, compress) in files)
                Add(zip, name, data, compress);
        });
        // read back: the file opens as a mod and holds what was written
        var check = ModPackage.Open(full);
        if (check.Manifest.Changes.Count != manifest.Changes.Count)
            throw new InvalidDataException("Собранный мод не читается обратно — файл не годится");
        return check;
    }

    /// <summary>The requirements as they go into the mod: trimmed, each mod once, not the mod itself.</summary>
    private static List<ModRequirement> Requirements(string id, IReadOnlyList<ModRequirement>? given)
    {
        var list = new List<ModRequirement>();
        foreach (var r in given ?? [])
        {
            var rid = r.Id.Trim();
            if (rid.Length == 0 || string.IsNullOrWhiteSpace(r.Name))
                throw new ArgumentException("У требуемого мода нет названия или номера — выберите его файл мода заново");
            if (string.Equals(rid, id, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Мод не может требовать сам себя («{r.Name.Trim()}» — это этот же проект)");
            if (list.Any(x => string.Equals(x.Id, rid, StringComparison.OrdinalIgnoreCase)))
                continue;
            list.Add(new ModRequirement { Id = rid, Name = r.Name.Trim(), MinVersion = string.IsNullOrWhiteSpace(r.MinVersion) ? null : r.MinVersion.Trim() });
        }
        return list;
    }

    private static void Add(ZipArchive zip, string name, byte[] data, bool compress)
    {
        var e = zip.CreateEntry(name, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
        using var s = e.Open();
        s.Write(data, 0, data.Length);
    }

    /// <summary>"Предметы: 3 числа у 2 предметов".</summary>
    public static string ItemsTitle(ItemEdits items)
    {
        int numbers = items.Count - items.TextCount - items.OwnCount - items.FoodCount, texts = items.TextCount, food = items.FoodCount;
        var what = new List<string>();
        string mine = items.OwnCount > 0 ? $"{items.OwnCount} {Plural(items.OwnCount, "свой предмет", "своих предмета", "своих предметов")}" : "";
        if (food > 0)
            mine = $"{(mine.Length > 0 ? mine + ", " : "")}еда и питьё — {food}";
        if (numbers == 0 && texts == 0)
            return "Предметы: " + mine;
        if (numbers > 0)
            what.Add($"{numbers} {Plural(numbers, "число", "числа", "чисел")}");
        if (texts > 0)
            what.Add($"{texts} {Plural(texts, "название или описание", "названия или описания", "названий или описаний")}");
        return $"Предметы: {(mine.Length > 0 ? mine + "; " : "")}{string.Join(" и ", what)} у {items.Items.Count} " + Plural(items.Items.Count, "предмета", "предметов", "предметов");
    }

    public static string Plural(int n, string one, string few, string many)
    {
        int m10 = n % 10, m100 = n % 100;
        return m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && m100 is < 12 or > 14 ? few : many;
    }

    /// <summary>The note inside the mod file: what it is and how to install it (Russian, then English).</summary>
    public static string Readme(ModManifest m)
    {
        var sb = new StringBuilder();
        string version = string.IsNullOrWhiteSpace(m.Version) ? "" : " " + m.Version;
        sb.AppendLine($"Мод для Exanima «{m.Name}»{version}" + (m.Author.Length > 0 ? $", автор {m.Author}" : ""));
        if (m.Description.Length > 0)
            sb.AppendLine().AppendLine(m.Description);
        sb.AppendLine().AppendLine("Что меняет:");
        foreach (var c in m.Lines.Distinct())
            sb.AppendLine("  • " + c);
        if (m.Requires is { Count: > 0 } requires)
        {
            sb.AppendLine().AppendLine("Требует моды — добавьте их в установщик вместе с этим (он поставит их раньше):");
            foreach (var r in requires)
                sb.AppendLine("  • " + r.Title);
        }
        sb.AppendLine().AppendLine($"Сделан в Exanima Creation Kit {m.KitVersion} для игры {m.Game.Version}.");
        sb.AppendLine("""

            Как поставить. Откройте этот файл программой «Установщик модов Exanima» (ExanimaModInstaller.exe) — можно
            просто перетащить файл мода на неё. Установщик найдёт игру, проверит, что мод подходит к вашей версии, и
            соберёт ОТДЕЛЬНУЮ копию игры с модом. Файлы игры не меняются; у копии свои сохранения. Играть — кнопкой
            «Играть» в установщике или файлом Exanima.exe в папке копии. Удалить мод — удалить копию.

            В файле мода нет файлов игры: только разница с ними, её применяют к вашей собственной игре.
            """);
        sb.AppendLine().AppendLine($"Exanima mod “{(string.IsNullOrWhiteSpace(m.NameEn) ? m.Name : m.NameEn)}”{version}" + (m.Author.Length > 0 ? $" by {m.Author}" : "") + ".");
        sb.AppendLine("""
            Install: open this file with "Exanima Mod Installer" (ExanimaModInstaller.exe; dropping the file on it works).
            It finds the game, checks the mod against your game version and builds a SEPARATE copy of the game with the
            mod; the game's own files are never changed and the copy keeps its own saves. The mod file holds no game
            files, only differences applied to your own game.
            """);
        if (m.Requires is { Count: > 0 })
            sb.AppendLine("Requires: " + string.Join(", ", m.Requires.Select(r => string.IsNullOrWhiteSpace(r.MinVersion) ? r.Name : $"{r.Name} {r.MinVersion}+")) +
                          " - add them to the installer together with this mod.");
        return sb.ToString().Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
    }
}
