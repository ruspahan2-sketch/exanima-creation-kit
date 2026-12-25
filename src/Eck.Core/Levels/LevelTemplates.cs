using System.Buffers.Binary;
using System.Text;
using Eck.Core.Formats.Rdb;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>
/// A level's own templates (chunk 0xDBDB, the format of objdb.rdb, docs/RESEARCH.md §4.8) with records added. The
/// game finds a template by binary search over the index (FUN_100104660), so a new id goes after the largest one and
/// its entry at the end of the index; the 16-byte tail of the index and the data before stay as they are.
/// </summary>
public static class LevelTemplates
{
    public const uint StringsMagic = 0xAFBF0C02;

    /// <summary>Text id of a level template's item part that has no text of its own (490 of 490 in exanima01).</summary>
    public const uint NoText = 0x80000000;

    /// <summary>An empty string library of level templates (chunk 0xDBCD), the 8 bytes the menu level has.</summary>
    public static byte[] EmptyStrings()
    {
        var w = new ByteWriter(16);
        w.U32(StringsMagic);
        w.U32(0);
        return w.ToArray();
    }

    /// <summary>The id after the largest of the table (1 for none).</summary>
    public static uint NextId(byte[]? table)
    {
        if (table == null)
            return 1;
        var entries = RdbDatabase.Parse(table).Entries;
        return entries.Count == 0 ? 1 : entries.Max(e => e.Id) + 1;
    }

    /// <summary>
    /// A level template made from a template of objdb.rdb the way the game's own are: all parts copied; the base
    /// part gets {u32 1; u32 source id} after the name; the item part's name and description text become
    /// <see cref="NoText"/> (the game and the kit then show the source's). Such a template stays linked to its
    /// source: when the level loads, the game copies the source's model and other data into it again
    /// (<see cref="Standalone"/>).
    /// </summary>
    public static byte[] Derive(RdbDatabase source, uint sourceId) =>
        Copy(source, sourceId, (kind, d) =>
        {
            if (kind == RdbPart.Base && d.Length >= 24)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 1);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(20), sourceId);
            }
            else if (kind == RdbPart.Item && d.Length >= 28)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(20), NoText);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(24), NoText);
            }
        });

    /// <summary>
    /// A level template of its own, made from a template of objdb.rdb: all parts copied; the base part gets
    /// {u32 1; u32 0} after the name (no source); the item part keeps the source's text (ids of objstrings.rdb, which
    /// the game reads from the global strings when bit 31 is clear) and gets <paramref name="model"/> (an Objects.rpk
    /// entry). Only such a template keeps a model of its own: when a level loads, the game passes every level
    /// template that names a source (base part +20 ≠ 0) through FUN_100102240 → FUN_100101d90, which copies the
    /// source's item part (model, flags), weapon, container and other parts over the level's
    /// [checked in the game under a debugger, 2026-12-20: a template linked to 31 with model "TorchA01" was read
    /// back as "TorchA02"].
    /// </summary>
    public static byte[] Standalone(RdbDatabase source, uint sourceId, string model) =>
        Copy(source, sourceId, (kind, d) =>
        {
            if (kind == RdbPart.Base && d.Length >= 24)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 1);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(20), 0);
            }
            else if (kind == RdbPart.Item && d.Length >= 28)
                WriteText16(d, model);
        });

    /// <summary>The template's parts copied into a record, each changed by <paramref name="change"/> first.</summary>
    private static byte[] Copy(RdbDatabase source, uint sourceId, Action<uint, byte[]> change)
    {
        var parts = source.Parts(sourceId);
        if (parts.Count == 0)
            throw new ArgumentException($"В базе игры нет шаблона {sourceId}");
        var w = new ByteWriter(256);
        foreach (var (kind, data) in parts)
        {
            var d = (byte[])data.Clone();
            change(kind, d);
            w.U32(kind);
            w.U32((uint)(d.Length + 8));
            w.Bytes(d);
        }
        return w.ToArray();
    }

    /// <summary>
    /// The table with record <paramref name="id"/> holding other bytes: they go at the end of the data and the index
    /// entry points there (its kind stays as it was — the game reads it); the old bytes stay unread.
    /// </summary>
    public static byte[] Replace(byte[] table, uint id, byte[] record)
    {
        uint start = 8 + BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(4));
        int dataLength = table.Length - (int)start;
        int at = -1;
        for (int p = 8; p < start - 16; p += 16)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(p)) == id)
            {
                at = p;
                break;
            }
        }
        if (at < 0)
            throw new ArgumentException($"В шаблонах уровня нет записи {id}");
        var result = new byte[table.Length + record.Length];
        table.CopyTo(result, 0);
        record.CopyTo(result, table.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(at + 8), (uint)dataLength);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(at + 12), (uint)record.Length);
        return result;
    }

    /// <summary>The table with one record added (a new table when <paramref name="table"/> is null or empty).</summary>
    public static byte[] Add(byte[]? table, uint id, uint kind, byte[] record)
    {
        var entries = new List<RdbDatabase.Entry>();
        var tail = new byte[16];
        var data = Array.Empty<byte>();
        if (table != null)
        {
            var db = RdbDatabase.Parse(table);
            entries.AddRange(db.Entries);
            if (table.Length > 8)
            {
                int start = 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(4));
                tail = table.AsSpan(start - 16, 16).ToArray();
                data = table.AsSpan(start).ToArray();
            }
        }
        if (entries.Count > 0 && id <= entries.Max(e => e.Id))
            throw new ArgumentException($"Номер нового шаблона уровня {id} должен быть больше последнего (игра ищет его делением пополам)");
        entries.Add(new RdbDatabase.Entry(id, kind, data.Length, record.Length));
        var w = new ByteWriter(8 + (entries.Count + 1) * 16 + data.Length + record.Length);
        w.U32(RdbDatabase.Magic);
        w.U32((uint)((entries.Count + 1) * 16));
        foreach (var e in entries)
        {
            w.U32(e.Id);
            w.U32(e.Kind);
            w.U32((uint)e.Offset);
            w.U32((uint)e.Size);
        }
        w.Bytes(tail);
        w.Bytes(data);
        w.Bytes(record);
        return w.ToArray();
    }

    private static void WriteText16(byte[] d, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        if (bytes.Length > 15)
            throw new ArgumentException($"Имя «{text}» длиннее 15 знаков");
        Array.Clear(d, 0, 16);
        bytes.CopyTo(d, 0);
    }
}
