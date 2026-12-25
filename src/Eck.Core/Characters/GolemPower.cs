using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// What a golem lives by (0.9.49): a power crystal among the things it wears — «Power Crystal A» (G431) for the guard and the
/// two BA golems, the large one (G500) for the boss and the suit. The race says which (races.rdb +0x18, bits 0x1000 and 0x2000).
/// Without it the game marks the character (+0x12a4, 0x100; FUN_1000eca40): no alarm wakes it (FUN_10019ff90) and it does not get
/// up once it is down (FUN_1000aa900). 67 golems of the game's levels wear theirs; the 68th, exanima08's suit, lies without one
/// until the player puts it in (FUN_100138760). [VERIFIED: code and data; CONFIRMED in the game: of two golems asleep 5 m from an
/// alarm the one with a crystal woke and attacked, the one without slept on]
/// </summary>
public static class GolemPower
{
    public const uint Crystal = 431, LargeCrystal = 500;
    /// <summary>The bits of races.rdb +0x18 that ask for them.</summary>
    public const uint NeedsCrystal = 0x1000, NeedsLargeCrystal = 0x2000;

    /// <summary>The crystal a race lives by; null — it needs none.</summary>
    public static uint? CrystalOf(int race) => race switch { 17 or 20 or 21 => Crystal, 18 or 19 => LargeCrystal, _ => null };

    private static uint? CrystalOf(byte[] record) => CharacterLook.Read(record) is { } look ? CrystalOf(look.RaceId) : null;

    /// <summary>A golem without its crystal.</summary>
    public static bool Lacks(byte[]? record) =>
        record != null && CrystalOf(record) is { } crystal && !CharacterRecord.Worn(record).Contains(crystal);

    /// <summary>A copy wearing the crystal of its race; the same record when it has it or needs none.</summary>
    public static byte[] WithCrystal(byte[] record) =>
        Lacks(record) ? CharacterRecord.WithWorn(record, [.. CharacterRecord.Worn(record), CrystalOf(record)!.Value]) : record;

    /// <summary>A copy of another race (<see cref="CharacterLook.WithRace"/>) with that race's crystal in place of the old one's.</summary>
    public static byte[] WithRace(byte[] record, int race)
    {
        var old = CrystalOf(record);
        var r = CharacterLook.WithRace(record, race);
        if (old is { } gone && CrystalOf(race) != gone && CharacterRecord.Worn(r) is var worn && worn.Contains(gone))
            r = CharacterRecord.WithWorn(r, worn.Where(w => w != gone).ToList());
        return WithCrystal(r);
    }
}
