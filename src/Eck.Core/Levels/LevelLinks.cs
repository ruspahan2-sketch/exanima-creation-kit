using System.Buffers.Binary;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Game;

namespace Eck.Core.Levels;

/// <summary>
/// The operative part 0x10000 of a mechanism (docs/ENTITY_SYSTEM.md §3.4): class, subclass, flags, value, timer and
/// the two targets of its signal <c>refA</c> (+8), <c>refB</c> (+0xC) — references to templates.
/// </summary>
public static class OperativeFields
{
    public const int FlagsAt = 2, ValueAt = 4, TimerAt = 6, RefAAt = 8, RefBAt = 0xC;

    public static int Class(byte[] d) => d.Length > 0 ? d[0] : -1;
    public static int Subclass(byte[] d) => d.Length > 1 ? d[1] : -1;
    public static int Flags(byte[] d) => d.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(FlagsAt)) : 0;
    public static int Value(byte[] d) => d.Length >= 6 ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ValueAt)) : 0;
    public static int Timer(byte[] d) => d.Length >= 8 ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(TimerAt)) : 0;
    public static uint Target(byte[] d, LinkField field) =>
        d.Length >= 16 ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(field == LinkField.A ? RefAAt : RefBAt)) : 0;

    public static byte[] WithTarget(byte[] d, LinkField field, uint reference) => With(d, c =>
        BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(field == LinkField.A ? RefAAt : RefBAt), reference));

    public static byte[] WithFlags(byte[] d, int flags) => With(d, c => BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(FlagsAt), (ushort)flags));

    public static byte[] WithTimer(byte[] d, int timer) => With(d, c => BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(TimerAt), (ushort)timer));

    /// <summary>A lever's timer in seconds: tenths of a second (FUN_10014b520 adds timer × 100 to the world's clock in ms).</summary>
    public static double TimerSeconds(int timer) => timer * GameTime.LeverTimerSeconds;

    /// <summary>
    /// What a lever with a timer does by itself (FUN_10014b410), empty without one: «через 5 с ручка сама вернётся и
    /// пошлёт «выкл»». A lever with a spring (flag 2) goes back at once, its timer changes nothing (FUN_10014b630).
    /// </summary>
    public static string Return(byte[] d) => Class(d) == 3 && (Flags(d) & 2) == 0 && Timer(d) is > 0 and var t
        ? $"через {TimerSeconds(t):0.#} с ручка сама вернётся" + ((Flags(d) & 8) == 0 ? " и пошлёт «выкл»" : "")
        : "";

    private static byte[] With(byte[] d, Action<byte[]> change)
    {
        if (d.Length < 16)
            throw new ArgumentException("Часть механизма короче 16 байт");
        var copy = (byte[])d.Clone();
        change(copy);
        return copy;
    }

    /// <summary>A mechanism that sends a signal when used: a lever (class 3, not the lamp switch 3/6), a button or plate (5), a secret switch (0/1).</summary>
    public static bool SendsSignal(byte[]? d) => d is { Length: >= 16 } && (d[0] == 3 && d[1] != 6 || d[0] == 5 || d[0] == 0 && d[1] == 1);

    /// <summary>A lamp that its own handle lights and puts out (class 3, subclass 6): it sends nothing.</summary>
    public static bool IsLampSwitch(byte[]? d) => d is { Length: >= 2 } && d[0] == 3 && d[1] == 6;

    /// <summary>What a signal can reach: a door (by its part), a fire or electricity (6), a button (5), logic (7).</summary>
    public static bool TakesSignal(byte[]? operative, bool door) =>
        door || operative is { Length: > 0 } && operative[0] is 5 or 6 or 7;
}

/// <summary>Which target of a mechanism: <c>refA</c> (the main one) or <c>refB</c> (the second one, a mask, the failure).</summary>
public enum LinkField
{
    A,
    B,
}

/// <summary>One link of the level: a template whose field points to a template.</summary>
public readonly record struct LevelLink(uint From, LinkField Field, uint To);

public static class LevelLinks
{
    /// <summary>All mechanism links of a template table (refA and refB of every operative part that is not 0).</summary>
    public static List<LevelLink> All(RdbDatabase table)
    {
        var list = new List<LevelLink>();
        foreach (var e in table.Entries)
        {
            if (table.Part(e.Id, RdbPart.Operative) is not { Length: >= 16 } op || op[0] == 1)
                continue;
            uint from = RfcObjectInstance.LevelTemplateBit | e.Id;
            foreach (var field in new[] { LinkField.A, LinkField.B })
            {
                if (OperativeFields.Target(op, field) is var to and not 0)
                    list.Add(new LevelLink(from, field, to));
            }
        }
        return list;
    }

    /// <summary>The links that end at a template.</summary>
    public static List<LevelLink> To(RdbDatabase table, uint reference) => All(table).Where(l => l.To == reference).ToList();

    /// <summary>The table with every mechanism field pointing to <paramref name="from"/> pointing to <paramref name="to"/>.</summary>
    public static byte[] Retarget(byte[] table, uint from, uint to)
    {
        var db = RdbDatabase.Parse(table);
        foreach (var link in All(db).Where(l => l.To == from).Select(l => l.From).Distinct().ToList())
        {
            uint id = link & 0x3FFFFFFF;
            var record = RdbDatabase.Parse(table).Record(id)!;
            var op = TemplateRecord.Part(record, RdbPart.Operative)!;
            foreach (var field in new[] { LinkField.A, LinkField.B })
            {
                if (OperativeFields.Target(op, field) == from)
                    op = OperativeFields.WithTarget(op, field, to);
            }
            table = LevelTemplates.Replace(table, id, TemplateRecord.WithPart(record, RdbPart.Operative, op));
        }
        return table;
    }
}

/// <summary>
/// Changes to the level's templates made as one edit (LevelDocument.ChangeTemplates): objects take templates of their
/// own, records get other bytes. The game sends a signal to the first object of the level with the target template,
/// so an object that must be reached alone gets a template only it uses (<see cref="Own"/>).
/// </summary>
public sealed class TemplateChange
{
    private readonly IReadOnlyList<RfcObjectInstance> _instances;
    private readonly Dictionary<RfcObjectInstance, uint> _refs = new(ReferenceEqualityComparer.Instance);

    internal TemplateChange(byte[] table, IReadOnlyList<RfcObjectInstance> instances)
    {
        Table = table;
        _instances = instances;
    }

    public byte[] Table { get; private set; }
    internal IReadOnlyDictionary<RfcObjectInstance, uint> Refs => _refs;

    /// <summary>The reference an object has in this change.</summary>
    public uint RefOf(RfcObjectInstance inst) => _refs.TryGetValue(inst, out var r) ? r : inst.Ref;

    /// <summary>
    /// The object gets a level template only it uses (its reference returned): its own when it already has one; else
    /// a copy after the last (of objdb.rdb's <paramref name="game"/> for an object of the game's template — the copy
    /// stays linked to its source, as the game's own). When the object was the first of a shared template — the one
    /// the links to that template reach — those links go to its new template with it.
    /// </summary>
    public uint Own(RfcObjectInstance inst, RdbDatabase? game)
    {
        uint reference = RefOf(inst);
        bool level = (reference & RfcObjectInstance.LevelTemplateBit) != 0;
        var sharing = _instances.Where(i => RefOf(i) == reference).ToList();
        if (level && sharing.Count == 1)
            return reference;
        uint id = reference & 0x3FFFFFFF;
        byte[] record;
        uint kind;
        if (level)
        {
            var db = RdbDatabase.Parse(Table);
            record = db.Record(id) ?? throw new InvalidOperationException($"В уровне нет шаблона L{id}");
            kind = db.KindOf(id);
        }
        else
        {
            if (game == null || (reference & RfcObjectInstance.OtherBaseBit) != 0 || !game.Contains(id))
                throw new InvalidOperationException($"Шаблона {id} нет в базе игры");
            record = LevelTemplates.Derive(game, id);
            kind = game.KindOf(id);
        }
        uint newId = LevelTemplates.NextId(Table);
        uint newRef = RfcObjectInstance.LevelTemplateBit | newId;
        Table = LevelTemplates.Add(Table, newId, kind, record);
        if (level && sharing.Count > 0 && ReferenceEquals(sharing[0], inst))
            Table = LevelLinks.Retarget(Table, reference, newRef);
        _refs[inst] = newRef;
        return newRef;
    }

    /// <summary>The record of a level template now.</summary>
    public byte[] Record(uint reference) =>
        RdbDatabase.Parse(Table).Record(reference & 0x3FFFFFFF) ?? throw new InvalidOperationException($"В уровне нет шаблона L{reference & 0x3FFFFFFF}");

    /// <summary>A level template takes other bytes (the index kind stays).</summary>
    public void Put(uint reference, byte[] record)
    {
        if ((reference & RfcObjectInstance.LevelTemplateBit) == 0)
            throw new ArgumentException("Менять можно только шаблон уровня");
        if (!Record(reference).AsSpan().SequenceEqual(record))
            Table = LevelTemplates.Replace(Table, reference & 0x3FFFFFFF, record);
    }
}
