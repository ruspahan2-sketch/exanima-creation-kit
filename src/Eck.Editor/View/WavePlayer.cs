using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Eck.Editor.View;

/// <summary>What a WAV file's header says (all the game's sounds are PCM WAV, checked on Sound.rpk: 1 131 files).</summary>
public sealed record WaveInfo(int Format, int Channels, int SampleRate, int Bits, long DataBytes, int ByteRate)
{
    public double Seconds => ByteRate > 0 ? DataBytes / (double)ByteRate : 0;

    public string Describe() =>
        $"{(Channels == 1 ? "моно" : Channels == 2 ? "стерео" : $"{Channels} канала")}, {SampleRate:N0} Гц, {Bits} бит" +
        (Format == 1 ? "" : $", формат 0x{Format:X}") + $", {Seconds:F1} с";

    /// <summary>Reads the "fmt " and "data" chunks; null — not a RIFF WAVE file.</summary>
    public static WaveInfo? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("WAVE"u8))
            return null;
        int format = 0, channels = 0, rate = 0, bits = 0, byteRate = 0;
        long data = -1;
        int pos = 12;
        while (pos + 8 <= file.Length)
        {
            var id = file.Slice(pos, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(pos + 4, 4));
            if (id.SequenceEqual("fmt "u8) && pos + 24 <= file.Length)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 8, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 10, 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(pos + 12, 4));
                byteRate = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(pos + 16, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 22, 2));
            }
            else if (id.SequenceEqual("data"u8))
            {
                data = size;
                break;
            }
            pos += 8 + (int)Math.Min(size + (size & 1), int.MaxValue - pos - 8);
        }
        return format == 0 || data < 0 ? null : new WaveInfo(format, channels, rate, bits, data, byteRate);
    }
}

/// <summary>
/// Plays a WAV from memory through Windows' own PlaySound (no extra libraries): one sound at a time, Stop ends it.
/// The bytes stay pinned while Windows may still read them.
/// </summary>
public static class WavePlayer
{
    private const uint SndAsync = 0x0001, SndNoDefault = 0x0002, SndMemory = 0x0004;
    private static GCHandle _pinned;

    public static bool Available => OperatingSystem.IsWindows();

    /// <summary>The same sound, quieter: its samples (PCM, 16 or 8 bits) times <paramref name="volume"/>; anything else stays as it is.</summary>
    public static byte[] Quieter(byte[] wav, float volume)
    {
        if (WaveInfo.Read(wav) is not { Format: 1, Bits: 16 or 8 } info)
            return wav;
        int at = wav.AsSpan().IndexOf("data"u8);
        if (at < 0)
            return wav;
        var copy = (byte[])wav.Clone();
        int end = (int)Math.Min(copy.Length, at + 8 + info.DataBytes);
        if (info.Bits == 8)
            for (int i = at + 8; i < end; i++)
                copy[i] = (byte)Math.Clamp(128 + (copy[i] - 128) * volume, 0, 255);
        else
            for (int i = at + 8; i + 1 < end; i += 2)
                BinaryPrimitives.WriteInt16LittleEndian(copy.AsSpan(i), (short)Math.Clamp(BinaryPrimitives.ReadInt16LittleEndian(copy.AsSpan(i)) * volume, short.MinValue, short.MaxValue));
        return copy;
    }

    public static bool Play(byte[] wav)
    {
        if (!Available)
            return false;
        Stop();
        _pinned = GCHandle.Alloc(wav, GCHandleType.Pinned);
        return PlaySound(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SndAsync | SndMemory | SndNoDefault);
    }

    public static void Stop()
    {
        if (!Available)
            return;
        PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        if (_pinned.IsAllocated)
            _pinned.Free();
    }

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
}
