using System.Diagnostics;
using Eck.Core.Assets;
using Eck.Core.Export;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rpk;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Own pictures in place of game textures: <see cref="RfiWriter"/> and <see cref="TextureEdits"/>.</summary>
public class TextureEditsTests(ITestOutputHelper output)
{
    private static readonly string[] Packages = ["Textures.rpk", "ComponentTex.rpk", "Apparel.rpk", "Emblems.rpk", "Resource.rpk"];

    /// <summary>
    /// The smallest texture of every kind the game has (format word, RLE or not, mips or not) is decoded to a picture
    /// and written back: the header stays the game's byte for byte, the data size too, and the picture is the same
    /// (exactly for uncompressed formats, within block-compression error for BCn).
    /// </summary>
    [SkippableFact]
    public void Every_kind_of_game_texture_is_written_back_with_the_games_header()
    {
        var install = RealGame.Require();
        var samples = new Dictionary<(uint Word, bool Rle, bool Mips), (string Name, byte[] File)>();
        int refused = 0;
        foreach (var pkg in Packages)
        {
            using var rpk = RpkArchive.Open(Path.Combine(install.Directory, pkg));
            foreach (var e in rpk.Entries)
            {
                if (e.Size < RfiHeader.Size || e.Size > 400_000 || !RfiHeader.LooksLikeRfi(rpk.ReadHead(e, 4)))
                    continue;
                var file = rpk.Read(e);
                var tex = RfiTexture.Parse(file);
                if (RfiWriter.CannotReplace(tex) != null)
                {
                    refused++;
                    continue;
                }
                var key = (tex.Header.FormatWord, tex.Header.IsRle, tex.Header.HasMips);
                if (!samples.TryGetValue(key, out var old) || old.File.Length > file.Length)
                    samples[key] = ($"{pkg}/{e.Name}", file);
            }
        }
        output.WriteLine($"kinds {samples.Count}, refused (cube maps, extra data) {refused}");
        Assert.True(samples.Count >= 20, $"kinds {samples.Count}");
        foreach (var (key, (name, file)) in samples.OrderBy(s => s.Key.Word))
        {
            var tex = RfiTexture.Parse(file);
            var picture = RfiTexture.FlipRows(tex.DecodeRgba(), tex.Width, tex.Height); // as «Извлечь» writes the PNG
            var sw = Stopwatch.StartNew();
            var written = RfiWriter.Like(tex, picture, tex.Width, tex.Height);
            sw.Stop();
            Assert.Equal(file.AsSpan(0, RfiHeader.Size).ToArray(), written.AsSpan(0, RfiHeader.Size).ToArray());
            var back = RfiTexture.Parse(written);
            Assert.Equal(tex.Data.Length, back.Data.Length);
            Assert.Equal(tex.MipCount, back.MipCount);
            var a = tex.DecodeRgba();
            var b = back.DecodeRgba();
            double diff = 0;
            int channels = RfiFormats.HasAlpha(tex.Format) ? 4 : 3;
            for (int i = 0; i < a.Length; i += 4)
                for (int c = 0; c < channels; c++)
                    diff += Math.Abs(a[i + c] - b[i + c]);
            diff /= a.Length / 4 * channels;
            output.WriteLine($"{key.Word:X8} {(key.Rle ? "rle" : "raw")} {(key.Mips ? "mips" : "    ")} {RfiFormats.Describe(tex.Format),-28} {name,-40} " +
                             $"{tex.Width}×{tex.Height} mean diff {diff:0.00} ({sw.ElapsedMilliseconds} ms, {file.Length:N0} → {written.Length:N0} bytes)");
            if (RfiFormats.IsBlockCompressed(tex.Format))
                Assert.True(diff < 4, $"{name}: mean diff {diff:0.00}");
            else
                Assert.Equal(a, b); // uncompressed: the same picture exactly
            // the last mip level is there and decodes
            if (tex.MipCount > 1)
                Assert.Equal(4, back.DecodeRgba(back.MipCount - 1).Length);
        }
    }

    [Fact]
    public void A_picture_of_another_size_is_scaled_to_the_textures_size()
    {
        // a synthetic 64×32 BC1 texture with mips; picture 300×200: left half red, right half blue
        var header = new RfiHeader(64, 32, 1, 0x813BC600, 0x20880000, RfiHeader.StorageRaw, 0);
        long size = RfiWriter.ChainSize(RfiPixelFormat.Bc1, 64, 32, true);
        var file = new byte[RfiHeader.Size + size];
        (header with { UnpackedSize = (uint)size }).WriteTo(file);
        var tex = RfiTexture.Parse(file);
        var pic = new byte[300 * 200 * 4];
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 300; x++)
            {
                int i = (y * 300 + x) * 4;
                pic[i] = (byte)(x < 150 ? 255 : 0);
                pic[i + 2] = (byte)(x < 150 ? 0 : 255);
                pic[i + 3] = 255;
            }
        var back = RfiTexture.Parse(RfiWriter.Like(tex, pic, 300, 200));
        Assert.Equal(64, back.Width);
        Assert.Equal(7, back.MipCount);
        var rgba = RfiTexture.FlipRows(back.DecodeRgba(), 64, 32);
        Assert.True(rgba[(10 * 64 + 5) * 4] > 240 && rgba[(10 * 64 + 5) * 4 + 2] < 15, "left is red");
        Assert.True(rgba[(10 * 64 + 60) * 4] < 15 && rgba[(10 * 64 + 60) * 4 + 2] > 240, "right is blue");
    }

    [SkippableFact]
    public void Project_texture_goes_to_the_copy_and_back_to_the_game()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Текстуры", install);
        var path = new AssetPath("Textures.rpk", "bldgr02d");
        var gameTex = RfiTexture.Parse(game.Read(path));
        // a red picture of another size, as a PNG
        var pic = new byte[100 * 50 * 4];
        for (int i = 0; i < pic.Length; i += 4)
        {
            pic[i] = 220;
            pic[i + 1] = 30;
            pic[i + 2] = 20;
            pic[i + 3] = 255;
        }
        var png = t.Sub("red.png");
        File.WriteAllBytes(png, TextureExport.EncodePng(pic, 100, 50));
        var edit = TextureEdits.Replace(game, project, path, png);
        Assert.Equal("textures/Textures/bldgr02d.png", edit.Image);
        Assert.True(File.Exists(project.ScenePath(edit.Image)));
        Assert.Equal(gameTex.Width, edit.Width);

        var problems = new List<string>();
        var sw = Stopwatch.StartNew();
        var built = Assert.Single(TextureEdits.BuildTextures(game, project, problems));
        long first = sw.ElapsedMilliseconds;
        Assert.Empty(problems);
        Assert.Equal(path, built.Target);
        var back = RfiTexture.Parse(built.Data);
        Assert.Equal(gameTex.Header, back.Header);
        var rgba = back.DecodeRgba();
        Assert.InRange(rgba[0], 200, 240);
        Assert.InRange(rgba[1], 10, 50);
        // F5 again: the encoded file comes from builds/textures
        sw.Restart();
        var again = Assert.Single(TextureEdits.BuildTextures(game, project));
        output.WriteLine($"first build {first} ms, second {sw.ElapsedMilliseconds} ms; {built.Title}");
        Assert.Equal(built.Data, again.Data);
        Assert.Single(Directory.GetFiles(Path.Combine(project.Directory, "builds", "textures"), "*.rfi"));

        // the mod carries it
        var content = Eck.Core.Mods.ModBuilder.Collect(game, project);
        Assert.Contains(content.Levels, l => l.Target == path);

        // another picture replaces the first; the first goes to backups
        var jpgLike = t.Sub("other.png");
        File.WriteAllBytes(jpgLike, TextureExport.EncodePng(pic, 100, 50));
        TextureEdits.Replace(game, project, path, jpgLike);
        Assert.Single(TextureEdits.Load(project).Textures);
        Assert.Contains(Directory.GetFiles(project.BackupDirectory), f => Path.GetFileName(f).StartsWith("bldgr02d.", StringComparison.Ordinal));

        Assert.True(TextureEdits.Reset(project, path));
        Assert.Empty(TextureEdits.Load(project).Textures);
        Assert.False(File.Exists(project.ScenePath(TextureEdits.File)));
        Assert.Empty(TextureEdits.BuildTextures(game, project));
        Assert.False(TextureEdits.Reset(project, path));
    }

    [SkippableFact]
    public void Textures_that_cannot_be_replaced_say_why()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        // a cube map: six faces under one header
        Assert.Contains("кубическая", TextureEdits.CannotReplace(game, new AssetPath("Textures.rpk", "genref01r")));
        Assert.NotNull(TextureEdits.CannotReplace(game, new AssetPath("Textures.rpk", "no such texture")));
        Assert.NotNull(TextureEdits.CannotReplace(game, new AssetPath("Resource.rpk", "exanima01.rfc")));
        Assert.Null(TextureEdits.CannotReplace(game, new AssetPath("Textures.rpk", "bldgr02d")));
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Текстуры", install);
        var txt = t.Sub("note.txt");
        File.WriteAllText(txt, "not a picture");
        Assert.Throws<InvalidDataException>(() => TextureEdits.Replace(game, project, new AssetPath("Textures.rpk", "bldgr02d"), txt));
        var fake = t.Sub("fake.png");
        File.WriteAllText(fake, "not a picture either");
        Assert.Throws<InvalidDataException>(() => TextureEdits.Replace(game, project, new AssetPath("Textures.rpk", "bldgr02d"), fake));
        Assert.Empty(TextureEdits.Load(project).Textures);
    }
}
