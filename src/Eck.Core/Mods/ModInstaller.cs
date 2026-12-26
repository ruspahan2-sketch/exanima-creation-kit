using System.Diagnostics;
using System.Text.Json;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.Items;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>What installing a list of mods would do: package changes, and why it cannot (problems) or what to know.</summary>
/// <param name="Mods">The mods in install order (required mods first, <see cref="ModOrder"/>).</param>
public sealed record ModPlan(IReadOnlyList<PackageOverride> Overrides, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Lines, IReadOnlyList<ModPackage> Mods)
{
    public bool CanInstall => Problems.Count == 0;
    /// <summary>The mods in another order would make another copy: two of them change the same and the later one wins, or their numbers move aside for one another.</summary>
    public bool Ordered { get; init; }
    /// <summary>The first level as the mods have it, and how its mod begins the game (0.9.50); null — the first level is the game's.</summary>
    public (byte[] Level, ModStart? Start)? First { get; init; }
    /// <summary>The numbers of the game's code all the mods ask for together (0.9.51); null — none.</summary>
    public ModNumbers? Numbers { get; init; }
    /// <summary>Abilities of the authors' own (0.9.52): the copy gets the kit's module and the file it reads.</summary>
    public IReadOnlyList<Abilities.OwnAbility> Abilities { get; init; } = [];
    /// <summary>Movements of the authors' own that they play (0.9.63).</summary>
    public IReadOnlyList<Motions.LoadedMotion> Motions { get; init; } = [];
    /// <summary>The authors' pictures for the abilities that are learned in the window of skills (0.9.77), by the names of the files of those (<see cref="Abilities.OwnAbility.FileName"/>).</summary>
    public IReadOnlyDictionary<string, byte[]> Pictures { get; init; } = new Dictionary<string, byte[]>();
    /// <summary>Events of levels of the authors' own (0.9.53), as the module reads them; empty — none.</summary>
    public string Events { get; init; } = "";
    /// <summary>What the exe of the copy needs to draw the Russian letters of the mods' texts (0.9.52); empty — nothing.</summary>
    public IReadOnlyList<ExePatch> Letters { get; init; } = [];
    /// <summary>The words of the game in Russian, the file the module reads (0.9.59); null — the game stays as it is.</summary>
    public byte[]? Words { get; init; }
    /// <summary>What the module gives the player's character at the beginning of a new story (<see cref="Characters.Hero.ModuleFile"/>); null — nothing.</summary>
    public byte[]? Hero { get; init; }
    /// <summary>How the body of the player's character grows (0.9.64), the file the module reads (<see cref="Characters.BodyRules.ModuleFile"/>); null — as in the game.</summary>
    public byte[]? Body { get; init; }
    /// <summary>The water of the levels of the mods (0.9.72), the file the module reads (<see cref="WaterMap.ModuleFile"/>); null — none has any. Reckoned when it is asked for.</summary>
    public Func<byte[]?>? Water { get; init; }
    /// <summary>The levels of the mods that lie under the open sky (0.9.75), the file the module reads (<see cref="OpenLevels.ModuleFile"/>); null — none.</summary>
    public byte[]? Open { get; init; }
    /// <summary>The skies over the levels of the mods (0.9.69), the file the module reads (<see cref="LevelSkies.ModuleFile"/>); null — none.</summary>
    public byte[]? Skies { get; init; }
    /// <summary>Who trades in the levels of the mods and with what (0.9.72), the file the module reads (<see cref="Trade.TradeEdits.ModuleFile"/>); null — nobody.</summary>
    public byte[]? Traders { get; init; }
    /// <summary>The levels whose ground the mods change, each with a print of it: a place for a save tells when the ground has become another (<see cref="SlotsFile"/>).</summary>
    public IReadOnlyDictionary<string, byte[]> Grounds { get; init; } = new Dictionary<string, byte[]>();
}

/// <param name="AllowOtherDrive">Copy the game's packages when the copy is on another drive (gigabytes).</param>
/// <param name="Ini">Keys set in the copy's Exanima.ini (the rest is the player's own settings).</param>
public sealed record ModInstallOptions(bool AllowOtherDrive = true, IReadOnlyDictionary<string, string>? Ini = null, IProgress<string>? Progress = null)
{
    /// <summary>A copy without mods is wanted too: the game as it is, with the kit's module — a game together, the menu «Моды», places for the saves.</summary>
    public bool Plain { get; init; }
    /// <summary>The game speaks Russian, or English when the player chooses it, whether a mod asks for that or not.</summary>
    public bool Words { get; init; }
    /// <summary>The program that builds the copy anew when mods are switched in its game (the mod installer): it is copied beside the mods. Null — the one that is there stays.</summary>
    public string? Helper { get; init; }
    /// <summary>What <see cref="ModInstaller.Plan"/> has said of these mods, with the same wish about the words: it is not reckoned again.</summary>
    public ModPlan? Planned { get; init; }
    /// <summary>The copy keeps the files of its mods and the list of them (<see cref="ModShelf"/>).</summary>
    public bool Shelf { get; init; } = true;
}

/// <summary>A mod copy of the game: which mods it has, made for which game (the marker file, JSON).</summary>
public sealed class ModCopyInfo
{
    public string KitVersion { get; set; } = KitInfo.Version;
    public DateTime InstalledUtc { get; set; }
    public string GameDirectory { get; set; } = "";
    public string? GameVersion { get; set; }
    public string? GameExeSha256 { get; set; }
    /// <summary>The kit's Russian words are in the copy: they stay when other mods are switched on.</summary>
    public bool Words { get; set; }
    /// <summary>The copy has been begun and is not ready (0.9.81): its game may have no mods in it yet.</summary>
    public bool Unfinished { get; set; }
    public List<ModCopyMod> Mods { get; set; } = new();
}

public sealed class ModCopyMod
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public List<string> Changes { get; set; } = new();
}

public sealed record ModInstallResult(string Directory, GameCopyResult Copy, ModCopyInfo Info, IReadOnlyList<string> Warnings)
{
    /// <summary>The errors of the game's own code mended in the copy (<see cref="Playtest.GameFixes"/>); none — another build of the game.</summary>
    public IReadOnlyList<Playtest.GameFix> Fixed { get; init; } = [];
}

/// <summary>
/// Installs mods for a player: a separate copy of their game (<see cref="GameCopy"/>) whose packages get the mods'
/// changes, rebuilt from the player's own files. The game folder is only read (spec 19.7); the copy has its own saves.
/// Each change is checked: the game's entry must be the one the mod was made against (SHA-256), and the result must be
/// the one the author had. Two mods changing the same entry are refused (item numbers merge field by field; the later
/// mod wins). Mods that require other mods are installed after them (<see cref="ModOrder"/>).
/// </summary>
public static class ModInstaller
{
    public const string MarkerFile = ".eck-mod-copy";

    /// <summary>Default place of a mod copy: "&lt;drive of the game&gt;:\Exanima Mods\&lt;name&gt;" (the same drive: hard links).</summary>
    public static string DefaultFolder(GameInstall game, string name) =>
        Path.Combine(Path.GetPathRoot(Path.GetFullPath(game.Directory)) ?? "C:\\", "Exanima Mods", SafeFiles.SafeFileName(name.Trim()));

    /// <summary>The end of every word about two mods that change the same.</summary>
    private const string LastWins = "(последний в списке).";

    /// <param name="spoken">The game speaks Russian whether a mod asks for that or not (<see cref="ModInstallOptions.Words"/>).</param>
    public static ModPlan Plan(GameData game, IReadOnlyList<ModPackage> mods, bool spoken = false)
    {
        var order = ModOrder.Arrange(mods, p => p.Manifest);
        if (order.Problems.Count > 0)
            return new ModPlan([], order.Problems, [], [], mods);
        mods = order.Mods;
        var problems = new List<string>();
        var warnings = new List<string>();
        var lines = new List<string>();
        if (order.Note != null)
            warnings.Add(order.Note);
        var replace = new Dictionary<string, (string Package, string Entry, byte[] Data, string Mod)>(StringComparer.Ordinal);
        var remove = new Dictionary<string, (string Package, string Entry, string Mod)>(StringComparer.Ordinal);
        var add = new Dictionary<string, (string Package, string Entry, byte[] Data, string Mod)>(StringComparer.Ordinal);
        ItemEdits? items = null;
        var itemOwner = new Dictionary<(uint, string), string>();
        string? itemsMods = null;
        var gameSha = game.Install.Version.Sha256.ToLowerInvariant();
        bool translated = ReferenceEquals(game.Install.Version.Known, KnownBuilds.Translated);
        (byte[] Level, ModStart? Start)? opening = null;
        ModNumbers? numbers = null;
        var numberOwner = new Dictionary<string, string>(StringComparer.Ordinal);
        var abilities = new List<(Abilities.OwnAbility Ability, ModPackage Mod)>();
        var rules = new List<Rules.LevelRuleSet>();
        var motions = new List<Motions.LoadedMotion>();
        bool aside = false;
        var firstLevel = new ModChange { Package = StoryStart.Level.Package, Entry = StoryStart.Level.Entry }.Key;
        foreach (var mod in mods)
        {
            var m = mod.Manifest;
            if (m.Game.ExeSha256 is { } sha && !string.Equals(sha, gameSha, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"{m.Title} сделан для игры {m.Game.Version}, у вас {game.Install.Version.Label}{(translated ? " с переводом" : "")}: каждый файл проверяется отдельно.");
            if (m.Numbers is { IsEmpty: false } theirs)
            {
                (numbers ??= new ModNumbers()).Take(theirs, m.Title, numberOwner, warnings);
                lines.AddRange(theirs.Lines().Select(l => $"{m.Title}: {l}"));
            }
            // movements of the author's own: another mod may have the same one (the kit's kick, say) cut otherwise — then this one goes under a number of its own, and the
            // blocks of this mod follow it
            var moved = new Dictionary<uint, uint>();
            foreach (var one in m.Motions ?? [])
            {
                var mine = new Motions.LoadedMotion(one, Motions.MotionClip.Read(mod.File($"{Motions.MotionEdits.Folder}/{one.ClipName}")!));
                if (motions.FirstOrDefault(o => o.Motion.Id == one.Id) is { } there)
                {
                    if (JsonSerializer.Serialize(there.Motion, EckJson.Options) == JsonSerializer.Serialize(one, EckJson.Options) && there.Clip.Write().AsSpan().SequenceEqual(mine.Clip.Write()))
                        continue;
                    uint id = one.Id;
                    while (motions.Any(o => o.Motion.Id == id) || m.Motions!.Any(o => o.Id == id))
                        id++;
                    var other = one.Clone();
                    other.Id = moved[one.Id] = id;
                    aside = true;
                    mine = mine with { Motion = other };
                }
                motions.Add(mine);
            }
            if (m.Motions is { Count: > 0 } moves)
                lines.Add($"{m.Title}: свои движения ({moves.Count}): {string.Join(", ", moves.Select(x => $"«{x.Name}»"))}");
            // abilities of the author's own: each project counts its numbers from the same one, so those another mod has taken get the next free ones,
            // and the creatures and the trees of this mod follow (below)
            var rekey = new Dictionary<uint, uint>();
            foreach (var a in m.Abilities ?? [])
            {
                var mine = a;
                if (moved.Count > 0)
                    Motions.MotionEdits.Renumber(mine = a.Clone(), moved);
                if (abilities.FirstOrDefault(o => AbilityEdits.Same(o.Ability.Identity, a.Identity)) is { Ability: { } taken })
                {
                    if (JsonSerializer.Serialize(taken, EckJson.Options) == JsonSerializer.Serialize(mine, EckJson.Options))
                        continue;
                    mine = mine.Clone();
                    try
                    {
                        // not one this mod has itself
                        mine.Number = AbilityEdits.NextNumber(abilities.Select(o => o.Ability).Concat(m.Abilities!), a.Domain);
                    }
                    catch (InvalidOperationException ex)
                    {
                        problems.Add($"{m.Title}: «{a.Name}» не ставится вместе с другими модами. {ex.Message}.");
                        continue;
                    }
                    rekey[a.Identity & 0xFFFF] = mine.Identity;
                    aside = true;
                }
                abilities.Add((mine, mod));
            }
            foreach (var set in m.Rules ?? [])
            {
                // (copies: the plan is made again when the list of mods changes)
                var mine = new Rules.LevelRuleSet { Level = set.Level, Rules = set.Rules.Select(r => r.Clone()).ToList() };
                Rules.RuleEdits.Rekey(mine.Rules, rekey);
                foreach (var r in mine.Rules)
                    Motions.MotionEdits.Renumber(r, moved);
                rules.Add(mine);
            }
            if (m.Rules is { Count: > 0 } events)
                lines.Add($"{m.Title}: {Rules.RuleEdits.Title(events)}");
            if (m.Abilities is { Count: > 0 } added)
                lines.Add($"{m.Title}: свои способности ({added.Count}): {string.Join(", ", added.Select(a => $"«{a.Name}»"))}");
            foreach (var c in m.Changes)
            {
                var claimed = replace.TryGetValue(c.Key, out var r) ? r.Mod : remove.TryGetValue(c.Key, out var d) ? d.Mod : null;
                if (c.Kind != ModChangeKind.Items && claimed != null)
                {
                    // the same change twice is no quarrel: two mods with foes and friends of the player bring the same roles (0.9.55)
                    if (c.Kind == ModChangeKind.Patch && r.Data != null && Hashes.Sha256(r.Data) == c.ResultSha256)
                        lines.Add($"{m.Title}: {c.Title}");
                    else
                        problems.Add($"{claimed} и {m.Title} меняют один и тот же файл игры ({c.Entry}). Оставьте один из них или поставьте их в разные копии.");
                    continue;
                }
                switch (c.Kind)
                {
                    case ModChangeKind.Add:
                    {
                        // two mods of one author may carry the same picture or model; a different one under the same name is a clash
                        var data = mod.File(c.File)!;
                        if (add.TryGetValue(c.Key, out var same) && !same.Data.AsSpan().SequenceEqual(data))
                        {
                            problems.Add($"{same.Mod} и {m.Title} приносят разные модели под одним именем ({c.Entry}). Оставьте один из них или поставьте их в разные копии.");
                            continue;
                        }
                        if (!GameData.IsOwn(c.Package) && game.FindEntry(new AssetPath(c.Package, c.Entry)) != null)
                        {
                            problems.Add($"{m.Title}: модель {c.Entry} в вашей игре уже есть — мод сделан для другой версии игры.");
                            continue;
                        }
                        add[c.Key] = (c.Package, c.Entry, data, m.Title);
                        if (!lines.Contains($"{m.Title}: {c.Title}"))
                            lines.Add($"{m.Title}: {c.Title}");
                        break;
                    }
                    case ModChangeKind.Patch:
                    {
                        // (the island is made here, of the player's own game)
                        var original = c.Made == null ? ReadEntry(game, c, m, problems) : Levels.Island.IslandStore.Made(game, LevelObjects.Globals.Load(game), keep: false).GetValueOrDefault(c.Key);
                        if (c.Made != null && (original == null || Hashes.Sha256(original) != c.SourceSha256))
                        {
                            problems.Add($"{m.Title} сделан поверх острова, который собирает другая версия комплекта. Поставьте его установщиком, который шёл вместе с модом.");
                            continue;
                        }
                        if (original == null)
                            continue;
                        if (Hashes.Sha256(original) != c.SourceSha256)
                        {
                            problems.Add(translated ? $"{m.Title} меняет {c.Entry}, а в вашей игре этот файл изменил перевод. Поставьте мод на игру без перевода " +
                                                      "(Steam → Exanima → Свойства → Установленные файлы → Проверить целостность): русские тексты мода видны и без него."
                                : $"{m.Title} сделан для другой версии игры: {c.Entry} в вашей игре другой " +
                                         $"(мод — для {m.Game.Version}, у вас {game.Install.Version.Label}). Нужна версия мода для вашей игры.");
                            continue;
                        }
                        byte[] result;
                        try
                        {
                            result = Delta.Apply(original, mod.File(c.File)!, c.ResultSize);
                        }
                        catch (InvalidDataException ex)
                        {
                            problems.Add($"{m.Title}: файл мода повреждён ({c.Entry}: {ex.Message}). Скачайте мод заново.");
                            continue;
                        }
                        if (result.Length != c.ResultSize || Hashes.Sha256(result) != c.ResultSha256)
                        {
                            problems.Add($"{m.Title}: {c.Entry} собрался не таким, как у автора мода — файл мода повреждён. Скачайте мод заново.");
                            continue;
                        }
                        if (rekey.Count > 0)
                            result = WithKeys(c.Entry, result, rekey);
                        if (c.Made != null && game.FindEntry(new AssetPath(c.Package, c.Entry)) == null)
                            add[c.Key] = (c.Package, c.Entry, result, m.Title);
                        else
                            replace[c.Key] = (c.Package, c.Entry, result, m.Title);
                        lines.Add($"{m.Title}: {c.Title}");
                        if (c.Key == firstLevel)
                            opening = (result, m.Start);
                        break;
                    }
                    case ModChangeKind.Remove:
                    {
                        var path = new AssetPath(c.Package, c.Entry);
                        if (!game.PackageNames.Contains(c.Package, StringComparer.OrdinalIgnoreCase) || game.FindEntry(path) == null)
                        {
                            warnings.Add($"{m.Title}: {c.Entry} и так нет в игре — убирать нечего.");
                            continue;
                        }
                        remove[c.Key] = (c.Package, c.Entry, m.Title);
                        lines.Add($"{m.Title}: {c.Title}");
                        break;
                    }
                    case ModChangeKind.Items:
                    {
                        var edits = mod.Items!;
                        items ??= new ItemEdits();
                        itemsMods = itemsMods == null ? m.Title : $"{itemsMods}, {m.Title}";
                        // items of the authors' own (0.9.49): each under its number
                        foreach (var own in edits.Own ?? [])
                        {
                            if (items.OwnOf(own.Id) is { } same)
                            {
                                if (JsonSerializer.Serialize(same) != JsonSerializer.Serialize(own))
                                    problems.Add($"{itemOwner.GetValueOrDefault((own.Id, "own"), "Другой мод")} и {m.Title} добавляют разные предметы под одним номером ({own.Id}). Оставьте один из них или поставьте их в разные копии.");
                                continue;
                            }
                            (items.Own ??= new()).Add(own);
                            itemOwner[(own.Id, "own")] = m.Title;
                        }
                        foreach (var item in edits.Items)
                        {
                            foreach (var (key, value) in item.Stats)
                            {
                                var was = items.Get(item.Id, key);
                                try
                                {
                                    items.Set(item.Id, item.Name, key, value);
                                }
                                catch (ArgumentException ex)
                                {
                                    warnings.Add($"{m.Title}: правка предмета {item.Id} ({item.Name}) пропущена: {ex.Message}");
                                    continue;
                                }
                                if (was is { } old && old != items.Get(item.Id, key) && itemOwner.TryGetValue((item.Id, key), out var first))
                                    warnings.Add($"Предмет {item.Id} ({item.Name}), «{ItemStats.Find(key)?.Label ?? key}»: его меняют {first} и {m.Title} — " +
                                                 $"взято из {m.Title} (последний в списке).");
                                itemOwner[(item.Id, key)] = m.Title;
                            }
                            // food and drink (0.9.64)
                            if (item.Food is { } food)
                            {
                                try
                                {
                                    items.SetFood(item.Id, item.Name, food);
                                }
                                catch (ArgumentException ex)
                                {
                                    warnings.Add($"{m.Title}: {item.Id} ({item.Name}) — не еда: {ex.Message}");
                                }
                            }
                            // own name and description: the last mod in the list wins, as with the numbers
                            foreach (var (key, text, label) in new[] { ("title", item.Title, "название"), ("description", item.Description, "описание") })
                            {
                                if (text == null)
                                    continue;
                                var was = key == "title" ? items.TitleOf(item.Id) : items.DescriptionOf(item.Id);
                                try
                                {
                                    if (key == "title")
                                        items.SetTitle(item.Id, item.Name, text);
                                    else
                                        items.SetDescription(item.Id, item.Name, text);
                                }
                                catch (ArgumentException ex)
                                {
                                    warnings.Add($"{m.Title}: {label} предмета {item.Id} ({item.Name}) пропущено: {ex.Message}");
                                    continue;
                                }
                                if (was != null && was != text && itemOwner.TryGetValue((item.Id, key), out var first))
                                    warnings.Add($"Предмет {item.Id} ({item.Name}), {label}: его меняют {first} и {m.Title} — взято из {m.Title} (последний в списке).");
                                itemOwner[(item.Id, key)] = m.Title;
                            }
                        }
                        lines.Add($"{m.Title}: {c.Title}");
                        break;
                    }
                }
            }
        }
        if (items is { Count: > 0 })
        {
            var key = new ModChange { Package = ItemEdits.Target.Package, Entry = ItemEdits.Target.Entry }.Key;
            if (replace.TryGetValue(key, out var other))
                problems.Add($"{other.Mod} заменяет базу предметов целиком, а {itemsMods} меняют в ней предметы или добавляют свои — вместе не ставятся.");
            else
            {
                var skipped = new List<string>();
                var (objdb, strings) = items.ApplyAll(game.Read(ItemEdits.Target), game.Read(ItemEdits.StringsTarget), skipped);
                warnings.AddRange(skipped.Select(s => "Правка предмета не войдёт в игру: " + s));
                replace[key] = (ItemEdits.Target.Package, ItemEdits.Target.Entry, objdb, itemsMods!);
                // own names and descriptions: the game's texts with the new ones after them
                if (strings != null)
                {
                    var textsKey = new ModChange { Package = ItemEdits.StringsTarget.Package, Entry = ItemEdits.StringsTarget.Entry }.Key;
                    if (replace.TryGetValue(textsKey, out var whole))
                        problems.Add($"{whole.Mod} заменяет тексты предметов целиком, а {itemsMods} дают предметам свои названия — вместе не ставятся.");
                    else
                        replace[textsKey] = (ItemEdits.StringsTarget.Package, ItemEdits.StringsTarget.Entry, strings, itemsMods!);
                }
            }
        }
        // (what comes now takes seconds, and is of no use to mods that do not go together)
        if (problems.Count > 0)
            return new ModPlan([], problems, warnings, lines, mods);
        // the kit's moves of close combat (0.9.77): once, however many mods ask for them; one a mod has a version of its own of is left out
        if (mods.Where(p => p.Manifest.Moves != null).ToList() is { Count: > 0 } fighting)
        {
            var off = fighting.Select(p => (IEnumerable<string>)(p.Manifest.Moves!.Off ?? [])).Aggregate((a, b) => a.Intersect(b)).ToList();
            foreach (var a in Abilities.KitMoves.Of(off, abilities.Select(x => x.Ability).ToList()))
                abilities.Add((a, fighting[0]));
        }
        // the abilities into the trees and the icons into their sheets, on top of what the mods change in them
        if (abilities.Count > 0 && problems.Count == 0)
        {
            static string Key(AssetPath p) => new ModChange { Package = p.Package, Entry = p.Entry }.Key;
            try
            {
                foreach (var b in AbilityEdits.Compose(game, abilities.Select(a => a.Ability).ToList(), p => replace.TryGetValue(Key(p), out var r) ? r.Data : null,
                             a => AbilityEdits.IconPower(a) == null && AbilityEdits.MotionOf(a) == null ? abilities.First(o => ReferenceEquals(o.Ability, a)).Mod.File(a.Icon) : null))
                    replace[Key(b.Target)] = (b.Target.Package, b.Target.Entry, b.Data, "Свои способности модов");
            }
            catch (InvalidDataException ex)
            {
                problems.Add("Способности модов не встают в деревья сил: " + ex.Message);
            }
        }
        // the events of the levels: for the module, and those who appear «like» a creature of a level — out of the level as it is with the mods
        string eventLines = "";
        if (rules.Count > 0 && problems.Count == 0)
        {
            static string Key(AssetPath p) => new ModChange { Package = p.Package, Entry = p.Entry }.Key;
            var placed = new List<Rules.PlacedRules>();
            foreach (var set in rules)
            {
                if (!AssetPath.TryParse(set.Level, out var level) || TriggerTemplates.LocaleOfLevel(level.Entry) is not { } locale || !replace.ContainsKey(Key(level)) && game.FindEntry(level) == null)
                    warnings.Add($"Событий уровня {set.Level} не будет: такого уровня в вашей игре нет.");
                else
                    placed.Add(new(level, set.Rules, locale.Id, replace.TryGetValue(Key(level), out var changed) ? changed.Data : game.Read(level)));
            }
            if (placed.Sum(p => p.Rules.Count) is > Rules.RuleEdits.MaxRules and var many)
                problems.Add($"Событий у модов вместе {many}: больше {Rules.RuleEdits.MaxRules} в одной копии не бывает.");
            var said = new List<string>();
            (eventLines, var actors) = Rules.RuleEdits.Compose(placed, said);
            warnings.AddRange(said);
            if (actors.Count > 0)
            {
                var key = Key(Rules.RuleEdits.Actors);
                replace[key] = (Rules.RuleEdits.Actors.Package, Rules.RuleEdits.Actors.Entry,
                    Rules.RuleEdits.WithActors(replace.TryGetValue(key, out var list) ? list.Data : game.Read(Rules.RuleEdits.Actors), actors), "Свои события модов");
            }
        }
        // the game in Russian (0.9.59), and Russian texts of the mods in a game without Russian letters
        List<ExePatch> letters = [];
        var pictures = new List<BuiltLevel>();
        byte[]? words = null;
        if ((spoken || mods.Any(m => m.Manifest.Words == true)) && (words = Language.GameWords.ForCopy(game, pictures, Language.Tongue.English ? Language.GameLanguage.English : Language.GameLanguage.Russian, out var silent)) == null)
            warnings.Add("Игра останется на своём языке: " + silent + ".");
        if (words != null || mods.Any(m => m.Manifest.Russian == true))
        {
            letters = Fonts.RussianLetters.AddTo(game, pictures);
            foreach (var b in pictures)
                replace.TryAdd(new ModChange { Package = b.Target.Package, Entry = b.Target.Entry }.Key, (b.Target.Package, b.Target.Entry, b.Data, "Русские буквы"));
            if (Fonts.RussianLetters.Problem(game) is { } dark)
                warnings.Add(dark);
        }
        // what the player's character begins with (0.9.62): one mod decides, the last of them
        byte[]? hero = null;
        if (mods.Where(m => m.Manifest.Hero != null).ToList() is { Count: > 0 } dressing)
        {
            if (dressing.Count > 1)
                warnings.Add($"Персонажа игрока снаряжают {string.Join(", ", dressing.Select(m => m.Manifest.Title))} — взято из {dressing[^1].Manifest.Title} (последний в списке).");
            var things = Formats.Rdb.RdbDatabase.Parse(replace.TryGetValue(new ModChange { Package = ItemEdits.Target.Package, Entry = ItemEdits.Target.Entry }.Key, out var changedItems) ? changedItems.Data
                : game.Read(ItemEdits.Target));
            var missing = new List<uint>();
            hero = Characters.Hero.ForGame(dressing[^1].Manifest.Hero!.Bytes(), look: false, things, missing);
            if (missing.Count > 0)
                warnings.Add($"{dressing[^1].Manifest.Title}: вещей, которых нет в вашей игре, у персонажа не будет — {missing.Count}.");
        }
        // the body of the player's character (0.9.64): one mod decides how it grows; what is food in any of them is food
        byte[]? body = null;
        if (mods.Where(m => m.Manifest.Body is { Grows: true }).ToList() is { Count: > 0 } growing)
        {
            if (growing.Count > 1)
                warnings.Add($"Развитие тела героя есть в {string.Join(", ", growing.Select(m => m.Manifest.Title))} — взято из {growing[^1].Manifest.Title} (последний в списке).");
            var foods = new List<Characters.FoodLine>();
            if (items is { FoodCount: > 0 })
            {
                var globals = LevelObjects.Globals.Load(game);
                var things = Formats.Rdb.RdbDatabase.Parse(replace.TryGetValue(new ModChange { Package = ItemEdits.Target.Package, Entry = ItemEdits.Target.Entry }.Key, out var changedItems) ? changedItems.Data
                    : game.Read(ItemEdits.Target));
                foods = Characters.BodyRules.Foods(items, things, id => ItemCatalog.Title(globals, id));
            }
            body = growing[^1].Manifest.Body!.ForGame(foods);
        }
        else if (items is { FoodCount: > 0 })
            warnings.Add("Еда и питьё модов — обычные вещи: развития тела героя в этих модах нет.");
        // the skies: of two over one level the last mod's
        var skies = new Dictionary<string, (LevelSkies.Entry Sky, string Mod)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods)
            foreach (var sky in m.Manifest.Skies ?? [])
            {
                if (skies.TryGetValue(sky.Level, out var other))
                    warnings.Add($"Небо над {Path.GetFileNameWithoutExtension(sky.Level)} есть в {other.Mod} и {m.Manifest.Title} — взято из {m.Manifest.Title} (последний в списке).");
                skies[sky.Level] = (sky, m.Manifest.Title);
            }
        // the water of all the levels as they go into the copy, and what floats of the models that come with them
        const string levels = "Resource.rpk";
        var wet = replace.Values.Concat(add.Values).Where(v => v.Package.Equals(levels, StringComparison.OrdinalIgnoreCase)).Select(v => (v.Entry, v.Data)).ToList();
        var floating = add.Values.Concat(replace.Values).Where(v => v.Package.Equals(GameData.OwnModels, StringComparison.OrdinalIgnoreCase)).Select(v => (v.Entry, v.Data)).ToList();
        var gone = remove.Values.Where(v => v.Package.Equals(levels, StringComparison.OrdinalIgnoreCase)).Select(v => v.Entry).ToList();
        // who trades: what they have on sale is reckoned out of the things this copy has
        byte[]? trade = null;
        if (mods.Where(m => m.Manifest.Trade is { Levels.Count: > 0 }).ToList() is { Count: > 0 } trading)
        {
            var placed = new List<Trade.PlacedTraders>();
            foreach (var set in trading.SelectMany(m => m.Manifest.Trade!.Levels))
                if (AssetPath.TryParse(set.Level, out var level) && TriggerTemplates.LocaleOfLevel(level.Entry) is { } at)
                    placed.Add(new(level, at.Id, set.Traders));
            var things = Formats.Rdb.RdbDatabase.Parse(replace.TryGetValue(new ModChange { Package = ItemEdits.Target.Package, Entry = ItemEdits.Target.Entry }.Key, out var changedThings) ? changedThings.Data
                : game.Read(ItemEdits.Target));
            trade = Trade.TradeEdits.Text(placed, trading[^1].Manifest.Trade!.Start, things, items?.Items.Where(i => i.Food != null).Select(i => i.Id).ToList() ?? [],
                russian: words != null || mods.Any(m => m.Manifest.Russian == true));
        }
        // models of own items go among the game's: their package is rebuilt with them
        foreach (var (key, v) in add.Where(a => !GameData.IsOwn(a.Value.Package)).ToList())
        {
            replace[key] = v;
            add.Remove(key);
        }
        var overrides = replace.Values.Select(v => v.Package).Concat(remove.Values.Select(v => v.Package))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(package =>
            {
                var put = replace.Values.Where(v => string.Equals(v.Package, package, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(v => v.Entry, v => v.Data, StringComparer.OrdinalIgnoreCase);
                var drop = remove.Values.Where(v => string.Equals(v.Package, package, StringComparison.OrdinalIgnoreCase)).Select(v => v.Entry).ToList();
                return new PackageOverride(package, archive => RpkWriter.Rebuild(archive, put, drop));
            })
            .ToList();
        overrides.AddRange(add.Values.GroupBy(v => v.Package, StringComparer.OrdinalIgnoreCase)
            .Select(g => PackageOverride.New(g.Key, g.ToDictionary(v => v.Entry, v => v.Data, StringComparer.OrdinalIgnoreCase))));
        var grounds = replace.Values.Concat(add.Values).Where(v => v.Entry.EndsWith(".rft", StringComparison.OrdinalIgnoreCase))
            .GroupBy(v => Path.GetFileNameWithoutExtension(v.Entry).ToLowerInvariant()).ToDictionary(g => g.Key, g => System.Security.Cryptography.SHA256.HashData(g.Last().Data));
        return new ModPlan(overrides, problems, warnings, lines, mods) { Ordered = aside || warnings.Exists(w => w.EndsWith(LastWins, StringComparison.Ordinal)), Grounds = grounds, First = opening, Numbers = numbers, Abilities = abilities.Select(a => a.Ability).ToList(), Motions = motions,
            Pictures = abilities.Where(a => a.Ability.IsMove && AbilityEdits.IconPower(a.Ability) == null && AbilityEdits.MotionOf(a.Ability) == null && a.Mod.File(a.Ability.Icon) != null)
                .ToDictionary(a => a.Ability.FileName, a => a.Mod.File(a.Ability.Icon)!), Events = eventLines, Letters = letters, Words = words, Hero = hero, Body = body, Skies = LevelSkies.Text(skies.Values.Select(s => s.Sky)), Traders = trade,
            Open = OpenLevels.Text(wet),
            Water = wet.Exists(l => l.Entry.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) && GroundWater.Has(l.Data)) ? () => WaterMap.FileOf(game, wet, gone, WaterMap.OwnFloats(floating)) : null };
    }

    /// <summary>A level or a tree of powers of a mod whose abilities got other numbers here.</summary>
    private static byte[] WithKeys(string entry, byte[] data, IReadOnlyDictionary<uint, uint> keys)
    {
        if (entry.EndsWith(".pwr", StringComparison.OrdinalIgnoreCase))
        {
            var tree = Powers.PowerTree.Parse(data);
            foreach (var n in tree.Nodes)
                if (keys.TryGetValue(n.Key.Value & 0xFFFF, out uint now))
                    n.Key = n.Key.WithNumber((int)(now & 0xFF));
            return tree.Write();
        }
        if (!entry.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase))
            return data;
        try
        {
            return AbilityEdits.Rekey(data, keys);
        }
        catch (Exception ex) when (ex is IO.EckFormatException or ArgumentException)
        {
            // a model, not a level
            Log.Debug("mod", $"{entry}: {ex.Message}");
            return data;
        }
    }

    /// <summary>
    /// What the exe of a copy needs for the first level of its mods: the place of the character, no torch of the game's where the
    /// level has torches of that model (the start would break off, docs/RESEARCH.md §4.11), no xac_derrin in a level of the author's.
    /// </summary>
    public static List<ExePatch> StartPatches(GameData game, ModPlan plan)
    {
        if (plan.First is not var (level, start))
            return [];
        bool torch = !StartPoint.HasStartTorchModel(LevelObjects.Read(RfcReader.Parse(level), LevelObjects.Globals.Load(game)));
        bool derrin = start is not { OwnLevel: true };
        if (start?.Feet is not { } at)
            return StartPoint.AsIs(torch, derrin);
        var list = StartPoint.Patches(at, torch, derrin);
        if (start.Turn is { } turn && float.IsFinite(turn))
            list.AddRange(StartPoint.Facing(new StandPlace(at, turn * MathF.PI / 180f).Front));
        return list;
    }

    private static byte[]? ReadEntry(GameData game, ModChange c, ModManifest m, List<string> problems)
    {
        if (!game.PackageNames.Contains(c.Package, StringComparer.OrdinalIgnoreCase))
        {
            problems.Add($"{m.Title}: в игре нет пакета {c.Package}.");
            return null;
        }
        var path = new AssetPath(c.Package, c.Entry);
        if (game.FindEntry(path) == null)
        {
            problems.Add($"{m.Title}: в игре нет {c.Package}/{c.Entry} — мод для другой версии игры.");
            return null;
        }
        return game.Read(path);
    }

    /// <summary>
    /// Builds (or rebuilds) the copy in <paramref name="directory"/> with the mods. The copy's saves (Userdata) stay
    /// when it is rebuilt. Problems of the plan stop the install before anything is written.
    /// </summary>
    public static ModInstallResult Install(GameData game, IReadOnlyList<ModPackage> mods, string directory, ModInstallOptions? options = null)
    {
        options ??= new ModInstallOptions();
        if (mods.Count == 0 && !options.Plain)
            throw new ArgumentException("Не выбран ни один мод");
        var clock = Stopwatch.StartNew();
        options.Progress?.Report("Проверяю моды…");
        var plan = options.Planned ?? Plan(game, mods, options.Words);
        if (!plan.CanInstall)
            throw new InvalidOperationException(string.Join("\n", plan.Problems));
        var info = new ModCopyInfo
        {
            InstalledUtc = DateTime.UtcNow,
            GameDirectory = game.Install.Directory,
            GameVersion = game.Install.Version.Label,
            GameExeSha256 = game.Install.Version.Sha256.ToLowerInvariant(),
            Words = plan.Words != null,
            Unfinished = true,
            Mods = plan.Mods.Select(p => new ModCopyMod
            {
                Id = p.Manifest.Id,
                Name = p.Manifest.Name,
                Version = p.Manifest.Version,
                Author = p.Manifest.Author,
                FileName = Path.GetFileName(p.FilePath),
                Sha256 = p.Sha256,
                Changes = p.Lines.ToList(),
            }).ToList(),
        };
        var marker = JsonSerializer.Serialize(info, EckJson.Options);
        IReadOnlyList<Playtest.GameFix> mended = [];
        var starting = StartPatches(game, plan);
        var numbers = plan.Numbers?.Patches() ?? [];
        // abilities, events of one's own, the bars of health and talks by a double click live in the kit's module: the copy gets it, and its exe loads it by itself
        var abilityFiles = AbilityEdits.WithIcons(AbilityEdits.Files(plan.Abilities, plan.Events), game, plan.Abilities, a => plan.Pictures.GetValueOrDefault(a.FileName));
        if (abilityFiles != null && Motions.MotionEdits.UsedBy(abilityFiles[AbilityEdits.ModuleFile]) is { Count: > 0 } played)
            abilityFiles = Motions.MotionEdits.With(abilityFiles, game, Motions.MotionEdits.WithKit(plan.Motions, played, Motions.MotionImport.Body(game)), played);
        if (plan.Words is { } words)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [Language.GameWords.FileName] = words };
        if (plan.Hero is { } hero)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [Characters.Hero.ModuleFile] = hero };
        if (plan.Body is { } body)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [Characters.BodyRules.ModuleFile] = body };
        if (plan.Skies is { } sky)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [LevelSkies.ModuleFile] = sky };
        if (plan.Open is { } open)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [OpenLevels.ModuleFile] = open };
        if (plan.Water?.Invoke() is { } water)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [WaterMap.ModuleFile] = water };
        if (plan.Traders is { } traders)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles ?? []) { [Trade.TradeEdits.ModuleFile] = traders };
        // the module mends faults of the game that no change of its file can: a cell of the ground left bright yellow (0.9.70), the end of the game on the way into another level (0.9.71, eck_mend.c)
        if (abilityFiles == null && RuntimeModule.Data() != null && game.Install.Version.IsKnown)
            abilityFiles = new Dictionary<string, byte[]>();
        // the keys, the bars and the talks; the views (0.9.78) are there for whoever puts their mod beside the others, today or later: it is switched without the copy being built anew
        if (abilityFiles != null)
            abilityFiles = new Dictionary<string, byte[]>(abilityFiles)
            {
                // (the names over the bars in the language of the mods' texts: a game without Russian letters has them then)
                [PlayFile.FileName] = PlayFile.Write(game, new PlayOptions(Bodies: false, Bars: plan.Mods.Any(m => m.Manifest.Bars == true), Talk: plan.Traders != null || plan.Mods.Any(m => m.Manifest.Talk == true))
                {
                    Moves = abilityFiles.ContainsKey(AbilityEdits.MovesFile), ViewByMod = true,
                }, russian: plan.Words != null || plan.Mods.Any(m => m.Manifest.Russian == true)),
            };
        // places for the saves in the menus of the game; they say when a level's ground has become another with the mods. A game together out of the first menu (0.9.78). Both are there while the kit's mods of these
        // names are switched on (0.9.79, the user's point 91): put beside the others today or later, without the copy being built anew
        if (abilityFiles != null)
        {
            abilityFiles[SlotsFile.FileName] = SlotsFile.Write(new SavesOf(true) { Grounds = new(plan.Grounds) }, quick: false, byMod: true);
            abilityFiles[TogetherFile.FileName] = TogetherFile.Offer(byMod: true);
        }
        if (abilityFiles != null)
            abilityFiles[RuntimeModule.FileName] = RuntimeModule.Data() ?? throw new InvalidOperationException("В этом установщике нет модуля для своих способностей и событий мода — возьмите установщик комплекта новее.");
        IReadOnlyList<ExePatch> module = abilityFiles != null ? RuntimeModule.LoadItself : [];
        var warnings = plan.Warnings.ToList();
        var copy = GameCopy.Build(game.Install, directory, new GameCopyOptions(
            MarkerFile,
            marker,
            AllowOtherDrive: options.AllowOtherDrive,
            Ini: options.Ini,
            Finish: target =>
            {
                foreach (var (name, data) in abilityFiles ?? [])
                    SafeFiles.WriteAllBytes(Path.Combine(target, name), data);
                if (plan.Letters.Count > 0)
                    SafeFiles.WriteAllBytes(Path.Combine(target, Fonts.RussianLetters.LicenceFile), Fonts.RussianLetters.Licence());
                // a mod may put creatures into fights the game never had: the errors they meet are mended here as in the test copy
                if (Playtest.ExePatching.Apply(Path.Combine(target, GameInstall.ExeName), [.. Playtest.GameFixes.Patches(), .. starting, .. numbers, .. module, .. plan.Letters]) is { } why)
                {
                    Log.Warn("mod", "Ошибки самой игры в копии не исправлены: " + why);
                    if (starting.Count > 0)
                        warnings.Add("Начало игры из мода в копию не записано (другая сборка игры): игра начнётся там, где начинается сама.");
                    if (numbers.Count > 0)
                        warnings.Add("Числа из мода (стоимость сил, разум существ, физика мира) в копию не записаны (другая сборка игры): они остались как в игре.");
                    if (plan.Letters.Count > 0)
                        warnings.Add("Русские буквы в копию не записаны (другая сборка игры): вместо них будут латинские буквы со знаками.");
                    if (module.Count > 0)
                        warnings.Add("Свои способности, события, полоски здоровья, развитие тела, торговля и русский язык мода в этой сборке игры не работают: способности в дереве сил видны, но ничего не делают.");
                }
                else
                    mended = Playtest.GameFixes.All;
            },
            Progress: options.Progress), plan.Overrides);
        // the mods stay beside the game: they are switched in its menu
        if (options.Shelf && ModShelf.Fill(copy.Directory, plan, options.Helper, (int)Math.Ceiling(clock.Elapsed.TotalSeconds) + 6) is { Helper: null } && options.Helper != null)
            warnings.Add("Программа сборки не легла рядом с модами (так бывает из-за антивируса): моды, которые меняют файлы игры, включайте этим установщиком, а не в меню игры.");
        info.Unfinished = false;
        SafeFiles.Unmark(Path.Combine(copy.Directory, MarkerFile));
        SafeFiles.WriteAllText(Path.Combine(copy.Directory, MarkerFile), JsonSerializer.Serialize(info, EckJson.Options));
        Log.Info("mod", $"Моды поставлены в копию {copy.Directory}: {(plan.Mods.Count > 0 ? string.Join(", ", plan.Mods.Select(m => m.Title)) : "ни одного")} " +
                        $"(ссылок {copy.Linked.Count}, копий {copy.Copied.Count}, пересобрано {copy.Rebuilt.Count})");
        return new ModInstallResult(copy.Directory, copy, info, warnings) { Fixed = mended };
    }

    /// <summary>The mods of a copy, null when the folder is not a mod copy.</summary>
    public static ModCopyInfo? ReadCopy(string directory)
    {
        var marker = Path.Combine(directory, MarkerFile);
        if (!File.Exists(marker))
            return null;
        try
        {
            var info = JsonSerializer.Deserialize<ModCopyInfo>(File.ReadAllText(marker), EckJson.Options) ?? new ModCopyInfo();
            // (these kits wrote no word of a copy that had stopped halfway; the list of its mods was the last they wrote)
            if (info.KitVersion is "0.9.78" or "0.9.79" or "0.9.80" && File.Exists(Path.Combine(directory, GameInstall.ExeName)) && !File.Exists(Path.Combine(directory, ModShelf.Folder, ModShelf.FileName)))
                info.Unfinished = true;
            return info;
        }
        catch (JsonException)
        {
            return new ModCopyInfo();
        }
    }

    /// <summary>Null when the copy matches the game; else why it should be installed again (the game was updated).</summary>
    public static string? Stale(ModCopyInfo info, GameInstall game) =>
        info.GameExeSha256 != null && !string.Equals(info.GameExeSha256, game.Version.Sha256, StringComparison.OrdinalIgnoreCase)
            ? $"Игра обновилась после установки модов ({info.GameVersion} → {game.Version.Label}) — установите моды заново."
            : null;

    /// <summary>Starts the copy's game. The caller owns the process.</summary>
    public static Process Launch(string directory)
    {
        if (!File.Exists(Path.Combine(directory, MarkerFile)) || !File.Exists(Path.Combine(directory, GameInstall.ExeName)))
            throw new InvalidOperationException("В этой папке нет копии игры с модами");
        if (ReadCopy(directory) is { Unfinished: true })
            throw new InvalidOperationException("Эта копия не доделана: её установка не дошла до конца. Поставьте моды в неё ещё раз.");
        var p = Process.Start(new ProcessStartInfo(Path.Combine(directory, GameInstall.ExeName))
                    { WorkingDirectory = directory, UseShellExecute = false })
                ?? throw new InvalidOperationException("Не удалось запустить игру");
        Log.Info("mod", $"Запущена копия с модами {directory}, PID {p.Id}");
        return p;
    }

    /// <summary>
    /// Removes a mod copy: its game files go (hard links — only the names; the game keeps its files). With
    /// <paramref name="keepSaves"/> the Userdata folder with the saves stays and the folder stays known as a mod copy
    /// without mods; else the whole folder goes. Returns what was done, for the user.
    /// </summary>
    public static string Remove(string directory, bool keepSaves)
    {
        var dir = SafeFiles.Normalize(directory);
        var info = ReadCopy(dir) ?? throw new InvalidOperationException("В этой папке нет копии игры с модами — удалять её нельзя");
        SafeFiles.EnsureWritable(dir);
        if (GameCopy.Running(dir) != null)
            throw new IOException("Игра из этой копии сейчас запущена. Закройте её и повторите.");
        if (Environment.ProcessPath is { } self && SafeFiles.IsSameOrInside(self, dir))
            throw new InvalidOperationException("Этот установщик запущен из самой копии. Удалите её установщиком из архива с модами.");
        foreach (var f in Directory.EnumerateFiles(dir).ToList())
        {
            if (string.Equals(Path.GetFileName(f), MarkerFile, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                SafeFiles.Delete(f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Не удалось удалить {Path.GetFileName(f)}: его держит другая программа. Закройте её (это может быть игра из этой копии или антивирус) и повторите.", ex);
            }
        }
        var userdata = Path.Combine(dir, "Userdata");
        // saves and the game's own files there (Exanima.set, *.rsg, *.rcp); the copy's ini and the game's log are not saves
        bool saves = Directory.Exists(userdata) && Directory.EnumerateFiles(userdata, "*", SearchOption.AllDirectories)
            .Any(f => Path.GetFileName(f) is var n && !string.Equals(n, "Exanima.ini", StringComparison.OrdinalIgnoreCase)
                                                   && !string.Equals(n, "Exanima.log", StringComparison.OrdinalIgnoreCase));
        if (keepSaves && saves)
        {
            // the shelf too: the program and the list go, a file of a mod may be the only one the player has
            var shelf = Path.Combine(dir, ModShelf.Folder);
            foreach (var name in new[] { ModShelf.HelperName, ModShelf.FileName, ModShelf.NoteFile })
                SafeFiles.Delete(Path.Combine(shelf, name));
            if (Directory.Exists(shelf) && !Directory.EnumerateFileSystemEntries(shelf).Any())
                Directory.Delete(shelf);
            info.Mods.Clear();
            info.Unfinished = false;
            SafeFiles.Unmark(Path.Combine(dir, MarkerFile));
            SafeFiles.WriteAllText(Path.Combine(dir, MarkerFile), JsonSerializer.Serialize(info, EckJson.Options));
            Log.Info("mod", $"Копия с модами удалена, сохранения оставлены: {userdata}");
            return $"Копия удалена. Сохранения остались в {userdata}.";
        }
        SafeFiles.DeleteFolder(dir);
        Log.Info("mod", $"Копия с модами удалена целиком: {dir}");
        return "Копия удалена целиком.";
    }
}
