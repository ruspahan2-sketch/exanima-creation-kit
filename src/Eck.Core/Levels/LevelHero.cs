namespace Eck.Core.Levels;

/// <summary>
/// The player's character in an open level (0.9.61): not a record of the level's file — the project keeps him, one for all its levels
/// (<see cref="Characters.Hero"/>) — but he is dressed and changed as the level's creatures are, with the same undo (<see cref="LevelDocument.SetCharacter"/>
/// of <see cref="Creature"/>).
/// </summary>
public sealed class LevelHero(byte[] record)
{
    /// <summary>What stands for him where a creature of the level is asked for; the level does not have it.</summary>
    public RfcCreature Creature { get; } = RfcCreature.Plain(0, default, 0);

    /// <summary>His record as it is now.</summary>
    public byte[] Record { get; private set; } = record;

    internal void Put(byte[] record) => Record = record;
}
