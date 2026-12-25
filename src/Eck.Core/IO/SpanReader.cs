using System.Buffers.Binary;
using System.Text;

namespace Eck.Core.IO;

/// <summary>A file did not match the expected layout. <see cref="Offset"/> points at the failing byte.</summary>
public sealed class EckFormatException : Exception
{
    public long Offset { get; }

    public EckFormatException(string message, long offset = -1)
        : base(offset >= 0 ? $"{message} (смещение 0x{offset:X})" : message) => Offset = offset;
}

/// <summary>Bounds-checked little-endian reader over a byte span.</summary>
public ref struct SpanReader
{
    private readonly ReadOnlySpan<byte> _buf;

    public SpanReader(ReadOnlySpan<byte> buffer, int position = 0)
    {
        _buf = buffer;
        Position = position;
    }

    public int Position { get; set; }
    public readonly int Length => _buf.Length;
    public readonly int Remaining => _buf.Length - Position;
    public readonly ReadOnlySpan<byte> Buffer => _buf;

    public uint U32()
    {
        Need(4);
        var v = BinaryPrimitives.ReadUInt32LittleEndian(_buf.Slice(Position));
        Position += 4;
        return v;
    }

    public int I32() => unchecked((int)U32());

    public ushort U16()
    {
        Need(2);
        var v = BinaryPrimitives.ReadUInt16LittleEndian(_buf.Slice(Position));
        Position += 2;
        return v;
    }

    public float F32()
    {
        Need(4);
        var v = BinaryPrimitives.ReadSingleLittleEndian(_buf.Slice(Position));
        Position += 4;
        return v;
    }

    public void F32(Span<float> dst)
    {
        for (int i = 0; i < dst.Length; i++)
            dst[i] = F32();
    }

    public ReadOnlySpan<byte> Bytes(int count)
    {
        Need(count);
        var s = _buf.Slice(Position, count);
        Position += count;
        return s;
    }

    public Name16 Name16() => IO.Name16.FromRaw(Bytes(IO.Name16.Size));

    /// <summary>u32 length + Latin-1 characters (Free Pascal AnsiString on disk).</summary>
    public string LengthString()
    {
        int n = Count(U32(), 1, "длина строки");
        return Encoding.Latin1.GetString(Bytes(n));
    }

    public void Skip(int count)
    {
        Need(count);
        Position += count;
    }

    /// <summary>Validates a count read from the file against the bytes that are left.</summary>
    public readonly int Count(uint value, int minBytesEach, string what)
    {
        if (value > int.MaxValue || (long)value * Math.Max(1, minBytesEach) > Remaining)
            throw new EckFormatException($"Неверное значение «{what}»: {value}", Position);
        return (int)value;
    }

    private readonly void Need(int count)
    {
        if (count < 0 || Position + (long)count > _buf.Length)
            throw new EckFormatException($"Файл обрывается: нужно {count} байт, осталось {Remaining}", Position);
    }
}

/// <summary>Little-endian writer into a growable buffer.</summary>
public sealed class ByteWriter
{
    private byte[] _buf;

    public ByteWriter(int capacity = 4096) => _buf = new byte[Math.Max(16, capacity)];

    public int Position { get; private set; }

    public void U32(uint v)
    {
        Ensure(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buf.AsSpan(Position), v);
        Position += 4;
    }

    public void I32(int v) => U32(unchecked((uint)v));

    public void U16(ushort v)
    {
        Ensure(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buf.AsSpan(Position), v);
        Position += 2;
    }

    public void F32(float v)
    {
        Ensure(4);
        BinaryPrimitives.WriteSingleLittleEndian(_buf.AsSpan(Position), v);
        Position += 4;
    }

    public void F32(ReadOnlySpan<float> values)
    {
        foreach (var v in values)
            F32(v);
    }

    public void Bytes(ReadOnlySpan<byte> data)
    {
        Ensure(data.Length);
        data.CopyTo(_buf.AsSpan(Position));
        Position += data.Length;
    }

    public void Name16(Name16 name) => Bytes(name.Raw);

    public void LengthString(string s)
    {
        var bytes = Encoding.Latin1.GetBytes(s);
        U32((uint)bytes.Length);
        Bytes(bytes);
    }

    /// <summary>Reserves a u32 to be patched later (chunk sizes).</summary>
    public int ReserveU32()
    {
        int at = Position;
        U32(0);
        return at;
    }

    public void PatchU32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(_buf.AsSpan(at), v);

    public byte[] ToArray() => _buf.AsSpan(0, Position).ToArray();

    private void Ensure(int extra)
    {
        if (Position + extra <= _buf.Length)
            return;
        long want = Math.Max((long)_buf.Length * 2, (long)Position + extra);
        Array.Resize(ref _buf, (int)Math.Min(want, Array.MaxLength));
    }
}
