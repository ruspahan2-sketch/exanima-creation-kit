using System.Buffers.Binary;
using System.Text;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>
/// A level's creature base, sub-chunk 0xCECDDB00 of chunk 0xCAC00001: <c>u32 0xDBACCD00; u32 (n+1)·16;
/// index[n] {u32 id; u32 x; u32 offset; u32 size}; u32[4] tail; data</c> — the layout of objdb.rdb with another magic.
/// What the game does with it (Exanima.exe 0.9.5.2g): the loader FUN_1001ba6a0 keeps the index and the data as they
/// are (the data is the rest of the chunk); the lookup FUN_1001ba230 finds an id by binary search and reads only the
/// offset and the size, so the ids must grow along the index and the field x is not read; the writer FUN_1001ba8c0
/// writes the same three parts back. The game's files pad the data to 1024 bytes; nothing reads the padding.
/// Written back byte for byte while nothing changed.
/// </summary>
public sealed class CreatureBase
{
    public const uint ChunkType = LevelCreatures.Base;
    public const uint Magic = LevelCreatures.BaseMagic;

    public readonly record struct Entry(uint Id, uint X, int Offset, int Size);

    private readonly List<Entry> _entries;
    private readonly byte[] _tail;
    private byte[] _data;

    private CreatureBase(List<Entry> entries, byte[] tail, byte[] data)
    {
        _entries = entries;
        _tail = tail;
        _data = data;
    }

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>The base from its chunk with the 8-byte header (null when it is not one or does not hold together).</summary>
    public static CreatureBase? Parse(ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(chunk) != ChunkType ||
            BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]) != chunk.Length - 8)
            return null;
        var body = chunk[8..];
        if (BinaryPrimitives.ReadUInt32LittleEndian(body) != Magic)
            return null;
        uint table = BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        if (table < 16 || table % 16 != 0 || 8L + table > body.Length)
            return null;
        int data = 8 + (int)table;
        var entries = new List<Entry>();
        for (int at = 8; at < data - 16; at += 16)
        {
            var e = new Entry(BinaryPrimitives.ReadUInt32LittleEndian(body[at..]), BinaryPrimitives.ReadUInt32LittleEndian(body[(at + 4)..]),
                              BinaryPrimitives.ReadInt32LittleEndian(body[(at + 8)..]), BinaryPrimitives.ReadInt32LittleEndian(body[(at + 12)..]));
            if (e.Offset < 0 || e.Size < 0 || (long)data + e.Offset + e.Size > body.Length)
                return null;
            entries.Add(e);
        }
        return new CreatureBase(entries, body.Slice(data - 16, 16).ToArray(), body[data..].ToArray());
    }

    public bool Contains(uint id) => _entries.Any(e => e.Id == id && e.Size > 0);

    /// <summary>The record of template <paramref name="id"/> (a copy), null when there is none.</summary>
    public byte[]? Record(uint id)
    {
        var e = _entries.FirstOrDefault(x => x.Id == id);
        return e.Size > 0 ? _data.AsSpan(e.Offset, e.Size).ToArray() : null;
    }

    public uint MaxId => _entries.Count == 0 ? 0 : _entries.Max(e => e.Id);

    /// <summary>A new template after the last (the game searches the ids by halves): its id.</summary>
    public uint Add(byte[] record, uint x)
    {
        uint id = MaxId + 1;
        _entries.Add(new Entry(id, x, Append(record), record.Length));
        return id;
    }

    /// <summary>Template <paramref name="id"/> takes other bytes (they go at the end of the data; the old stay unread).</summary>
    public void Replace(uint id, byte[] record)
    {
        int k = _entries.FindIndex(e => e.Id == id);
        if (k < 0)
            throw new ArgumentException($"В базе существ нет шаблона {id}");
        _entries[k] = _entries[k] with { Offset = Append(record), Size = record.Length };
    }

    private int Append(byte[] record)
    {
        int at = _data.Length;
        var grown = new byte[at + record.Length];
        _data.CopyTo(grown, 0);
        record.CopyTo(grown, at);
        _data = grown;
        return at;
    }

    /// <summary>The chunk with its header.</summary>
    public byte[] Write()
    {
        int table = (_entries.Count + 1) * 16;
        var w = new ByteWriter(16 + table + _data.Length);
        w.U32(ChunkType);
        w.U32((uint)(8 + table + _data.Length));
        w.U32(Magic);
        w.U32((uint)table);
        foreach (var e in _entries)
        {
            w.U32(e.Id);
            w.U32(e.X);
            w.U32((uint)e.Offset);
            w.U32((uint)e.Size);
        }
        w.Bytes(_tail);
        w.Bytes(_data);
        return w.ToArray();
    }
}

/// <summary>
/// Fields of a character record 0xCDAC05..07 (the creature base's records, docs/CHARACTER_SYSTEM.md §3) that sit at
/// the same place in every version: <c>u32 type; u32 size (after this field); char name[16]; char name2[16]; …;
/// char voice[16] at 72; u32 f54 at 92; {u32 ref; u32 x}[2] in the hands at 100; u8[16]; u32 n at 132;
/// {u32 ref; u32 x}[n] worn from 136</c>. A reference: bit 31 — a template of the level (L), bit 30 — another base,
/// else objdb.rdb (G). The rest of the record is kept as it is.
/// </summary>
public static partial class CharacterRecord
{
    public const int HandsAt = 100, WornCountAt = 132, WornAt = 136;
    public const uint Version7 = 0xCDAC07;

    public static uint Type(byte[] r) => BinaryPrimitives.ReadUInt32LittleEndian(r);
    public static string Name(byte[] r) => Text(r, 8);
    public static string Voice(byte[] r) => Text(r, 72);
    /// <summary>A copy with another name (16 bytes, Latin letters; a longer one is cut).</summary>
    public static byte[] WithName(byte[] r, string name)
    {
        var c = (byte[])r.Clone();
        c.AsSpan(8, 16).Clear();
        int n = 0;
        foreach (char ch in name)
            if (ch is >= ' ' and < (char)127 && n < 15)
                c[8 + n++] = (byte)ch;
        return c;
    }

    /// <summary>The record holds together: type, size and the worn list inside it.</summary>
    public static bool IsValid(byte[] r) =>
        r.Length >= WornAt && Type(r) is >= 0xCDAC05 and <= 0xCDAC07 &&
        BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(4)) == r.Length - 8 &&
        WornCount(r) is >= 0 and < 64 && WornAt + 8 * WornCount(r) <= r.Length;

    /// <summary>The thing in a hand: slot 0 — the weapon hand, 1 — the other (a shield, a second weapon); 0 — empty.</summary>
    public static uint Hand(byte[] r, int slot) => BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(HandsAt + 8 * slot));

    public static int WornCount(byte[] r) => BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(WornCountAt));

    public static List<uint> Worn(byte[] r)
    {
        var list = new List<uint>();
        for (int k = 0; k < WornCount(r); k++)
            list.Add(BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(WornAt + 8 * k)));
        return list;
    }

    /// <summary>A copy with <paramref name="reference"/> in a hand (its second word as the game's records have it: 0).</summary>
    public static byte[] WithHand(byte[] r, int slot, uint reference)
    {
        var copy = (byte[])r.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(HandsAt + 8 * slot), reference);
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(HandsAt + 8 * slot + 4), 0);
        return copy;
    }

    /// <summary>A copy wearing <paramref name="worn"/> (the size field follows the length).</summary>
    public static byte[] WithWorn(byte[] r, IReadOnlyList<uint> worn)
    {
        int old = WornCount(r);
        var w = new ByteWriter(r.Length + 8 * worn.Count);
        w.Bytes(r.AsSpan(0, WornCountAt).ToArray());
        w.U32((uint)worn.Count);
        foreach (var reference in worn)
        {
            w.U32(reference);
            w.U32(0);
        }
        w.Bytes(r.AsSpan(WornAt + 8 * old).ToArray());
        var copy = w.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(4), copy.Length - 8);
        return copy;
    }

    /// <summary>"G23", "L71", "R5" — as the research scripts write a reference.</summary>
    public static string Code(uint reference) => reference == 0 ? "—"
        : ((reference & 0x80000000) != 0 ? "L" : (reference & 0x40000000) != 0 ? "R" : "G") + (reference & 0x3FFFFFFF);

    private static string Text(byte[] r, int at)
    {
        var s = r.AsSpan(at, 16);
        int zero = s.IndexOf((byte)0);
        return Encoding.Latin1.GetString(zero < 0 ? s : s[..zero]);
    }
}
