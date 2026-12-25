using Eck.Core.Assets;

namespace Eck.Core.Levels;

/// <summary>
/// Every creature of a level has a record of its own in the level's creature base, as in every level of the game (0.9.57; 29 levels, 477 creatures —
/// none share one). The game keeps in the record what is of one body: the lock that guards its talks among it. Two bodies of one record in sight of
/// each other, one of them wounded: <c>FUN_1001cf3a0</c> locks the record of the one who sees and then the same record of the wounded
/// (<c>FUN_1001ced60</c>), and the thread of the world waits for itself for ever — the picture lives on, nobody moves (user's point 31).
/// </summary>
public static class CreatureRecords
{
    /// <summary>The creatures that share a record with one before them get a copy of it; returns how many did.</summary>
    internal static int Separate(CreatureChunk chunk)
    {
        if (CreatureBase.Parse(chunk.Head) is not { } b)
            return 0;
        var taken = new HashSet<uint>();
        int made = 0;
        foreach (var c in chunk.Creatures)
        {
            if (!c.FromLevelBase || taken.Add(c.Template) || b.Record(c.Template) is not { } record)
                continue;
            uint own = b.Add(record, b.Entries.First(e => e.Id == c.Template).X);
            c.SetTemplate(own);
            taken.Add(own);
            made++;
        }
        if (made > 0)
            chunk.Head = b.Write();
        return made;
    }

    /// <summary>A level file where every creature has its own record: the same bytes when it is so already (or it is not a level that can be read).</summary>
    public static byte[] Separate(AssetPath source, byte[] level)
    {
        var doc = new LevelDocument(source, level);
        return doc.Separated > 0 ? doc.Write() : level;
    }
}
