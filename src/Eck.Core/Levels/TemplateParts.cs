using System.Buffers.Binary;
using Eck.Core.Formats.Rdb;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>A template record of objdb.rdb or of a level (0xDBDB): parts <c>{u32 kind; u32 length with this header; data}</c>.</summary>
public static class TemplateRecord
{
    public static List<(uint Kind, byte[] Data)> Parts(byte[] record)
    {
        var list = new List<(uint, byte[])>();
        int p = 0;
        while (p + 8 <= record.Length)
        {
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(p));
            int len = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(p + 4));
            if (len < 8 || p + len > record.Length)
                break;
            list.Add((kind, record.AsSpan(p + 8, len - 8).ToArray()));
            p += len;
        }
        return list;
    }

    public static byte[]? Part(byte[] record, uint kind) => Parts(record).FirstOrDefault(p => p.Kind == kind).Data;

    /// <summary>The record with the first part of <paramref name="kind"/> holding <paramref name="data"/> (the others as they are).</summary>
    public static byte[] WithPart(byte[] record, uint kind, byte[] data)
    {
        var parts = Parts(record);
        int k = parts.FindIndex(p => p.Kind == kind);
        if (k < 0)
            throw new ArgumentException($"В шаблоне нет части 0x{kind:X}");
        parts[k] = (kind, data);
        var w = new ByteWriter(record.Length + data.Length);
        foreach (var (kd, d) in parts)
        {
            w.U32(kd);
            w.U32((uint)(d.Length + 8));
            w.Bytes(d);
        }
        return w.ToArray();
    }
}

/// <summary>One thing of a container: a template (an item, or a table 0x200 the game rolls when the level loads), its variant and place in the panel.</summary>
public readonly record struct ContainerEntry(uint Ref, uint Variant, short X, short Y)
{
    /// <summary>What a rolled table leaves when it gives nothing: {0, 0x100} (FUN_1002067d0).</summary>
    public bool IsEmpty => Ref == 0;
}

/// <summary>
/// Container part 0x20000 (docs/ENTITY_SYSTEM.md §3.5): <c>u16 w, h (panel); u32 0; u16 capacity; u16 largest size
/// class; u32 0, 0; u32 n; n × {u32 ref; u32 variant; i16 x; i16 y}</c>. Places are in 1/80 of a panel unit
/// (FUN_10010a680 × 0.0125).
/// </summary>
public static class ContainerPart
{
    public const int Header = 24;

    public static bool IsValid(byte[] d) => d.Length >= Header && Header + 12L * Count(d) == d.Length;
    public static int Width(byte[] d) => BinaryPrimitives.ReadUInt16LittleEndian(d);
    public static int Height(byte[] d) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(2));
    public static int Capacity(byte[] d) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8));
    /// <summary>The largest size class of a thing it takes (the item part's byte +0x1C, FUN_10024b140).</summary>
    public static int LargestSize(byte[] d) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(0xA));
    public static int Count(byte[] d) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(0x14));

    public static List<ContainerEntry> Entries(byte[] d)
    {
        var list = new List<ContainerEntry>();
        for (int k = 0; k < Count(d); k++)
        {
            var s = d.AsSpan(Header + 12 * k);
            list.Add(new ContainerEntry(BinaryPrimitives.ReadUInt32LittleEndian(s), BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
                                        BinaryPrimitives.ReadInt16LittleEndian(s[8..]), BinaryPrimitives.ReadInt16LittleEndian(s[10..])));
        }
        return list;
    }

    public static byte[] WithEntries(byte[] d, IReadOnlyList<ContainerEntry> entries)
    {
        var w = new ByteWriter(Header + 12 * entries.Count);
        w.Bytes(d.AsSpan(0, 0x14).ToArray());
        w.U32((uint)entries.Count);
        foreach (var e in entries)
        {
            w.U32(e.Ref);
            w.U32(e.Variant);
            w.U16((ushort)e.X);
            w.U16((ushort)e.Y);
        }
        return w.ToArray();
    }

    /// <summary>
    /// A new thing for the panel: spread over a 5 × 3 grid inside it by its number (the game's own default is the
    /// middle, w·40, h·40); variant 0.
    /// </summary>
    public static ContainerEntry NewEntry(byte[] d, uint reference, int number)
    {
        int w = Width(d) * 80, h = Height(d) * 80;
        int col = number % 5, row = number / 5 % 3;
        return new ContainerEntry(reference, 0, (short)Math.Clamp(w * (2 + 3 * col) / 16, 0, short.MaxValue),
                                  (short)Math.Clamp(h * (1 + row) / 4, 0, short.MaxValue));
    }
}

/// <summary>Door part 0x40000 (docs/ENTITY_SYSTEM.md §3.3): u32 flags; u32 ref of the key (or of a mechanism); sounds; zeros.</summary>
public static class DoorPart
{
    public static uint Key(byte[] d) => d.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4)) : 0;

    /// <summary>
    /// What the word at +0 says of a door (work/research/r2 §1.2, FUN_10014ca10): 0x2 — it locks itself when it shuts; 0x8 — a hand
    /// does not take it; 0x10 — a motor opens it on a signal, locked or not, and shuts a hinged one again; 0x40 — a sliding one is
    /// shut by the signal's end too (a hinged one sooner); 0x80 — the signal the other way round.
    /// </summary>
    public const uint SelfLocks = 0x2, NoHand = 0x8, Motor = 0x10, ShutsOnEnd = 0x40, Inverted = 0x80;

    public static uint Flags(byte[] d) => d.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(d) : 0;

    public static byte[] WithFlag(byte[] d, uint flag, bool on)
    {
        var copy = (byte[])d.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy, on ? Flags(d) | flag : Flags(d) & ~flag);
        return copy;
    }

    /// <summary>
    /// A door that a lever, a button or a plate opens and shuts by itself: with the motor. Without it the signal only unlocks the
    /// door — a gate moves by a few centimetres and waits for a hand; with it a gate goes all the way in under two seconds, and shuts
    /// and locks when the signal ends [VERIFIED: in the game, 2026-12-23].
    /// </summary>
    /// <param name="slides">A gate that runs aside: the end of the signal shuts it only with <see cref="ShutsOnEnd"/>.</param>
    public static byte[] Driven(byte[] d, bool slides)
    {
        var with = WithFlag(d, Motor, true);
        return slides ? WithFlag(with, ShutsOnEnd, true) : with;
    }

    public static byte[] WithKey(byte[] d, uint key)
    {
        var copy = (byte[])d.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(4), key);
        return copy;
    }
}

/// <summary>What the operative part 0x10000 says: byte 0 — class (1 key or a used-up thing, 3 lever…), byte 1 — subclass (key: 0 or 1).</summary>
public static class OperativePart
{
    public static bool IsKey(byte[]? d) => d is { Length: >= 2 } && d[0] == 1 && d[1] <= 1;
}

/// <summary>The item part 0x100000: model, flags, texts; byte +0x1C — the size class a container compares with its largest.</summary>
public static class ItemPart
{
    public static int SizeClass(byte[]? d) => d is { Length: > 0x1C } ? d[0x1C] : 0;
}
