using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Eck.Core.Diagnostics;
using Eck.Editor.View;

namespace Eck.Editor.Sound;

/// <summary>
/// The game's sounds as the game itself has them (0.9.61, the user's point 43): many at once, from where they sound. OpenAL Soft does it — the library
/// lies in the folder of the game (OpenAL64.dll); the kit takes it from there and has none of its own. Everything here is told in the listener's own
/// space (right, up, behind him), so left is left whatever way a level's axes go. All calls come from one thread.
/// <para>With <c>quiet</c> nothing goes to the speakers: the sound is made in memory, for whoever wants to look at it (the self-test).</para>
/// </summary>
public sealed unsafe class SoundDevice : IDisposable
{
    /// <summary>Nearer than this a sound is as loud as it is, then it falls off with the distance; farther than the other it does not fall any more (the game's numbers, centimetres).</summary>
    public const float Near = 400, Far = 3000;

    private const int AlSourceRelative = 0x202, AlPitch = 0x1003, AlPosition = 0x1004, AlLooping = 0x1007, AlBuffer = 0x1009, AlGain = 0x100A, AlOrientation = 0x100F,
        AlMaxGain = 0x100E, AlSourceState = 0x1010, AlPlaying = 0x1012, AlReferenceDistance = 0x1020, AlRolloff = 0x1021, AlMaxDistance = 0x1023, AlSecOffset = 0x1024,
        AlFormatMono16 = 0x1101, AlInverseClamped = 0xD002, AlcFrequency = 0x1007, AlcChannels = 0x1990, AlcType = 0x1991, AlcStereo = 0x1501, AlcFloat = 0x1406,
        AlcConnected = 0x313, Most = 48, Rate = 44100;

    private readonly nint _library;
    private nint _device, _context;
    private readonly bool _quiet;
    private readonly uint[] _sources = new uint[Most];
    private readonly int[] _owner = new int[Most];
    private int _count, _turn;
    private readonly Dictionary<string, (uint Buffer, float Seconds, float Peak)> _buffers = new(StringComparer.OrdinalIgnoreCase);

    private readonly delegate* unmanaged[Cdecl]<byte*, nint> _openDevice;
    private readonly delegate* unmanaged[Cdecl]<nint, byte> _closeDevice;
    private readonly delegate* unmanaged[Cdecl]<nint, int*, nint> _createContext;
    private readonly delegate* unmanaged[Cdecl]<nint, byte> _makeCurrent;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _destroyContext;
    private readonly delegate* unmanaged[Cdecl]<nint, int, int, int*, void> _getInteger;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, nint> _getProc;
    private readonly delegate* unmanaged[Cdecl]<int, uint*, void> _genBuffers, _genSources, _deleteBuffers, _deleteSources;
    private readonly delegate* unmanaged[Cdecl]<uint, int, void*, int, int, void> _bufferData;
    private readonly delegate* unmanaged[Cdecl]<uint, int, int, void> _sourcei;
    private readonly delegate* unmanaged[Cdecl]<uint, int, float, void> _sourcef;
    private readonly delegate* unmanaged[Cdecl]<uint, int, float, float, float, void> _source3f;
    private readonly delegate* unmanaged[Cdecl]<uint, int, int*, void> _getSourcei;
    private readonly delegate* unmanaged[Cdecl]<uint, void> _play, _stop;
    private readonly delegate* unmanaged[Cdecl]<int, float, void> _listenerf;
    private readonly delegate* unmanaged[Cdecl]<int, float*, void> _listenerfv;
    private readonly delegate* unmanaged[Cdecl]<int, void> _distanceModel;
    private readonly delegate* unmanaged[Cdecl]<int> _error;
    private readonly delegate* unmanaged[Cdecl]<nint, float*, int, void> _render;

    private SoundDevice(nint library, bool quiet)
    {
        _library = library;
        _quiet = quiet;
        nint F(string name) => NativeLibrary.GetExport(library, name);
        _openDevice = (delegate* unmanaged[Cdecl]<byte*, nint>)F("alcOpenDevice");
        _closeDevice = (delegate* unmanaged[Cdecl]<nint, byte>)F("alcCloseDevice");
        _createContext = (delegate* unmanaged[Cdecl]<nint, int*, nint>)F("alcCreateContext");
        _makeCurrent = (delegate* unmanaged[Cdecl]<nint, byte>)F("alcMakeContextCurrent");
        _destroyContext = (delegate* unmanaged[Cdecl]<nint, void>)F("alcDestroyContext");
        _getInteger = (delegate* unmanaged[Cdecl]<nint, int, int, int*, void>)F("alcGetIntegerv");
        _getProc = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)F("alcGetProcAddress");
        _genBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)F("alGenBuffers");
        _genSources = (delegate* unmanaged[Cdecl]<int, uint*, void>)F("alGenSources");
        _deleteBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)F("alDeleteBuffers");
        _deleteSources = (delegate* unmanaged[Cdecl]<int, uint*, void>)F("alDeleteSources");
        _bufferData = (delegate* unmanaged[Cdecl]<uint, int, void*, int, int, void>)F("alBufferData");
        _sourcei = (delegate* unmanaged[Cdecl]<uint, int, int, void>)F("alSourcei");
        _sourcef = (delegate* unmanaged[Cdecl]<uint, int, float, void>)F("alSourcef");
        _source3f = (delegate* unmanaged[Cdecl]<uint, int, float, float, float, void>)F("alSource3f");
        _getSourcei = (delegate* unmanaged[Cdecl]<uint, int, int*, void>)F("alGetSourcei");
        _play = (delegate* unmanaged[Cdecl]<uint, void>)F("alSourcePlay");
        _stop = (delegate* unmanaged[Cdecl]<uint, void>)F("alSourceStop");
        _listenerf = (delegate* unmanaged[Cdecl]<int, float, void>)F("alListenerf");
        _listenerfv = (delegate* unmanaged[Cdecl]<int, float*, void>)F("alListenerfv");
        _distanceModel = (delegate* unmanaged[Cdecl]<int, void>)F("alDistanceModel");
        _error = (delegate* unmanaged[Cdecl]<int>)F("alGetError");
        if (quiet)
            _render = (delegate* unmanaged[Cdecl]<nint, float*, int, void>)Proc("alcRenderSamplesSOFT");
    }

    private nint Proc(string name)
    {
        fixed (byte* n = System.Text.Encoding.ASCII.GetBytes(name + "\0"))
            return _getProc(0, n);
    }

    /// <summary>
    /// Opens the sound; null — there is none (<paramref name="problem"/>). <paramref name="copy"/> — where the library is put before it is loaded: the game's own
    /// file stays free, Steam may change it.
    /// </summary>
    public static SoundDevice? Open(string gameDirectory, string copy, bool quiet, out string? problem)
    {
        problem = null;
        try
        {
            var from = new FileInfo(Path.Combine(gameDirectory, "OpenAL64.dll"));
            if (!from.Exists)
            {
                problem = "в папке игры нет OpenAL64.dll";
                return null;
            }
            var to = new FileInfo(copy);
            if (!to.Exists || to.Length != from.Length || to.LastWriteTimeUtc != from.LastWriteTimeUtc)
            {
                Directory.CreateDirectory(to.DirectoryName!);
                from.CopyTo(to.FullName, overwrite: true);
            }
            var d = new SoundDevice(NativeLibrary.Load(to.FullName), quiet);
            if (d.Begin() is { } why)
            {
                d.Dispose();
                problem = why;
                return null;
            }
            return d;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            problem = ex.Message;
            return null;
        }
    }

    private string? Begin()
    {
        if (_quiet)
        {
            var open = (delegate* unmanaged[Cdecl]<byte*, nint>)Proc("alcLoopbackOpenDeviceSOFT");
            if (open == null || _render == null)
                return "эта OpenAL не делает звук в память";
            _device = open(null);
        }
        else
            _device = _openDevice(null);
        if (_device == 0)
            return "Windows не даёт устройства для звука";
        int* attributes = stackalloc int[8] { AlcFrequency, Rate, AlcChannels, AlcStereo, AlcType, AlcFloat, 0, 0 };
        _context = _createContext(_device, _quiet ? attributes : null);
        if (_context == 0 || _makeCurrent(_context) == 0)
            return "звук не начался";
        _distanceModel(AlInverseClamped);
        float* look = stackalloc float[6] { 0, 0, -1, 0, 1, 0 };
        _listenerfv(AlOrientation, look);
        fixed (uint* s = _sources)
        {
            _error();
            // as many as the device gives
            for (_count = 0; _count < Most; _count++)
            {
                _genSources(1, s + _count);
                if (_error() != 0)
                    break;
            }
        }
        for (int i = 0; i < _count; i++)
        {
            _sourcei(_sources[i], AlSourceRelative, 1);
            _sourcef(_sources[i], AlReferenceDistance, Near);
            _sourcef(_sources[i], AlRolloff, 1);
            _sourcef(_sources[i], AlMaxDistance, Far);
            _sourcef(_sources[i], AlMaxGain, 4);
        }
        return _count == 0 ? "нет ни одного голоса" : null;
    }

    /// <summary>The device is there still (headphones pulled out, another device chosen).</summary>
    public bool Connected
    {
        get
        {
            int there = 1;
            if (!_quiet)
                _getInteger(_device, AlcConnected, 1, &there);
            return there != 0;
        }
    }

    /// <summary>How loud everything is, 0…1.</summary>
    public float Volume
    {
        set => _listenerf(AlGain, Math.Clamp(value, 0, 1));
    }

    public bool Has(string name) => _buffers.ContainsKey(name);

    /// <summary>A sound of the game kept ready under its name (one channel, 16 bits: a sound with a place has one); false — it is no such WAV.</summary>
    public bool Take(string name, byte[] wav)
    {
        if (_buffers.ContainsKey(name))
            return true;
        if (Mono(wav) is not { Samples.Length: > 0 } sound)
            return false;
        uint buffer = 0;
        _genBuffers(1, &buffer);
        fixed (short* s = sound.Samples)
            _bufferData(buffer, AlFormatMono16, s, sound.Samples.Length * 2, sound.Rate);
        if (_error() != 0)
            return false;
        int peak = 1;
        foreach (short s in sound.Samples)
            peak = Math.Max(peak, Math.Abs((int)s));
        _buffers[name] = (buffer, sound.Samples.Length / (float)sound.Rate, peak / 32768f);
        return true;
    }

    /// <summary>The loudest sample of a sound taken, 0…1.</summary>
    public float Peak(string name) => _buffers.TryGetValue(name, out var b) ? b.Peak : 0;

    /// <summary>The samples of a WAV (PCM of 8, 16, 24 and 32 bits, 32-bit float), several channels made one.</summary>
    public static (short[] Samples, int Rate)? Mono(byte[] wav)
    {
        if (WaveInfo.Read(wav) is not { } info || info.Channels is < 1 or > 8 || info.Bits is not (8 or 16 or 24 or 32))
            return null;
        int at = 12;
        while (at + 8 <= wav.Length && !wav.AsSpan(at, 4).SequenceEqual("data"u8))
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(at + 4));
            at = (int)Math.Min(wav.Length, at + 8 + (long)size + (size & 1));
        }
        at += 8;
        if (at >= wav.Length)
            return null;
        int bytes = info.Bits / 8, frame = bytes * info.Channels;
        long length = Math.Min(info.DataBytes, wav.Length - at) / frame;
        bool real = info.Format == 3 || info.Format == 0xFFFE && info.Bits == 32;
        var made = new short[length];
        for (long i = 0; i < length; i++)
        {
            float sum = 0;
            for (int c = 0; c < info.Channels; c++)
            {
                var s = wav.AsSpan((int)(at + i * frame + c * bytes), bytes);
                sum += bytes switch
                {
                    1 => (s[0] - 128) / 128f,
                    2 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                    3 => ((s[0] | s[1] << 8 | (sbyte)s[2] << 16)) / 8388608f,
                    _ => real ? BinaryPrimitives.ReadSingleLittleEndian(s) : BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                };
            }
            made[i] = (short)Math.Clamp(sum / info.Channels * 32767f, short.MinValue, short.MaxValue);
        }
        return (made, info.SampleRate);
    }

    /// <summary>A sound that is playing; <see cref="Id"/> 0 — none.</summary>
    public readonly record struct Voice(int Slot, int Id);

    /// <summary>
    /// Plays a sound taken before. <paramref name="at"/> — from where, in the listener's space (right, up, behind him; centimetres). All voices busy — the oldest
    /// that is no loop gives its place.
    /// </summary>
    public Voice Play(string name, Vector3 at, float gain, float pitch, bool loop = false, float from = 0)
    {
        if (!_buffers.TryGetValue(name, out var sound))
            return default;
        int slot = -1, oldest = int.MaxValue;
        for (int i = 0; i < _count && slot < 0; i++)
            if (!Sounds(i))
                slot = i;
        if (slot < 0)
            for (int i = 0; i < _count; i++)
                if (_owner[i] > 0 && _owner[i] < oldest)
                    (slot, oldest) = (i, _owner[i]);
        if (slot < 0)
            return default;
        uint s = _sources[slot];
        _stop(s);
        _sourcei(s, AlBuffer, (int)sound.Buffer);
        _sourcei(s, AlLooping, loop ? 1 : 0);
        _sourcef(s, AlGain, Math.Clamp(gain, 0, 4));
        _sourcef(s, AlPitch, Math.Clamp(pitch, 0.25f, 4));
        _source3f(s, AlPosition, at.X, at.Y, at.Z);
        if (from > 0)
            _sourcef(s, AlSecOffset, from % Math.Max(sound.Seconds, 0.01f));
        _play(s);
        // loops have numbers below nought: nobody takes their place
        int id = ++_turn;
        _owner[slot] = loop ? -id : id;
        return new Voice(slot, _owner[slot]);
    }

    public float Seconds(string name) => _buffers.TryGetValue(name, out var b) ? b.Seconds : 0;

    private bool Sounds(int slot)
    {
        int state = 0;
        _getSourcei(_sources[slot], AlSourceState, &state);
        return state == AlPlaying;
    }

    public bool Playing(Voice v) => v.Id != 0 && _owner[v.Slot] == v.Id && Sounds(v.Slot);

    public void Move(Voice v, Vector3 at, float gain)
    {
        if (v.Id == 0 || _owner[v.Slot] != v.Id)
            return;
        _source3f(_sources[v.Slot], AlPosition, at.X, at.Y, at.Z);
        _sourcef(_sources[v.Slot], AlGain, Math.Clamp(gain, 0, 4));
    }

    public void Stop(Voice v)
    {
        if (v.Id == 0 || _owner[v.Slot] != v.Id)
            return;
        _stop(_sources[v.Slot]);
        _sourcei(_sources[v.Slot], AlBuffer, 0);
        _owner[v.Slot] = 0;
    }

    public void StopAll()
    {
        for (int i = 0; i < _count; i++)
        {
            _stop(_sources[i]);
            _sourcei(_sources[i], AlBuffer, 0);
            _owner[i] = 0;
        }
    }

    /// <summary>How many sound now.</summary>
    public int Voices => Enumerable.Range(0, _count).Count(Sounds);

    /// <summary>With <c>quiet</c>: the next part of the sound, left and right by turns.</summary>
    public float[] Render(float seconds)
    {
        if (!_quiet)
            throw new InvalidOperationException("Звук идёт в колонки, а не в память");
        int frames = (int)(seconds * Rate);
        var made = new float[frames * 2];
        fixed (float* m = made)
            _render(_device, m, frames);
        return made;
    }

    public void Dispose()
    {
        if (_context != 0)
        {
            StopAll();
            fixed (uint* s = _sources)
                if (_count > 0)
                    _deleteSources(_count, s);
            foreach (var b in _buffers.Values)
            {
                uint buffer = b.Buffer;
                _deleteBuffers(1, &buffer);
            }
            _makeCurrent(0);
            _destroyContext(_context);
        }
        if (_device != 0)
            _closeDevice(_device);
        (_context, _device, _count) = (0, 0, 0);
        _buffers.Clear();
        NativeLibrary.Free(_library);
    }
}
