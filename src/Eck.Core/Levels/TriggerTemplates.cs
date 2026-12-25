using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>One locale of locales.rdb: the number exits and arrivals keep in field b, its name and level file.</summary>
public sealed record TriggerLocale(uint Id, string Name, string? Level);

/// <summary>A trigger standing in a level: what it is, its fields a and b, its template name and place.</summary>
public sealed record TriggerPlace(LevelTrigger Trigger, string Name, Vector3 Position)
{
    public TriggerKind Kind => Trigger.Kind;
}

/// <summary>
/// Trigger templates of a level (chunk 0xDBDB): two parts, the base <c>{char name[16]; u32 1; u32 0}</c> and the trigger
/// part 0x8000AC07 (<see cref="LevelTrigger"/>), as 140 of the game's 141 triggers have them (TriggerEditTests). The
/// presets copy the game's own triggers (exanima01–04): sizes, flags and scripts as they are there.
/// <para>
/// Passages between levels, as all 50 exits of the game into a level with a file of its own have them: an exit has
/// b = the locale it leads to and a = the passage's number; the level there has an arrival with b = the locale the
/// player comes from and the same a (the place the game puts the player — this pairing is read from the game's data,
/// the kit has not watched the game choose by it).
/// </para>
/// </summary>
public static class TriggerTemplates
{
    /// <summary>Index kind of the game's trigger templates (two memory triggers of exanima01 have 0x10000000).</summary>
    public const uint IndexKind = 0x9000AC07;

    /// <summary>The name is char[16]; one byte is kept for the terminating zero.</summary>
    public const int NameLength = 15;

    /// <summary>A half size is a u16 in centimetres.</summary>
    public const int MaxHalf = ushort.MaxValue;

    /// <summary>Locales 1–17 of locales.rdb in their order (docs/GAMEPLAY_LOGIC.md); level null — no level file of its own.</summary>
    public static readonly IReadOnlyList<TriggerLocale> Locales =
    [
        new(1, "Exanima", null),
        new(2, "Exanima01", "exanima01"),
        new(3, "Exanima02", "exanima02"),
        new(4, "Exanima03", "exanima03"),
        new(5, "ExanimaC1", "exanimac1"),
        new(6, "Exanima04", "exanima04"),
        new(7, "Exanima05", "exanima05"),
        new(8, "Exanima06", "exanima06"),
        new(9, "Exanima05_Sw", "exanima05_sw"),
        new(10, "Exanima07", "exanima07"),
        new(11, "Exanima07_Sw", "exanima07_sw"),
        new(12, "Exanima08", "exanima08"),
        new(13, "Exanima67", "exanima67"),
        new(14, "Exanima67_C1", "exanima67_c1"),
        new(15, "Exanima11", null),
        new(16, "Exanima12", null),
        new(17, "Arak_Ar", null),
    ];

    /// <summary>The locales that have a level file: where an exit can lead and an arrival can come from.</summary>
    public static IEnumerable<TriggerLocale> LevelLocales => Locales.Where(l => l.Level != null);

    public static TriggerLocale? Locale(uint id) => Locales.FirstOrDefault(l => l.Id == id);

    /// <summary>The locale of a level file ("exanima02" or "Resource.rpk/exanima02.rfc"), null for another.</summary>
    public static TriggerLocale? LocaleOfLevel(string level)
    {
        var stem = Path.GetFileNameWithoutExtension(level.Replace('\\', '/').Split('/')[^1]);
        return Locales.FirstOrDefault(l => string.Equals(l.Level, stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The trigger part's bytes: <c>u16 sx, sy, sz, 0; u32 flags, a, b, length; char script[length]</c> (no zero after it).</summary>
    public static byte[] Part(LevelTrigger t)
    {
        var script = Encoding.Latin1.GetBytes(t.Script ?? "");
        var w = new ByteWriter(24 + script.Length);
        w.U16(Half(t.Size.X));
        w.U16(Half(t.Size.Y));
        w.U16(Half(t.Size.Z));
        w.U16(0);
        w.U32(t.Flags);
        w.U32(t.A);
        w.U32(t.B);
        w.U32((uint)script.Length);
        w.Bytes(script);
        return w.ToArray();
    }

    /// <summary>A new trigger template: the base part with <paramref name="name"/> and the trigger part.</summary>
    public static byte[] Record(string name, LevelTrigger t)
    {
        var parts = new List<(uint, byte[])> { (RdbPart.Base, BasePart(name, null)), (RdbPart.Trigger, Part(t)) };
        return Write(parts);
    }

    /// <summary>The record with another trigger part (the other parts as they are).</summary>
    public static byte[] WithTrigger(byte[] record, LevelTrigger t) => TemplateRecord.WithPart(record, RdbPart.Trigger, Part(t));

    /// <summary>The record with another name in its base part (the rest of the base as it is).</summary>
    public static byte[] WithName(byte[] record, string name) =>
        TemplateRecord.WithPart(record, RdbPart.Base, BasePart(name, TemplateRecord.Part(record, RdbPart.Base)));

    /// <summary>The template name of a record (its base part), "" without one.</summary>
    public static string Name(byte[] record)
    {
        var b = TemplateRecord.Part(record, RdbPart.Base);
        if (b == null)
            return "";
        int n = Array.IndexOf(b, (byte)0, 0, Math.Min(16, b.Length));
        return Encoding.Latin1.GetString(b, 0, n < 0 ? Math.Min(16, b.Length) : n);
    }

    /// <summary>Whether a name can be a template name: 1–15 printable ASCII characters (as all names of the game).</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= NameLength && name.All(c => c is >= ' ' and <= '~');

    /// <summary>Whether a script fits a trigger: printable ASCII on one line, as the game's scripts are.</summary>
    public static bool IsValidScript(string? script) => script == null || script.All(c => c is >= ' ' and <= '~');

    /// <summary>
    /// The kinds the kit makes new triggers of. An alarm (0.9.36) takes its pass in field b — a thing of objdb.rdb
    /// (<see cref="LevelObjects.AlarmPasses"/>); a new one has none.
    /// </summary>
    public static readonly TriggerKind[] Makeable =
        [TriggerKind.Script, TriggerKind.Exit, TriggerKind.Arrival, TriggerKind.Memory, TriggerKind.Alarm];

    /// <summary>What a new trigger of a kind is called in the editor.</summary>
    public static string KindText(TriggerKind kind, bool checkpoint = false) => kind switch
    {
        TriggerKind.Exit => "Выход в другой уровень",
        TriggerKind.Arrival => "Точка прибытия из другого уровня",
        TriggerKind.Script when checkpoint => "Контрольная точка (сохранение)",
        TriggerKind.Script => "Зона со скриптом при входе",
        TriggerKind.Memory => "Воспоминание",
        TriggerKind.Alarm => "Тревога",
        _ => "Другой триггер",
    };

    /// <summary>The checkpoint of exanima01 (L426 "Checkpoint"): 160 × 246 × 100 cm, saves the game on entering.</summary>
    public static (string Name, LevelTrigger Trigger) Checkpoint() =>
        ("Checkpoint", new LevelTrigger(new Vector3(80, 123, 50), 0x1110, 0, 0, "CheckpointSave(1);"));

    /// <summary>
    /// A new trigger of <paramref name="kind"/> as the game's own of that kind: <paramref name="locale"/> — where an exit
    /// leads or where an arrival comes from (field b), <paramref name="memory"/> — the memory's bit (field b, as the
    /// game's memories keep it).
    /// </summary>
    public static (string Name, LevelTrigger Trigger) Preset(TriggerKind kind, uint locale = 3, uint memory = FirstModMemoryBit)
    {
        var to = Locale(locale) ?? Locales[2];
        return kind switch
        {
            // exits of exanima01/02: >level, 0x1120, b = the locale
            TriggerKind.Exit => (">" + (to.Level ?? to.Name.ToLowerInvariant()), new LevelTrigger(new Vector3(160, 150, 160), 0x1120, 0, to.Id, "")),
            // arrivals: the locale's name, a cube of 1 m, 0x1040, b = where the player comes from
            TriggerKind.Arrival => (to.Name, new LevelTrigger(new Vector3(50, 50, 50), 0x1040, 0, to.Id, "")),
            // memories: 0x1210, b = the bit, GameEvent(C0xxxx) with the bit in hex
            TriggerKind.Memory => (MemoryName(memory), new LevelTrigger(new Vector3(300, 100, 300), 0x1210, 0, memory, MemoryScript(memory))),
            // alarms of exanima06 (Alarm_000001DC): 340 × 200 × 300 cm, 0x1102, b = the pass (none here), no script
            TriggerKind.Alarm => ("Alarm", new LevelTrigger(new Vector3(170, 100, 150), 0x1102, 0, 0, "")),
            // dialog zones: 0x1110, a = the zone's number
            _ => ("Zone", new LevelTrigger(new Vector3(200, 100, 200), 0x1110, 0, 0, "")),
        };
    }

    /// <summary>
    /// The script of a memory trigger: <c>GameEvent(C0xxxx)</c>, the value 0xC00000 | bit in hex (b 0x40 → C00040).
    /// The game shows a memory once per bit (the low 16 bits; GAMEPLAY_LOGIC.md §7.4).
    /// </summary>
    public static string MemoryScript(uint bit) => $"GameEvent({0xC00000u | (bit & 0xFFFF):X6});";

    /// <summary>The bits of the game's own memories (exanima01–06): C00001 … C00040.</summary>
    public static readonly uint[] GameMemoryBits = [0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40];

    /// <summary>The first bit free for a mod's memory.</summary>
    public const uint FirstModMemoryBit = 0x80;

    /// <summary>Whether a value is one bit of the 16 a memory has.</summary>
    public static bool IsMemoryBit(uint bit) => bit is > 0 and <= 0x8000 && (bit & (bit - 1)) == 0;

    /// <summary>The lowest bit from 0x80 up that neither the game nor <paramref name="used"/> takes; 0 when all are taken.</summary>
    public static uint FreeMemoryBit(IEnumerable<uint> used)
    {
        var taken = used.ToHashSet();
        for (uint bit = FirstModMemoryBit; bit <= 0x8000; bit <<= 1)
        {
            if (!taken.Contains(bit))
                return bit;
        }
        return 0;
    }

    /// <summary>The name of a new memory trigger: Memory_80.</summary>
    public static string MemoryName(uint bit) => $"Memory_{bit:X}";

    /// <summary>
    /// The trigger as another kind: the flags of the game's triggers of that kind (an exit keeps its low bit, 0x1121),
    /// size, a, b and script kept — except a checkpoint script given to a zone that had none.
    /// </summary>
    public static LevelTrigger AsKind(LevelTrigger t, TriggerKind kind)
    {
        if (t.Kind == kind)
            return t;
        uint flags = kind switch
        {
            TriggerKind.Exit => 0x1120,
            TriggerKind.Arrival => 0x1040,
            TriggerKind.Memory => 0x1210,
            TriggerKind.Alarm => 0x1102,
            TriggerKind.Script => 0x1110,
            _ => t.Flags,
        };
        return t with { Flags = flags };
    }

    /// <summary>The name the game's triggers of a kind have for field b: ">exanima02" for an exit, "Exanima02" for an arrival.</summary>
    public static string? NameFor(TriggerKind kind, uint b) => (kind, Locale(b)) switch
    {
        (TriggerKind.Exit, { } l) => ">" + (l.Level ?? l.Name.ToLowerInvariant()),
        (TriggerKind.Arrival, { } l) => l.Name,
        _ => null,
    };

    /// <summary>The triggers that stand in a level (objects of its own templates with a trigger part).</summary>
    public static List<TriggerPlace> Places(RfcFile level)
    {
        var list = new List<TriggerPlace>();
        if (level.ObjectDb is not { Templates: { } table } odb)
            return list;
        var db = RdbDatabase.Parse(table);
        foreach (var i in odb.Instances)
        {
            if (!i.UsesLevelTemplate || LevelTrigger.Parse(db.Part(i.TemplateId, RdbPart.Trigger)) is not { } t)
                continue;
            list.Add(new TriggerPlace(t, db.Record(i.TemplateId) is { } r ? Name(r) : "", i.LocalMatrix.Translation));
        }
        return list;
    }

    /// <summary>The arrival of <paramref name="places"/> for a player coming from locale <paramref name="from"/> by passage <paramref name="gate"/>.</summary>
    public static TriggerPlace? ArrivalFor(IEnumerable<TriggerPlace> places, uint from, uint gate) =>
        places.FirstOrDefault(p => p.Kind == TriggerKind.Arrival && p.Trigger.B == from && p.Trigger.A == gate);

    /// <summary>The exit of <paramref name="places"/> that leads to locale <paramref name="to"/> by passage <paramref name="gate"/>.</summary>
    public static TriggerPlace? ExitTo(IEnumerable<TriggerPlace> places, uint to, uint gate) =>
        places.FirstOrDefault(p => p.Kind == TriggerKind.Exit && p.Trigger.B == to && p.Trigger.A == gate);

    private static ushort Half(float v) => (ushort)Math.Clamp((int)MathF.Round(v), 1, MaxHalf);

    private static byte[] BasePart(string name, byte[]? old)
    {
        var b = new byte[Math.Max(24, old?.Length ?? 0)];
        if (old != null)
            old.CopyTo(b, 0);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 1);
        Array.Clear(b, 0, 16);
        var bytes = Encoding.Latin1.GetBytes(name.Length > NameLength ? name[..NameLength] : name);
        bytes.CopyTo(b, 0);
        return b;
    }

    private static byte[] Write(List<(uint Kind, byte[] Data)> parts)
    {
        var w = new ByteWriter(parts.Sum(p => p.Data.Length + 8));
        foreach (var (kind, data) in parts)
        {
            w.U32(kind);
            w.U32((uint)(data.Length + 8));
            w.Bytes(data);
        }
        return w.ToArray();
    }
}
