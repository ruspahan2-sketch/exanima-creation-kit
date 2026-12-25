using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Own sounds in place of the game's (<see cref="SoundEdits"/>, <see cref="WavAudio"/>, 0.9.42).</summary>
public class SoundEditsTests(ITestOutputHelper output)
{
    /// <summary>A WAV of a sine: <paramref name="tag"/> 1 PCM / 3 float, or 0xFFFE extensible of <paramref name="sub"/>.</summary>
    internal static byte[] Sine(int channels, int rate, int bits, int tag = 1, int sub = 1, double seconds = 0.25, double hz = 440)
    {
        int frames = (int)(rate * seconds), bytes = bits / 8, align = bytes * channels;
        bool ext = tag == 0xFFFE;
        int fmtSize = ext ? 40 : 16;
        var data = new byte[frames * align];
        for (int k = 0; k < frames; k++)
        {
            for (int c = 0; c < channels; c++)
            {
                double v = 0.5 * Math.Sin(2 * Math.PI * hz * k / rate) * (c == 0 ? 1 : -1);
                int o = k * align + c * bytes;
                bool isFloat = (ext ? sub : tag) == 3;
                if (isFloat && bits == 32)
                    BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(o), (float)v);
                else if (bits == 8)
                    data[o] = (byte)(128 + (int)Math.Round(v * 127));
                else if (bits == 16)
                    BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(o), (short)Math.Round(v * 32767));
                else if (bits == 24)
                {
                    int x = (int)Math.Round(v * 8388607);
                    data[o] = (byte)x;
                    data[o + 1] = (byte)(x >> 8);
                    data[o + 2] = (byte)(x >> 16);
                }
            }
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(4 + 8 + fmtSize + 8 + data.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(fmtSize);
        w.Write((ushort)tag);
        w.Write((ushort)channels);
        w.Write(rate);
        w.Write(rate * align);
        w.Write((ushort)align);
        w.Write((ushort)bits);
        if (ext)
        {
            w.Write((ushort)22);
            w.Write((ushort)bits);
            w.Write(channels == 1 ? 4 : 3);
            w.Write((ushort)sub);
            w.Write(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 });
        }
        // a chunk before the data, as sound editors write
        w.Write("LIST"u8);
        w.Write(4);
        w.Write("INFO"u8);
        w.Write("data"u8);
        w.Write(data.Length);
        w.Write(data);
        w.Flush();
        var bytesOut = ms.ToArray();
        // RIFF size with the LIST chunk
        BinaryPrimitives.WriteInt32LittleEndian(bytesOut.AsSpan(4), bytesOut.Length - 8);
        return bytesOut;
    }

    [Fact]
    public void Sounds_of_sound_editors_are_read_and_become_the_game_s_pcm16()
    {
        foreach (var (channels, rate, bits, tag, sub, encoding) in new[]
                 {
                     (2, 22050, 24, 1, 1, "PCM 24 бит"), (1, 44100, 16, 1, 1, "PCM 16 бит"), (2, 48000, 8, 1, 1, "PCM 8 бит"),
                     (1, 96000, 32, 3, 3, "float 32 бит"), (2, 44100, 24, 0xFFFE, 1, "PCM 24 бит"), (1, 32000, 32, 0xFFFE, 3, "float 32 бит"),
                 })
        {
            var a = WavAudio.Read(Sine(channels, rate, bits, tag, sub));
            Assert.Equal(channels, a.Channels);
            Assert.Equal(rate, a.Rate);
            Assert.Equal(encoding, a.Encoding);
            Assert.Equal((int)(rate * 0.25), a.Frames);
            // the sine's peak survives (0.5, within the format's step)
            Assert.InRange(a.Samples.Max(), 0.48f, 0.51f);

            var mono = a.WithChannels(1);
            Assert.Equal(a.Frames, mono.Frames);
            if (channels == 2)
                Assert.True(mono.Samples.All(s => Math.Abs(s) < 0.02f)); // the channels are opposite: the mean is silence
            var stereo = mono.WithChannels(2);
            Assert.Equal(mono.Samples[100], stereo.Samples[201]);

            var game = a.WithRate(48000);
            Assert.Equal(48000, game.Rate);
            Assert.InRange(game.Frames, 12000 - 1, 12000 + 1);
            Assert.InRange(game.Samples.Max(), 0.45f, 0.51f);

            var pcm = game.ToPcm16();
            Assert.Null(WavCheck.Problem(pcm));
            var back = WavAudio.Read(pcm);
            Assert.Equal((channels, 48000, "PCM 16 бит"), (back.Channels, back.Rate, back.Encoding));
            Assert.True(back.Samples.Zip(game.Samples).All(p => Math.Abs(p.First - p.Second) <= 1.5f / 32768));
            output.WriteLine($"{encoding} {channels} кан. {rate} Гц → {back.Describe()}");
        }
        Assert.Throws<InvalidDataException>(() => WavAudio.Read("OggS"u8.ToArray()));
        var adpcm = Sine(1, 44100, 16);
        BinaryPrimitives.WriteUInt16LittleEndian(adpcm.AsSpan(20), 2);
        Assert.Contains("сжатом", Assert.Throws<InvalidDataException>(() => WavAudio.Read(adpcm)).Message);
    }

    [SkippableFact]
    public void A_game_sound_is_replaced_in_the_project_built_for_the_copy_and_put_back()
    {
        using var game = GameData.Open(RealGame.Require());
        var entries = game.Package("Sound.rpk").Entries;
        AssetPath? mono = null, stereo = null;
        foreach (var e in entries)
        {
            var path = new AssetPath("Sound.rpk", e.Name);
            var (ch, _) = SoundEdits.GameFormat(game, path);
            if (ch == 1)
                mono ??= path;
            else
                stereo ??= path;
            if (mono != null && stereo != null)
                break;
        }
        Assert.NotNull(mono);
        Assert.NotNull(stereo);
        Assert.Null(SoundEdits.CannotReplace(game, mono!.Value));
        Assert.NotNull(SoundEdits.CannotReplace(game, new AssetPath("Sound.rpk", "no such sound")));
        Assert.NotNull(SoundEdits.CannotReplace(game, new AssetPath("Resource.rpk", "exanima01.rfc")));

        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Звуки", game.Install);
        var wav = Path.Combine(t.Path, "my sound.wav");
        File.WriteAllBytes(wav, Sine(2, 22050, 24, seconds: 0.5));
        Assert.Throws<InvalidDataException>(() => SoundEdits.Replace(game, project, mono.Value, Path.ChangeExtension(wav, ".mp3")));

        var edit = SoundEdits.Replace(game, project, mono.Value, wav);
        var (gameChannels, gameRate) = SoundEdits.GameFormat(game, mono.Value);
        Assert.Equal((1, gameRate), (edit.Channels, edit.Rate));
        Assert.True(File.Exists(project.ScenePath(edit.File)));
        Assert.StartsWith("sounds/Sound/", edit.File);
        var stereoEdit = SoundEdits.Replace(game, project, stereo!.Value, wav);
        Assert.Equal(2, SoundEdits.Load(project).Sounds.Count);

        var problems = new List<string>();
        var built = SoundEdits.BuildSounds(game, project, problems);
        Assert.Empty(problems);
        Assert.Equal(2, built.Count);
        var monoBuilt = WavAudio.Read(built.Single(b => b.Target.Equals(mono.Value)).Data);
        // mono as the game's; 22.05 kHz is no rate of the game's sounds: the game sound's rate
        Assert.Equal((1, gameRate, "PCM 16 бит"), (monoBuilt.Channels, monoBuilt.Rate, monoBuilt.Encoding));
        Assert.InRange(monoBuilt.Seconds, 0.49, 0.51);
        var stereoBuilt = WavAudio.Read(built.Single(b => b.Target.Equals(stereo.Value)).Data);
        Assert.Equal(2, stereoBuilt.Channels);
        output.WriteLine($"{mono}: {SoundEdits.Describe(SoundEdits.Own(project, edit), gameChannels, gameRate)}; {built[0].Title}");

        // the project check names them; the mod takes them
        var check = ProjectCheck.Run(game, project);
        Assert.Contains(check.Issues, i => i.Where == $"Звук {mono}" && i.Text.StartsWith("свой звук sounds/Sound/"));
        var content = Eck.Core.Mods.ModBuilder.Collect(game, project);
        Assert.Contains(content.Levels, l => l.Target.Equals(mono.Value));

        // put back: the file into backups, the list empty and its file gone
        Assert.True(SoundEdits.Reset(project, mono.Value));
        Assert.True(SoundEdits.Reset(project, stereo.Value));
        Assert.False(SoundEdits.Reset(project, stereo.Value));
        Assert.Empty(SoundEdits.Load(project).Sounds);
        Assert.False(File.Exists(project.ScenePath(SoundEdits.File)));
        Assert.False(File.Exists(project.ScenePath(stereoEdit.File)));
        Assert.Contains(Directory.GetFiles(project.BackupDirectory), f => Path.GetFileName(f).StartsWith(mono.Value.Entry));
    }
}
