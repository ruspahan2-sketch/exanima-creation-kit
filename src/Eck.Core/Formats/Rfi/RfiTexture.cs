using System.Buffers.Binary;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Eck.Core.IO;

namespace Eck.Core.Formats.Rfi;

/// <summary>Pixel layouts found in RFI files.</summary>
public enum RfiPixelFormat
{
    Unknown,
    /// <summary>DXT1 / BC1, 8 bytes per 4×4 block.</summary>
    Bc1,
    /// <summary>DXT5 / BC3, 16 bytes per block.</summary>
    Bc3,
    /// <summary>
    /// One-channel block compression (RGTC1 / BC4), 8 bytes per block like BC1: clothing shade maps and dye masks,
    /// weapon component maps, gloss/height maps (format word 0x813B4200, channel layout 0x4200 "L").
    /// </summary>
    Bc4,
    /// <summary>Two-channel block compression (RGTC2 / BC5, used for normal maps), 16 bytes per block.</summary>
    Bc5,
    A8,
    L8,
    La8,
    Rgb8,
    Rgba8,
}

/// <summary>32-byte RFI header.</summary>
public readonly record struct RfiHeader(uint Width, uint Height, uint Layers, uint FormatWord, uint Flags, uint Storage, uint UnpackedSize)
{
    public const uint Magic = 0x1D2D3DC6;
    public const int Size = 32;
    public const uint FlagMips = 0x00080000;
    public const uint StorageRaw = 0x10000000;
    public const uint StorageRle = 0x40000000;

    public bool HasMips => (Flags & FlagMips) != 0;
    public bool IsRle => (Storage & StorageRle) != 0;

    public static bool LooksLikeRfi(ReadOnlySpan<byte> head) =>
        head.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(head) == Magic;

    public static RfiHeader Parse(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic)
            throw new EckFormatException("Не текстура RFI", 0);
        return new RfiHeader(r.U32(), r.U32(), r.U32(), r.U32(), r.U32(), r.U32(), r.U32());
    }

    public void WriteTo(Span<byte> dst)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dst, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[4..], Width);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[8..], Height);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[12..], Layers);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[16..], FormatWord);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[20..], Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[24..], Storage);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[28..], UnpackedSize);
    }
}

/// <summary>
/// Format word → pixel layout. Table from all 9 000+ textures of V 0.9.5.2g (data sizes) + community notes.
/// 0x813B4200 has the size of BC1 but one channel: it is BC4 (checked 2026-12-20 by decoding apparel shade maps,
/// masks and component maps — as BC1 they come out as colour noise, as BC4 as clean grey pictures).
/// </summary>
public static class RfiFormats
{
    private static readonly Dictionary<uint, RfiPixelFormat> Known = new()
    {
        [0x813B4200] = RfiPixelFormat.Bc4,
        [0x813BC600] = RfiPixelFormat.Bc1,
        [0x823BC600] = RfiPixelFormat.Bc1,
        [0x813BE601] = RfiPixelFormat.Bc1,
        [0x927B8400] = RfiPixelFormat.Bc5,
        [0x817BE608] = RfiPixelFormat.Bc3,
        [0x827BE608] = RfiPixelFormat.Bc3,
        [0x827BA408] = RfiPixelFormat.Bc3,
        [0x01002008] = RfiPixelFormat.A8,
        [0x01004200] = RfiPixelFormat.L8,
        [0x01114200] = RfiPixelFormat.L8,
        [0x01006208] = RfiPixelFormat.La8,
        [0x0100C600] = RfiPixelFormat.Rgb8,
        [0x0111C600] = RfiPixelFormat.Rgb8,
        [0x1111C600] = RfiPixelFormat.Rgb8,
        [0x0100E608] = RfiPixelFormat.Rgba8,
    };

    /// <summary>Classifies a format word; <paramref name="guessed"/> is true when it is not in the verified table.</summary>
    public static RfiPixelFormat Classify(uint word, out bool guessed)
    {
        if (Known.TryGetValue(word, out var f))
        {
            guessed = false;
            return f;
        }
        guessed = true;
        // Low 16 bits = channel layout (0x2008 A, 0x4200 L, 0x6208 LA, 0xC600 RGB, 0xE608 RGBA, 0x8400 RG),
        // bit 31 = block compressed. Seen consistently across the table above.
        bool compressed = (word & 0x80000000) != 0;
        uint layout = word & 0xFFFF;
        bool alpha = (layout & 0x0008) != 0;
        if (compressed)
            return layout switch
            {
                0x8400 => RfiPixelFormat.Bc5,
                0x4200 => RfiPixelFormat.Bc4,
                _ => alpha ? RfiPixelFormat.Bc3 : RfiPixelFormat.Bc1,
            };
        return layout switch
        {
            0x2008 => RfiPixelFormat.A8,
            0x4200 => RfiPixelFormat.L8,
            0x6208 => RfiPixelFormat.La8,
            0xC600 => RfiPixelFormat.Rgb8,
            0xE608 => RfiPixelFormat.Rgba8,
            _ => RfiPixelFormat.Unknown,
        };
    }

    public static bool IsBlockCompressed(RfiPixelFormat f) =>
        f is RfiPixelFormat.Bc1 or RfiPixelFormat.Bc3 or RfiPixelFormat.Bc4 or RfiPixelFormat.Bc5;

    public static int BlockBytes(RfiPixelFormat f) => f is RfiPixelFormat.Bc1 or RfiPixelFormat.Bc4 ? 8 : 16;

    /// <summary>One channel only (shown as grey).</summary>
    public static bool IsSingleChannel(RfiPixelFormat f) => f is RfiPixelFormat.Bc4 or RfiPixelFormat.L8;

    public static int BytesPerPixel(RfiPixelFormat f) => f switch
    {
        RfiPixelFormat.A8 or RfiPixelFormat.L8 => 1,
        RfiPixelFormat.La8 => 2,
        RfiPixelFormat.Rgb8 => 3,
        RfiPixelFormat.Rgba8 => 4,
        _ => 0,
    };

    public static bool HasAlpha(RfiPixelFormat f) => f is RfiPixelFormat.Bc3 or RfiPixelFormat.A8 or RfiPixelFormat.La8 or RfiPixelFormat.Rgba8;

    public static long LevelSize(RfiPixelFormat f, int w, int h) => IsBlockCompressed(f)
        ? (long)Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * BlockBytes(f)
        : (long)w * h * BytesPerPixel(f);

    public static string Describe(RfiPixelFormat f) => f switch
    {
        RfiPixelFormat.Bc1 => "DXT1 (BC1)",
        RfiPixelFormat.Bc3 => "DXT5 (BC3)",
        RfiPixelFormat.Bc4 => "BC4 / RGTC1 (1 канал, серый)",
        RfiPixelFormat.Bc5 => "BC5 / RGTC2 (2 канала)",
        RfiPixelFormat.A8 => "A8 (только альфа)",
        RfiPixelFormat.L8 => "L8 (оттенки серого)",
        RfiPixelFormat.La8 => "LA8 (серый + альфа)",
        RfiPixelFormat.Rgb8 => "RGB8 (без сжатия)",
        RfiPixelFormat.Rgba8 => "RGBA8 (без сжатия)",
        _ => "неизвестный",
    };
}

/// <summary>
/// RFI texture: header + base level and mip levels (down to 1×1 when <see cref="RfiHeader.HasMips"/>).
/// Rows are stored bottom-up (OpenGL order). Uncompressed data may be RLE-packed per pixel.
/// </summary>
public sealed class RfiTexture
{
    private RfiTexture(RfiHeader header, RfiPixelFormat format, bool guessed, byte[] data, int mips)
    {
        Header = header;
        Format = format;
        FormatGuessed = guessed;
        Data = data;
        MipCount = mips;
    }

    public RfiHeader Header { get; }
    public RfiPixelFormat Format { get; }
    public bool FormatGuessed { get; }
    public int Width => (int)Header.Width;
    public int Height => (int)Header.Height;
    /// <summary>Unpacked pixel data of all levels (and layers), as the GPU would receive it.</summary>
    public byte[] Data { get; }
    public int MipCount { get; }

    public static RfiTexture Parse(ReadOnlySpan<byte> file)
    {
        var h = RfiHeader.Parse(file);
        if (h.Width == 0 || h.Height == 0 || h.Width > 16384 || h.Height > 16384)
            throw new EckFormatException($"Неверный размер текстуры {h.Width}×{h.Height}", 4);
        var format = RfiFormats.Classify(h.FormatWord, out bool guessed);
        if (format == RfiPixelFormat.Unknown)
            throw new EckFormatException($"Неизвестный формат текстуры {h.FormatWord:X8}", 16);
        var payload = file[RfiHeader.Size..];
        byte[] data;
        if (h.IsRle)
        {
            if (RfiFormats.IsBlockCompressed(format))
                throw new EckFormatException("RLE-упаковка сжатой (DXT) текстуры не встречалась и не поддерживается", 24);
            data = RfiRle.Decode(payload, RfiFormats.BytesPerPixel(format), checked((int)h.UnpackedSize));
        }
        else
        {
            data = payload.ToArray();
        }
        int mips = h.HasMips ? CountLevels((int)h.Width, (int)h.Height) : 1;
        long need = 0;
        for (int i = 0; i < mips; i++)
            need += RfiFormats.LevelSize(format, Math.Max(1, (int)h.Width >> i), Math.Max(1, (int)h.Height >> i));
        if (data.Length < RfiFormats.LevelSize(format, (int)h.Width, (int)h.Height))
            throw new EckFormatException($"Мало данных текстуры: {data.Length} байт, нужно {need}", RfiHeader.Size);
        if (data.Length < need)
            mips = 1; // keep the base level usable
        return new RfiTexture(h, format, guessed, data, mips);
    }

    public static int CountLevels(int w, int h)
    {
        int n = 1;
        while (w > 1 || h > 1)
        {
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
            n++;
        }
        return n;
    }

    public (int Offset, int Size, int Width, int Height) Level(int index)
    {
        if (index < 0 || index >= MipCount)
            throw new ArgumentOutOfRangeException(nameof(index));
        long off = 0;
        for (int i = 0; i < index; i++)
            off += RfiFormats.LevelSize(Format, Math.Max(1, Width >> i), Math.Max(1, Height >> i));
        int w = Math.Max(1, Width >> index), hh = Math.Max(1, Height >> index);
        return ((int)off, (int)RfiFormats.LevelSize(Format, w, hh), w, hh);
    }

    /// <summary>All levels of the first layer (what a GPU upload with mipmaps needs).</summary>
    public byte[] MipChain()
    {
        var last = Level(MipCount - 1);
        return Data.AsSpan(0, last.Offset + last.Size).ToArray();
    }

    /// <summary>Decodes a level to RGBA (4 bytes per pixel), rows in storage order (bottom-up).</summary>
    public byte[] DecodeRgba(int level = 0)
    {
        var (off, size, w, h) = Level(level);
        var src = Data.AsSpan(off, size);
        var dst = new byte[w * h * 4];
        switch (Format)
        {
            case RfiPixelFormat.Bc1:
            case RfiPixelFormat.Bc3:
            case RfiPixelFormat.Bc4:
            case RfiPixelFormat.Bc5:
                DecodeBlocks(src.ToArray(), w, h, dst);
                break;
            case RfiPixelFormat.A8:
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 4] = dst[i * 4 + 1] = dst[i * 4 + 2] = 255;
                    dst[i * 4 + 3] = src[i];
                }
                break;
            case RfiPixelFormat.L8:
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 4] = dst[i * 4 + 1] = dst[i * 4 + 2] = src[i];
                    dst[i * 4 + 3] = 255;
                }
                break;
            case RfiPixelFormat.La8:
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 4] = dst[i * 4 + 1] = dst[i * 4 + 2] = src[i * 2];
                    dst[i * 4 + 3] = src[i * 2 + 1];
                }
                break;
            case RfiPixelFormat.Rgb8:
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 4] = src[i * 3];
                    dst[i * 4 + 1] = src[i * 3 + 1];
                    dst[i * 4 + 2] = src[i * 3 + 2];
                    dst[i * 4 + 3] = 255;
                }
                break;
            case RfiPixelFormat.Rgba8:
                src.CopyTo(dst);
                break;
            default:
                throw new NotSupportedException(Format.ToString());
        }
        return dst;
    }

    /// <summary>Reverses row order (storage bottom-up ↔ image top-down) of a 4-byte-per-pixel buffer.</summary>
    public static byte[] FlipRows(byte[] rgba, int width, int height)
    {
        var dst = new byte[rgba.Length];
        int stride = width * 4;
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(rgba, y * stride, dst, (height - 1 - y) * stride, stride);
        return dst;
    }

    private void DecodeBlocks(byte[] src, int w, int h, byte[] dst)
    {
        var fmt = Format switch
        {
            RfiPixelFormat.Bc1 => CompressionFormat.Bc1,
            RfiPixelFormat.Bc3 => CompressionFormat.Bc3,
            RfiPixelFormat.Bc4 => CompressionFormat.Bc4,
            _ => CompressionFormat.Bc5,
        };
        var decoder = new BcDecoder();
        var pixels = decoder.DecodeRaw(src, w, h, fmt);
        for (int i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            if (Format == RfiPixelFormat.Bc4)
            {
                // one channel: grey picture
                dst[i * 4] = dst[i * 4 + 1] = dst[i * 4 + 2] = p.r;
                dst[i * 4 + 3] = 255;
                continue;
            }
            dst[i * 4] = p.r;
            dst[i * 4 + 1] = p.g;
            dst[i * 4 + 2] = p.b;
            dst[i * 4 + 3] = Format == RfiPixelFormat.Bc1 ? (byte)255 : p.a;
        }
        if (Format == RfiPixelFormat.Bc5)
        {
            // Two-channel normal map: rebuild Z so the picture looks like a usual normal map.
            for (int i = 0; i < pixels.Length; i++)
            {
                float x = dst[i * 4] / 127.5f - 1f, y = dst[i * 4 + 1] / 127.5f - 1f;
                float z = MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y));
                dst[i * 4 + 2] = (byte)Math.Clamp((int)MathF.Round((z + 1f) * 127.5f), 0, 255);
                dst[i * 4 + 3] = 255;
            }
        }
    }
}

/// <summary>
/// Per-pixel RLE of uncompressed RFI data (documented by exanima-zh-cn, checked byte-exact on game files):
/// control byte c; base = 64 for 1-byte pixels, else 63; c &lt; base → c+1 literal pixels follow,
/// otherwise one pixel follows and repeats c−61 times.
/// </summary>
public static class RfiRle
{
    public static byte[] Decode(ReadOnlySpan<byte> src, int bytesPerPixel, int unpackedSize)
    {
        if (bytesPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(bytesPerPixel));
        int baseValue = bytesPerPixel == 1 ? 64 : 63;
        var dst = new byte[unpackedSize];
        int p = 0, o = 0;
        while (o < unpackedSize)
        {
            if (p >= src.Length)
                throw new EckFormatException($"RLE: данные кончились, распаковано {o} из {unpackedSize}", RfiHeader.Size + p);
            int c = src[p++];
            if (c < baseValue)
            {
                int n = (c + 1) * bytesPerPixel;
                if (p + n > src.Length || o + n > unpackedSize)
                    throw new EckFormatException("RLE: серия выходит за границы", RfiHeader.Size + p);
                src.Slice(p, n).CopyTo(dst.AsSpan(o));
                p += n;
                o += n;
            }
            else
            {
                int count = c - 61;
                if (p + bytesPerPixel > src.Length || o + count * bytesPerPixel > unpackedSize)
                    throw new EckFormatException("RLE: повтор выходит за границы", RfiHeader.Size + p);
                var px = src.Slice(p, bytesPerPixel);
                p += bytesPerPixel;
                for (int i = 0; i < count; i++, o += bytesPerPixel)
                    px.CopyTo(dst.AsSpan(o));
            }
        }
        return dst;
    }

    /// <summary>Simple encoder (runs of 2+ equal pixels become repeats). Used by tests and future texture import.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> pixels, int bytesPerPixel)
    {
        int baseValue = bytesPerPixel == 1 ? 64 : 63;
        int maxRepeat = 255 - 61, maxLiteral = baseValue;
        int count = pixels.Length / bytesPerPixel;
        var outp = new List<byte>(pixels.Length + pixels.Length / 32 + 16);
        int i = 0;
        while (i < count)
        {
            int run = 1;
            while (i + run < count && run < maxRepeat && Same(pixels, i, i + run, bytesPerPixel))
                run++;
            if (run >= baseValue - 61 && run >= 2)
            {
                outp.Add((byte)(run + 61));
                outp.AddRange(pixels.Slice(i * bytesPerPixel, bytesPerPixel).ToArray());
                i += run;
                continue;
            }
            int start = i, lit = 0;
            while (i < count && lit < maxLiteral)
            {
                int r = 1;
                while (i + r < count && r < 3 && Same(pixels, i, i + r, bytesPerPixel))
                    r++;
                if (r >= 3 && r >= baseValue - 61)
                    break;
                i++;
                lit++;
            }
            if (lit == 0)
                continue;
            outp.Add((byte)(lit - 1));
            outp.AddRange(pixels.Slice(start * bytesPerPixel, lit * bytesPerPixel).ToArray());
        }
        return outp.ToArray();
    }

    private static bool Same(ReadOnlySpan<byte> px, int a, int b, int bpp) =>
        px.Slice(a * bpp, bpp).SequenceEqual(px.Slice(b * bpp, bpp));
}
