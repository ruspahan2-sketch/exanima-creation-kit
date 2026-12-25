using BCnEncoder.Encoder;
using BCnEncoder.Shared;

namespace Eck.Core.Formats.Rfi;

/// <summary>
/// Writes a texture in the shape of a game texture: the game's header is kept byte for byte (size, format word,
/// flags, storage), only the pixels are new. A picture of another size is scaled to the game's size first, the mip
/// chain is rebuilt the way the header asks, uncompressed data is RLE-packed when the game's file was.
/// Checked against all 8 839 game textures (2026-12-22): the header is fully defined by size, format and the mip
/// flag, the unpacked size is always the whole chain; the few files with extra data (cube maps) are refused.
/// </summary>
public static class RfiWriter
{
    /// <summary>Why a game texture cannot be replaced, or null when it can.</summary>
    public static string? CannotReplace(RfiTexture game)
    {
        if (game.Header.Layers > 1)
            return $"у текстуры {game.Header.Layers} слоя — такие не заменяются";
        long full = ChainSize(game.Format, game.Width, game.Height, game.Header.HasMips);
        if (game.Data.Length != full)
            return $"в файле текстуры {game.Data.Length} байт данных, а не {full} (кубическая карта или лишние данные) — такие не заменяются";
        if (game.FormatGuessed)
            return $"формат {game.Header.FormatWord:X8} не проверен — такие не заменяются";
        return null;
    }

    public static long ChainSize(RfiPixelFormat format, int width, int height, bool mips)
    {
        int levels = mips ? RfiTexture.CountLevels(width, height) : 1;
        long size = 0;
        for (int i = 0; i < levels; i++)
            size += RfiFormats.LevelSize(format, Math.Max(1, width >> i), Math.Max(1, height >> i));
        return size;
    }

    /// <summary>
    /// The file of a texture like <paramref name="game"/> with the picture <paramref name="rgbaTopDown"/> (RGBA, rows
    /// top-down as in a PNG). Grey formats take the picture's brightness, opacity masks its alpha, normal maps (BC5)
    /// its red and green.
    /// </summary>
    public static byte[] Like(RfiTexture game, byte[] rgbaTopDown, int width, int height,
                              CompressionQuality quality = CompressionQuality.Balanced)
    {
        if (CannotReplace(game) is { } why)
            throw new InvalidOperationException(why);
        if (rgbaTopDown.Length != width * height * 4)
            throw new ArgumentException("Размер картинки не совпадает с её данными", nameof(rgbaTopDown));
        int w = game.Width, h = game.Height;
        var level = width == w && height == h ? rgbaTopDown : ImageOps.Resize(rgbaTopDown, width, height, w, h);
        level = RfiTexture.FlipRows(level, w, h); // the game keeps rows bottom-up
        Prepare(level, game.Format, Bc1Alpha(game));
        int levels = game.Header.HasMips ? RfiTexture.CountLevels(w, h) : 1;
        var chain = new MemoryStream((int)ChainSize(game.Format, w, h, game.Header.HasMips));
        for (int i = 0; i < levels; i++)
        {
            int lw = Math.Max(1, w >> i), lh = Math.Max(1, h >> i);
            if (i > 0)
                level = ImageOps.Half(level, Math.Max(1, w >> (i - 1)), Math.Max(1, h >> (i - 1)));
            var bytes = Encode(level, lw, lh, game, quality);
            if (bytes.Length != RfiFormats.LevelSize(game.Format, lw, lh))
                throw new InvalidOperationException($"Уровень {i}: {bytes.Length} байт вместо {RfiFormats.LevelSize(game.Format, lw, lh)}");
            chain.Write(bytes);
        }
        var data = chain.ToArray();
        var payload = game.Header.IsRle ? RfiRle.Encode(data, RfiFormats.BytesPerPixel(game.Format)) : data;
        var file = new byte[RfiHeader.Size + payload.Length];
        (game.Header with { UnpackedSize = (uint)data.Length }).WriteTo(file);
        payload.CopyTo(file.AsSpan(RfiHeader.Size));
        return file;
    }

    /// <summary>A texture with this header (the game's own, with other sides) and the picture <paramref name="rgbaTopDown"/> of exactly that size (0.9.52).</summary>
    public static byte[] Shaped(RfiHeader header, byte[] rgbaTopDown, int width, int height)
    {
        var format = RfiFormats.Classify(header.FormatWord, out _);
        var empty = new byte[(int)header.UnpackedSize];
        var payload = header.IsRle ? RfiRle.Encode(empty, RfiFormats.BytesPerPixel(format)) : empty;
        var shape = new byte[RfiHeader.Size + payload.Length];
        header.WriteTo(shape);
        payload.CopyTo(shape.AsSpan(RfiHeader.Size));
        return Like(RfiTexture.Parse(shape), rgbaTopDown, width, height);
    }

    /// <summary>What a new texture of the kit is for: the words of its header are those most of the game's textures of that kind have.</summary>
    public enum NewKind
    {
        /// <summary>Colour without holes: BC1 (0x813BC600).</summary>
        Colour,
        /// <summary>Colour with an alpha channel: BC3 (0x817BE608).</summary>
        ColourAlpha,
        /// <summary>Normals: BC5 (0x927B8400).</summary>
        Normal,
        /// <summary>Mask, gloss, metal: BC1.</summary>
        Specular,
    }

    /// <summary>The largest side of a new texture.</summary>
    public const int NewSide = 2048;

    /// <summary>
    /// A new texture file (0.9.48) of the picture <paramref name="rgbaTopDown"/>: sides brought to powers of two (at most
    /// <see cref="NewSide"/>), the whole mip chain, the header of the game's own textures of the kind.
    /// </summary>
    public static byte[] New(NewKind kind, byte[] rgbaTopDown, int width, int height, CompressionQuality quality = CompressionQuality.Balanced)
    {
        int w = Side(width), h = Side(height);
        var (word, flags) = kind switch
        {
            NewKind.ColourAlpha => (0x817BE608u, 0x20880000u),
            NewKind.Normal => (0x927B8400u, 0x24880000u),
            _ => (0x813BC600u, 0x20880000u),
        };
        var format = RfiFormats.Classify(word, out _);
        var header = new RfiHeader((uint)w, (uint)h, 1, word, flags, RfiHeader.StorageRaw, (uint)ChainSize(format, w, h, true));
        // the shape the pixels are written into: this header with an empty chain
        var shape = new byte[RfiHeader.Size + (int)header.UnpackedSize];
        header.WriteTo(shape);
        return Like(RfiTexture.Parse(shape), rgbaTopDown, width, height, quality);

        static int Side(int n)
        {
            int side = 4;
            // the nearest power of two, not the next: a picture of 1000 becomes 1024, of 1100 — 1024 too
            while (side < NewSide && side * 1.42f < n)
                side *= 2;
            return side;
        }
    }

    /// <summary>Puts what the format keeps into the channels the encoder reads (in place).</summary>
    private static void Prepare(byte[] rgba, RfiPixelFormat format, bool keepAlpha)
    {
        switch (format)
        {
            case RfiPixelFormat.Bc4:
            case RfiPixelFormat.L8:
                for (int i = 0; i < rgba.Length; i += 4)
                    rgba[i] = rgba[i + 1] = rgba[i + 2] = Luma(rgba, i);
                break;
            case RfiPixelFormat.La8:
                for (int i = 0; i < rgba.Length; i += 4)
                    rgba[i] = rgba[i + 1] = rgba[i + 2] = Luma(rgba, i);
                break;
            case RfiPixelFormat.Bc1 when !keepAlpha:
            case RfiPixelFormat.Rgb8:
                for (int i = 3; i < rgba.Length; i += 4)
                    rgba[i] = 255;
                break;
        }
    }

    /// <summary>BC1 with one-bit alpha (format word 0x813BE601: RGBA layout, the only BC1 word with it).</summary>
    private static bool Bc1Alpha(RfiTexture t) => t.Format == RfiPixelFormat.Bc1 && (t.Header.FormatWord & 0xFFFF) == 0xE601;

    private static byte Luma(byte[] p, int i) =>
        (byte)Math.Clamp((int)MathF.Round(0.299f * p[i] + 0.587f * p[i + 1] + 0.114f * p[i + 2]), 0, 255);

    private static byte[] Encode(byte[] rgba, int w, int h, RfiTexture game, CompressionQuality quality)
    {
        switch (game.Format)
        {
            case RfiPixelFormat.Bc1:
            case RfiPixelFormat.Bc3:
            case RfiPixelFormat.Bc4:
            case RfiPixelFormat.Bc5:
            {
                var encoder = new BcEncoder();
                encoder.OutputOptions.GenerateMipMaps = false;
                encoder.OutputOptions.Quality = quality;
                encoder.OutputOptions.Format = game.Format switch
                {
                    RfiPixelFormat.Bc1 => Bc1Alpha(game) ? CompressionFormat.Bc1WithAlpha : CompressionFormat.Bc1,
                    RfiPixelFormat.Bc3 => CompressionFormat.Bc3,
                    RfiPixelFormat.Bc4 => CompressionFormat.Bc4,
                    _ => CompressionFormat.Bc5,
                };
                encoder.InputOptions.Bc4Component = ColorComponent.R;
                encoder.InputOptions.Bc5Component1 = ColorComponent.R;
                encoder.InputOptions.Bc5Component2 = ColorComponent.G;
                var levels = encoder.EncodeToRawBytes(rgba, w, h, PixelFormat.Rgba32);
                return levels[0];
            }
            case RfiPixelFormat.A8:
            {
                var dst = new byte[w * h];
                for (int i = 0; i < dst.Length; i++)
                    dst[i] = rgba[i * 4 + 3];
                return dst;
            }
            case RfiPixelFormat.L8:
            {
                var dst = new byte[w * h];
                for (int i = 0; i < dst.Length; i++)
                    dst[i] = rgba[i * 4];
                return dst;
            }
            case RfiPixelFormat.La8:
            {
                var dst = new byte[w * h * 2];
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 2] = rgba[i * 4];
                    dst[i * 2 + 1] = rgba[i * 4 + 3];
                }
                return dst;
            }
            case RfiPixelFormat.Rgb8:
            {
                var dst = new byte[w * h * 3];
                for (int i = 0; i < w * h; i++)
                {
                    dst[i * 3] = rgba[i * 4];
                    dst[i * 3 + 1] = rgba[i * 4 + 1];
                    dst[i * 3 + 2] = rgba[i * 4 + 2];
                }
                return dst;
            }
            case RfiPixelFormat.Rgba8:
                return (byte[])rgba.Clone();
            default:
                throw new NotSupportedException(game.Format.ToString());
        }
    }
}

/// <summary>Small picture operations on RGBA buffers (4 bytes per pixel).</summary>
public static class ImageOps
{
    /// <summary>
    /// Scales a picture: a tent filter as wide as the step between source samples when shrinking (every source pixel
    /// counts), plain bilinear when growing.
    /// </summary>
    public static byte[] Resize(byte[] src, int sw, int sh, int dw, int dh)
    {
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0)
            throw new ArgumentOutOfRangeException(nameof(dw));
        var tmp = new float[dw * sh * 4];
        Pass(src, sw, sh, tmp, dw, horizontal: true);
        var dst = new float[dw * dh * 4];
        Pass(tmp, dw, sh, dst, dh, horizontal: false);
        var result = new byte[dst.Length];
        for (int i = 0; i < dst.Length; i++)
            result[i] = (byte)Math.Clamp((int)MathF.Round(dst[i]), 0, 255);
        return result;
    }

    private static void Pass<T>(T[] src, int sw, int sh, float[] dst, int dn, bool horizontal) where T : System.Numerics.INumberBase<T>
    {
        int sn = horizontal ? sw : sh, other = horizontal ? sh : sw;
        float scale = (float)sn / dn, radius = Math.Max(1f, scale);
        int dstW = horizontal ? dn : sw;
        var weights = new List<(int Index, float Weight)>();
        for (int d = 0; d < dn; d++)
        {
            float centre = (d + 0.5f) * scale - 0.5f;
            weights.Clear();
            float total = 0;
            int from = (int)MathF.Floor(centre - radius), to = (int)MathF.Ceiling(centre + radius);
            for (int s = from; s <= to; s++)
            {
                float wgt = 1f - MathF.Abs(s - centre) / radius;
                if (wgt <= 0)
                    continue;
                weights.Add((Math.Clamp(s, 0, sn - 1), wgt));
                total += wgt;
            }
            for (int o = 0; o < other; o++)
            {
                for (int c = 0; c < 4; c++)
                {
                    float sum = 0;
                    foreach (var (s, wgt) in weights)
                        sum += wgt * float.CreateTruncating(src[(horizontal ? o * sw + s : s * sw + o) * 4 + c]);
                    dst[(horizontal ? o * dstW + d : d * dstW + o) * 4 + c] = sum / total;
                }
            }
        }
    }

    /// <summary>The next mip level: each pixel = mean of the 2 × 2 (or 2 × 1 at a side of 1) pixels above it.</summary>
    public static byte[] Half(byte[] src, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var dst = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
        for (int x = 0; x < nw; x++)
        {
            int x0 = Math.Min(w - 1, x * 2), x1 = Math.Min(w - 1, x * 2 + 1);
            int y0 = Math.Min(h - 1, y * 2), y1 = Math.Min(h - 1, y * 2 + 1);
            for (int c = 0; c < 4; c++)
            {
                int sum = src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] + src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c];
                dst[(y * nw + x) * 4 + c] = (byte)((sum + 2) / 4);
            }
        }
        return dst;
    }

    /// <summary>Reads a PNG, JPG, BMP, TGA, GIF or PSD file into RGBA rows top-down.</summary>
    public static (byte[] Rgba, int Width, int Height) Load(byte[] file)
    {
        try
        {
            var img = StbImageSharp.ImageResult.FromMemory(file, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            return (img.Data, img.Width, img.Height);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Картинка не читается (нужен PNG, JPG, BMP, TGA, GIF или PSD): " + ex.Message, ex);
        }
    }
}
