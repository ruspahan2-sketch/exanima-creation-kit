using System.Buffers.Binary;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;

namespace Eck.Core.Items;

/// <summary>An item of objdb.rdb as lists show it.</summary>
public sealed record ItemEntry(uint Id, string Title, string? Template, string Kind, int Value, string? Model);

/// <summary>The game's items (objdb.rdb records with an object part 0x100000) for the editor's list and the CLI.</summary>
public static class ItemCatalog
{
    /// <summary>
    /// Every record with an object part, by id; containers, doors, mechanisms and triggers left out, and so are the folders of
    /// the developers' own tool («+Head», «+Misc»): they have a name and nothing else.
    /// </summary>
    public static List<ItemEntry> List(LevelObjects.Globals globals)
    {
        var db = globals.Database;
        var list = new List<ItemEntry>();
        foreach (var e in db.Entries)
        {
            if (db.Record(e.Id) is not { } record || db.Part(e.Id, RdbPart.Item) == null || db.Name(e.Id)?.StartsWith('+') == true)
                continue;
            if (db.Part(e.Id, RdbPart.Container) != null || db.Part(e.Id, RdbPart.Door) != null || db.Part(e.Id, RdbPart.Trigger) != null)
                continue;
            if (db.Part(e.Id, RdbPart.Operative) is { Length: > 0 } op && op[0] != 1)
                continue; // keys (class 1) stay: they are things in a pocket
            int value = ItemStats.Find("value") is { } v ? ItemStats.ReadShown(record, v) ?? 0 : 0;
            list.Add(new ItemEntry(e.Id, Title(globals, e.Id), db.Name(e.Id), ItemStats.KindOf(record), value, db.Model(e.Id)));
        }
        return list;
    }

    /// <summary>The item's shown name (objstrings.rdb, item part +20), else its template name, else its number.</summary>
    public static string Title(LevelObjects.Globals globals, uint id)
    {
        var db = globals.Database;
        if (db.Part(id, RdbPart.Item) is { Length: >= 24 } item)
        {
            uint t = BinaryPrimitives.ReadUInt32LittleEndian(item.AsSpan(20));
            if (t != 0 && (t & 0x80000000) == 0 && globals.Strings?.Text(t) is { } text && !string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }
        return db.Name(id) is { Length: > 0 } name ? name : $"#{id}";
    }

    /// <summary>The item's description in the game (objstrings.rdb, item part +24; the quality mark as <see cref="GameText.QualityToken"/>), null without one.</summary>
    public static string? Description(LevelObjects.Globals globals, uint id)
    {
        if (globals.Database.Part(id, RdbPart.Item) is not { Length: >= 28 } item)
            return null;
        uint t = BinaryPrimitives.ReadUInt32LittleEndian(item.AsSpan(24));
        return t != 0 && (t & 0x80000000) == 0 && globals.Strings?.Text(t) is { } text && !string.IsNullOrWhiteSpace(text) ? GameText.Shown(text.Trim()) : null;
    }
}
