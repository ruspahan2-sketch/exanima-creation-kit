using System.Buffers.Binary;

namespace Eck.Core.Game;

/// <summary>The sections of a 64-bit exe: where in the file an address of the loaded program lies.</summary>
public sealed class ExeImage
{
    public ulong Base { get; }
    private readonly List<(uint Rva, uint Size, uint Raw)> _sections = [];

    public ExeImage(ReadOnlySpan<byte> exe)
    {
        int pe = exe.Length < 0x40 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(exe[0x3c..]);
        if (pe <= 0 || pe + 0x108 > exe.Length || BinaryPrimitives.ReadUInt32LittleEndian(exe[pe..]) != 0x4550)
            return;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(exe[(pe + 6)..]), table = pe + 24 + BinaryPrimitives.ReadUInt16LittleEndian(exe[(pe + 20)..]);
        Base = BinaryPrimitives.ReadUInt64LittleEndian(exe[(pe + 24 + 24)..]);
        for (int i = 0; i < count && table + 40 * (i + 1) <= exe.Length; i++)
        {
            var s = exe.Slice(table + 40 * i, 40);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]), rva = BinaryPrimitives.ReadUInt32LittleEndian(s[12..]);
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(s[16..]), at = BinaryPrimitives.ReadUInt32LittleEndian(s[20..]);
            if (raw > 0)
                _sections.Add((rva, Math.Min(size, raw), at));
        }
    }

    /// <summary>The place in the file, −1 — the address is not in it.</summary>
    public int Offset(uint rva)
    {
        foreach (var (start, size, raw) in _sections)
            if (rva >= start && rva < start + size)
                return (int)(rva - start + raw);
        return -1;
    }
}
