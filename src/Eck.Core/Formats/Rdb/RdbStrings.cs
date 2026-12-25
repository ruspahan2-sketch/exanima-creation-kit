using System.Buffers.Binary;
using System.Text;

namespace Eck.Core.Formats.Rdb;

/// <summary>
/// String library in the format of <c>Resource.rpk/objstrings.rdb</c> and of a level's chunk 0xDBCD:
/// <c>u32 0xAFBF0C02; u32 (n+1)·16; index[n] {u32 0; u32 uses; u32 offset; u32 length}; u32[4] tail; text (cp1252)</c>.
/// Strings are referenced by number from 1 (0 — none). The game (FUN_10006eeb0) takes the index by its size and counts
/// size/16 − 1 strings: the last 16 bytes of the index (the "tail") are not read. <see cref="Append"/> adds strings.
/// </summary>
public sealed class RdbStrings
{
    public const uint Magic = 0xAFBF0C02;

    private readonly byte[] _raw;
    private readonly int _pool;
    private readonly List<(int Offset, int Length)> _index = new();

    private RdbStrings(byte[] raw, int pool)
    {
        _raw = raw;
        _pool = pool;
    }

    public int Count => _index.Count;

    public static RdbStrings Parse(byte[] raw)
    {
        if (raw.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(raw) != Magic)
            throw new InvalidDataException("Не библиотека строк (нет сигнатуры 0xAFBF0C02)");
        // an empty library is written as the 8-byte header alone (11 levels of the game: the menu, arenas…)
        if (raw.Length == 8)
            return new RdbStrings(raw, 8);
        uint table = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4));
        if (table < 16 || table % 16 != 0 || 8L + table > raw.Length)
            throw new InvalidDataException($"Библиотека строк: неверный размер индекса {table}");
        var s = new RdbStrings(raw, 8 + (int)table);
        for (int at = 8; at < s._pool - 16; at += 16)
        {
            int off = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at + 8));
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at + 12));
            s._index.Add(off >= 0 && len >= 0 && (long)s._pool + off + len <= raw.Length ? (off, len) : (0, 0));
        }
        return s;
    }

    /// <summary>String number <paramref name="number"/> (from 1), null for 0 or out of range.</summary>
    public string? Text(uint number)
    {
        if (number == 0 || number > _index.Count)
            return null;
        var (off, len) = _index[(int)number - 1];
        return GameText.Read(_raw.AsSpan(_pool + off, len));
    }

    /// <summary>
    /// The library with <paramref name="texts"/> (the game's bytes, <see cref="GameText.Encode"/>) after its strings:
    /// they get the numbers <see cref="Count"/> + 1 …; every string it has keeps its number, index row and bytes, the
    /// tail of the index stays last. A new row is {0, uses 1, offset, length}.
    /// </summary>
    public static byte[] Append(byte[] library, IReadOnlyList<byte[]> texts)
    {
        var lib = Parse(library);
        if (texts.Count == 0)
            return (byte[])library.Clone();
        int table = library.Length == 8 ? 0 : (int)BinaryPrimitives.ReadUInt32LittleEndian(library.AsSpan(4));
        int rows = lib.Count;
        var tail = table >= 16 ? library.AsSpan(8 + table - 16, 16).ToArray() : new byte[16];
        var oldPool = library.AsSpan(8 + table);
        int newTable = (rows + texts.Count + 1) * 16;
        var o = new byte[8 + newTable + oldPool.Length + texts.Sum(t => t.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(o, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(4), (uint)newTable);
        library.AsSpan(8, rows * 16).CopyTo(o.AsSpan(8));
        int pool = 8 + newTable;
        oldPool.CopyTo(o.AsSpan(pool));
        int offset = oldPool.Length;
        for (int i = 0; i < texts.Count; i++)
        {
            var row = o.AsSpan(8 + (rows + i) * 16, 16);
            BinaryPrimitives.WriteUInt32LittleEndian(row[4..], 1);
            BinaryPrimitives.WriteUInt32LittleEndian(row[8..], (uint)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)texts[i].Length);
            texts[i].CopyTo(o.AsSpan(pool + offset));
            offset += texts[i].Length;
        }
        tail.CopyTo(o.AsSpan(8 + (rows + texts.Count) * 16));
        return o;
    }

    /// <summary>The bytes of string <paramref name="number"/> (from 1), null for 0 or out of range.</summary>
    public byte[]? Bytes(uint number)
    {
        if (number == 0 || number > _index.Count)
            return null;
        var (off, len) = _index[(int)number - 1];
        return _raw.AsSpan(_pool + off, len).ToArray();
    }

    /// <summary>Windows-1252 without the code-pages provider: Latin-1 except 0x80–0x9F (quotes, dashes, …).</summary>
    public static string Cp1252(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(b.Length);
        foreach (byte c in b)
            sb.Append(c is >= 0x80 and <= 0x9F ? High[c - 0x80] : (char)c);
        return sb.ToString();
    }

    private const string High =
        "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F" +
        "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";
}
