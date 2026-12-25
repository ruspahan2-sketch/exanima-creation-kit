using System.Buffers.Binary;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;

namespace Eck.Core.Items;

/// <summary>
/// The parts of an item's template as the game has them once a level is loaded (0.9.46) [VERIFIED: code FUN_100101d90]: a
/// template of the level that names a source in objdb.rdb takes from it what the item is — the model, how it is worn, the
/// kind of weapon — and keeps its own look: seeds, dyes, materials, pieces, quality, wear and dirt.
/// </summary>
public static class LoadedPart
{
    private const uint Unique = 0xFFFFFFFF;

    /// <summary>
    /// A part (<see cref="RdbPart"/>) of the template a reference names: bit 31 — of the level, else of objdb.rdb; null —
    /// no such template or it has no such part.
    /// </summary>
    public static byte[]? Of(uint reference, uint kind, RdbDatabase? level, RdbDatabase objects)
    {
        uint id = reference & 0x3FFFFFFF;
        if ((reference & 0x80000000) == 0)
            return (reference & 0x40000000) != 0 ? null : objects.Part(id, kind);
        if (level?.Part(id, kind) is not { } own)
            return null;
        uint source = SourceOf(id, level);
        return source == 0 || objects.Part(source, kind) is not { } from ? own : Linked(kind, own, from);
    }

    /// <summary>The template of objdb.rdb a level's template takes its kind from; 0 — it stands alone.</summary>
    public static uint SourceOf(uint id, RdbDatabase level) =>
        level.Part(id, RdbPart.Base) is { Length: >= 24 } b ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;

    private static uint U32(byte[] part, int at) => BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(at));

    private static byte[] Linked(uint kind, byte[] own, byte[] from)
    {
        var part = (byte[])own.Clone();
        void Take(int at, int length)
        {
            if (at + length <= Math.Min(from.Length, part.Length))
                from.AsSpan(at, length).CopyTo(part.AsSpan(at));
        }
        switch (kind)
        {
            case RdbPart.Item:
                Take(0, 20);
                Take(28, 4);
                break;
            case RdbPart.Weapon when own.Length >= Forge.PartSize && from.Length >= Forge.PartSize:
                if (U32(from, 4) == Unique)
                    Take(4, 12);
                BinaryPrimitives.WriteUInt32LittleEndian(part, U32(own, 0) & 0xF0000000 | U32(from, 0) & 0x0FFFFFFF);
                if (!Forge.DrawnAnew(part))
                    Take(0x30, 0x13);
                break;
            case RdbPart.Apparel when own.Length >= ItemStats.ApparelPartSize && from.Length >= ItemStats.ApparelPartSize:
                if (U32(from, Apparel.SeedAt) == Unique)
                    Take(Apparel.SeedAt, 6);
                else if (U32(own, Apparel.SeedAt) == Unique)
                    return (byte[])from.Clone();
                Take(Apparel.ModelAt, 16);
                Take(Apparel.PiecesAt, 160);
                Take(Apparel.CoversAt, 160);
                Take(0x150, 80);
                Take(0x1A6, 3);
                Take(0x220, 4);
                break;
        }
        return part;
    }
}
