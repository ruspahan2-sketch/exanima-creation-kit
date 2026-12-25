using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Walls and floors from the level grid 0x3DED (docs/RESEARCH.md §4.9), against the research prototype.</summary>
public class GridBuilderTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, 1, 0, 0, 0, 1)]
    [InlineData(1, 0, -1, 1, 0, 0)]
    [InlineData(2, -1, 0, 0, 0, -1)]
    [InlineData(3, 0, 1, -1, 0, 0)]
    public void Side_rotation_matches_the_game(int side, float r0x, float r0z, float r2x, float r2y, float r2z)
    {
        // FUN_1001447a0: rows (c, 0, −s), (0, 1, 0), (s, 0, c); side 1 turns the −Z wall onto −X
        var m = LevelGridBuilder.SideRotation(side, new Vector3(10, 0, 20));
        Assert.Equal((r0x, 0f, r0z), (m.M11, m.M12, m.M13));
        Assert.Equal((r2x, r2y, r2z), (m.M31, m.M32, m.M33));
        Assert.Equal(new Vector3(10, 0, 20), m.Translation);
        var wallNormal = Vector3.TransformNormal(-Vector3.UnitZ, m); // a side-0 piece faces −Z
        var expected = side switch { 0 => -Vector3.UnitZ, 1 => -Vector3.UnitX, 2 => Vector3.UnitZ, _ => Vector3.UnitX };
        Assert.True(Vector3.Distance(expected, wallNormal) < 1e-6f, $"{side}: {wallNormal}");
    }

    [Fact]
    public void Mask_rotation_moves_side_fields()
    {
        // type 2 (W) covers all sides (FFFF) and corners 1 and 3 (0x7070…): one quarter turn moves corner 3 → 0, 1 → 2
        Assert.Equal(0x0707FFFFu, LevelGridBuilder.RotateMask(0x7070FFFF, 1));
        Assert.Equal(0x7070FFFFu, LevelGridBuilder.RotateMask(0x7070FFFF, 2));
        Assert.Equal(0x0000FFF0u, LevelGridBuilder.RotateMask(0x00000FFF, 1)); // sides 0, 1, 2 -> 1, 2, 3
        Assert.Equal(0x88880000u | 0x000000F0u, LevelGridBuilder.RotateMask(0x8888000F, 1));
    }

    private static Func<string, RfcFile?> Loader(GameData game) => name =>
    {
        var path = new AssetPath("Resource.rpk", name + ".rfc");
        return game.FindEntry(path) == null ? null : RfcReader.Parse(game.Read(path));
    };

    [SkippableFact]
    public void Real_levels_build_like_the_prototype()
    {
        using var game = GameData.Open(RealGame.Require());
        var load = Loader(game);
        // research/scripts/grid_pieces.py list <level> (ceilings off), 0.9.5.2g
        var expected = new Dictionary<string, (int Cells, int Walls, int Doors, int Corners, int Specials, int Floors, int Ceilings, int Props)>
        {
            ["menuscene.rfc"] = (10, 13, 1, 24, 0, 90, 0, 4),
            ["arena.rfc"] = (6, 8, 2, 16, 0, 54, 0, 0),
            ["exanima01.rfc"] = (803, 1067, 352, 2257, 43, 807, 520, 34),
            ["exanima08.rfc"] = (1817, 1511, 499, 2831, 291, 240, 986, 0),
            ["exanima67.rfc"] = (2963, 747, 100, 1223, 277, 186, 4782, 0),
        };
        int levels = 0, built = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var grid = RfcReader.Parse(game.Read(path)).Grid;
            Assert.NotNull(grid);
            var b = new LevelGridBuilder(grid, load).Build();
            levels++;
            Assert.Equal(0, b.UnknownKinds);
            Assert.DoesNotContain(b.Notes, n => n.Contains("не найден") || n.Contains("вне списка") || n.Contains("пропущен"));
            if (b.Meshes.Count > 0)
                built++;
            if (expected.TryGetValue(path.Entry.ToLowerInvariant(), out var e))
            {
                Assert.Equal(e, (b.Cells, b.Walls, b.Doors, b.Corners, b.Specials, b.FloorParts, b.CeilingParts, b.Props));
            }
            if (path.Entry.Equals("menuscene.rfc", StringComparison.OrdinalIgnoreCase))
            {
                // the arch of the far wall: +WDF01.008 of GEWS_UWA02, side 0 of row 14, column 15
                var arch = Assert.Single(b.Meshes, m => b.NodeName(m) == "+WDF01.008");
                Assert.Equal((GridPieceKind.Door, 14, 15), (arch.Kind, arch.Row, arch.Column));
                Assert.Equal(new Vector3(-300, 0, -900), arch.World.Translation);
                Assert.Equal(Matrix4x4.Identity with { M41 = -300, M43 = -900 }, arch.World);
                Assert.All(b.Meshes.Where(m => m.Kind == GridPieceKind.Floor), m => Assert.Equal("+uw01_fl00", m.FloorMaterial));
            }
        }
        // 29 levels; six arenas have no wall sets and build nothing
        Assert.Equal((29, 23), (levels, built));
    }

    [SkippableFact]
    public void Floor_materials_have_colour_textures()
    {
        using var game = GameData.Open(RealGame.Require());
        var load = Loader(game);
        var report = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in LevelScene.FindLevels(game))
        {
            var b = new LevelGridBuilder(RfcReader.Parse(game.Read(path)).Grid!, load).Build();
            foreach (var m in b.Meshes.Where(m => m.FloorMaterial != null))
            {
                if (!seen.Add(m.FloorSet + "|" + m.FloorMaterial))
                    continue;
                var setPath = new AssetPath("Resource.rpk", m.FloorSet + ".rfc");
                var rfc = load(m.FloorSet!);
                var tex = game.FindDiffuseTexture(m.FloorMaterial!, rfc, setPath);
                var (mat, source) = game.FindMaterial(m.FloorMaterial!, rfc);
                report.Add($"{m.FloorSet} {m.FloorMaterial}: {tex?.Path.ToString() ?? "нет текстуры"} (материал {source}: "
                           + (mat == null ? "—" : string.Join(", ", mat.Layers.Select(l => $"{l.KindName} {l.Texture}"))) + ")");
            }
        }
        foreach (var r in report)
            output.WriteLine(r);
        Assert.NotEmpty(report);
        Assert.True(report.All(r => !r.Contains("нет текстуры")), string.Join("\n", report));
    }

    [SkippableFact]
    public void Dungeon_floor_material_has_the_relief_values_the_shader_needs()
    {
        using var game = GameData.Open(RealGame.Require());
        var set = RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "GEFS_UWA01.rfc")));
        var (mat, _) = game.FindMaterial("+uw01_fl00", set);
        Assert.NotNull(mat);
        // height layer UA1FA01H, scale 0.6 (layer float +0xc); option 0x100000 = relief self-shadow; (+0x5c, +0x60)
        Assert.Equal("UA1FA01H.rfi", mat!.Texture(Eck.Core.Formats.Rfc.RfcMaterialLayer.KindDisplacement), ignoreCase: true);
        Assert.Equal(0.6f, mat.DisplacementScale, 4);
        Assert.NotEqual(0u, mat.Options & Eck.Core.Formats.Rfc.RfcMaterial.OptionReliefShadow);
        Assert.Equal(new System.Numerics.Vector2(0.5f, 0.5f), mat.ReliefShadow);
    }

    [Fact]
    public void Blend_word_gives_the_game_factors()
    {
        // FUN_100073e90 and the table at VA 0x1002ae220: 0x100 = blending off
        Assert.Null(Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x100));
        Assert.Null(Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x4100));
        Assert.Equal((0x302, 0x303), Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x203)); // source alpha, one − source alpha
        Assert.Equal((1, 0x303), Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x103));     // one, one − source alpha
        Assert.Equal((0x302, 0x303), Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x4213)); // 0x10 and 0x4000 not in the factors
        Assert.Equal((0x302, 1), Eck.Core.Formats.Rfc.RfcMaterial.BlendFactorsOf(0x2A1));      // additive glow
    }

    [SkippableFact]
    public void Game_materials_carry_their_blend_and_alpha_test()
    {
        using var game = GameData.Open(RealGame.Require());
        var start = game.ReadModel(new AssetPath("Resource.rpk", "exanima01.rfc"));
        // the rotten hay decal of the first level blends (0x203); ivy of the underworld library is cut out (0x4100)
        var hay = start.FindMaterial("hayrotten01b");
        Assert.NotNull(hay);
        Assert.Equal((0x302, 0x303), hay!.BlendFactors);
        Assert.False(hay.AlphaTested);
        Assert.True(game.LibraryMaterials.TryGetValue("ivyuw01", out var ivy));
        Assert.True(ivy.Material.AlphaTested);
        Assert.Null(ivy.Material.BlendFactors);
        // dungeon walls keep other data in the colour texture's alpha: opaque, not cut out
        var (wall, _) = game.FindMaterial("+uw01_fl00", RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "GEFS_UWA01.rfc"))));
        Assert.False(wall!.AlphaTested);
        Assert.Null(wall.BlendFactors);
    }
}
