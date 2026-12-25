using System.Buffers.Binary;
using System.Text;

namespace Eck.Core.Formats.Rdb;

/// <summary>Part kinds of an object database record (docs/RESEARCH.md §4.5, §4.8).</summary>
public static class RdbPart
{
    public const uint Base = 0x10000000;      // char name[16]; u32 ?; u32 parent (category or source template)
    public const uint Item = 0x100000;        // char model[16]; u32 flags; u32 name string; u32 description …
    public const uint Container = 0x20000;    // inner size and contents
    public const uint Door = 0x40000;         // +4: ref of what opens it (key, lever)
    public const uint Operative = 0x10000;    // byte 0 class (1 key, 2 teleport, 3 lever/lamp, 4 compass, 6/8 fire)
    public const uint Weapon = 0x4000;
    public const uint Apparel = 0x1000;
    public const uint Shield = 0x8000;
    public const uint LootTable = 0x200;
    public const uint Light = 0x100;          // only Torch A01 (assumed: light)
    public const uint Trigger = 0x8000AC07;   // invisible volume: exits, arrivals, checkpoint, dialog zones
    public const uint Map = 0x80000B03;
}

/// <summary>
/// Object database in the format of <c>Resource.rpk/objdb.rdb</c> and of a level's own templates (chunk 0xDBDB):
/// <c>u32 0xDBAC0D09; u32 (n+1)·16; index[n] {u32 id; u32 kind; u32 offset; u32 size}; u32[4] tail; data</c>.
/// A record is a list of parts <c>{u32 kind; u32 length with this header; data}</c>. Read-only here: the level
/// keeps the chunk bytes as they are (the index kind is read by the game and must never be recomputed).
/// </summary>
public sealed class RdbDatabase
{
    public const uint Magic = 0xDBAC0D09;

    public readonly record struct Entry(uint Id, uint Kind, int Offset, int Size);

    private readonly byte[] _raw;
    private readonly int _data;
    private readonly Dictionary<uint, Entry> _byId = new();

    private RdbDatabase(byte[] raw, int data, List<Entry> entries)
    {
        _raw = raw;
        _data = data;
        Entries = entries;
        foreach (var e in entries)
            _byId.TryAdd(e.Id, e);
    }

    public IReadOnlyList<Entry> Entries { get; }

    public static RdbDatabase Parse(byte[] raw)
    {
        if (raw.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(raw) != Magic)
            throw new InvalidDataException("Не база объектов (нет сигнатуры 0xDBAC0D09)");
        // an empty base is written as the 8-byte header alone (the 16-byte tail of the table is left out)
        if (raw.Length == 8)
            return new RdbDatabase(raw, 8, new List<Entry>());
        uint table = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4));
        if (table < 16 || table % 16 != 0 || 8L + table > raw.Length)
            throw new InvalidDataException($"База объектов: неверный размер индекса {table}");
        int data = 8 + (int)table;
        var entries = new List<Entry>();
        for (int at = 8; at < data - 16; at += 16)
        {
            var s = raw.AsSpan(at);
            var e = new Entry(BinaryPrimitives.ReadUInt32LittleEndian(s), BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
                              (int)BinaryPrimitives.ReadUInt32LittleEndian(s[8..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(s[12..]));
            if (e.Offset < 0 || e.Size < 0 || (long)data + e.Offset + e.Size > raw.Length)
                throw new InvalidDataException($"База объектов: запись {e.Id} за пределами данных");
            entries.Add(e);
        }
        return new RdbDatabase(raw, data, entries);
    }

    public bool Contains(uint id) => _byId.ContainsKey(id);

    /// <summary>Kind from the index (what the game reads for door / operative behaviour).</summary>
    public uint KindOf(uint id) => _byId.TryGetValue(id, out var e) ? e.Kind : 0;

    /// <summary>The record's bytes as they are (its parts), null for an unknown id.</summary>
    public byte[]? Record(uint id) => _byId.TryGetValue(id, out var e) ? _raw.AsSpan(_data + e.Offset, e.Size).ToArray() : null;

    /// <summary>Parts of a record in order; empty for an unknown id or a broken record.</summary>
    public List<(uint Kind, byte[] Data)> Parts(uint id)
    {
        var list = new List<(uint, byte[])>();
        if (!_byId.TryGetValue(id, out var e))
            return list;
        var rec = _raw.AsSpan(_data + e.Offset, e.Size);
        int p = 0;
        while (p + 8 <= rec.Length)
        {
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(rec[p..]);
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec[(p + 4)..]);
            if (len < 8 || p + len > rec.Length)
                break;
            list.Add((kind, rec.Slice(p + 8, len - 8).ToArray()));
            p += len;
        }
        return list;
    }

    public byte[]? Part(uint id, uint kind)
    {
        foreach (var (k, d) in Parts(id))
        {
            if (k == kind)
                return d;
        }
        return null;
    }

    /// <summary>Name from the base part (<c>Chest A01</c>, <c>&gt;exanima02</c>), null without one.</summary>
    public string? Name(uint id) => Part(id, RdbPart.Base) is { Length: >= 16 } b ? Text16(b) : null;

    /// <summary>Model of the item part (<c>Objects.rpk</c> entry; <c>@…</c> — built from parts, Factories.rpk).</summary>
    public string? Model(uint id) => Part(id, RdbPart.Item) is { Length: >= 16 } b ? Text16(b) : null;

    public static string Text16(ReadOnlySpan<byte> b)
    {
        int n = b[..16].IndexOf((byte)0);
        return Encoding.Latin1.GetString(b[..(n < 0 ? 16 : n)]);
    }
}
