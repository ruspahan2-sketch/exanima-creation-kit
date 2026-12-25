using System.Buffers.Binary;
using System.Text;
using Eck.Core.Assets;

namespace Eck.Core.Levels;

/// <summary>A role of charroles.rdb (research r3 r3_roles.py, r8 §4).</summary>
/// <param name="Id">Its number (what a creature's role entry holds).</param>
/// <param name="Name">The game's name ("Human", "Activity Wait").</param>
/// <param name="Flags">+4: 0x10000 — has a parent; 0x1 — a pair role (works only for one other character).</param>
/// <param name="Parent">+0x18: the parent role.</param>
/// <param name="Weight">+0x20: how much the role's relations count (×0.01).</param>
/// <param name="Script">The script run when the role is given ("Actor.Activity = 2;").</param>
public sealed record CharRole(uint Id, string Name, uint Flags, uint Parent, byte Weight, string Script)
{
    public bool HasParent => (Flags & 0x10000) != 0;

    /// <summary>The role's relations, file order (entries with flag 0x1000).</summary>
    public IReadOnlyList<RoleRelation> Relations { get; init; } = [];
}

/// <summary>
/// A relation of a role toward another role (charroles entry with flag 0x1000: <c>{u32 size; u32 flags; u32 target;
/// u32; i8 v; u8 c}</c>, FUN_1001bb8f0; research ai §3–4).
/// </summary>
/// <param name="Target">The other role (0 — the character a pair role was given for).</param>
/// <param name="Value">Disposition −100…100: + friendly, − hostile.</param>
/// <param name="Restraint">c 0…100: raises the bar to attack (engage threshold 2 + c + 7c², c = value/100).</param>
public readonly record struct RoleRelation(uint Target, sbyte Value, byte Restraint);

/// <summary>What one creature thinks of another by their roles (no memory yet, as on a fresh level).</summary>
/// <param name="By">The role of the first creature whose relation decided (0 — none: neutral).</param>
/// <param name="Toward">The role of the other creature it was about.</param>
/// <param name="Disposition">d = v·weight/100 (the memory part is 0 on a fresh level): + friendly, − hostile.</param>
/// <param name="Restraint">c/100, 0…1.</param>
public readonly record struct RoleAttitude(uint By, uint Toward, float Disposition, float Restraint);

/// <summary>
/// The game's roles (<c>Resource.rpk/charroles.rdb</c>, magic 0xDBCB0D03, the container of objdb.rdb) and the edits
/// of a creature's role list made the way the game makes them. Adding (FUN_1001baf60): the role and its parents;
/// one already in the list gets the "given" bit (the role itself) or one more "inherited" (a parent); the new ones
/// go to the FRONT of the list as one block. Removing is the reverse (the game's RemoveRole FUN_1001bb300 was not
/// read line by line). What roles do (FUN_1001bb8f0, r8 §4.2): a creature's attitude to another = the relation of
/// its FIRST role that has one for a role of the other; the role's script sets what it does (Actor.Activity).
/// A role missing from the file makes the game show «Invalid role ID» — such ids are refused here.
/// </summary>
public sealed class CharacterRoles
{
    public const uint Magic = 0xDBCB0D03;
    public static readonly AssetPath File = new("Resource.rpk", "charroles.rdb");

    /// <summary>Who the creature sides with: roles with relations to other sides (r8 §4.3).</summary>
    public static readonly IReadOnlyList<(uint Id, string Label)> Factions =
    [
        (1, "Человек"),
        (2, "Нежить"),
        (8, "Зомби (Corpse)"),
        (9, "Скелет"),
        (10, "Древний (Ancient)"),
        (11, "Демон"),
        (3, "Животное"),
        (12, "Голем"),
        (16, "Сам за себя (арена: все против всех)"),
        (17, "Отряд 1 (арена)"),
        (18, "Отряд 2 (арена)"),
    ];

    /// <summary>What it does: roles whose script sets Actor.Activity (0 — none: the game's default).</summary>
    public static readonly IReadOnlyList<(uint Id, string Label)> Activities =
    [
        (0, "Бродит (без роли занятия)"),
        (33, "Стоит на месте"),
        (44, "Спит"),
        (43, "Ходит дозором"),
    ];

    /// <summary>Activity roles a new choice replaces (also Activity Roam, 32: no script).</summary>
    private static readonly HashSet<uint> ActivityIds = [32, 33, 43, 44];

    private static readonly HashSet<uint> FactionIds = Factions.Select(f => f.Id).ToHashSet();

    private readonly Dictionary<uint, CharRole> _roles;

    private CharacterRoles(Dictionary<uint, CharRole> roles) => _roles = roles;

    public IReadOnlyCollection<CharRole> All => _roles.Values;

    public static CharacterRoles Load(GameData game) => Parse(game.Read(File));

    public static CharacterRoles Parse(byte[] raw)
    {
        if (raw.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(raw) != Magic)
            throw new InvalidDataException("Это не charroles.rdb");
        int table = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4));
        if (table < 16 || table % 16 != 0 || 8L + table > raw.Length)
            throw new InvalidDataException("charroles.rdb: оглавление не сходится");
        int data = 8 + table;
        var roles = new Dictionary<uint, CharRole>();
        for (int at = 8; at < data - 16; at += 16)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at));
            int offset = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(at + 8));
            int size = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(at + 12));
            if (size < 0x38 || offset < 0 || (long)data + offset + size > raw.Length)
                continue;
            var r = raw.AsSpan(data + offset, size);
            var name = r.Slice(8, 16);
            int zero = name.IndexOf((byte)0);
            int textLength = BinaryPrimitives.ReadInt32LittleEndian(r[0x34..]);
            string script = textLength > 0 && 0x38 + textLength <= size ? Encoding.Latin1.GetString(r.Slice(0x38, textLength)).TrimEnd('\0') : "";
            roles[id] = new CharRole(id, Encoding.Latin1.GetString(zero < 0 ? name : name[..zero]), BinaryPrimitives.ReadUInt32LittleEndian(r[4..]),
                                     BinaryPrimitives.ReadUInt32LittleEndian(r[0x18..]), r[0x20], script) { Relations = RelationsOf(r) };
        }
        return new CharacterRoles(roles);
    }

    /// <summary>
    /// The relation entries of one role record (r3_roles.py): after the header (0x38), the script text (+0x34 bytes),
    /// n1 and n2 tables of 0x14 bytes (+0x24, +0x28), then +0x30 entries {u32 size; u32 flags; u32 target; u32; …}.
    /// A record that does not walk gives none.
    /// </summary>
    private static List<RoleRelation> RelationsOf(ReadOnlySpan<byte> r)
    {
        var list = new List<RoleRelation>();
        long n1 = BinaryPrimitives.ReadUInt32LittleEndian(r[0x24..]), n2 = BinaryPrimitives.ReadUInt32LittleEndian(r[0x28..]);
        long count = BinaryPrimitives.ReadUInt32LittleEndian(r[0x30..]), text = BinaryPrimitives.ReadUInt32LittleEndian(r[0x34..]);
        long at = 0x38 + text + 0x14 * (n1 + n2);
        for (long k = 0; k < count && count < 4096; k++)
        {
            if (at + 16 > r.Length)
                return [];
            int size = BinaryPrimitives.ReadInt32LittleEndian(r[(int)at..]);
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(r[(int)(at + 4)..]);
            if (size < 16 || at + size > r.Length)
                return [];
            if ((flags & 0x1000) != 0 && size >= 18)
                list.Add(new RoleRelation(BinaryPrimitives.ReadUInt32LittleEndian(r[(int)(at + 8)..]), (sbyte)r[(int)(at + 16)], r[(int)(at + 17)]));
            at += size;
        }
        return list;
    }

    /// <summary>The role a new game gives the player (r8 §4.2 item 5).</summary>
    public const uint PlayerRole = 7;

    /// <summary>
    /// The attitude of a creature with roles <paramref name="of"/> toward one with roles <paramref name="toward"/> on a
    /// fresh level (FUN_1001bb8f0 with an empty memory): the FIRST role of <paramref name="of"/>, list order, with a
    /// relation whose target is one of <paramref name="toward"/> decides; none — neutral (all zero).
    /// </summary>
    public RoleAttitude Attitude(IReadOnlyList<RoleEntry> of, IReadOnlyCollection<uint> toward)
    {
        foreach (var e in of)
        {
            if (!_roles.TryGetValue(e.Id, out var role))
                continue;
            foreach (var rel in role.Relations)
                if (rel.Target != 0 && toward.Contains(rel.Target))
                    return new RoleAttitude(e.Id, rel.Target, rel.Value * role.Weight * 0.01f, Math.Min(rel.Restraint, (byte)100) * 0.01f);
        }
        return default;
    }

    /// <summary>
    /// The player's roles for <see cref="Attitude"/>: Player and Human (a new game gives both, r8 §4.2 item 5; the file
    /// gives Player no parent) and their parents. The story role (XA_Unknown…) is left out.
    /// </summary>
    public IReadOnlyCollection<uint> PlayerRoles => Chain(PlayerRole).Union(Chain(HumanRole)).ToList();

    public const uint HumanRole = 1;

    public bool Has(uint id) => _roles.ContainsKey(id);

    public CharRole? Role(uint id) => _roles.GetValueOrDefault(id);

    public string Name(uint id) => _roles.TryGetValue(id, out var r) ? r.Name : $"роль {id}";

    /// <summary>The role and its parents, nearest first.</summary>
    public List<uint> Chain(uint id)
    {
        var chain = new List<uint>();
        uint at = id;
        while (_roles.TryGetValue(at, out var r) && !chain.Contains(at))
        {
            chain.Add(at);
            if (!r.HasParent)
                break;
            at = r.Parent;
        }
        return chain;
    }

    /// <summary>The list with role <paramref name="id"/> given as the game gives it (FUN_1001baf60).</summary>
    public List<RoleEntry> Add(IReadOnlyList<RoleEntry> list, uint id)
    {
        if (!Has(id))
            throw new ArgumentException($"Роли {id} нет в charroles.rdb: игра покажет «Invalid role ID»");
        var result = list.ToList();
        if (result.Any(e => e.Id == id && e.Direct))
            return result;
        var added = new List<RoleEntry>();
        foreach (uint at in Chain(id))
        {
            bool itself = at == id;
            int k = result.FindIndex(e => e.Id == at);
            if (k >= 0)
                result[k] = itself ? result[k] with { Flags = (byte)(result[k].Flags | 1) } : result[k] with { Inherited = (byte)(result[k].Inherited + 1) };
            else
                added.Add(new RoleEntry(at, BitConverter.SingleToUInt32Bits(_roles[at].Weight * 0.01f), (byte)(itself ? 1 : 0), (byte)(itself ? 0 : 1), 0, []));
        }
        added.AddRange(result);
        return added;
    }

    /// <summary>The list without role <paramref name="id"/> given itself; its parents lose one "inherited" (an entry left with nothing goes).</summary>
    public List<RoleEntry> Remove(IReadOnlyList<RoleEntry> list, uint id)
    {
        var result = list.ToList();
        int k = result.FindIndex(e => e.Id == id && e.Direct);
        if (k < 0)
            return result;
        result[k] = result[k] with { Flags = (byte)(result[k].Flags & ~1) };
        foreach (uint parent in Chain(id).Skip(1))
        {
            int p = result.FindIndex(e => e.Id == parent);
            if (p >= 0 && result[p].Inherited > 0)
                result[p] = result[p] with { Inherited = (byte)(result[p].Inherited - 1) };
        }
        result.RemoveAll(e => !e.Direct && e.Inherited == 0);
        return result;
    }

    /// <summary>The side shown for the list: the first given role of <see cref="Factions"/>, 0 — none of them.</summary>
    public static uint FactionOf(IReadOnlyList<RoleEntry> list) => list.FirstOrDefault(e => e.Direct && FactionIds.Contains(e.Id))?.Id ?? 0;

    /// <summary>The activity role given (the first in the list), 0 — none.</summary>
    public static uint ActivityOf(IReadOnlyList<RoleEntry> list) => list.FirstOrDefault(e => e.Direct && ActivityIds.Contains(e.Id))?.Id ?? 0;

    /// <summary>The first role given that is neither a side nor an activity (a story role: «XA Undead Bandit», «Golem Sentry»), 0 — none.</summary>
    public static uint OwnRoleOf(IReadOnlyList<RoleEntry> list) =>
        list.FirstOrDefault(e => e.Direct && !FactionIds.Contains(e.Id) && !ActivityIds.Contains(e.Id))?.Id ?? 0;

    /// <summary>
    /// Another side: the sides given go, the new one is given (front of the list — its relations decide first), the
    /// activity role is given again so it stays first as in the game's records. Other roles stay as they are.
    /// </summary>
    public List<RoleEntry> WithFaction(IReadOnlyList<RoleEntry> list, uint faction)
    {
        uint activity = ActivityOf(list);
        var result = list.ToList();
        foreach (var e in list.Where(e => e.Direct && FactionIds.Contains(e.Id)))
            result = Remove(result, e.Id);
        if (activity != 0)
            result = Remove(result, activity);
        if (faction != 0)
            result = Add(result, faction);
        if (activity != 0)
            result = Add(result, activity);
        return result;
    }

    /// <summary>Another activity (0 — none): the activity roles given go, the new one is given at the front.</summary>
    public List<RoleEntry> WithActivity(IReadOnlyList<RoleEntry> list, uint activity)
    {
        var result = list.ToList();
        foreach (var e in list.Where(e => e.Direct && ActivityIds.Contains(e.Id)))
            result = Remove(result, e.Id);
        return activity != 0 ? Add(result, activity) : result;
    }

    /// <summary>"Activity Patrol* | Skeleton* | Undead+1" — as the research scripts print a list.</summary>
    public string Describe(IReadOnlyList<RoleEntry> list) =>
        list.Count == 0 ? "—" : string.Join(" | ", list.Select(e => Name(e.Id) + (e.Direct ? "*" : "") + (e.Inherited > 0 ? $"+{e.Inherited}" : "")));
}
