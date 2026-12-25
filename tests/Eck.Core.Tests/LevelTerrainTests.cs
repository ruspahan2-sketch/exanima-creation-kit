using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

public sealed class LevelTerrainTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Exanima01_terrain_matches_the_research_numbers()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = new AssetPath("Resource.rpk", "exanima01.rfc");
        var grid = game.ReadModel(level).Chunks.OfType<RfcGridChunk>().Single();
        var terrain = LevelTerrain.Load(game, level, grid);
        Assert.NotNull(terrain);
        output.WriteLine($"palette {terrain.File.Palette}, blocks {terrain.File.Width}×{terrain.File.Height}, tiles {terrain.Tiles.Count}");

        // work/research/r5/REPORT.md: 4 × 5 blocks, 682 tiles (cells with A & 0x800000), 1 219 869 triangles
        Assert.Equal(("UWA1", 4, 5), (terrain.File.Palette, terrain.File.Width, terrain.File.Height));
        Assert.Equal(682, terrain.Tiles.Count);
        Assert.NotNull(terrain.Palette);
        Assert.Equal(15, terrain.Palette.Materials.Count);
        Assert.Equal(26, terrain.Palette.Brushes.Count);

        var model = terrain.BuildModel();
        output.WriteLine($"parts {model.Parts.Count}, vertices {model.VertexCount}, triangles {model.TriangleCount}, bounds {model.BoundsMin} … {model.BoundsMax}");
        foreach (var g in model.Parts.SelectMany(p => p.Surfaces).GroupBy(s => s.Material))
            output.WriteLine($"  {g.Key}: {g.Sum(s => s.Indices.Length / 3)} triangles");
        Assert.Equal(1_219_869, model.TriangleCount);
        Assert.Equal(682, model.Parts.Count);

        // the start point lies on a tile, ground there at Y 4.4 (r5: world height, already × 2)
        var y = terrain.HeightAt(8100, 3920);
        Assert.NotNull(y);
        Assert.InRange(y.Value, 4.2f, 4.6f);
        // a cell without the bit has no tile
        Assert.Null(terrain.HeightAt(-14000, -11000));

        // normals point up, triangles face up (the game's winding)
        var s0 = model.Parts[0].Surfaces[0];
        Assert.All(s0.Normals, n => Assert.True(n.Y > 0.3f));
        var a = s0.Positions[s0.Indices[0]];
        var b = s0.Positions[s0.Indices[1]];
        var c = s0.Positions[s0.Indices[2]];
        Assert.True(System.Numerics.Vector3.Cross(b - a, c - a).Y > 0);
    }

    [SkippableFact]
    public void Every_terrain_of_the_game_reads()
    {
        using var game = GameData.Open(RealGame.Require());
        var files = game.Package("Resource.rpk").Entries.Where(e => e.Name.EndsWith(".rft", StringComparison.OrdinalIgnoreCase))
            .Select(e => new AssetPath("Resource.rpk", e.Name)).ToList();
        output.WriteLine($"{files.Count} files");
        Assert.Equal(17, files.Count);
        foreach (var f in files)
        {
            var rft = RftFile.Read(game.Read(f));
            Assert.Equal(rft.Blocks.Count, rft.Blocks.Select(b => (b.X, b.Y)).Distinct().Count());
            Assert.All(rft.Blocks, b => Assert.InRange(b.X, 0, rft.Width - 1));
            var palette = LevelTerrain.LoadPalette(game, f, rft.Palette);
            output.WriteLine($"{f.Entry}: {rft.Width}×{rft.Height}, {rft.Blocks.Count} blocks, palette {rft.Palette} {(palette == null ? "not read" : $"{palette.Materials.Count} materials")}");
        }
    }
}
