using System.Buffers.Binary;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>One thing a creature carries: <c>{u32 ref; u32 flags; i16 x; i16 y}</c> (research r8 §1.1).</summary>
/// <param name="Ref">The item: G — objdb.rdb, L — a template of the level; 0 — empty (skipped by the game).</param>
/// <param name="Flags"><see cref="CharacterRecord.Held"/> — the thing is in an active hand; other bits are kept as they are.</param>
/// <param name="X">Where its icon sits in the inventory panel (1/16 of the panel's unit; the game pulls it inside).</param>
/// <param name="Y">Same, down.</param>
public readonly record struct InventoryEntry(uint Ref, uint Flags, short X, short Y)
{
    public bool InHand => (Flags & CharacterRecord.Held) != 0;
}

/// <summary>
/// One role of a creature: <c>{u32 id; f32 w; u8 flags; u8 inherited; u8 nextra; u8 0; u32 extra[nextra]}</c>
/// (research r8 §4.1; written by the game's FUN_1001baf60).
/// </summary>
/// <param name="Id">The role in charroles.rdb.</param>
/// <param name="WBits">f32: the role's weight / 100 when it was added (kept as bits); the relation code does not read it.</param>
/// <param name="Flags">Bit 0 — the role was given itself, not only as a parent of another.</param>
/// <param name="Inherited">How many given roles have this one as a parent.</param>
/// <param name="Pad">The fourth byte (0 in all the game's records).</param>
/// <param name="Extra">The extra words (none in the game's records).</param>
public sealed record RoleEntry(uint Id, uint WBits, byte Flags, byte Inherited, byte Pad, uint[] Extra)
{
    public float W => BitConverter.UInt32BitsToSingle(WBits);

    public bool Direct => (Flags & 1) != 0;
}

/// <summary>A skill of a character: <c>{u16 index; u16 points; u8 n; u8 technique[n]}</c>, the techniques from 1 in the order he takes them up; five thousand points learn one.</summary>
public sealed record SkillRow(ushort Index, ushort Points, byte[] Techniques);

/// <summary>
/// The parts of a character record after the worn list (research r8 §1, readers FUN_100115450 / FUN_1001140a0):
/// <code>
/// 36 bytes (f90 … f180)
/// u32 nskills; {u16 index; u16 value; u8 len; u8 text[len]}[nskills]   skills
/// u32 ninv; {u32 ref; u32 flags; i16 x; i16 y}[ninv]                    the bag (what can be taken from the body)
/// v7 only: u32 nroles; u32 bytes; roles                                 roles
/// … (memory of others, sub-chunks) — kept as it is
/// </code>
/// Where they sit depends on the lengths before them, so every reader walks the record.
/// </summary>
public static partial class CharacterRecord
{
    /// <summary>Flag of an inventory entry: the thing is in an active hand (FUN_100111670, FUN_1001115a0).</summary>
    public const uint Held = 0x100;

    /// <summary>The game's own place for a new thing: x 40, y 4 (FUN_100113a20).</summary>
    public const short NewX = 40, NewY = 4;

    private const int AfterWorn = 36;

    /// <summary>Where the parts begin: skills, the bag, roles (−1 for a record of an older version), the end of roles.</summary>
    public readonly record struct Places(int Skills, int Inventory, int Roles, int RolesEnd);

    /// <summary>The parts' places, null when the record does not hold them together.</summary>
    public static Places? Locate(byte[] r)
    {
        if (!IsValid(r))
            return null;
        int at = WornAt + 8 * WornCount(r) + AfterWorn;
        int skills = at;
        if (!Fits(r, at, 4))
            return null;
        int n = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at));
        at += 4;
        if (n is < 0 or > 64)
            return null;
        for (int k = 0; k < n; k++)
        {
            if (!Fits(r, at, 5))
                return null;
            at += 5 + r[at + 4];
        }
        int inventory = at;
        if (!Fits(r, at, 4))
            return null;
        n = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at));
        if (n is < 0 or > 4096 || !Fits(r, at + 4, 12 * n))
            return null;
        at += 4 + 12 * n;
        if (Type(r) != Version7)
            return new Places(skills, inventory, -1, -1);
        if (!Fits(r, at, 8))
            return null;
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at + 4));
        if (bytes < 0 || !Fits(r, at + 8, bytes))
            return null;
        return new Places(skills, inventory, at, at + 8 + bytes);
    }

    /// <summary>The skills (window K of the game); null when the record does not hold together.</summary>
    public static List<SkillRow>? Skills(byte[] r)
    {
        if (Locate(r) is not { } p)
            return null;
        var list = new List<SkillRow>();
        int n = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(p.Skills));
        for (int k = 0, at = p.Skills + 4; k < n; k++)
        {
            int length = r[at + 4];
            list.Add(new SkillRow(BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(at)), BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(at + 2)), r.AsSpan(at + 5, length).ToArray()));
            at += 5 + length;
        }
        return list;
    }

    /// <summary>A copy with <paramref name="skills"/>; one without a technique is left out, as the game's writer does.</summary>
    public static byte[] WithSkills(byte[] r, IReadOnlyList<SkillRow> skills)
    {
        var p = Locate(r) ?? throw new InvalidDataException("Запись существа не разбирается: навыки менять нельзя");
        var there = skills.Where(s => s.Techniques.Length > 0).ToList();
        var w = new ByteWriter(r.Length + 12 * there.Count);
        w.Bytes(r.AsSpan(0, p.Skills).ToArray());
        w.U32((uint)there.Count);
        foreach (var s in there)
        {
            w.U16(s.Index);
            w.U16(s.Points);
            w.Bytes([(byte)s.Techniques.Length]);
            w.Bytes(s.Techniques);
        }
        w.Bytes(r.AsSpan(p.Inventory).ToArray());
        return Sized(w.ToArray());
    }

    /// <summary>What the creature carries (its own list, as the game's records hold it); empty when the record does not hold together.</summary>
    public static List<InventoryEntry> Inventory(byte[] r)
    {
        var list = new List<InventoryEntry>();
        if (Locate(r) is not { } p)
            return list;
        int n = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(p.Inventory));
        for (int k = 0, at = p.Inventory + 4; k < n; k++, at += 12)
            list.Add(new InventoryEntry(BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at)), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at + 4)),
                                        BinaryPrimitives.ReadInt16LittleEndian(r.AsSpan(at + 8)), BinaryPrimitives.ReadInt16LittleEndian(r.AsSpan(at + 10))));
        return list;
    }

    /// <summary>A copy carrying <paramref name="items"/> (the size field follows the length).</summary>
    public static byte[] WithInventory(byte[] r, IReadOnlyList<InventoryEntry> items)
    {
        var p = Locate(r) ?? throw new InvalidDataException("Запись существа не разбирается: сумку менять нельзя");
        int old = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(p.Inventory));
        var w = new ByteWriter(r.Length + 12 * items.Count);
        w.Bytes(r.AsSpan(0, p.Inventory).ToArray());
        w.U32((uint)items.Count);
        foreach (var e in items)
        {
            w.U32(e.Ref);
            w.U32(e.Flags);
            w.U16(unchecked((ushort)e.X));
            w.U16(unchecked((ushort)e.Y));
        }
        w.Bytes(r.AsSpan(p.Inventory + 4 + 12 * old).ToArray());
        return Sized(w.ToArray());
    }

    /// <summary>
    /// A copy with <paramref name="reference"/> in a hand and the bag kept in step the way the game keeps it
    /// (FUN_100111670): the "in hand" entry of the old thing goes (one; <paramref name="sourceOf"/> tells which game
    /// item a level template copies — the game's Zombie01 holds G23 and carries its level copy L2768), the new thing
    /// gets <c>{ref, 0x100, 40, 4}</c> at the end. A record whose bag does not read keeps the bag as it is.
    /// </summary>
    public static byte[] WithHeld(byte[] r, int slot, uint reference, Func<uint, uint>? sourceOf = null)
    {
        uint old = Hand(r, slot);
        var copy = WithHand(r, slot, reference);
        if (Locate(copy) == null || old == reference)
            return copy;
        var items = Inventory(copy);
        if (old != 0)
        {
            int k = items.FindIndex(e => e.InHand && e.Ref == old);
            if (k < 0 && sourceOf != null)
                k = items.FindIndex(e => e.InHand && (e.Ref & 0x80000000) != 0 && sourceOf(e.Ref) == old);
            if (k >= 0)
                items.RemoveAt(k);
        }
        if (reference != 0)
        {
            int holding = Hand(copy, 0) == reference ? 1 : 0;
            holding += Hand(copy, 1) == reference ? 1 : 0;
            if (items.Count(e => e.InHand && e.Ref == reference) < holding)
                items.Add(new InventoryEntry(reference, Held, NewX, NewY));
        }
        return WithInventory(copy, items);
    }

    /// <summary>
    /// A free place in the panel for the i-th new thing: (40, 4), (140, 4), (240, 4), (40, 94)… — the game's own place
    /// first, then a grid so the icons do not lie on each other (any place works: the game pulls icons into the panel).
    /// </summary>
    public static (short X, short Y) PlaceFor(IReadOnlyList<InventoryEntry> items)
    {
        for (int k = 0; ; k++)
        {
            short x = (short)(NewX + 100 * (k % 3)), y = (short)(NewY + 90 * (k / 3));
            if (!items.Any(e => !e.InHand && e.X == x && e.Y == y))
                return (x, y);
        }
    }

    /// <summary>The roles in the record's order (the newest first); null for a record of an older version or one that does not hold together.</summary>
    public static List<RoleEntry>? Roles(byte[] r)
    {
        if (Locate(r) is not { Roles: >= 0 } p)
            return null;
        int n = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(p.Roles));
        var list = new List<RoleEntry>();
        int at = p.Roles + 8;
        for (int k = 0; k < n; k++)
        {
            if (at + 12 > p.RolesEnd)
                return null;
            int extra = r[at + 10];
            if (at + 12 + 4 * extra > p.RolesEnd)
                return null;
            var words = new uint[extra];
            for (int j = 0; j < extra; j++)
                words[j] = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at + 12 + 4 * j));
            list.Add(new RoleEntry(BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at)), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at + 4)),
                                   r[at + 8], r[at + 9], r[at + 11], words));
            at += 12 + 4 * extra;
        }
        return at == p.RolesEnd ? list : null;
    }

    /// <summary>A copy with <paramref name="roles"/> (count and byte length written as the game's writer does).</summary>
    public static byte[] WithRoles(byte[] r, IReadOnlyList<RoleEntry> roles)
    {
        if (Locate(r) is not { Roles: >= 0 } p)
            throw new InvalidDataException("Роли есть только в записи версии 7 (0xCDAC07)");
        var blob = new ByteWriter(16 * roles.Count + 16);
        foreach (var e in roles)
        {
            blob.U32(e.Id);
            blob.U32(e.WBits);
            blob.Bytes([e.Flags, e.Inherited, (byte)e.Extra.Length, e.Pad]);
            foreach (var x in e.Extra)
                blob.U32(x);
        }
        var bytes = blob.ToArray();
        var w = new ByteWriter(r.Length + bytes.Length);
        w.Bytes(r.AsSpan(0, p.Roles).ToArray());
        w.U32((uint)roles.Count);
        w.U32((uint)bytes.Length);
        w.Bytes(bytes);
        w.Bytes(r.AsSpan(p.RolesEnd).ToArray());
        return Sized(w.ToArray());
    }

    private static bool Fits(byte[] r, int at, int length) => at >= 0 && length >= 0 && (long)at + length <= r.Length;

    private static byte[] Sized(byte[] copy)
    {
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(4), copy.Length - 8);
        return copy;
    }
}
