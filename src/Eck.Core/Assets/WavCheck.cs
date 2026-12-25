using System.Buffers.Binary;

namespace Eck.Core.Assets;

/// <summary>
/// Whether a sound of the game (RIFF / WAVE in Sound.rpk) is whole: the RIFF and WAVE marks, a "fmt " chunk with
/// channels and a rate, then a "data" chunk that ends inside the file. Used by the check of damaged resources.
/// </summary>
public static class WavCheck
{
    /// <summary>Null when the sound is whole; otherwise what is wrong with it (in Russian).</summary>
    public static string? Problem(ReadOnlySpan<byte> d)
    {
        if (d.Length < 12 || !d[..4].SequenceEqual("RIFF"u8) || !d.Slice(8, 4).SequenceEqual("WAVE"u8))
            return "не звук WAV: нет меток RIFF и WAVE";
        bool fmt = false;
        long p = 12;
        while (p + 8 <= d.Length)
        {
            var id = d.Slice((int)p, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(d[((int)p + 4)..]);
            long body = p + 8;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body + size > d.Length)
                    return "заголовок fmt обрезан";
                int channels = BinaryPrimitives.ReadUInt16LittleEndian(d[((int)body + 2)..]);
                uint rate = BinaryPrimitives.ReadUInt32LittleEndian(d[((int)body + 4)..]);
                if (channels == 0 || rate == 0)
                    return "в заголовке fmt нет каналов или частоты";
                fmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!fmt)
                    return "данные звука идут раньше заголовка fmt";
                if (body + size > d.Length)
                    return $"звук обрезан: данных {size} байт, в файле после заголовка {d.Length - body}";
                return null;
            }
            // chunks are padded to an even size
            p = body + size + (size & 1);
        }
        return fmt ? "нет данных звука (data)" : "нет заголовка fmt";
    }
}
