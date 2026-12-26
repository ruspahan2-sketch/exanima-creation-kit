using System.Security.Cryptography;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>
/// <c>mod.json</c> of a mod file (<c>.eckmod</c>, a zip). A mod carries no game files: a changed level is a binary
/// difference (bsdiff) against the player's own copy of that level, item changes are numbers by item id
/// (<c>items.json</c>, the project's format). The player's installer rebuilds the changed files from their own game
/// and checks each one by SHA-256 before and after.
/// </summary>
public sealed class ModManifest
{
    public const string FileName = "mod.json";
    public const string Extension = ".eckmod";
    public const string ReadmeName = "ЧИТАТЬ.txt";
    /// <summary>The newest format this installer reads.</summary>
    public const int CurrentFormat = FeatureFormat;
    /// <summary>Format of a mod without requirements (read by every installer).</summary>
    public const int BaseFormat = 1;
    /// <summary>Format of a mod that requires other mods: older installers refuse it instead of ignoring the requirement.</summary>
    public const int RequiresFormat = 2;
    /// <summary>Format of a mod with models of its author's own (<see cref="ModChangeKind.Add"/>, 0.9.48).</summary>
    public const int OwnFormat = 3;
    /// <summary>Format of a mod with items of its author's own and their models in Objects.rpk (0.9.49).</summary>
    public const int ItemsFormat = 4;
    /// <summary>Format of a mod that says how its new game begins (<see cref="Start"/>, 0.9.50): an older installer would lay the
    /// game's own torch among those of the start room, and the game's start would break off.</summary>
    public const int StartFormat = 5;
    /// <summary>Format of a mod that changes numbers of the game's code (<see cref="Numbers"/>, 0.9.51): an older installer would leave
    /// them out and say nothing.</summary>
    public const int NumbersFormat = 6;
    /// <summary>Format of a mod with abilities of its author's own (<see cref="Abilities"/>, 0.9.52).</summary>
    public const int AbilitiesFormat = 7;
    /// <summary>Format of a mod with events of levels of its author's own (<see cref="Rules"/>, 0.9.53).</summary>
    public const int RulesFormat = 8;
    /// <summary>Format of a mod whose events send creatures, turn levers or make one of them stronger (<see cref="Core.Rules.RuleEdits.IsNewer"/>, 0.9.54).</summary>
    public const int CreaturesFormat = 9;
    /// <summary>Format of a mod with bars of health over everybody (<see cref="Bars"/>, 0.9.55).</summary>
    public const int BarsFormat = 10;
    /// <summary>Format of a mod that says what the player's character begins with (<see cref="Hero"/>, 0.9.62).</summary>
    public const int HeroFormat = 11;
    /// <summary>Format of a mod with movements of its author's own (<see cref="Motions"/>) or a technique that no place on the bar begins (0.9.63).</summary>
    public const int MotionsFormat = 12;
    /// <summary>Format of a mod in whose game the body of the player's character grows (<see cref="Body"/>), or with things to eat and to drink (0.9.64).</summary>
    public const int BodyFormat = 13;
    /// <summary>Format of a mod with an ability or an event that slows the time, or an ability that begins when he is wounded (<see cref="Core.Abilities.AbilityEdits.IsNewer"/>, 0.9.65).</summary>
    public const int TimeFormat = 14;
    /// <summary>Format of a mod with a sky and weather over its levels (<see cref="Skies"/>), or with blocks that change them (0.9.69).</summary>
    public const int SkyFormat = 15;
    /// <summary>Format of a mod with traders in its levels (<see cref="Trade"/>, 0.9.72).</summary>
    public const int TradeFormat = 16;
    /// <summary>Format of a mod that begins on the island (0.9.75): its changes are of files the installer makes itself out of the player's game (<see cref="ModChange.Made"/>).</summary>
    public const int IslandFormat = 17;
    /// <summary>
    /// Format of a mod with the kit's moves of close combat (<see cref="Moves"/>, 0.9.77), or whose abilities are learned among them or begin as only they do
    /// (<see cref="Core.Abilities.AbilityEdits.IsMoveOnly"/>).
    /// </summary>
    public const int MovesFormat = 18;
    /// <summary>Format of a mod that is a wish of the kit's module and nothing more (<see cref="Feature"/>, 0.9.78): an older installer would say that it changes nothing.</summary>
    public const int FeatureFormat = 19;

    public int Format { get; set; } = BaseFormat;
    /// <summary>The project's id: the same mod keeps it from version to version.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The name in English, for the menu «Mods» of a game that speaks English; null — the same.</summary>
    public string? NameEn { get; set; }
    public string Author { get; set; } = "";
    public string Version { get; set; } = "1.0";
    public string Description { get; set; } = "";
    public DateTime BuiltUtc { get; set; }
    public string KitVersion { get; set; } = KitInfo.Version;
    /// <summary>The game the mod was made with (for the player's information; each change is checked on its own).</summary>
    public ModGameInfo Game { get; set; } = new();
    public List<ModChange> Changes { get; set; } = new();
    /// <summary>How the new game begins in the first level as the mod has it; null = as in the game.</summary>
    public ModStart? Start { get; set; }
    /// <summary>Numbers of the game's code the mod changes (costs of powers, the mind of creatures, the physics of the world); null = none.</summary>
    public ModNumbers? Numbers { get; set; }
    /// <summary>
    /// Abilities of the author's own: what each does, by blocks — no code. The installer puts the kit's module into the copy (its own, not one of the
    /// mod's) with the file it reads, the abilities into the trees of powers and their icons into the sheets, both of the player's own game; the
    /// author's pictures are files of the mod named as <see cref="Core.Abilities.OwnAbility.Icon"/> says. null = none.
    /// </summary>
    public List<Abilities.OwnAbility>? Abilities { get; set; }
    /// <summary>
    /// Events of levels of the author's own (0.9.53), by blocks as the abilities: a set for each file of the game the level stands in. The installer
    /// gives them to the kit's module; those who appear «like» a creature of the level are taken out of the level it has built. null = none.
    /// </summary>
    public List<Rules.LevelRuleSet>? Rules { get; set; }
    /// <summary>The mod has Russian texts: a copy of a game without Russian letters gets them from the kit (0.9.52). An older installer leaves them out: signs instead of letters.</summary>
    public bool? Russian { get; set; }
    /// <summary>Bars of health over everybody (the key H), the player's own as long as he has health (0.9.55): the kit's module draws them. null — as in the game.</summary>
    public bool? Bars { get; set; }
    /// <summary>The mod has talks of its author's own: a double click on somebody begins one (0.9.55, the kit's module). An older installer leaves it out: the key T is there anyway.</summary>
    public bool? Talk { get; set; }
    /// <summary>
    /// The game speaks Russian, or English when the player chooses it in the game's settings, and its menus have no «Manual» (0.9.59): the kit's own translation,
    /// which the installer has — the mod carries only this wish. An older installer leaves it out: the game stays English.
    /// </summary>
    public bool? Words { get; set; }
    /// <summary>
    /// What the player's character begins a new story with (0.9.62): things worn, held and carried, powers, techniques. The body and the name he makes himself. The kit's
    /// module gives it to him. null — as in the game.
    /// </summary>
    public ModHero? Hero { get; set; }
    /// <summary>
    /// Movements of the author's own (0.9.63) that the abilities and the events play: what each is; its frames are a file of the mod named by its number
    /// (<see cref="Core.Motions.OwnMotion.ClipName"/>, in <c>motions/</c>). The installer gives them to the kit's module. null = none.
    /// </summary>
    public List<Motions.OwnMotion>? Motions { get; set; }
    /// <summary>
    /// The body of the player's character grows by fights, moving, food and drink, the bag is laid out anew and shows it (0.9.64): the kit's module does it. null — as in the
    /// game.
    /// </summary>
    public Characters.BodyRules? Body { get; set; }
    /// <summary>The sky and the weather over levels (0.9.69), each under the level of the game it is over: the kit's module sets the game's own sky so. null — none.</summary>
    public List<Levels.LevelSkies.Entry>? Skies { get; set; }
    /// <summary>
    /// Who trades in the levels (0.9.72), each set under the level of the game it stands in: what they sell is reckoned at a player's, out of his game's things and those of the mods. The kit's module
    /// opens the game's own window of trade. null — nobody.
    /// </summary>
    public Trade.TradeFile? Trade { get; set; }
    /// <summary>
    /// The kit's moves of close combat (0.9.77): kicks, blows of the fists, a guard — learned in the game's window of skills (the key K). They are the installer's own, the mod carries only the wish. null —
    /// it brings none (another mod of the copy may).
    /// </summary>
    public ModMoves? Moves { get; set; }
    /// <summary>
    /// The mod is a wish of the kit's module and nothing more: its name there (<see cref="ShelfWay.Module"/>). It changes nothing of the game's, so it is switched in the menu «Моды» of the game at once and does not count when
    /// games are played together. null — a mod like any other.
    /// </summary>
    public string? Feature { get; set; }
    /// <summary>Mods this one is built on: they go into the same copy and are installed before it (format 2); null = none.</summary>
    public List<ModRequirement>? Requires { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => string.IsNullOrWhiteSpace(Version) ? $"«{Called}»" : $"«{Called}» {Version}";

    /// <summary>What it is called on the screen: by its English name there when the kit speaks English and its author has given one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Called => Language.Tongue.English && !string.IsNullOrWhiteSpace(NameEn) ? NameEn : Name;

    /// <summary>One line per change, for people.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> Lines => Changes.Select(c => c.Title.Length > 0 ? c.Title : $"{c.Package}/{c.Entry}").Distinct().Concat(Numbers?.Lines() ?? [])
        .Concat(Abilities is { Count: > 0 } own ? [$"Свои способности ({own.Count}): {string.Join(", ", own.Select(a => $"«{a.Name}»"))}"] : [])
        .Concat(Rules is { Count: > 0 } events ? [Core.Rules.RuleEdits.Title(events)] : [])
        .Concat(Bars == true ? ["Полоски здоровья над всеми (H — показать и убрать)"] : [])
        .Concat(Motions is { Count: > 0 } moves ? [$"Свои движения ({moves.Count}): {string.Join(", ", moves.Select(m => $"«{m.Name}»"))}"] : [])
        .Concat(Moves != null ? [$"Приёмы ближнего боя: навыки, клавиша K ({Core.Abilities.KitMoves.All.Count(m => Moves.Off?.Contains(m.Key) != true)})"] : [])
        .Concat(Hero != null ? [$"Персонаж игрока начинает новую игру так: {Hero.About}"] : [])
        .Concat(Body is { Grows: true } ? [$"Развитие тела героя и новая сумка: {Body.Describe()}"] : [])
        .Concat(Skies is { Count: > 0 } skies ? [$"Небо и погода: {string.Join("; ", skies.Select(s => $"{Path.GetFileNameWithoutExtension(s.Level)} — {s.Sky.Describe()}"))}"] : [])
        .Concat(Trade is { Levels.Count: > 0 } trade ? [Core.Trade.TradeEdits.Title(trade.Levels)] : [])
        .Concat(Feature is { } wish && KitMods.All.Contains(wish) ? [KitMods.About(wish)] : [])
        .Concat(Words == true ? ["Игра на русском: язык меняется в её настройках (Русский / English)"] : []);
}

/// <summary>The kit's moves of close combat a mod brings: all but these (<see cref="Core.Abilities.KitMove.Key"/>).</summary>
public sealed class ModMoves
{
    public List<string>? Off { get; set; }
}

/// <summary>What the player's character begins with (0.9.62): a record of the game's own kind (base64), and in words what is in it.</summary>
public sealed class ModHero
{
    public string Record { get; set; } = "";
    public string About { get; set; } = "";

    /// <summary>The record; throws when it is none, or has things of some level.</summary>
    public byte[] Bytes()
    {
        byte[] r;
        try
        {
            r = Convert.FromBase64String(Record);
        }
        catch (FormatException)
        {
            throw new InvalidDataException("запись персонажа повреждена");
        }
        return Characters.Hero.Problem(r) is { } why ? throw new InvalidDataException(why) : r;
    }
}

/// <summary>A mod another mod needs: by its id (kept from version to version), not older than <see cref="MinVersion"/>.</summary>
public sealed class ModRequirement
{
    public string Id { get; set; } = "";
    /// <summary>The name for people (the mod may be renamed; the id decides).</summary>
    public string Name { get; set; } = "";
    /// <summary>Lowest version that fits; null or empty = any.</summary>
    public string? MinVersion { get; set; }

    /// <summary>"«Оружейная» 1.2 или новее".</summary>
    public string Title => string.IsNullOrWhiteSpace(MinVersion) ? $"«{Name}»" : $"«{Name}» {MinVersion} или новее";

    /// <summary>The requirement of exactly this mod, its version or newer.</summary>
    public static ModRequirement Of(ModManifest m) => new() { Id = m.Id, Name = m.Name, MinVersion = m.Version };
}

/// <summary>
/// The beginning of the new game of a mod (0.9.50). The game has it in its code, so the installer writes it into the exe of the
/// player's copy (<see cref="Playtest.StartPoint"/>) — of the build it knows; another build starts as the game does.
/// </summary>
public sealed class ModStart
{
    /// <summary>Where the character lies when the game begins: the floor under it, cm; null — at the game's own point.</summary>
    public float? X { get; set; }
    public float? Y { get; set; }
    public float? Z { get; set; }
    /// <summary>Which way it looks, degrees: 0 — along +Z, 90 — along +X.</summary>
    public float? Turn { get; set; }
    /// <summary>The first level is the author's own (the start room), not exanima01 changed: the story's Derrin is not made in it.</summary>
    public bool OwnLevel { get; set; }

    public static ModStart Of(Levels.StandPlace? place, bool ownLevel) => new()
    {
        X = place?.Feet.X, Y = place?.Feet.Y, Z = place?.Feet.Z, Turn = place?.Yaw * 180f / MathF.PI, OwnLevel = ownLevel,
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public System.Numerics.Vector3? Feet => X is { } x && Y is { } y && Z is { } z && float.IsFinite(x + y + z) ? new(x, y, z) : null;
}

public sealed class ModGameInfo
{
    public string? Version { get; set; }
    public string? ExeSha256 { get; set; }
}

public static class ModChangeKind
{
    /// <summary>An entry of a game package rebuilt from the player's original by a bsdiff patch.</summary>
    public const string Patch = "patch";
    /// <summary>An entry left out of the copy's package (e.g. the terrain of a level the mod replaces).</summary>
    public const string Remove = "remove";
    /// <summary>Changed numbers of the game's items (objdb.rdb), applied to the player's objdb.</summary>
    public const string Items = "items";
    /// <summary>A new entry of the kit's own packages (own models and their pictures), whole inside the mod.</summary>
    public const string Add = "add";

    public static bool IsKnown(string? kind) => kind is Patch or Remove or Items or Add;
}

/// <summary>One change of a game package entry.</summary>
public sealed class ModChange
{
    public string Kind { get; set; } = ModChangeKind.Patch;
    /// <summary>Game package, e.g. "Resource.rpk".</summary>
    public string Package { get; set; } = "";
    /// <summary>Entry of the package, e.g. "exanima01.rfc".</summary>
    public string Entry { get; set; } = "";
    /// <summary>File inside the mod (patch, items.json); null for <see cref="ModChangeKind.Remove"/>.</summary>
    public string? File { get; set; }
    /// <summary>SHA-256 of the game's entry the change was made against.</summary>
    public string? SourceSha256 { get; set; }
    public long SourceSize { get; set; }
    /// <summary>SHA-256 of the entry after the patch.</summary>
    public string? ResultSha256 { get; set; }
    public long ResultSize { get; set; }
    /// <summary>What it is, for people: "Уровень exanima01", "Стартовая комната вместо exanima01".</summary>
    public string Title { get; set; } = "";

    /// <summary>
    /// What the change is made against when that is no entry of the game: <see cref="MadeIsland"/> — a file of the kit's island, which the installer makes out of the player's own game (0.9.75). So a mod with it
    /// is small and nothing of the game is in it. Null — the game's entry.
    /// </summary>
    public string? Made { get; set; }
    public const string MadeIsland = "island";

    public string Key => $"{Package}/{Entry}".ToLowerInvariant();
}

public static class Hashes
{
    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha256File(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static bool IsSha256(string? text) =>
        text is { Length: 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
