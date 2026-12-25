using System.Buffers.Binary;
using System.Text;
using Eck.Core.IO;

namespace Eck.Core.Talk;

/// <summary>A variable a role keeps for each creature that has it (a script writes it as <c>Role.Name</c>).</summary>
public sealed record RoleVariable(string Name, uint Word);

/// <summary>
/// What a role says about another role (research r3, r8, talk §2): <c>u32 size; u32 flags; u32 role; u32 x; i8 v; u8 c; u16; blocks</c>.
/// The blocks stand in the order of the bits: 0x1 — not seen in the game's file, kept as it is; 0x2 — a talk; 0x4 — the script
/// run when the creature sees the other (FUN_1001bd210); 0x20, 0x40 — two more scripts («Corlian»: GameEvent; golems:
/// <c>result = Actor[1].HasItem(…)</c>); 0x1000 — the disposition and restraint count.
/// </summary>
public sealed class RoleRelationEntry
{
    public const uint TalkBit = 0x2, MeetBit = 0x4, Script20Bit = 0x20, Script40Bit = 0x40, RelationBit = 0x1000;

    public uint Flags { get; set; }
    /// <summary>The other role; 0 — anyone.</summary>
    public uint Target { get; set; }
    /// <summary>0xC0000000 + a level's number: only for the actor <see cref="Target"/> of that level.</summary>
    public uint Level { get; set; }
    public sbyte Value { get; set; }
    public byte Restraint { get; set; }
    public ushort Rest { get; set; }
    public byte[]? Block1 { get; set; }
    public TalkGraph? Talk { get; set; }
    public string? Meet { get; set; }
    public string? Script20 { get; set; }
    public string? Script40 { get; set; }
}

/// <summary>
/// One role of charroles.rdb, whole (research r3 r3_roles.py, talk §2):
/// <c>u32 size; u32 flags; char name[16]; u32 parent; u32; u8 weight; u8[3]; u32 n1; u32 n2; u32; u32 entries; u32 text bytes;
/// text; n1 × {char name[16]; u32}; n2 × 20 bytes; entries</c>.
/// </summary>
public sealed class RoleRecord
{
    public const uint ParentBit = 0x10000, PairBit = 0x1;

    public uint Flags { get; set; }
    public string Name { get; set; } = "";
    public uint Parent { get; set; }
    public uint Word1C { get; set; }
    public byte Weight { get; set; } = 100;
    public byte[] Bytes21 { get; set; } = new byte[3];
    public uint Word2C { get; set; }
    /// <summary>Run when the role is given («Actor.Activity = 2;»).</summary>
    public string Script { get; set; } = "";
    public List<RoleVariable> Variables { get; set; } = [];
    public List<byte[]> Table2 { get; set; } = [];
    public List<RoleRelationEntry> Entries { get; set; } = [];

    public static RoleRecord Read(ReadOnlySpan<byte> r, Encoding text)
    {
        if (r.Length < 0x38 || U32(r, 0) != r.Length)
            throw new InvalidDataException("Роль: длина записи не сходится");
        var role = new RoleRecord
        {
            Flags = U32(r, 4), Name = NameAt(r.Slice(8, 16), text), Parent = U32(r, 0x18), Word1C = U32(r, 0x1C),
            Weight = r[0x20], Bytes21 = r.Slice(0x21, 3).ToArray(), Word2C = U32(r, 0x2C),
        };
        uint n1 = U32(r, 0x24), n2 = U32(r, 0x28), entries = U32(r, 0x30), bytes = U32(r, 0x34);
        int at = 0x38;
        role.Script = text.GetString(Take(r, ref at, bytes));
        for (uint i = 0; i < n1; i++)
        {
            var v = Take(r, ref at, 20);
            role.Variables.Add(new RoleVariable(NameAt(v[..16], text), U32(v, 16)));
        }
        for (uint i = 0; i < n2; i++)
            role.Table2.Add(Take(r, ref at, 20).ToArray());
        for (uint i = 0; i < entries; i++)
        {
            uint size = U32(r, at);
            var e = Take(r, ref at, size);
            if (size < 20)
                throw new InvalidDataException($"Роль «{role.Name}»: запись о другой роли короче 20 байт");
            var entry = new RoleRelationEntry
            {
                Flags = U32(e, 4), Target = U32(e, 8), Level = U32(e, 12), Value = (sbyte)e[16], Restraint = e[17],
                Rest = BinaryPrimitives.ReadUInt16LittleEndian(e[18..]),
            };
            int p = 20;
            if ((entry.Flags & 1) != 0)
                entry.Block1 = Take(e, ref p, U32(e, p) + 4).ToArray();
            if ((entry.Flags & RoleRelationEntry.TalkBit) != 0)
            {
                entry.Talk = TalkGraph.Read(e[p..], text, out int length);
                p += length;
            }
            if ((entry.Flags & RoleRelationEntry.MeetBit) != 0)
                entry.Meet = TextAt(e, ref p, text);
            if ((entry.Flags & RoleRelationEntry.Script20Bit) != 0)
                entry.Script20 = TextAt(e, ref p, text);
            if ((entry.Flags & RoleRelationEntry.Script40Bit) != 0)
                entry.Script40 = TextAt(e, ref p, text);
            if (p != e.Length)
                throw new InvalidDataException($"Роль «{role.Name}»: у записи о роли {entry.Target} лишние {e.Length - p} байт");
            role.Entries.Add(entry);
        }
        if (at != r.Length)
            throw new InvalidDataException($"Роль «{role.Name}»: лишние {r.Length - at} байт");
        return role;
    }

    /// <summary>The record's bytes. The flags of the entries follow what they hold.</summary>
    public byte[] Write(Func<string, byte[]> text)
    {
        var w = new ByteWriter(1024);
        w.U32(0);
        w.U32(Flags);
        PutName(w, Name, text);
        w.U32(Parent);
        w.U32(Word1C);
        w.Bytes([Weight, .. Bytes21]);
        w.U32((uint)Variables.Count);
        w.U32((uint)Table2.Count);
        w.U32(Word2C);
        w.U32((uint)Entries.Count);
        var script = text(Script);
        w.U32((uint)script.Length);
        w.Bytes(script);
        foreach (var v in Variables)
        {
            PutName(w, v.Name, text);
            w.U32(v.Word);
        }
        foreach (var t in Table2)
            w.Bytes(t);
        foreach (var e in Entries)
        {
            var b = new ByteWriter(256);
            uint flags = e.Flags & ~(1u | RoleRelationEntry.TalkBit | RoleRelationEntry.MeetBit | RoleRelationEntry.Script20Bit | RoleRelationEntry.Script40Bit);
            if (e.Block1 != null)
                flags |= 1;
            if (e.Talk != null)
                flags |= RoleRelationEntry.TalkBit;
            if (e.Meet != null)
                flags |= RoleRelationEntry.MeetBit;
            if (e.Script20 != null)
                flags |= RoleRelationEntry.Script20Bit;
            if (e.Script40 != null)
                flags |= RoleRelationEntry.Script40Bit;
            b.U32(0);
            b.U32(flags);
            b.U32(e.Target);
            b.U32(e.Level);
            b.Bytes([(byte)e.Value, e.Restraint]);
            b.U16(e.Rest);
            if (e.Block1 != null)
                b.Bytes(e.Block1);
            if (e.Talk != null)
                b.Bytes(e.Talk.Write(text));
            foreach (var s in new[] { e.Meet, e.Script20, e.Script40 })
            {
                if (s == null)
                    continue;
                var t = text(s);
                b.U32((uint)t.Length);
                b.Bytes(t);
            }
            var bytes = b.ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)bytes.Length);
            w.Bytes(bytes);
        }
        var all = w.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(all, (uint)all.Length);
        return all;
    }

    private static string TextAt(ReadOnlySpan<byte> b, ref int at, Encoding text)
    {
        uint n = U32(b, at);
        at += 4;
        return text.GetString(Take(b, ref at, n));
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> b, ref int at, uint length)
    {
        if (length > (uint)Math.Max(0, b.Length - at))
            throw new InvalidDataException("Роль обрывается");
        var s = b.Slice(at, (int)length);
        at += (int)length;
        return s;
    }

    private static uint U32(ReadOnlySpan<byte> b, int at) =>
        at >= 0 && at + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) : throw new InvalidDataException("Роль обрывается");

    private static string NameAt(ReadOnlySpan<byte> b, Encoding text)
    {
        int n = b.IndexOf((byte)0);
        return text.GetString(n < 0 ? b : b[..n]);
    }

    private static void PutName(ByteWriter w, string name, Func<string, byte[]> text)
    {
        var b = text(name);
        if (b.Length > 16)
            throw new InvalidDataException($"Имя «{name}» длиннее 15 знаков");
        w.Bytes(b);
        w.Bytes(new byte[16 - b.Length]);
    }
}

/// <summary>
/// The file of roles (<c>Resource.rpk/charroles.rdb</c>, the container of objdb.rdb with the magic 0xDBCB0D03): read whole,
/// changed by adding roles and putting others in place of the game's; all other bytes stay as they are.
/// </summary>
public sealed class RoleFile
{
    public const uint Magic = 0xDBCB0D03;

    private readonly record struct Entry(uint Id, uint Kind, int Offset, int Size);

    private readonly List<Entry> _entries = [];
    private readonly byte[] _tail;
    private readonly byte[] _data;
    private readonly Dictionary<uint, byte[]> _changed = [];

    private RoleFile(byte[] tail, byte[] data) => (_tail, _data) = (tail, data);

    public static RoleFile Parse(byte[] raw)
    {
        if (raw.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(raw) != Magic)
            throw new InvalidDataException("Это не charroles.rdb");
        int table = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4));
        if (table < 16 || table % 16 != 0 || 8L + table > raw.Length)
            throw new InvalidDataException("charroles.rdb: оглавление не сходится");
        int start = 8 + table;
        var f = new RoleFile(raw.AsSpan(start - 16, 16).ToArray(), raw.AsSpan(start).ToArray());
        for (int at = 8; at < start - 16; at += 16)
        {
            var s = raw.AsSpan(at);
            var e = new Entry(BinaryPrimitives.ReadUInt32LittleEndian(s), BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
                              BinaryPrimitives.ReadInt32LittleEndian(s[8..]), BinaryPrimitives.ReadInt32LittleEndian(s[12..]));
            if (e.Offset < 0 || e.Size < 0x38 || (long)e.Offset + e.Size > f._data.Length)
                throw new InvalidDataException($"charroles.rdb: роль {e.Id} за пределами данных");
            f._entries.Add(e);
        }
        return f;
    }

    public IEnumerable<uint> Ids => _entries.Select(e => e.Id).Concat(_changed.Keys.Where(k => _entries.All(e => e.Id != k))).OrderBy(i => i);

    public bool Has(uint id) => _changed.ContainsKey(id) || _entries.Any(e => e.Id == id);

    /// <summary>The bytes of a role as they are now, null when there is none.</summary>
    public byte[]? Record(uint id)
    {
        if (_changed.TryGetValue(id, out var own))
            return own;
        int k = _entries.FindIndex(e => e.Id == id);
        return k < 0 ? null : _data.AsSpan(_entries[k].Offset, _entries[k].Size).ToArray();
    }

    /// <summary>Adds a role or puts another in its place.</summary>
    public void Put(uint id, byte[] record)
    {
        if (id == 0 || record.Length < 0x38)
            throw new ArgumentException($"Роль {id}: нечего записать");
        _changed[id] = record;
    }

    /// <summary>
    /// The file: the game's bytes, then the changed roles; the index by numbers (the game finds a role by halving:
    /// FUN_10026ecc0).
    /// </summary>
    public byte[] Write()
    {
        var entries = new List<Entry>(_entries);
        var added = new ByteWriter(4096);
        foreach (var (id, bytes) in _changed.OrderBy(c => c.Key))
        {
            var at = new Entry(id, entries.FirstOrDefault(e => e.Id == id).Kind, _data.Length + added.Position, bytes.Length);
            added.Bytes(bytes);
            int k = entries.FindIndex(e => e.Id == id);
            if (k >= 0)
                entries[k] = at;
            else
                entries.Add(at);
        }
        entries.Sort((a, b) => a.Id.CompareTo(b.Id));
        var w = new ByteWriter(24 + entries.Count * 16 + _data.Length + added.Position);
        w.U32(Magic);
        w.U32((uint)((entries.Count + 1) * 16));
        foreach (var e in entries)
        {
            w.U32(e.Id);
            w.U32(e.Kind);
            w.I32(e.Offset);
            w.I32(e.Size);
        }
        w.Bytes(_tail);
        w.Bytes(_data);
        w.Bytes(added.ToArray());
        return w.ToArray();
    }
}
