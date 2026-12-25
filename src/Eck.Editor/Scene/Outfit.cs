using System.Runtime.CompilerServices;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;

namespace Eck.Editor.Scene;

/// <summary>
/// What the bodies of the view wear (0.9.46): the things their records name, as the items of the game say they are worn
/// (<see cref="Apparel"/>); <see cref="Wardrobe"/> puts them together. Up to 0.9.45 only the player had a loincloth, its
/// cut and colour guessed.
/// </summary>
public static class Outfit
{
    /// <summary>What a new character of the game wears: the loincloth with this name in objdb.rdb (G8 — read from the character's record in the running game).</summary>
    public const string Loincloth = "Braies_A";

    private static readonly ConditionalWeakTable<GameData, StrongBox<RdbDatabase?>> Objects = new();
    private static readonly ConditionalWeakTable<byte[], StrongBox<RdbDatabase?>> Templates = new();

    /// <summary>objdb.rdb with the project's own items (read once per game and per change of theirs); null — it does not read.</summary>
    private static RdbDatabase? Database(GameData game) => game.OwnItems is { } own && LevelDatabase(own.Base) is { } mine ? mine : Objects.GetValue(game, g =>
    {
        try
        {
            return new StrongBox<RdbDatabase?>(RdbDatabase.Parse(g.Read(LevelObjects.GlobalDatabase)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            Log.Warn("view", $"База предметов не прочитана, существа без одежды: {ex.Message}");
            return new StrongBox<RdbDatabase?>(null);
        }
    }).Value;

    /// <summary>A new character's loincloth.</summary>
    public static IReadOnlyList<Apparel> Start(GameData game) =>
        Database(game) is { } db && db.Entries.FirstOrDefault(e => db.Name(e.Id) == Loincloth) is { Id: > 0 } e && Apparel.Of(e.Id, null, db) is { } item ? [item] : [];

    /// <summary>
    /// How the things of a record are worn, in its order (things that are not clothing — crystals, keys — are left out).
    /// <paramref name="templates"/> — the level's own templates (chunk 0xDBDB) for references of the level.
    /// </summary>
    public static IReadOnlyList<Apparel> Of(GameData game, IReadOnlyList<uint> worn, byte[]? templates) =>
        worn.Count == 0 || Database(game) is not { } db ? [] : worn.Select(r => Apparel.Of(r, LevelDatabase(templates), db)).OfType<Apparel>().ToList();

    /// <summary>What is in the hands of a record: <paramref name="hands"/> — its two references, the right hand first.</summary>
    public static IReadOnlyList<HeldItem> InHands(GameData game, IReadOnlyList<uint> hands, byte[]? templates) =>
        hands.All(h => h == 0) || Database(game) is not { } db ? []
            : hands.Select((r, hand) => HeldItem.Of(r, hand, LevelDatabase(templates), db)).OfType<HeldItem>().ToList();

    /// <summary>Whether one of the things is another record in the second table of a level's templates than in the first.</summary>
    public static bool Differ(IReadOnlyList<uint> things, byte[]? before, byte[]? after) => things.Any(r =>
        (r & 0x80000000) != 0 && !(LevelDatabase(before)?.Record(r & 0x3FFFFFFF)).AsSpan().SequenceEqual(LevelDatabase(after)?.Record(r & 0x3FFFFFFF)));

    /// <summary>The part 0x4000 of an item as the game has it once the level is loaded: what a «@…» weapon is made by.</summary>
    public static byte[]? Weapon(GameData game, uint reference, byte[]? templates) =>
        Database(game) is { } db ? LoadedPart.Of(reference, RdbPart.Weapon, LevelDatabase(templates), db) : null;

    /// <summary>The part 0x10000 of an item — what it does by itself or by a signal: levers, fires, crystals; null — it has none.</summary>
    public static byte[]? Operative(GameData game, uint reference, byte[]? templates) =>
        Database(game) is { } db ? LoadedPart.Of(reference, RdbPart.Operative, LevelDatabase(templates), db) : null;

    private static RdbDatabase? LevelDatabase(byte[]? templates) => templates == null ? null : Templates.GetValue(templates, t =>
    {
        try
        {
            return new StrongBox<RdbDatabase?>(RdbDatabase.Parse(t));
        }
        catch (InvalidDataException)
        {
            return new StrongBox<RdbDatabase?>(null);
        }
    }).Value;
}
