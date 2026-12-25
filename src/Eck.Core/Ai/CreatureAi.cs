using System.Buffers.Binary;
using Eck.Core.Characters;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Powers;

namespace Eck.Core.Ai;

/// <summary>
/// The AI inputs of a creature record (research ai, <c>research/evidence/ai_report.md</c> §2; reader FUN_100115450,
/// AI constructor FUN_1000afbb0). All sit at fixed places after the worn list, <c>W = 136 + 8·nworn</c>.
/// </summary>
/// <param name="Decay">W+0 f32, 0…1: rot; also an AI input (weaker combat terms, another fear curve) and the look.</param>
/// <param name="Skill">W+12 f32, 0…100: combat skill (×0.01, capped at 1 by the AI).</param>
/// <param name="P0">W+20 byte − 100: no reader found in the exe (kept as it is).</param>
/// <param name="Courage">W+21 byte − 100: start courage, courage floor and recovery → when it flees.</param>
/// <param name="Aggression">W+22 byte − 100: how fast hostility builds toward a disliked character.</param>
/// <param name="P3">W+23 byte − 100: no reader found (kept as it is).</param>
public readonly record struct AiTraits(float Decay, float Skill, int P0, int Courage, int Aggression, int P3);

/// <summary>One sub-chunk at the end of a creature record: <c>{u32 type; u32 len; len bytes}</c>.</summary>
/// <param name="At">Offset of the type field in the record.</param>
/// <param name="Length">Bytes of data after the length field.</param>
public readonly record struct RecordSubChunk(uint Type, int At, int Length)
{
    public int DataAt => At + 8;
    public int End => At + 8 + Length;
}

/// <summary>A power the creature knows: <c>{u32 key; u32 state [; i32 size; size − 4 bytes]}</c>.</summary>
/// <param name="Binding">The binding data with its own size field (empty when <c>state &amp; 0x10000000</c> is clear).</param>
public sealed record NpcPowerEntry(uint Key, uint State, byte[] Binding)
{
    public const uint BindingBit = 0x10000000;
}

/// <summary>
/// The power block of a creature record, sub-chunk <c>0xCDEC01</c> (reader FUN_100115450): f32 capacity, u32 bar[10],
/// u32 n, n entries. The AI casts only from the bar (FUN_1000b7e20); the entries and the capacity are not consulted.
/// </summary>
public sealed class NpcPowers
{
    public const int BarSlots = 10;

    /// <summary>The state the game's own NPC (GdnShaperD) gives every power it knows.</summary>
    public const uint KnownState = 0x5FFF;

    public float Capacity { get; set; }
    public uint[] Bar { get; } = new uint[BarSlots];
    public List<NpcPowerEntry> Entries { get; } = [];

    /// <summary>The keys on the bar, slot order, empty slots left out.</summary>
    public IEnumerable<uint> Keys => Bar.Where(k => k != 0);

    /// <summary>Reads a block; null when it does not walk to its last byte.</summary>
    public static NpcPowers? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 48)
            return null;
        var p = new NpcPowers { Capacity = BinaryPrimitives.ReadSingleLittleEndian(data) };
        for (int k = 0; k < BarSlots; k++)
            p.Bar[k] = BinaryPrimitives.ReadUInt32LittleEndian(data[(4 + 4 * k)..]);
        int n = BinaryPrimitives.ReadInt32LittleEndian(data[44..]);
        int at = 48;
        if (n is < 0 or > 1024)
            return null;
        for (int k = 0; k < n; k++)
        {
            if (at + 8 > data.Length)
                return null;
            uint key = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]), state = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 4)..]);
            at += 8;
            byte[] binding = [];
            if ((state & NpcPowerEntry.BindingBit) != 0)
            {
                if (at + 4 > data.Length)
                    return null;
                int size = BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
                if (size < 4 || at + size > data.Length)
                    return null;
                binding = data.Slice(at, size).ToArray();
                at += size;
            }
            p.Entries.Add(new NpcPowerEntry(key, state, binding));
        }
        return at == data.Length ? p : null;
    }

    public byte[] ToBytes()
    {
        var w = new ByteWriter(48 + 8 * Entries.Count);
        w.F32(Capacity);
        foreach (uint k in Bar)
            w.U32(k);
        w.U32((uint)Entries.Count);
        foreach (var e in Entries)
        {
            w.U32(e.Key);
            w.U32(e.State);
            w.Bytes(e.Binding);
        }
        return w.ToArray();
    }

    public NpcPowers Clone()
    {
        var c = new NpcPowers { Capacity = Capacity };
        Bar.CopyTo(c.Bar, 0);
        c.Entries.AddRange(Entries);
        return c;
    }
}

/// <summary>
/// Reading and writing the AI part of a creature record: the traits at fixed places and the power block among the
/// sub-chunks at the record's end (after block148, list168, list138 — walked as the game's readers do).
/// </summary>
public static class CreatureAi
{
    public const uint PowersTag = 0xCDEC01, PowersTagOld = 0xCDEC02;

    /// <summary>
    /// Powers the AI casts (FUN_1001d3790 → the force, energy and displace tables): force Blast, Barrier, Shell, Strikes;
    /// energy Shock, Shock Weapons; displace Vanish, 0x602, 0x20603, Summon Demon. Mind powers are never cast by the AI.
    /// </summary>
    public static readonly IReadOnlyList<uint> CastableKeys = [0x201, 0x10205, 0x20208, 0x2020B, 0x401, 0x2040B, 0x10601, 0x602, 0x20603, 0x604];

    public static IReadOnlyList<PowerInfo> Castable { get; } = CastableKeys.Select(k => PowerCatalog.Find(k)!).ToList();

    /// <summary>What a creature uses in a fight: the game's AI — these powers, the kit's module — abilities of the project's own.</summary>
    public static bool IsCastable(uint key) => CastableKeys.Contains(key & PowerKey.IdentityMask) || Abilities.AbilityEdits.IsOwn(key);

    /// <summary>The power's name for the user («Взрыв (Blast)»), or its key.</summary>
    public static string PowerTitle(uint key) => PowerCatalog.Find(key) is { } p ? p.Title
        : Abilities.AbilityEdits.IsOwn(key) ? $"своя способность {PowerKey.DomainName(new PowerKey(key).Domain).ToLowerInvariant()} {new PowerKey(key).Number}" : $"сила {key:X}";

    public const int CourageAt = 21, AggressionAt = 22, SkillAt = 12;

    /// <summary>Start of the fixed AI fields (W), −1 when the record does not hold them.</summary>
    public static int TraitsAt(byte[] r)
    {
        if (!CharacterRecord.IsValid(r))
            return -1;
        int w = CharacterRecord.WornAt + 8 * CharacterRecord.WornCount(r);
        return w + 24 <= r.Length ? w : -1;
    }

    public static AiTraits? Traits(byte[] r)
    {
        int w = TraitsAt(r);
        if (w < 0)
            return null;
        return new AiTraits(BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(w)), BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(w + SkillAt)),
                            r[w + 20] - 100, r[w + CourageAt] - 100, r[w + AggressionAt] - 100, r[w + 23] - 100);
    }

    public const int MinTrait = -100, MaxTrait = 100;
    public const float MinSkill = 0, MaxSkill = 100;

    /// <summary>A copy with the given traits changed (null — kept). Courage and aggression −100…100, skill 0…100.</summary>
    public static byte[] WithTraits(byte[] r, int? courage = null, int? aggression = null, float? skill = null)
    {
        int w = TraitsAt(r);
        if (w < 0)
            throw new InvalidDataException("Запись существа не разбирается: черты ИИ менять нельзя");
        var copy = (byte[])r.Clone();
        if (courage is { } c)
            copy[w + CourageAt] = (byte)(Math.Clamp(c, MinTrait, MaxTrait) + 100);
        if (aggression is { } a)
            copy[w + AggressionAt] = (byte)(Math.Clamp(a, MinTrait, MaxTrait) + 100);
        if (skill is { } s)
        {
            if (float.IsNaN(s))
                throw new ArgumentException("Боевое умение — не число");
            BinaryPrimitives.WriteSingleLittleEndian(copy.AsSpan(w + SkillAt), Math.Clamp(s, MinSkill, MaxSkill));
        }
        return copy;
    }

    /// <summary>
    /// Where the sub-chunks begin: after the roles, block148, list168 and list138 of a v7 record, or after the old blocks
    /// of a v5/v6 record (FUN_100114a20). −1 when the record does not walk.
    /// </summary>
    public static int SubChunksAt(byte[] r)
    {
        if (CharacterRecord.Locate(r) is not { } p)
            return -1;
        var w = new Walker(r, 0);
        try
        {
            if (p.Roles >= 0)
            {
                w.At = p.RolesEnd;
                w.Block();                       // block148: relationship memory
                for (uint k = 0, n = w.Count(); k < n; k++)
                {
                    w.Skip(8);                   // list168: per-locale memory
                    w.Block();
                }
            }
            else
            {
                int inventory = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(p.Inventory));
                w.At = p.Inventory + 4 + 12 * inventory;
                w.Skip(8 * (int)w.Count());      // old roles {id; x}
                if (CharacterRecord.Type(r) < 0xCDAC06)
                {
                    w.Skip(16 * (int)w.Count());
                    for (uint k = 0, n = w.Count(); k < n; k++)
                    {
                        w.Skip(8);
                        w.Skip(16 * (int)w.Count());
                    }
                }
                else
                {
                    w.Block();
                    for (uint k = 0, n = w.Count(); k < n; k++)
                    {
                        w.Skip(8);
                        w.Block();
                    }
                }
            }
            w.Skip(8 * (int)w.Count());          // list138
            return w.At;
        }
        catch (InvalidDataException)
        {
            return -1;
        }
    }

    /// <summary>The record's sub-chunks in order; null when they do not end exactly at the record's end.</summary>
    public static List<RecordSubChunk>? SubChunks(byte[] r)
    {
        int at = SubChunksAt(r);
        if (at < 0)
            return null;
        var list = new List<RecordSubChunk>();
        while (at < r.Length)
        {
            if (at + 8 > r.Length)
                return null;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at));
            int length = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at + 4));
            if (length < 0 || (long)at + 8 + length > r.Length)
                return null;
            list.Add(new RecordSubChunk(type, at, length));
            at += 8 + length;
        }
        return list;
    }

    /// <summary>The power block (0xCDEC01, or the old 0xCDEC02); null when there is none or it does not read.</summary>
    public static NpcPowers? Powers(byte[] r)
    {
        if (SubChunks(r) is not { } subs || subs.FirstOrDefault(s => s.Type is PowersTag or PowersTagOld) is not { Length: > 0 } sub)
            return null;
        return NpcPowers.Parse(r.AsSpan(sub.DataAt, sub.Length));
    }

    /// <summary>Why the power block of this record cannot be changed, null when it can.</summary>
    public static string? WhyNoPowers(byte[] r)
    {
        if (CharacterRecord.Type(r) != CharacterRecord.Version7)
            return "запись старой версии игры — силы не правятся";
        if (SubChunks(r) is not { } subs)
            return "хвост записи не разбирается — силы не правятся";
        if (subs.FirstOrDefault(s => s.Type is PowersTag or PowersTagOld) is { Length: > 0 } sub && NpcPowers.Parse(r.AsSpan(sub.DataAt, sub.Length)) == null)
            return "блок сил записи не разбирается — силы не правятся";
        return null;
    }

    /// <summary>
    /// A copy with <paramref name="powers"/> as its power block (null or an empty one — no block, as the game's writer
    /// leaves it out when it has no entries). The block replaces the old one in place or is added at the end; the size
    /// field follows the length.
    /// </summary>
    public static byte[] WithPowers(byte[] r, NpcPowers? powers)
    {
        if (WhyNoPowers(r) is { } why)
            throw new InvalidDataException(why[..1].ToUpperInvariant() + why[1..]);
        var subs = SubChunks(r)!;
        var old = subs.FirstOrDefault(s => s.Type is PowersTag or PowersTagOld);
        bool has = subs.Any(s => s.Type is PowersTag or PowersTagOld);
        bool empty = powers == null || (powers.Entries.Count == 0 && powers.Keys.Any() == false);
        var w = new ByteWriter(r.Length + 128);
        int cut = has ? old.At : r.Length, resume = has ? old.End : r.Length;
        w.Bytes(r.AsSpan(0, cut));
        if (!empty)
        {
            var data = powers!.ToBytes();
            w.U32(PowersTag);
            w.U32((uint)data.Length);
            w.Bytes(data);
        }
        w.Bytes(r.AsSpan(resume));
        var copy = w.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(4), copy.Length - 8);
        return copy;
    }

    /// <summary>
    /// A copy whose bar holds exactly <paramref name="keys"/> (castable powers, at most 10): keys already on the bar stay
    /// in their slots, new ones take the free slots, each new key also gets a known-power entry <c>{key, 0x5FFF}</c>;
    /// entries of castable powers taken off the bar go (entries of other powers stay). No keys and no entries — no block.
    /// </summary>
    public static byte[] WithBar(byte[] r, IReadOnlyList<uint> keys)
    {
        var wanted = keys.Where(k => k != 0).Distinct().ToList();
        if (wanted.Count > NpcPowers.BarSlots)
            throw new ArgumentException($"На панели сил {NpcPowers.BarSlots} мест, а сил {wanted.Count}");
        uint bad = wanted.FirstOrDefault(k => !IsCastable(k));
        if (bad != 0)
            throw new ArgumentException($"{PowerTitle(bad)}: ИИ эту силу не применяет (применяет только силы из своих таблиц: сила, энергия, перемещение)");
        var p = Powers(r)?.Clone() ?? new NpcPowers();
        for (int k = 0; k < NpcPowers.BarSlots; k++)
            if (p.Bar[k] != 0 && !wanted.Contains(p.Bar[k]))
                p.Bar[k] = 0;
        foreach (uint key in wanted.Where(k => !p.Bar.Contains(k)))
            p.Bar[Array.IndexOf(p.Bar, 0u)] = key;
        p.Entries.RemoveAll(e => IsCastable(e.Key) && !wanted.Contains(e.Key) && e.Binding.Length == 0);
        foreach (uint key in wanted.Where(k => p.Entries.All(e => e.Key != k)))
            p.Entries.Add(new NpcPowerEntry(key, NpcPowers.KnownState, []));
        return WithPowers(r, p);
    }

    /// <summary>Walks the record's tail; throws InvalidDataException past its end.</summary>
    private sealed class Walker(byte[] r, int at)
    {
        public int At { get; set; } = at;

        public uint Count()
        {
            Need(4);
            uint n = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(At));
            At += 4;
            if (n > 100000)
                throw new InvalidDataException("count");
            return n;
        }

        public void Skip(int bytes)
        {
            if (bytes < 0)
                throw new InvalidDataException("negative");
            Need(bytes);
            At += bytes;
        }

        /// <summary>FUN_100114990: u32 n; if n ≥ 1: n × 8 bytes; u32 len; len bytes.</summary>
        public void Block()
        {
            uint n = Count();
            if (n >= 1)
            {
                Skip(8 * (int)n);
                Skip((int)Count());
            }
        }

        private void Need(int bytes)
        {
            if ((long)At + bytes > r.Length)
                throw new InvalidDataException("past the end");
        }
    }
}

/// <summary>
/// Guards asleep until an alarm (0.9.39). The record's field at 92 (the character's +0x54: race, sex, beard…) has bit
/// 27 on such a creature: its AI waits (FUN_1000aff80: +0x59). An alarm trigger (flags 0x1102) the player enters without
/// its pass (FUN_1000aa540 → FUN_1001a0560) wakes the sleepers within 800 units of the trigger's centre, along the floor
/// (FUN_1001a02a0 over the level grid's cells, radius DAT_100323c60 = 800): the sound "golem_act", the bit cleared, the
/// player its target (FUN_1001a04e0, FUN_10019ff90). In the game 46 «Golem» and the «GolemBoss» of exanima06 have it.
/// <para>
/// Three things make a guard (0.9.49) [VERIFIED: code; the running game]: the bit; a race of golems — both functions look
/// at bit 0x1000 of the same field, races 17–32, so a man or a skeleton with the bit is not held by it and no alarm calls
/// him; the role Golem Sentry (41) or Golem Boss (45), whose script sets Actor.Activity = 5 — the activity that stands and
/// sleeps (FUN_1000b0120 → FUN_1000b15e0); with another activity the golem walks about.
/// </para>
/// </summary>
public static class AlarmGuards
{
    public const int LookAt = 92;
    public const uint DormantBit = 0x08000000;
    /// <summary>Races 17–32 (race − 1 in bits 8–15 of the field): the golems, the only ones that sleep until an alarm.</summary>
    public const uint GolemBit = 0x1000;
    /// <summary>Roles whose script makes a golem stand and sleep.</summary>
    public const uint SentryRole = 41, BossRole = 45;

    /// <summary>How far from an alarm's centre it wakes sleepers: 800 units (8 m), along the floor.</summary>
    public const float Radius = 800;

    public static bool IsDormant(byte[]? r) =>
        r != null && CharacterRecord.IsValid(r) && r.Length >= LookAt + 4 && (BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(LookAt)) & DormantBit) != 0;

    /// <summary>A race that can sleep until an alarm.</summary>
    public static bool IsGolem(byte[]? r) =>
        r != null && CharacterRecord.IsValid(r) && r.Length >= LookAt + 4 && (BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(LookAt)) & GolemBit) != 0;

    /// <summary>The game keeps it asleep: the bit, a golem, a role that makes it stand.</summary>
    public static bool Sleeps(byte[]? r) =>
        IsDormant(r) && IsGolem(r) && CharacterRecord.Roles(r!) is { } list && list.Any(e => e.Direct && e.Id is SentryRole or BossRole);

    /// <summary>
    /// A golem made a guard asleep until an alarm: the bit, the role Golem Sentry in place of its other activity and the power
    /// crystal it lives by (<see cref="GolemPower"/>: without it no alarm wakes it).
    /// </summary>
    public static byte[] WithGuard(byte[] r, CharacterRoles roles)
    {
        if (!IsGolem(r))
            throw new ArgumentException("Спать до тревоги умеют только големы (расы 17–21)");
        var guard = GolemPower.WithCrystal(WithDormant(r, true));
        return Sleeps(guard) || CharacterRecord.Roles(guard) is not { } list ? guard : CharacterRecord.WithRoles(guard, roles.WithActivity(list, SentryRole));
    }

    /// <summary>A copy with the guard's sleep on or off (the rest of the field as it was).</summary>
    public static byte[] WithDormant(byte[] r, bool on)
    {
        if (!CharacterRecord.IsValid(r) || r.Length < LookAt + 4)
            throw new InvalidDataException("Запись существа не разбирается: сон стража не поставить");
        var copy = (byte[])r.Clone();
        uint f = BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(LookAt));
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(LookAt), on ? f | DormantBit : f & ~DormantBit);
        return copy;
    }

    /// <summary>The record's name, or the creature's number in the level (as its list shows it) when the record has none.</summary>
    public static string Label(int index, byte[] r) =>
        CharacterRecord.Name(r) is { Length: > 0 } name ? name : $"существо #{index + 1}";

    /// <summary>The distance along the floor (X, Z) the game measures.</summary>
    public static float FloorDistance(System.Numerics.Vector3 a, System.Numerics.Vector3 b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>The sleeping guards of <paramref name="creatures"/> an alarm centred at <paramref name="centre"/> wakes, nearest first.</summary>
    public static List<(RfcCreature Creature, string Name, float Distance)> Near(
        IEnumerable<RfcCreature> creatures, Func<RfcCreature, byte[]?> record, System.Numerics.Vector3 centre)
    {
        var list = new List<(RfcCreature, string, float)>();
        int index = -1;
        foreach (var c in creatures)
        {
            index++;
            var r = record(c);
            float d = FloorDistance(c.Position, centre);
            if (d < Radius && IsDormant(r) && IsGolem(r) && !GolemPower.Lacks(r))
                list.Add((c, Label(index, r!), d));
        }
        return list.OrderBy(x => x.Item3).ToList();
    }

    /// <summary>
    /// The golems within 8 m of <paramref name="centre"/> that sleep until no alarm yet but can be made guards, nearest first
    /// (an ambush, 0.9.40; only golems since 0.9.49: no alarm wakes the others).
    /// </summary>
    public static List<(RfcCreature Creature, string Name, float Distance)> Awake(
        IEnumerable<RfcCreature> creatures, Func<RfcCreature, byte[]?> record, System.Numerics.Vector3 centre)
    {
        var list = new List<(RfcCreature, string, float)>();
        int index = -1;
        foreach (var c in creatures)
        {
            index++;
            var r = record(c);
            float d = FloorDistance(c.Position, centre);
            if (d < Radius && IsGolem(r) && (!Sleeps(r) || GolemPower.Lacks(r)))
                list.Add((c, Label(index, r!), d));
        }
        return list.OrderBy(x => x.Item3).ToList();
    }

    /// <summary>The sleeping guards of a level file near <paramref name="centre"/>.</summary>
    public static List<(RfcCreature Creature, string Name, float Distance)> Near(Eck.Core.Formats.Rfc.RfcFile level, System.Numerics.Vector3 centre)
    {
        var creatures = LevelCreatures.Records(level);
        var cbase = creatures.Count > 0 && LevelCreatures.BaseChunk(level) is { } chunk ? CreatureBase.Parse(chunk) : null;
        return Near(creatures, c => c.FromLevelBase ? cbase?.Record(c.Template) : null, centre);
    }
}
