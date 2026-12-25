using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Export;

namespace Eck.Core.Tests;

/// <summary>The check of damaged resources (ТЗ §12.1): WAV sounds and the whole game read through.</summary>
public class ResourceCheckTests
{
    /// <summary>A WAV: "RIFF", size, "WAVE", then the chunks given.</summary>
    private static byte[] Wav(params (string Id, byte[] Body, int? SaidSize)[] chunks)
    {
        var list = new List<byte>();
        list.AddRange("RIFF"u8.ToArray());
        list.AddRange(new byte[4]);
        list.AddRange("WAVE"u8.ToArray());
        foreach (var (id, body, said) in chunks)
        {
            list.AddRange(System.Text.Encoding.ASCII.GetBytes(id));
            var size = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(said ?? body.Length));
            list.AddRange(size);
            list.AddRange(body);
            if (body.Length % 2 == 1)
                list.Add(0);
        }
        var bytes = list.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8));
        return bytes;
    }

    private static byte[] Fmt(int channels = 1, int rate = 22050)
    {
        var f = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(f, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(2), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(8), (uint)(rate * channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(12), (ushort)(channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(14), 16);
        return f;
    }

    [Fact]
    public void A_whole_wav_passes_and_a_damaged_one_is_told()
    {
        Assert.Null(WavCheck.Problem(Wav(("fmt ", Fmt(), null), ("data", new byte[100], null))));
        // a chunk the check does not know (odd size, padded) before the data
        Assert.Null(WavCheck.Problem(Wav(("fmt ", Fmt(2, 44100), null), ("LIST", new byte[7], null), ("data", new byte[64], null))));
        Assert.StartsWith("не звук WAV", WavCheck.Problem("RIFX0000WAVE"u8));
        Assert.StartsWith("не звук WAV", WavCheck.Problem("RIFF"u8));
        // the data says more than the file has: cut short
        Assert.StartsWith("звук обрезан: данных 1000 байт", WavCheck.Problem(Wav(("fmt ", Fmt(), null), ("data", new byte[100], 1000))));
        Assert.Equal("данные звука идут раньше заголовка fmt", WavCheck.Problem(Wav(("data", new byte[10], null), ("fmt ", Fmt(), null))));
        Assert.Equal("в заголовке fmt нет каналов или частоты", WavCheck.Problem(Wav(("fmt ", Fmt(0), null), ("data", new byte[10], null))));
        Assert.Equal("заголовок fmt обрезан", WavCheck.Problem(Wav(("fmt ", new byte[8], null), ("data", new byte[10], null))));
        Assert.Equal("нет данных звука (data)", WavCheck.Problem(Wav(("fmt ", Fmt(), null))));
        Assert.Equal("нет заголовка fmt", WavCheck.Problem(Wav(("LIST", new byte[4], null))));
    }

    [Fact]
    public void Damaged_files_of_a_game_folder_are_found()
    {
        using var t = new TempDir();
        var dir = Directory.CreateDirectory(t.Sub("game")).FullName;
        File.WriteAllBytes(Path.Combine(dir, "Exanima.exe"), [0x4D, 0x5A, 0, 0]);
        File.WriteAllBytes(Path.Combine(dir, "Exanima.rfp"), [1, 2, 3, 4]);
        static byte[] Head(uint magic, int length)
        {
            var b = new byte[length];
            BinaryPrimitives.WriteUInt32LittleEndian(b, magic);
            for (int i = 4; i < length; i++)
                b[i] = 0xEE;
            return b;
        }
        var whole = Wav(("fmt ", Fmt(), null), ("data", new byte[200], null));
        var cut = Wav(("fmt ", Fmt(), null), ("data", new byte[50], 5000));
        File.WriteAllBytes(Path.Combine(dir, "Resource.rpk"), Eck.Core.Formats.Rpk.RpkWriter.Build(
        [
            new("whole.wav", Eck.Core.Formats.Rpk.RpkSource.FromBytes(whole)),
            new("cut.wav", Eck.Core.Formats.Rpk.RpkSource.FromBytes(cut)),
            new("broken.rfc", Eck.Core.Formats.Rpk.RpkSource.FromBytes(Head(0x0001AFCF, 40))),
            new("broken.rfi", Eck.Core.Formats.Rpk.RpkSource.FromBytes(Head(0x1D2D3DC6, 40))),
            new("broken.rft", Eck.Core.Formats.Rpk.RpkSource.FromBytes(Head(0x3EEFAD01, 30))),
            new("notes.txt", Eck.Core.Formats.Rpk.RpkSource.FromBytes("plain text"u8.ToArray())),
        ]));
        // a package cut short: its last entry lies past the end — the package does not open
        var sound = Eck.Core.Formats.Rpk.RpkWriter.Build(
        [
            new("a.wav", Eck.Core.Formats.Rpk.RpkSource.FromBytes(whole)),
            new("b.wav", Eck.Core.Formats.Rpk.RpkSource.FromBytes(whole)),
        ]);
        File.WriteAllBytes(Path.Combine(dir, "Sound.rpk"), sound[..^100]);

        using var game = GameData.Open(Eck.Core.Game.GameInstall.TryOpen(dir, out var problem) ?? throw new InvalidOperationException(problem));
        var r = GameValidator.Run(game, roundTrip: false);
        Assert.Equal((2, 1), (r.Packages, r.PackageFailures));
        Assert.Equal((6, 0), (r.Entries, r.EntryFailures));
        Assert.Equal((2, 1), (r.Sounds, r.SoundFailures));
        Assert.Equal((1, 1), (r.Models, r.ModelFailures));
        Assert.Equal((1, 1), (r.Textures, r.TextureFailures));
        Assert.Equal((1, 1), (r.Terrains, r.TerrainFailures));
        Assert.Equal(5, r.Failures);
        Assert.EndsWith("повреждённых: 5", r.Summary);
        Assert.Contains(r.Problems, p => p.StartsWith("Resource.rpk/cut.wav: звук обрезан"));
        Assert.Contains(r.Problems, p => p.StartsWith("Sound.rpk: пакет не открывается — ") && p.Contains("b.wav"));
        Assert.StartsWith("пакетов 2 (не открываются: 1), записей 6", r.Summary);
        Assert.Contains(r.Problems, p => p.StartsWith("Resource.rpk/broken.rfc: "));
        Assert.Contains(r.Problems, p => p.StartsWith("Resource.rpk/broken.rfi: "));
        Assert.Contains(r.Problems, p => p.StartsWith("Resource.rpk/broken.rft: "));
    }

    [SkippableFact]
    public void Every_resource_of_the_game_reads()
    {
        using var game = GameData.Open(RealGame.Require());
        var r = GameValidator.Run(game, roundTrip: false);
        Assert.Equal(0, r.Failures);
        Assert.Empty(r.Problems);
        Assert.Equal(game.PackageNames.Count, r.Packages);
        Assert.Equal(game.PackageNames.Sum(p => game.Package(p).Entries.Count), r.Entries);
        Assert.True(r.Models > 7000 && r.Textures > 8000 && r.Sounds > 1000 && r.Terrains > 0, r.Summary);
        Assert.EndsWith("повреждённых нет", r.Summary);
    }
}
