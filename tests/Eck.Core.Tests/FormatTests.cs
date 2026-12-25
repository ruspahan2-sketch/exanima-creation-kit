using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rfp;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Tests;

public class RfpTests
{
    [Fact]
    public void Synthetic_project_file_round_trips()
    {
        var f = new RfpFile { ResourceDir = "Resource" };
        f.ObjectLibraries.Add("Objlib");
        f.TextureLibraries.Add("Textures");
        f.MaterialLibraries.AddRange(["Resource\\Common.rml", "D:\\Mods\\Extra.rml"]);
        var g = RfpFile.Parse(f.ToBytes());
        Assert.Equal(f.ToBytes(), g.ToBytes());
        Assert.Equal("D:\\Mods\\Extra.rml", g.MaterialLibraries[1]);
        Assert.Equal("Exanima", g.Name.Text);
    }

    [SkippableFact]
    public void Real_Exanima_rfp_round_trips_byte_for_byte()
    {
        var game = RealGame.Require();
        var bytes = File.ReadAllBytes(game.RfpPath);
        var f = RfpFile.Parse(bytes);
        Assert.Equal(bytes, f.ToBytes());
        Assert.Contains("Objlib", f.ObjectLibraries);
        Assert.Contains("Textures", f.TextureLibraries);
    }
}

public class RfiTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Rle_encode_decode_round_trips(int bpp)
    {
        var rnd = new Random(bpp);
        var px = new byte[bpp * 5000];
        // runs, noise and long repeats mixed
        for (int i = 0; i < 5000; i++)
        {
            byte v = (byte)(i % 700 < 300 ? (i / 50) : rnd.Next(256));
            for (int c = 0; c < bpp; c++)
                px[i * bpp + c] = (byte)(v + c);
        }
        var packed = RfiRle.Encode(px, bpp);
        Assert.True(packed.Length < px.Length);
        Assert.Equal(px, RfiRle.Decode(packed, bpp, px.Length));
    }

    [Fact]
    public void Rle_control_bytes_follow_the_game_rules()
    {
        // 3-byte pixels: c=1 → 2 literal pixels; c=65 → one pixel repeated 65−61 = 4 times.
        byte[] src = [1, 10, 11, 12, 20, 21, 22, 65, 7, 8, 9];
        var d = RfiRle.Decode(src, 3, 6 * 3);
        Assert.Equal(new byte[] { 10, 11, 12, 20, 21, 22, 7, 8, 9, 7, 8, 9, 7, 8, 9, 7, 8, 9 }, d);
        // 1-byte pixels use base 64: c=63 is still a literal run of 64.
        var lit = new byte[65];
        lit[0] = 63;
        Assert.Equal(64, RfiRle.Decode(lit, 1, 64).Length);
        Assert.Throws<EckFormatException>(() => RfiRle.Decode([5, 1], 1, 6));
    }

    [Theory]
    [InlineData(0x813B4200u, RfiPixelFormat.Bc4)]
    [InlineData(0x813BC600u, RfiPixelFormat.Bc1)]
    [InlineData(0x823BC600u, RfiPixelFormat.Bc1)]
    [InlineData(0x927B8400u, RfiPixelFormat.Bc5)]
    [InlineData(0x817BE608u, RfiPixelFormat.Bc3)]
    [InlineData(0x827BA408u, RfiPixelFormat.Bc3)]
    [InlineData(0x01002008u, RfiPixelFormat.A8)]
    [InlineData(0x01004200u, RfiPixelFormat.L8)]
    [InlineData(0x01114200u, RfiPixelFormat.L8)]
    [InlineData(0x01006208u, RfiPixelFormat.La8)]
    [InlineData(0x0100C600u, RfiPixelFormat.Rgb8)]
    [InlineData(0x1111C600u, RfiPixelFormat.Rgb8)]
    [InlineData(0x0100E608u, RfiPixelFormat.Rgba8)]
    public void Known_format_words_are_classified_exactly(uint word, RfiPixelFormat expected)
    {
        Assert.Equal(expected, RfiFormats.Classify(word, out bool guessed));
        Assert.False(guessed);
    }

    [Fact]
    public void Unknown_format_words_are_marked_as_guesses()
    {
        Assert.Equal(RfiPixelFormat.Rgba8, RfiFormats.Classify(0x0222E608, out bool g1));
        Assert.True(g1);
        Assert.Equal(RfiPixelFormat.Unknown, RfiFormats.Classify(0x01001234, out _));
        // compressed one-channel layout → BC4 (a guess outside the table)
        Assert.Equal(RfiPixelFormat.Bc4, RfiFormats.Classify(0x823B4200, out bool g2));
        Assert.True(g2);
    }

    [Fact]
    public void Bc4_is_decoded_as_grey_with_eight_bytes_per_block()
    {
        // one 4×4 block: endpoints 200 and 40, all indices 0 → every pixel 200
        byte[] block = [200, 40, 0, 0, 0, 0, 0, 0];
        var file = MakeRfi(4, 4, 0x813B4200, 0, RfiHeader.StorageRaw, block, 8);
        var t = RfiTexture.Parse(file);
        Assert.Equal(RfiPixelFormat.Bc4, t.Format);
        Assert.Equal(8, RfiFormats.LevelSize(t.Format, 4, 4));
        var rgba = t.DecodeRgba();
        Assert.All(Enumerable.Range(0, 16), i =>
        {
            Assert.Equal(200, rgba[i * 4]);
            Assert.Equal(200, rgba[i * 4 + 1]);
            Assert.Equal(200, rgba[i * 4 + 2]);
            Assert.Equal(255, rgba[i * 4 + 3]);
        });
    }

    private static byte[] MakeRfi(int w, int h, uint word, uint flags, uint storage, byte[] payload, uint unpacked)
    {
        var file = new byte[RfiHeader.Size + payload.Length];
        new RfiHeader((uint)w, (uint)h, 1, word, flags, storage, unpacked).WriteTo(file);
        payload.CopyTo(file, RfiHeader.Size);
        return file;
    }

    [Fact]
    public void Uncompressed_rle_texture_decodes_and_flips_upright()
    {
        // 2×2 RGBA: bottom row red, top row blue (stored bottom-up).
        byte[] pixels = [255, 0, 0, 255, 255, 0, 0, 255, 0, 0, 255, 255, 0, 0, 255, 255];
        var file = MakeRfi(2, 2, 0x0100E608, 0, RfiHeader.StorageRaw | RfiHeader.StorageRle, RfiRle.Encode(pixels, 4), 16);
        var tex = RfiTexture.Parse(file);
        Assert.Equal(RfiPixelFormat.Rgba8, tex.Format);
        Assert.Equal(pixels, tex.DecodeRgba());
        var upright = RfiTexture.FlipRows(tex.DecodeRgba(), 2, 2);
        Assert.Equal(0, upright[0]); // top-left is blue now
        Assert.Equal(255, upright[2]);
    }

    [Fact]
    public void Bc1_solid_block_decodes_to_its_colour()
    {
        // colour0 = pure red in RGB565 (0xF800), all indices 0.
        byte[] block = [0x00, 0xF8, 0x00, 0x00, 0, 0, 0, 0];
        var tex = RfiTexture.Parse(MakeRfi(4, 4, 0x813BC600, 0, RfiHeader.StorageRaw, block, 8));
        var rgba = tex.DecodeRgba();
        Assert.Equal(64, rgba.Length);
        Assert.True(rgba[0] > 240 && rgba[1] < 10 && rgba[2] < 10 && rgba[3] == 255);
    }

    [Fact]
    public void Mip_chain_offsets_cover_all_levels()
    {
        // 8×4 DXT1 with mips: 8×4 (2 blocks), 4×2 (1), 2×1 (1), 1×1 (1) = 5 blocks.
        var tex = RfiTexture.Parse(MakeRfi(8, 4, 0x813BC600, RfiHeader.FlagMips, RfiHeader.StorageRaw, new byte[40], 40));
        Assert.Equal(4, tex.MipCount);
        Assert.Equal((24, 8, 2, 1), tex.Level(2));
        Assert.Equal(40, tex.MipChain().Length);
    }

    [SkippableFact]
    public void Real_textures_of_every_format_decode()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var p in new[] { "Textures.rpk/seedbank01d", "Apparel.rpk/armet___aan", "Emblems.rpk/emblemdes001", "Resource.rpk/maintitle01.rfi" })
        {
            var tex = game.ReadTexture(AssetPath.Parse(p));
            var rgba = tex.DecodeRgba();
            Assert.Equal(tex.Width * tex.Height * 4, rgba.Length);
            Assert.False(tex.FormatGuessed, p);
        }
    }
}

public class RfcTests
{
    [Fact]
    public void Synthetic_model_round_trips_byte_for_byte()
    {
        var bytes = RfcWriter.Write(Synth.Cube());
        var parsed = RfcReader.Parse(bytes);
        Assert.Equal(bytes, RfcWriter.Write(parsed));
        var node = Assert.Single(parsed.Nodes);
        Assert.Equal("Cube", node.Name.Text);
        Assert.Equal(12, node.Mesh!.TriangleCount);
        Assert.Equal("Test01D.rfi", parsed.FindMaterial("TESTMAT")!.DiffuseTexture);
    }

    [Fact]
    public void Old_version_files_have_no_mesh_flags()
    {
        var f = Synth.Cube();
        f.Version = RfcChunkTypes.VersionOld;
        var bytes = RfcWriter.Write(f);
        Assert.Equal(RfcWriter.Write(Synth.Cube()).Length - 4, bytes.Length);
        Assert.Equal(bytes, RfcWriter.Write(RfcReader.Parse(bytes)));
    }

    [Fact]
    public void Model_builder_gives_outward_normals_and_bounds()
    {
        var model = ModelBuilder.Build(Synth.Cube(offset: new Vector3(10, 0, 0)));
        Assert.Equal(12, model.TriangleCount);
        Assert.Equal(new Vector3(9, -1, -1), model.BoundsMin);
        Assert.Equal(new Vector3(11, 1, 1), model.BoundsMax);
        var s = model.Parts[0].Surfaces[0];
        for (int i = 0; i < s.Positions.Length; i++)
            Assert.True(Vector3.Dot(s.Normals[i], s.Positions[i]) > 0, "normal points inward");
    }

    [Fact]
    public void Child_nodes_are_placed_relative_to_their_parent()
    {
        var file = Synth.Cube(offset: new Vector3(0, 100, 0), name: "Root");
        var child = Synth.Cube(offset: new Vector3(5, 0, 0), parent: 1, name: "Child");
        file.Chunks.OfType<RfcNodesChunk>().Single().Nodes.Add(child.Nodes.Single());
        var model = ModelBuilder.Build(RfcReader.Parse(RfcWriter.Write(file)));
        var world = model.Parts.Single(p => p.Name == "Child").World;
        Assert.Equal(new Vector3(5, 100, 0), world.Translation);
    }

    [Fact]
    public void Truncated_file_reports_offset()
    {
        var bytes = RfcWriter.Write(Synth.Cube());
        var ex = Assert.Throws<EckFormatException>(() => RfcReader.Parse(bytes.AsSpan(0, bytes.Length - 10)));
        Assert.True(ex.Offset > 0);
    }

    [SkippableFact]
    public void Real_models_round_trip_and_build()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var p in new[] { "Objects.rpk/apothshelf01", "Characters.rpk/armet___b", "Components.rpk/axedn head 01", "Objlib.rpk/bench_brass a02", "Resource.rpk/gews_uwb03.rfc" })
        {
            var data = game.Read(AssetPath.Parse(p));
            var rfc = RfcReader.Parse(data);
            Assert.Equal(data, RfcWriter.Write(rfc));
            Assert.False(ModelBuilder.Build(rfc).IsEmpty, p);
        }
    }

    [SkippableFact]
    public void Human_model_stands_on_the_ground_about_179_units_tall()
    {
        using var game = GameData.Open(RealGame.Require());
        var model = ModelBuilder.Build(game.ReadModel(AssetPath.Parse("Resource.rpk/humanbase.rfc")));
        Assert.InRange(model.BoundsMin.Y, -3, 3);
        Assert.InRange(model.BoundsMax.Y, 170, 190);
    }

    [SkippableFact]
    public void Materials_resolve_to_textures()
    {
        using var game = GameData.Open(RealGame.Require());
        var path = AssetPath.Parse("Objects.rpk/apothshelf01");
        var rfc = game.ReadModel(path);
        var t = game.FindDiffuseTexture("seedbank01", rfc, path);
        Assert.NotNull(t);
        Assert.Equal("Textures.rpk/seedbank01d", t!.Path.ToString());
        Assert.False(t.Guessed);
        Assert.True(game.LibraryMaterials.ContainsKey("_component"));
    }
}
