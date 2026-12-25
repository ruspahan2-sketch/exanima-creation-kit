using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>One creature of a level as its record stores it (chunk 0xCAC00001, record 0xCAC0CA00).</summary>
public sealed record LevelCreatureRecord(int Index, uint Id, string Name, Vector3 Position, float Yaw, uint State, int Extra)
{
    /// <summary>Bit 31 of the id: a template of the level's own creature base (the name comes from there).</summary>
    public bool FromLevelBase => (Id & 0x80000000) != 0 && (Id & 0x40000000) == 0;
    public uint Template => Id & 0x0FFFFFFF;

    public string Title => Name.Length > 0 ? Name : $"существо #{Index + 1} (шаблон {Template})";
}

/// <summary>
/// The creatures of a level file: chunk 0xCAC00001 = u32 count, then chunks {u32 type; u32 size; data}: the level's
/// creature base 0xCECDDB00 (objdb layout, magic 0xDBACCD00: index {u32 id; u32 x; u32 offset; u32 size}, records
/// 0xCDAC05…07 with the name at +8) and one record 0xCAC0CA00 per creature {u32 id; f32 x, y, z; f32 yaw;
/// u32 state; sub-chunks}. Layout from the game's level reader (FUN_1001c6b10) and all 29 levels
/// [checked: research script r3_creatures.py over every level; what state and the sub-chunks mean is not known].
/// </summary>
public static class LevelCreatures
{
    public const uint Chunk = 0xCAC00001, Base = 0xCECDDB00, Record = 0xCAC0CA00, BaseMagic = 0xDBACCD00;

    public static List<LevelCreatureRecord> Read(RfcFile level)
    {
        var result = new List<LevelCreatureRecord>();
        var raw = level.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == Chunk)?.Chunk.Data;
        if (raw == null || raw.Length < 4)
            return result;
        var names = new Dictionary<uint, string>();
        int pos = 4;
        while (pos + 8 <= raw.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(pos + 4));
            if (size < 0 || pos + 8 + size > raw.Length)
                break;
            var body = raw.AsSpan(pos + 8, size);
            if (type == Base)
            {
                foreach (var (id, name) in BaseNames(body))
                    names[id] = name;
            }
            else if (type == Record && body.Length >= 24)
            {
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(body);
                var p = new Vector3(F(body, 4), F(body, 8), F(body, 12));
                float yaw = F(body, 16);
                uint state = BinaryPrimitives.ReadUInt32LittleEndian(body[20..]);
                string name = (id & 0x40000000) == 0 && names.TryGetValue(id & 0x0FFFFFFF, out var n) ? n : "";
                result.Add(new LevelCreatureRecord(result.Count, id, name, p, yaw, state, body.Length - 24));
            }
            pos += 8 + size;
        }
        return result;
    }

    /// <summary>The creature records of a level (copies, in file order — the same order as <see cref="Read"/>).</summary>
    public static List<RfcCreature> Records(RfcFile level)
    {
        var result = new List<RfcCreature>();
        var raw = level.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == Chunk)?.Chunk.Data;
        if (raw == null || raw.Length < 4)
            return result;
        int pos = 4;
        while (pos + 8 <= raw.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(pos + 4));
            if (size < 0 || pos + 8 + size > raw.Length)
                break;
            if (type == Record && size >= RfcCreature.HeaderSize)
                result.Add(new RfcCreature(raw.AsSpan(pos + 8, size).ToArray()));
            pos += 8 + size;
        }
        return result;
    }

    /// <summary>The level's creature base chunk 0xCECDDB00 with its 8-byte header, null when the level has none.</summary>
    public static byte[]? BaseChunk(RfcFile level)
    {
        var raw = level.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == Chunk)?.Chunk.Data;
        if (raw == null || raw.Length < 12)
            return null;
        int pos = 4;
        while (pos + 8 <= raw.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(pos + 4));
            if (size < 0 || pos + 8 + size > raw.Length)
                return null;
            if (type == Base)
                return raw.AsSpan(pos, 8 + size).ToArray();
            pos += 8 + size;
        }
        return null;
    }

    /// <summary>
    /// Chunk 0xCAC00001: u32 number of creatures, the creature base <paramref name="baseChunk"/> as it is (header
    /// included), one record {u32 template | bit 31; f32 x, y, z; f32 yaw; u32 state 0} per creature, no sub-chunks
    /// (the kit's start room opponent is written so and stands in the game [checked in the game, 0.4]).
    /// </summary>
    public static RfcRawTopChunk Write(byte[] baseChunk, IReadOnlyList<LevelCreature> creatures)
    {
        var w = new ByteWriter(16 + baseChunk.Length + creatures.Count * 32);
        w.U32((uint)creatures.Count);
        w.Bytes(baseChunk);
        foreach (var c in creatures)
        {
            w.U32(Record);
            w.U32(24);
            w.U32(c.Template | 0x80000000);
            w.F32(c.Position.X);
            w.F32(c.Position.Y);
            w.F32(c.Position.Z);
            w.F32(c.YawRadians);
            w.U32(0);
        }
        return new RfcRawTopChunk(new RfcRawChunk(Chunk, w.ToArray()));
    }

    private static float F(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadSingleLittleEndian(b[at..]);

    /// <summary>Template ids of a creature base and the names of their character records.</summary>
    public static IEnumerable<(uint Id, string Name)> BaseNames(ReadOnlySpan<byte> body)
    {
        var list = new List<(uint, string)>();
        if (body.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(body) != BaseMagic)
            return list;
        int table = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
        if (table < 16 || table % 16 != 0 || 8 + table > body.Length)
            return list;
        var blob = body[(8 + table)..];
        for (int i = 0; i < table / 16 - 1; i++)
        {
            var e = body.Slice(8 + i * 16, 16);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(e);
            int off = BinaryPrimitives.ReadInt32LittleEndian(e[8..]);
            int len = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            if (len < 24 || off < 0 || off + len > blob.Length)
                continue;
            var rec = blob.Slice(off, len);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec);
            if (type is < 0xCDAC00 or > 0xCDAC07)
                continue;
            var text = rec.Slice(8, 16);
            int zero = text.IndexOf((byte)0);
            list.Add((id, Encoding.Latin1.GetString(zero < 0 ? text : text[..zero])));
        }
        return list;
    }
}
