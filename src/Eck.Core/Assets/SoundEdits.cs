using System.Buffers.Binary;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Assets;

/// <summary>
/// A sound read from a WAV file: its samples as floats (−1…1), frame by frame (channel after channel), and its rate.
/// Reads what sound editors write: PCM 8 (unsigned), 16, 24, 32 bits, IEEE float 32 / 64, WAVE_FORMAT_EXTENSIBLE of
/// those; chunks in any order (the game's own files carry bext, iXML, LIST… after the data).
/// </summary>
public sealed class WavAudio
{
    public int Channels { get; }
    public int Rate { get; }
    /// <summary>Interleaved samples: frame k, channel c at <c>k·Channels + c</c>.</summary>
    public float[] Samples { get; }
    /// <summary>What the file was: «PCM 24 бит», «float 32 бит».</summary>
    public string Encoding { get; }

    public WavAudio(int channels, int rate, float[] samples, string encoding = "PCM 16 бит")
    {
        if (channels < 1 || rate < 1)
            throw new ArgumentException("У звука нет каналов или частоты");
        Channels = channels;
        Rate = rate;
        Samples = samples;
        Encoding = encoding;
    }

    public int Frames => Samples.Length / Channels;
    public double Seconds => (double)Frames / Rate;

    /// <summary>The rates the game's own sounds have (Sound.rpk: 1131 files, all PCM 16 bits).</summary>
    public static readonly int[] GameRates = [44100, 48000, 96000, 192000];

    public static WavAudio Read(ReadOnlySpan<byte> d)
    {
        if (d.Length < 12 || !d[..4].SequenceEqual("RIFF"u8) || !d.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Это не звук WAV: нет меток RIFF и WAVE");
        int tag = 0, channels = 0, rate = 0, bits = 0, align = 0;
        bool fmt = false;
        long p = 12;
        while (p + 8 <= d.Length)
        {
            var id = d.Slice((int)p, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(d[((int)p + 4)..]);
            long body = p + 8;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body + 16 > d.Length)
                    throw new InvalidDataException("Заголовок fmt звука обрезан");
                var f = d[(int)body..];
                tag = BinaryPrimitives.ReadUInt16LittleEndian(f);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(f[2..]);
                rate = (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(f[4..]));
                align = BinaryPrimitives.ReadUInt16LittleEndian(f[12..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(f[14..]);
                // WAVE_FORMAT_EXTENSIBLE: the real format is the first two bytes of the sub-format GUID
                if (tag == 0xFFFE && size >= 40 && body + 26 <= d.Length)
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(f[24..]);
                fmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!fmt)
                    throw new InvalidDataException("Данные звука идут раньше заголовка fmt");
                // a file written while recording may say 0 or more than it has: the rest of the file then
                long have = Math.Min(size == 0 || size == uint.MaxValue ? d.Length - body : size, d.Length - body);
                return Decode(d.Slice((int)body, (int)Math.Max(0, have)), tag, channels, rate, bits, align);
            }
            p = body + size + (size & 1);
        }
        throw new InvalidDataException(fmt ? "В звуке нет данных (data)" : "В звуке нет заголовка fmt");
    }

    private static WavAudio Decode(ReadOnlySpan<byte> data, int tag, int channels, int rate, int bits, int align)
    {
        if (channels < 1 || channels > 32 || rate < 1000 || rate > 768000)
            throw new InvalidDataException($"Странный звук: каналов {channels}, частота {rate} Гц");
        int bytes = bits / 8;
        if (bits % 8 != 0 || bytes < 1 || align < bytes * channels)
            align = Math.Max(1, bytes) * channels;
        string encoding;
        Func<int, float> sample;
        int stride = align / channels;
        var src = data.ToArray();
        switch (tag, bits)
        {
            case (1, 8):
                encoding = "PCM 8 бит";
                sample = o => (src[o] - 128) / 128f;
                break;
            case (1, 16):
                encoding = "PCM 16 бит";
                sample = o => BinaryPrimitives.ReadInt16LittleEndian(src.AsSpan(o)) / 32768f;
                break;
            case (1, 24):
                encoding = "PCM 24 бит";
                sample = o => ((src[o] | (src[o + 1] << 8) | (src[o + 2] << 16)) << 8 >> 8) / 8388608f;
                break;
            case (1, 32):
                encoding = "PCM 32 бит";
                sample = o => BinaryPrimitives.ReadInt32LittleEndian(src.AsSpan(o)) / 2147483648f;
                break;
            case (3, 32):
                encoding = "float 32 бит";
                sample = o => BinaryPrimitives.ReadSingleLittleEndian(src.AsSpan(o));
                break;
            case (3, 64):
                encoding = "float 64 бит";
                sample = o => (float)BinaryPrimitives.ReadDoubleLittleEndian(src.AsSpan(o));
                break;
            default:
                throw new InvalidDataException(tag is 1 or 3
                    ? $"Звук {bits} бит не читается (нужен PCM 8, 16, 24, 32 бит или float 32 / 64)"
                    : $"Звук в сжатом виде (код формата {tag}) не читается: сохраните его как WAV PCM 16 или 24 бит");
        }
        int frames = src.Length / align;
        var samples = new float[frames * channels];
        for (int k = 0; k < frames; k++)
        {
            for (int c = 0; c < channels; c++)
            {
                float v = sample(k * align + c * stride);
                samples[k * channels + c] = float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;
            }
        }
        return new WavAudio(channels, rate, samples, encoding);
    }

    /// <summary>The same sound with <paramref name="channels"/> channels: mono — the channels averaged; stereo from mono — the one twice; more — the first ones.</summary>
    public WavAudio WithChannels(int channels)
    {
        if (channels == Channels)
            return this;
        int frames = Frames;
        var s = new float[frames * channels];
        for (int k = 0; k < frames; k++)
        {
            if (channels == 1)
            {
                float sum = 0;
                for (int c = 0; c < Channels; c++)
                    sum += Samples[k * Channels + c];
                s[k] = sum / Channels;
            }
            else
            {
                for (int c = 0; c < channels; c++)
                    s[k * channels + c] = Samples[k * Channels + Math.Min(c, Channels - 1)];
            }
        }
        return new WavAudio(channels, Rate, s, Encoding);
    }

    /// <summary>
    /// The same sound at <paramref name="rate"/>: up — linear between neighbouring samples; down — each new sample the
    /// mean of the old ones it covers (no ringing; for effects of a game that is enough).
    /// </summary>
    public WavAudio WithRate(int rate)
    {
        if (rate == Rate)
            return this;
        int frames = Frames;
        int outFrames = Math.Max(1, (int)Math.Round((double)frames * rate / Rate));
        var s = new float[outFrames * Channels];
        double step = (double)Rate / rate;
        for (int k = 0; k < outFrames; k++)
        {
            double at = k * step;
            for (int c = 0; c < Channels; c++)
            {
                float v;
                if (step <= 1)
                {
                    int i = (int)at;
                    double t = at - i;
                    float a = Samples[Math.Min(i, frames - 1) * Channels + c], b = Samples[Math.Min(i + 1, frames - 1) * Channels + c];
                    v = (float)(a + (b - a) * t);
                }
                else
                {
                    int from = (int)at, to = Math.Min(frames, Math.Max(from + 1, (int)(at + step)));
                    float sum = 0;
                    for (int i = from; i < to; i++)
                        sum += Samples[i * Channels + c];
                    v = sum / (to - from);
                }
                s[k * Channels + c] = v;
            }
        }
        return new WavAudio(Channels, rate, s, Encoding);
    }

    /// <summary>A WAV file as the game's own are written: RIFF, "fmt " (PCM, 16 bytes), "data", 16-bit samples.</summary>
    public byte[] ToPcm16()
    {
        int dataBytes = Samples.Length * 2;
        var b = new byte[44 + dataBytes];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)(36 + dataBytes));
        "WAVE"u8.CopyTo(b.AsSpan(8));
        "fmt "u8.CopyTo(b.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(22), (ushort)Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(24), (uint)Rate);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(28), (uint)(Rate * Channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(32), (ushort)(Channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(34), 16);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(40), (uint)dataBytes);
        for (int i = 0; i < Samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(44 + 2 * i), (short)Math.Clamp((int)Math.Round(Samples[i] * 32767f), -32768, 32767));
        return b;
    }

    /// <summary>«моно, 48 кГц, 1,25 с».</summary>
    public string Describe() =>
        $"{(Channels == 1 ? "моно" : Channels == 2 ? "стерео" : $"{Channels} канала")}, {Rate / 1000.0:0.#} кГц, {Seconds:0.##} с";
}

/// <summary>A game sound the project replaces with its own WAV.</summary>
public sealed class SoundEdit
{
    public string Package { get; set; } = "";
    public string Entry { get; set; } = "";
    /// <summary>The user's sound as given, relative to the project folder (<c>sounds/…</c>).</summary>
    public string File { get; set; } = "";
    /// <summary>The game sound's channels and rate when it was replaced (the user's sound takes its channels).</summary>
    public int Channels { get; set; }
    public int Rate { get; set; }

    public AssetPath Path => new(Package, Entry);
}

/// <summary>The project's replaced sounds (<c>sounds/edits.json</c>).</summary>
public sealed class SoundEditSet
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<SoundEdit> Sounds { get; set; } = new();

    public SoundEdit? Find(AssetPath path) =>
        Sounds.FirstOrDefault(t => string.Equals(t.Package, path.Package, StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(t.Entry, path.Entry, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Own sounds in place of the game's (ТЗ §12.1 import, §12.3 sounds; 0.9.42), as own pictures replace textures
/// (<see cref="TextureEdits"/>). The user's WAV is kept in the project as given; for a test copy or a mod it becomes
/// a WAV as the game's own are (PCM 16 bits) with the game sound's channels — mono stays mono (sounds placed in the
/// world), stereo stays stereo — at the user's rate when the game uses such rates (44.1, 48, 96, 192 kHz), else at
/// the game sound's rate. The sound changes everywhere the game plays it; the game's files are never touched.
/// </summary>
public static class SoundEdits
{
    public const string File = "sounds/edits.json";
    public const string Folder = "sounds";
    public static readonly string[] Extensions = [".wav"];

    public static SoundEditSet Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new SoundEditSet();
        var set = EckJson.Load<SoundEditSet>(path);
        if (set.Format > SoundEditSet.CurrentFormat)
            throw new InvalidDataException($"{File}: формат {set.Format} новее, чем знает комплект ({SoundEditSet.CurrentFormat})");
        return set;
    }

    public static void Save(EckProject project, SoundEditSet set)
    {
        var path = project.ScenePath(File);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        set.Sounds.Sort((a, b) => string.Compare(a.Path.ToString(), b.Path.ToString(), StringComparison.OrdinalIgnoreCase));
        if (set.Sounds.Count == 0)
        {
            if (System.IO.File.Exists(path))
            {
                EckJson.Save(path, set, project.BackupDirectory);
                System.IO.File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, set, project.BackupDirectory);
    }

    /// <summary>Why the game's sound cannot be replaced (null: it can).</summary>
    public static string? CannotReplace(GameData game, AssetPath path)
    {
        if (path.Inner != null)
            return "звук внутри вложенного пакета — такие не заменяются";
        if (game.FindEntry(path) == null)
            return $"в игре нет {path}";
        if (game.DetectKind(path) != AssetKind.Sound)
            return $"{path} — не звук WAV";
        return WavCheck.Problem(game.Read(path)) is { } bad ? $"звук игры повреждён: {bad}" : null;
    }

    /// <summary>The game sound's channels and rate.</summary>
    public static (int Channels, int Rate) GameFormat(GameData game, AssetPath path)
    {
        var d = game.Read(path);
        var a = WavAudio.Read(d);
        return (a.Channels, a.Rate);
    }

    /// <summary>
    /// Replaces the game sound <paramref name="path"/> with the WAV <paramref name="wavFile"/>: the file is read (it must
    /// be a WAV the kit reads), copied into the project's <c>sounds/</c> and remembered. The previous sound of this
    /// entry goes to <c>backups/</c>.
    /// </summary>
    public static SoundEdit Replace(GameData game, EckProject project, AssetPath path, string wavFile)
    {
        if (CannotReplace(game, path) is { } why)
            throw new InvalidOperationException($"Звук {path} заменить нельзя: {why}");
        var ext = System.IO.Path.GetExtension(wavFile).ToLowerInvariant();
        if (!Extensions.Contains(ext))
            throw new InvalidDataException($"Нужен звук WAV, а не «{ext}» (MP3 и OGG сохраните как WAV в звуковом редакторе, например Audacity)");
        var bytes = System.IO.File.ReadAllBytes(wavFile);
        var own = WavAudio.Read(bytes);
        if (own.Frames == 0)
            throw new InvalidDataException("В звуке нет ни одного отсчёта");
        var (channels, rate) = GameFormat(game, path);
        var set = Load(project);
        var edit = set.Find(path);
        if (edit != null)
            Retire(project, edit);
        else
            set.Sounds.Add(edit = new SoundEdit { Package = path.Package, Entry = path.Entry });
        var package = System.IO.Path.GetFileNameWithoutExtension(path.Package);
        edit.File = $"{Folder}/{SafeFiles.SafeFileName(package)}/{SafeFiles.SafeFileName(path.Entry)}{ext}";
        edit.Channels = channels;
        edit.Rate = rate;
        var target = project.ScenePath(edit.File);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        SafeFiles.WriteAllBytes(target, bytes);
        Save(project, set);
        Log.Info("sounds", $"Звук {path} заменён своим {System.IO.Path.GetFileName(wavFile)}: {Describe(own, channels, rate)}");
        project.Note($"Звук {path}: свой {System.IO.Path.GetFileName(wavFile)}");
        return edit;
    }

    /// <summary>Puts the game's sound back (the user's file goes to <c>backups/</c>). False when it was not replaced.</summary>
    public static bool Reset(EckProject project, AssetPath path)
    {
        var set = Load(project);
        if (set.Find(path) is not { } edit)
            return false;
        Retire(project, edit);
        set.Sounds.Remove(edit);
        Save(project, set);
        Log.Info("sounds", $"Звук {path} — снова как в игре");
        project.Note($"Звук {path}: как в игре");
        return true;
    }

    private static void Retire(EckProject project, SoundEdit edit)
    {
        if (string.IsNullOrEmpty(edit.File))
            return;
        var file = project.ScenePath(edit.File);
        if (!System.IO.File.Exists(file))
            return;
        Directory.CreateDirectory(project.BackupDirectory);
        var backup = System.IO.Path.Combine(project.BackupDirectory,
            $"{System.IO.Path.GetFileNameWithoutExtension(file)}.{DateTime.Now:yyyyMMdd-HHmmss}{System.IO.Path.GetExtension(file)}");
        System.IO.File.Move(file, backup, overwrite: true);
    }

    /// <summary>The project's sound of an edit as read.</summary>
    public static WavAudio Own(EckProject project, SoundEdit edit)
    {
        var file = project.ScenePath(edit.File);
        if (!System.IO.File.Exists(file))
            throw new FileNotFoundException($"Нет звука {edit.File} для {edit.Path}");
        return WavAudio.Read(System.IO.File.ReadAllBytes(file));
    }

    /// <summary>The rate the game gets: the user's when the game's sounds use it, else the game sound's.</summary>
    public static int RateFor(WavAudio own, int gameRate) => WavAudio.GameRates.Contains(own.Rate) ? own.Rate : gameRate;

    /// <summary>The sound file the game gets: PCM 16 bits, the game sound's channels.</summary>
    public static byte[] Build(GameData game, EckProject project, SoundEdit edit)
    {
        var (channels, rate) = GameFormat(game, edit.Path);
        var own = Own(project, edit);
        return own.WithChannels(channels).WithRate(RateFor(own, rate)).ToPcm16();
    }

    /// <summary>The project's replaced sounds as package changes for a test copy or a mod.</summary>
    public static List<BuiltLevel> BuildSounds(GameData game, EckProject project, List<string>? problems = null)
    {
        var list = new List<BuiltLevel>();
        SoundEditSet set;
        try
        {
            set = Load(project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            problems?.Add($"{File}: {ex.Message}");
            return list;
        }
        foreach (var edit in set.Sounds)
        {
            try
            {
                if (CannotReplace(game, edit.Path) is { } why)
                {
                    problems?.Add($"{edit.Path}: {why}");
                    continue;
                }
                var data = Build(game, project, edit);
                var made = WavAudio.Read(data);
                list.Add(new BuiltLevel(File, edit.Path, data, 1)
                {
                    Title = $"Звук «{edit.Entry}» ({System.IO.Path.GetFileName(edit.File)}, {made.Describe()})",
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                problems?.Add($"{edit.Path}: {ex.Message}");
            }
        }
        return list;
    }

    /// <summary>What the user's sound becomes: «стерео, 44,1 кГц, PCM 24 бит → моно, 44,1 кГц, PCM 16 бит; 2,5 с».</summary>
    public static string Describe(WavAudio own, int gameChannels, int gameRate)
    {
        int rate = RateFor(own, gameRate);
        string Ch(int n) => n == 1 ? "моно" : n == 2 ? "стерео" : $"{n} канала";
        var from = $"{Ch(own.Channels)}, {own.Rate / 1000.0:0.#} кГц, {own.Encoding}";
        var to = $"{Ch(gameChannels)}, {rate / 1000.0:0.#} кГц, PCM 16 бит";
        return (from == to ? to : $"{from} → {to}") + $"; {own.Seconds:0.##} с";
    }
}
