using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>The kit's own room grid (start room) and level lights read from light nodes.</summary>
public class RoomTests
{
    private static uint Side(uint a, int s) => (a >> (4 * s)) & 0xF;
    // three bits: bit 19 (the top bit of corner 0's nibble) is the "built" flag 0x80000
    private static uint Corner(uint a, int k) => (a >> (16 + 4 * k)) & 0x7;

    [Fact]
    public void Room_grid_has_an_empty_frame_and_walls_round_the_inside()
    {
        var g = RoomGrid.Create(2, 3, "GEWS_UWA02", "GEFS_UWA01", seed: 3);
        Assert.Equal(4, g.Width);
        Assert.Equal(5, g.Height);
        Assert.Equal("GEWS_UWA02", g.WallSets.Single().Text);
        Assert.Equal("GEFS_UWA01", g.FloorSets.Single().Text);
        int walls = 0;
        for (int r = 0; r < g.Height; r++)
        {
            for (int c = 0; c < g.Width; c++)
            {
                int i = r * g.Width + c;
                bool inside = r is >= 1 and <= 3 && c is >= 1 and <= 2;
                if (!inside)
                {
                    Assert.Equal(0u, g.Walls[i]);
                    Assert.Equal(0xFFu, g.Sets[i]);
                    continue;
                }
                Assert.NotEqual(0u, g.Walls[i] & RoomGrid.Built);
                for (int s = 0; s < 4; s++)
                {
                    uint kind = Side(g.Walls[i], s);
                    Assert.True(kind is 0 or 7, $"cell ({c},{r}) side {s}: {kind}");
                    if (kind == 7)
                        walls++;
                }
            }
        }
        // a 2×3 room has 2 + 2 + 3 + 3 outer sides
        Assert.Equal(10, walls);
    }

    [Fact]
    public void Corner_codes_follow_the_game_rule()
    {
        // top-left cell of a 2×2 room: walls on side 0 (−Z) and side 1 (−X)
        var g = RoomGrid.Create(2, 2, "GEWS_UWA02", "GEFS_UWA01");
        uint a = g.Walls[1 * g.Width + 1];
        Assert.Equal(7u, Side(a, 0));
        Assert.Equal(7u, Side(a, 1));
        Assert.Equal(0u, Side(a, 2));
        Assert.Equal(0u, Side(a, 3));
        // corner 0 sits between the two walls (CI 3), corner 1 ends the −X wall (CL 1), corner 3 starts the −Z wall (CR 2)
        Assert.Equal(3u, Corner(a, 0));
        Assert.Equal(1u, Corner(a, 1));
        Assert.Equal(0u, Corner(a, 2));
        Assert.Equal(2u, Corner(a, 3));
    }

    [Fact]
    public void Same_seed_gives_the_same_room()
    {
        var a = RoomGrid.Create(3, 2, "GEWS_UWA02", "GEFS_UWA01", seed: 7);
        var b = RoomGrid.Create(3, 2, "GEWS_UWA02", "GEFS_UWA01", seed: 7);
        Assert.Equal(a.Walls, b.Walls);
        Assert.Equal(a.Variants, b.Variants);
        Assert.Equal(a.Sets, b.Sets);
        Assert.Throws<ArgumentOutOfRangeException>(() => RoomGrid.Create(0, 2, "a", "b"));
    }

    private static RfcNode LightNode(float[] values, float radius = 700)
    {
        var data = new byte[4 + values.Length * 4];
        BitConverter.GetBytes(0x10u).CopyTo(data, 0);
        for (int i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(data, 4 + i * 4);
        var node = new RfcNode
        {
            ChunkType = RfcChunkTypes.NodeLight,
            Name = Name16.From("Omni Light"),
            TypeData = data,
            Radius = radius,
        };
        node.Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 10, 20, 30];
        return node;
    }

    [Fact]
    public void Light_node_gives_colour_brightness_and_range()
    {
        var light = LevelLight.TryRead(LightNode([1f, 0.5f, 0.25f, 1f, 1f, 2f, 900f, 0f, 1f]));
        Assert.NotNull(light);
        Assert.Equal(new Vector3(10, 20, 30), light.Position);
        Assert.Equal(2f, light.Intensity, 3);
        Assert.Equal(900f, light.Range);
        Assert.Equal(0x10u, light.Flags);
        // sRGB colour → linear by the exact curve (exe FUN_100269c30)
        Assert.Equal(1f, light.Color.X, 3);
        Assert.Equal(0.2140f, light.Color.Y, 3);
        Assert.Equal(0.0508f, light.Color.Z, 3);
        // F(4) is the GI factor, F(5) alone the intensity, F(8) the shadow softness
        Assert.Equal((1f, 1f), (light.GiFactor, light.Softness));
    }

    [Fact]
    public void Light_under_a_parent_node_is_placed_through_it()
    {
        var parent = new RfcNode { ChunkType = RfcChunkTypes.NodeMesh, Matrix = [0, 0, -1, 0, 1, 0, 1, 0, 0, 100, 0, 0] };
        var light = LightNode([1f, 1f, 1f, 1f, 1f, 1f, 500f]);
        light.Parent = 1;
        var nodes = new[] { parent, light };
        // the parent turns a quarter round about Y (x → −z, z → x) and moves by +100 on X
        Assert.Equal(new Vector3(130, 20, -10), LevelLight.TryRead(light, nodes)!.Position);
        // alone, only its own matrix counts (as before)
        Assert.Equal(new Vector3(10, 20, 30), LevelLight.TryRead(light)!.Position);
        // a broken parent chain (a node its own parent, or one out of range) does not hang
        light.Parent = 2;
        Assert.Equal(new Vector3(10, 20, 30), LevelLight.TryRead(light, nodes)!.Position);
        light.Parent = 9;
        Assert.Equal(new Vector3(10, 20, 30), LevelLight.TryRead(light, nodes)!.Position);
    }

    [Fact]
    public void Light_without_a_range_uses_the_node_radius_and_odd_nodes_are_skipped()
    {
        var light = LevelLight.TryRead(LightNode([1f, 1f, 1f, 1f, 0.1f, 60f, float.NaN], radius: 630));
        Assert.NotNull(light);
        Assert.Equal(630f, light.Range);
        // the start light of exanima01: F(4) = 0.1 is its GI factor, F(5) = 60 alone the intensity (r4 §7.1), no clamp
        Assert.Equal((60f, 0.1f), (light.Intensity, light.GiFactor));
        Assert.Null(LevelLight.TryRead(LightNode([1f, 1f])));
        var mesh = LightNode([1f, 1f, 1f, 1f, 1f, 1f, 500f]);
        mesh.ChunkType = RfcChunkTypes.NodeMesh;
        Assert.Null(LevelLight.TryRead(mesh));
    }

    [Fact]
    public void Shaped_light_shines_down_and_less_to_the_sides()
    {
        // a = 0.5, k − 1 = 1: y = 0.5·sin(π/4), k = 2, w = 1/3 (FUN_100052030)
        var node = LightNode([1f, 1f, 1f, 1f, 1f, 1f, 500f, 0f, 0.25f, 0.5f, 1f]);
        node.Flags2 = LevelLight.HasRangeFlag | LevelLight.ShadowFlag | LevelLight.ShapedLight;
        var light = LevelLight.TryRead(node)!;
        Assert.Equal(0.5f * MathF.Sin(MathF.PI / 4), light.Shape.X, 5);
        Assert.Equal((2f, 1f / 3f), (light.Shape.Y, light.Shape.Z));
        Assert.Equal(1f, LevelLight.ShapeFactor(light.Shape, 1f), 5);      // straight below the light: all of it
        Assert.InRange(LevelLight.ShapeFactor(light.Shape, 0f), 0.1f, 0.3f); // level with it: (2^(2·0.354) − 1)/3
        Assert.Equal(0f, LevelLight.ShapeFactor(light.Shape, -1f));         // above it: nothing
        // a negative spread narrows it: y = 3 − 3/cos(a·π/2) < 0
        Assert.True(LevelLight.ShapeOf(-0.5f, 1f).X < 0);
        // without the shape bits the same data is an ordinary light
        node.Flags2 = LevelLight.HasRangeFlag | LevelLight.ShadowFlag | 0x100;
        Assert.Equal(LevelLight.RoundShape, LevelLight.TryRead(node)!.Shape);
        Assert.Equal(1f, LevelLight.ShapeFactor(LevelLight.RoundShape, -0.7f), 5);
    }

    [SkippableFact]
    public void Exanima01_shaped_lights_are_read()
    {
        using var game = Eck.Core.Assets.GameData.Open(RealGame.Require());
        var level = RfcReader.Parse(game.Read(StoryStart.Level));
        var nodes = level.Nodes.ToList();
        var lights = nodes.Select(n => LevelLight.TryRead(n, nodes)).OfType<LevelLight>().ToList();
        var shaped = nodes.Where(n => n.ChunkType == RfcChunkTypes.NodeLight && (n.Flags2 & LevelLight.ShapeMask) == LevelLight.ShapedLight).ToList();
        Assert.NotEmpty(shaped);
        foreach (var n in shaped)
        {
            var l = LevelLight.TryRead(n, nodes)!;
            Assert.NotEqual(LevelLight.RoundShape, l.Shape);
            Assert.Equal(1f, LevelLight.ShapeFactor(l.Shape, 1f), 3);
            Assert.True(float.IsFinite(l.Shape.X) && l.Shape.Y > 0 && l.Shape.Z > 0, $"{l.Name}: {l.Shape}");
        }
        Assert.Equal(lights.Count - shaped.Count, lights.Count(l => l.Shape == LevelLight.RoundShape));
    }
}
