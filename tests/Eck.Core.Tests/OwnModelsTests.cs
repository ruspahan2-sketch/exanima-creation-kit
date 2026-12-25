using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Export;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rfp;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Own models (0.9.48): files of other programs, simple shapes, the game's file of them, the copy and the mod with them.</summary>
public sealed class OwnModelsTests(ITestOutputHelper output)
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    /// <summary>Area and signed volume of the triangles, the box round them.</summary>
    private static (float Area, float Volume, Vector3 Min, Vector3 Max) Measure(IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> triangles)
    {
        double area = 0, volume = 0;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var (a, b, c) in triangles)
        {
            area += Vector3.Cross(b - a, c - a).Length() / 2;
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6;
            min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
            max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
        }
        return ((float)area, (float)volume, min, max);
    }

    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Corners(SourceModel m) =>
        m.Triangles.Select(t => (m.Positions[t.A.Position], m.Positions[t.B.Position], m.Positions[t.C.Position]));

    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Corners(ModelData m) =>
        m.Parts.SelectMany(p => p.Surfaces.SelectMany(s => Enumerable.Range(0, s.Indices.Length / 3).Select(i =>
            (Vector3.Transform(s.Positions[s.Indices[i * 3]], p.World), Vector3.Transform(s.Positions[s.Indices[i * 3 + 1]], p.World), Vector3.Transform(s.Positions[s.Indices[i * 3 + 2]], p.World)))));

    private static void Near(Vector3 expected, Vector3 actual, float within)
    {
        Assert.True(Vector3.Distance(expected, actual) <= within, $"{actual} вместо {expected}");
    }

    /// <summary>
    /// One table (a box with a picture on its top and an L-shaped plate under a turned, moved, stretched parent) as Blender
    /// saved it in each format: the same triangles in the same place, the same sides, the same picture the right way up.
    /// The numbers were counted by Blender itself.
    /// </summary>
    [Theory]
    [InlineData("fixture.glb", 1f)]
    [InlineData("fixture_parts.gltf", 1f)]
    [InlineData("fixture.obj", 1f)]
    [InlineData("fixture.fbx", 100f)]
    public void The_same_table_reads_the_same_from_every_format(string file, float unitsInMetre)
    {
        var m = ModelFiles.Read(Fixture(file));
        output.WriteLine($"{file}: {m.Triangles.Count} triangles, {m.Positions.Count} points, materials {string.Join(", ", m.Materials.Select(x => x.Name))}, {m.CentimetresPerUnit} cm, up {m.Up}; {string.Join("; ", m.Notes)}");
        var (area, volume, min, max) = Measure(Corners(m).Select(t => (t.A / unitsInMetre, t.B / unitsInMetre, t.C / unitsInMetre)));
        Assert.Equal(32, m.Triangles.Count);
        Assert.Equal(12.2f, area, 0.001f);
        // positive: the faces look outwards
        Assert.Equal(1.4f, volume, 0.001f);
        // Blender's x, z, −y
        Near(new Vector3(4.234f, 3.75f, -3.5f), min, 0.001f);
        Near(new Vector3(5.6f, 5.5392f, -1f), max, 0.001f);
        Assert.Equal(100f / unitsInMetre, m.CentimetresPerUnit ?? m.GuessCentimetres());
        Assert.Empty(m.Notes);

        var wood = m.Materials.FindIndex(x => x.Name.Replace('_', ' ') == "Wood marks");
        var iron = m.Materials.FindIndex(x => x.Name == "Iron");
        Assert.True(wood >= 0 && iron >= 0);
        Assert.NotNull(m.Materials[wood].Picture);
        Assert.Null(m.Materials[iron].Picture);
        var (rgba, w, h) = ImageOps.Load(m.Materials[wood].Picture!.Data);
        Assert.Equal((64, 64), (w, h));
        // the picture's upper half is red, its lower left corner green, the lower right one blue
        var top = m.Triangles.Where(t => t.Material == wood).ToList();
        Assert.Equal(2, top.Count);
        foreach (var t in top)
        {
            // seen from the front the picture is not mirrored
            var (a, b, c) = (m.Uvs[t.A.Uv], m.Uvs[t.B.Uv], m.Uvs[t.C.Uv]);
            Assert.True((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) > 0.9f);
            // the corner (1, 1) of the picture is the box's corner x = 1, y = 0.5: up the turned slope, away from the parent's side
            foreach (var k in new[] { t.A, t.B, t.C })
                if (m.Uvs[k.Uv] is { X: > 0.9f, Y: > 0.9f })
                    Near(new Vector3(4.6670f, 4.4232f, -3f), m.Positions[k.Position] / unitsInMetre, 0.001f);
        }
        string Colour(int x, int y) => $"{rgba[(y * w + x) * 4]} {rgba[(y * w + x) * 4 + 1]} {rgba[(y * w + x) * 4 + 2]}";
        Assert.Equal(("255 0 0", "0 255 0", "0 0 255"), (Colour(5, 5), Colour(5, 60), Colour(60, 60)));
        if (!file.EndsWith(".obj"))
        {
            // the same iron: the colour is linear light in these formats
            var c = m.Materials[iron].Colour;
            Assert.Equal(Srgb.FromLinear(0.2f), c.X, 0.01f);
            Assert.Equal(Srgb.FromLinear(0.4f), c.Z, 0.01f);
        }
        if (file.StartsWith("fixture_parts") || file.EndsWith(".glb"))
            Assert.Equal((1f, 0.25f), (m.Materials[iron].Metal, m.Materials[iron].Roughness));
        // normals agree with the faces everywhere on this table
        Assert.All(m.Triangles, t =>
        {
            var face = Vector3.Normalize(Vector3.Cross(m.Positions[t.B.Position] - m.Positions[t.A.Position], m.Positions[t.C.Position] - m.Positions[t.A.Position]));
            Assert.True(Vector3.Dot(face, m.Normals[t.A.Normal]) > 0.99f);
        });
    }

    [Fact]
    public void Polygons_are_cut_into_triangles_that_fill_them()
    {
        // an arrow head: concave, seven corners
        Vector3[] arrow = [new(0, 0, 0), new(4, 0, 0), new(4, 0, -1), new(6, 0, 1), new(4, 0, 3), new(4, 0, 2), new(0, 0, 2)];
        var cut = Polygons.Triangulate(arrow);
        Assert.Equal(5, cut.Count);
        var (area, _, _, _) = Measure(cut.Select(t => (arrow[t.A], arrow[t.B], arrow[t.C])));
        Assert.Equal(8 + 4, area, 0.001f);
        // a quad that is not flat is cut along the shorter diagonal, both halves keep the winding
        Vector3[] quad = [new(0, 0, 0), new(1, 0, 0), new(1.2f, 1, 0), new(0, 0.5f, 0)];
        Assert.All(Polygons.Triangulate(quad), t => Assert.True(Vector3.Cross(quad[t.B] - quad[t.A], quad[t.C] - quad[t.A]).Z > 0));
        // a dart: one diagonal lies outside
        Vector3[] dart = [new(0, 0, 0), new(2, 1, 0), new(0, 2, 0), new(0.5f, 1, 0)];
        Assert.All(Polygons.Triangulate(dart), t => Assert.True(Vector3.Cross(dart[t.B] - dart[t.A], dart[t.C] - dart[t.A]).Z > 0));
    }

    [Fact]
    public void Broken_and_foreign_files_are_refused_in_plain_words()
    {
        using var t = new TempDir();
        string Write(string name, string text)
        {
            File.WriteAllText(t.Sub(name), text);
            return t.Sub(name);
        }
        Assert.Contains("ни одного треугольника", Assert.Throws<InvalidDataException>(() => ModelFiles.Read(Write("a.obj", "v 0 0 0\nv 1 0 0\n"))).Message);
        Assert.Contains("ссылается на точку 9", Assert.Throws<InvalidDataException>(() => ModelFiles.Read(Write("b.obj", "v 0 0 0\nv 1 0 0\nv 1 1 0\nf 1 2 9\n"))).Message);
        Assert.Contains("текстовый FBX", Assert.Throws<InvalidDataException>(() => ModelFiles.Read(Write("c.fbx", "; FBX 7.4.0 project file\nFBXHeaderExtension: {}"))).Message);
        Assert.Contains("glTF", Assert.Throws<InvalidDataException>(() => ModelFiles.Read(Write("d.glb", "not a model"))).Message);
        Assert.Contains("не читает", Assert.Throws<InvalidDataException>(() => ModelFiles.Read(Write("e.blend", "BLENDER"))).Message);
        // negative numbers count from the end, a missing material file is told
        var m = ModelFiles.Read(Write("f.obj", "mtllib no.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nusemtl stone wall\nf -4 -3 -2 -1\n"));
        Assert.Equal((2, "stone wall"), (m.Triangles.Count, m.Materials[0].Name));
        Assert.Contains("no.mtl", Assert.Single(m.Notes));
    }

    // ---------------------------------------------------------------- the game's file

    [Fact]
    public void A_model_of_the_game_holds_the_same_shape_and_reads_back()
    {
        var table = ModelFiles.Read(Fixture("fixture.glb")).Transformed(Matrix4x4.CreateScale(100));
        var materials = table.Materials.Select(m => ("mat " + m.Name[..4].ToLowerInvariant(), (RfcMaterial?)GameMaterials.Make("mat " + m.Name[..4].ToLowerInvariant(), Vector3.One, new("tex"), 0.4f, "wod"))).ToList();
        var bytes = RfcWriter.Write(GameModel.Build(table, "table", materials));
        var file = RfcReader.Parse(bytes);
        Assert.Equal(bytes, RfcWriter.Write(file));
        var node = Assert.Single(file.Nodes);
        Assert.Equal((0x89u, 0x00231000u, 0u, 0u), (node.Flags1, node.Flags2, node.Ref, node.Parent));
        var mesh = node.Mesh!;
        Assert.Equal([1u, 0x10u], mesh.Streams.Select(s => s.Id));
        Assert.Equal([0x10001u, 0x10010u, 2u], mesh.Lists.Select(l => l.Id));
        Assert.Equal([0x3DC2u, 0x3DC3u], mesh.TriangleSubChunks.Select(c => c.Type));
        Assert.Equal((32, 128), (mesh.TriangleSubChunks[0].Data.Length, mesh.TriangleSubChunks[1].Data.Length));
        // the points of the seams are one again: 8 corners of the box, 12 of the plate
        Assert.Equal(20, mesh.PositionStream!.Count);
        // the groups follow each other without holes, every triangle keeps to its group's points
        Assert.Equal(2, mesh.Groups.Count);
        int vertex = 0, triangle = 0;
        foreach (var g in mesh.Groups)
        {
            Assert.Equal((vertex, triangle), (g.FirstVertex, g.FirstTriangle));
            for (int i = g.FirstTriangle * 3; i <= g.LastTriangle * 3 + 2; i++)
                Assert.InRange(mesh.Triangles[i], g.FirstVertex, g.LastVertex);
            (vertex, triangle) = (g.LastVertex + 1, g.LastTriangle + 1);
        }
        Assert.Equal((mesh.VertexCount, mesh.TriangleCount), (vertex, triangle));
        Assert.Equal(["mat iron", "mat wood"], file.Materials.Select(m => m.Name.Text).Order());
        var model = ModelBuilder.Build(file, objectSpace: true);
        var (area, volume, min, max) = Measure(Corners(model));
        Assert.Equal(122_000f, area, 5f);
        Assert.Equal(1_400_000f, volume, 60f);
        Near(node.BoundsCenter - node.BoundsHalf, min, 0.01f);
        Near(node.BoundsCenter + node.BoundsHalf, max, 0.01f);
        Assert.InRange(node.Radius, node.BoundsHalf.Length() * 0.6f, node.BoundsHalf.Length() + 0.01f);
        // every corner is sharp here: a point of the box has a normal of its own for each face
        foreach (var s in model.Parts.SelectMany(p => p.Surfaces))
            for (int i = 0; i < s.Indices.Length; i += 3)
            {
                var (a, b, c) = (s.Positions[s.Indices[i]], s.Positions[s.Indices[i + 1]], s.Positions[s.Indices[i + 2]]);
                var face = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                Assert.True(Vector3.Dot(face, s.Normals[s.Indices[i]]) > 0.999f && Vector3.Dot(face, s.Normals[s.Indices[i + 2]]) > 0.999f);
            }
        Assert.Equal(0x00031000u, Assert.Single(GameModel.Build(table, "ghost", materials, new GameModelOptions(Solid: false)).Nodes).Flags2);
    }

    [Fact]
    public void The_shading_points_fill_a_solid_and_follow_a_thin_wall()
    {
        List<Vector3> Points(ShapeSizes size)
        {
            var file = GameModel.Build(Shapes.Build(size), "x", [("a", null), ("b", null)]);
            var chunk = Assert.Single(file.Nodes.Single().SubChunks);
            Assert.Equal((GameModel.ShadePoints, 40u), (chunk.Type, BitConverter.ToUInt32(chunk.Data)));
            int n = BitConverter.ToInt32(chunk.Data, 4);
            Assert.Equal(8 + n * 12, chunk.Data.Length);
            return Enumerable.Range(0, n).Select(i => new Vector3(BitConverter.ToSingle(chunk.Data, 8 + i * 12), BitConverter.ToSingle(chunk.Data, 12 + i * 12), BitConverter.ToSingle(chunk.Data, 16 + i * 12))).ToList();
        }
        // a metre cube: five cells of 20 cm each way
        var cube = Points(new ShapeSizes());
        Assert.Equal(125, cube.Count);
        Assert.All(cube, p => Assert.True(p.X is >= -40.01f and <= 40.01f && p.Y is >= 9.99f and <= 90.01f));
        // a wall two centimetres thick still shades: a point for every cell of its face
        var wall = Points(new ShapeSizes { Width = 200, Height = 100, Depth = 2 });
        Assert.Equal(10 * 5, wall.Count);
        Assert.All(wall, p => Assert.InRange(p.Z, -1.01f, 1.01f));
    }

    /// <summary>A thing to push over: the body the game's own crates have — particles, shares of the mass, spheres under the surface.</summary>
    [Fact]
    public void A_thing_that_moves_gets_a_body_like_the_games()
    {
        // the size of «crate mtob a01»: its particles are known
        var crate = Shapes.Build(new ShapeSizes { Width = 116.98f, Height = 72.14f, Depth = 76.96f });
        var file = GameModel.Build(crate, "crate", [("a", null), ("b", null)], new GameModelOptions(Mass: 70));
        file = RfcReader.Parse(RfcWriter.Write(file));
        var node = file.Nodes.Single();
        Assert.Equal((0x08010089u, 0x00231010u), (node.Flags1, node.Flags2));
        Assert.Equal([Physics.PhysicsBody.ChunkType, GameModel.ShadePoints], node.SubChunks.Select(c => c.Type));
        var body = Physics.PhysicsBody.Parse(node.SubChunks[0].Data);
        Assert.Equal(70, body.Mass, 0.01f);
        Vector3[] game = [new(-58.49f, 36.07f + 51.01f, 0), new(-58.49f, 36.07f - 51.01f, 0), new(58.49f, 36.07f, 54.42f), new(58.49f, 36.07f, -54.42f)];
        for (int i = 0; i < 4; i++)
            Near(game[i], body.Particles[i], 0.05f);
        Assert.All(body.Factors, f => Assert.Equal(16f, f, 0.05f));
        Near(new Vector3(0, 36.07f, 0), body.CentreOfMass, 0.1f);
        output.WriteLine($"crate: {body.Spheres.Count} spheres, radius {body.Spheres.Min(s => s.Radius):0.##}…{body.Spheres.Max(s => s.Radius):0.##}");
        Assert.InRange(body.Spheres.Count, 150, 600);
        // they touch all six sides from inside
        var (min, max) = body.SphereBounds!.Value;
        Near(new Vector3(-58.49f, 0, -38.48f), min, 0.6f);
        Near(new Vector3(58.49f, 72.14f, 38.48f), max, 0.6f);

        // a wedge is heavier at its foot: the centre of mass is the solid's own
        var wedge = GameModel.Build(Shapes.Build(ShapeSizes.Default(ShapeKind.Ramp)), "wedge", [("a", null), ("b", null)], new GameModelOptions(Mass: 20));
        var slope = Physics.PhysicsBody.Parse(wedge.Nodes.Single().SubChunks[0].Data);
        Near(new Vector3(0, 100 / 3f, -50), slope.CentreOfMass, 1f);
        // a board two centimetres thick: spheres of one centimetre in its middle
        var board = GameModel.Build(Shapes.Build(new ShapeSizes { Width = 100, Height = 2, Depth = 30 }), "board", [("a", null), ("b", null)], new GameModelOptions(Mass: 3));
        var flat = Physics.PhysicsBody.Parse(board.Nodes.Single().SubChunks[0].Data);
        output.WriteLine($"board: {flat.Spheres.Count} spheres, radius {flat.Spheres.Min(s => s.Radius):0.##}…{flat.Spheres.Max(s => s.Radius):0.##}");
        Assert.All(flat.Spheres, s => Assert.True(s.Radius <= 1.01f && s.Centre.Y - s.Radius > -0.02f && s.Centre.Y + s.Radius < 2.02f, $"{s}"));
        // a wooden crate of this size weighs about forty kilograms, the same of stone — ten times more
        Assert.Equal((39f, 584f), (GameBody.UsualMass(new Vector3(117, 72, 77), "wod"), GameBody.UsualMass(new Vector3(117, 72, 77), "stn")));
    }

    // ---------------------------------------------------------------- shapes

    public static TheoryData<string, float> Volumes => new()
    {
        { ShapeKind.Box, 100 * 60 * 200 },
        { ShapeKind.Ramp, 100 * 60 * 200 / 2f },
        // six steps: 1 + 2 + … + 6 sixths of the height over a sixth of the length
        { ShapeKind.Stairs, 100 * 60 * 200 * 21 / 36f },
        // 28 sides: the circle's area less the slivers
        { ShapeKind.Column, 0.5f * 28 * 50 * 50 * 0.22252093f * 60 },
        { ShapeKind.Wall, (100 * 60 - 40 * 50) * 200 },
        { "arch", (100 * 60 - (40 * 30 + 0.5f * 32 * 20 * 20 * 0.19509032f / 2)) * 200 },
        { "window", (100 * 60 - 40 * 30) * 200 },
    };

    [Theory]
    [MemberData(nameof(Volumes))]
    public void Shapes_are_closed_and_as_big_as_asked(string kind, float volume)
    {
        var size = new ShapeSizes { Kind = kind is "arch" or "window" ? ShapeKind.Wall : kind, Width = 100, Height = 60, Depth = 200, Steps = 6 };
        size = kind switch
        {
            ShapeKind.Wall => size with { Opening = 40, OpeningHeight = 50 },
            "arch" => size with { Opening = 40, OpeningHeight = 50, Round = true },
            "window" => size with { Opening = 40, OpeningHeight = 30, OpeningFrom = 20 },
            _ => size,
        };
        Assert.Null(size.Problem());
        var shape = Shapes.Build(size);
        var (_, got, min, max) = Measure(Corners(shape));
        Assert.Equal(volume, got, volume * 0.001f);
        float deep = kind == ShapeKind.Column ? 50 : 100;
        Near(new Vector3(-50, 0, -deep), min, 0.01f);
        Near(new Vector3(50, 60, deep), max, 0.01f);
        // closed: what looks one way is balanced by what looks the other
        var sum = Vector3.Zero;
        foreach (var (a, b, c) in Corners(shape))
            sum += Vector3.Cross(b - a, c - a);
        Assert.True(sum.Length() < 0.5f, $"{sum}");
        // given normals look the way of the faces, coordinates of the picture are centimetres
        Assert.All(shape.Triangles, t =>
        {
            var (a, b, c) = (shape.Positions[t.A.Position], shape.Positions[t.B.Position], shape.Positions[t.C.Position]);
            var cross = Vector3.Cross(b - a, c - a);
            Assert.True(Vector3.Dot(Vector3.Normalize(cross), shape.Normals[t.A.Normal]) > 0.98f);
            var (u, v, w) = (shape.Uvs[t.A.Uv], shape.Uvs[t.B.Uv], shape.Uvs[t.C.Uv]);
            float picture = (v.X - u.X) * (w.Y - u.Y) - (v.Y - u.Y) * (w.X - u.X);
            Assert.InRange(picture / cross.Length(), 0.98f, 1.02f);
        });
    }

    [Fact]
    public void Sizes_that_make_no_shape_are_explained()
    {
        Assert.Contains("шире", new ShapeSizes { Kind = ShapeKind.Wall, Width = 100, Opening = 120, OpeningHeight = 50 }.Problem());
        Assert.Contains("выше", new ShapeSizes { Kind = ShapeKind.Wall, Height = 200, Opening = 50, OpeningHeight = 200 }.Problem());
        Assert.Contains("Ступеней", new ShapeSizes { Kind = ShapeKind.Stairs }.Problem());
        Assert.Contains("от 1 до 5000", new ShapeSizes { Width = 0 }.Problem());
        Assert.All(ShapeKind.All, s => Assert.Null(ShapeSizes.Default(s.Kind).Problem()));
    }

    // ---------------------------------------------------------------- the project

    [Fact]
    public void Names_for_the_game_are_short_latin_and_free()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Next(string title)
        {
            var name = OwnModels.NameFor(title, taken.Contains);
            Assert.True(RpkNames.IsValid(name, out var problem), problem);
            Assert.InRange(name.Length, 4, OwnModels.NameMax);
            taken.Add(name);
            return name;
        }
        Assert.Equal("my kamennyj sto", Next("Каменный стол"));
        Assert.Equal("my kamennyj st2", Next("Каменный стол"));
        Assert.Equal("my table", Next("Table!"));
        Assert.Equal("my model", Next("★"));
        for (int i = 2; i < 12; i++)
            Next("Table");
        Assert.Contains("my table12", new[] { Next("Table") });
    }

    /// <summary>A game of the parts the kit looks into: libraries of objects, textures and materials.</summary>
    private static GameData FakeGame(TempDir t, out GameInstall install)
    {
        var g = t.Sub("FakeGame");
        Directory.CreateDirectory(g);
        File.WriteAllBytes(Path.Combine(g, GameInstall.ExeName), "MZ fake exe"u8.ToArray());
        var rfp = new RfpFile();
        rfp.ObjectLibraries.Add("Objlib");
        rfp.TextureLibraries.Add("Textures");
        rfp.MaterialLibraries.Add("Resource\\Common.rml");
        File.WriteAllBytes(Path.Combine(g, GameInstall.RfpName), rfp.ToBytes());
        var stone = GameMaterials.Make("ub6wl01", Vector3.One, new("ub6bw01d"), 0.3f, "stn");
        RpkWriter.Write(Path.Combine(g, "Resource.rpk"),
        [
            new RpkItem("common.rml", RpkSource.FromBytes(RpkWriter.Build([new RpkItem("ub6wl01", RpkSource.FromBytes(stone.Record)), new RpkItem("wodpl02", RpkSource.FromBytes(stone.Record))]))),
            new RpkItem("level.rfc", RpkSource.FromBytes("level"u8.ToArray())),
        ]);
        RpkWriter.Write(Path.Combine(g, "Objlib.rpk"), [new RpkItem("my table", RpkSource.FromBytes(RfcWriter.Write(Synth.Cube())))]);
        RpkWriter.Write(Path.Combine(g, "Textures.rpk"), [new RpkItem("ub6bw01d", RpkSource.FromBytes("tex"u8.ToArray()))]);
        install = GameInstall.TryOpen(g, out var problem) ?? throw new InvalidOperationException(problem);
        return GameData.Open(install);
    }

    [SkippableFact]
    public void A_models_file_and_pictures_live_in_the_project_and_become_files_of_the_game()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = FakeGame(t, out _);
        var project = EckProject.Create(t.Sub("Project"), "Свои модели", null);
        var notes = new List<string>();
        var model = OwnModels.Import(game, project, Fixture("fixture_parts.gltf"), notes, "Table");
        // «my table» is a name of this game: the next free one
        Assert.Equal(("my table2", "Table", 100f, "y"), (model.Name, model.Title, model.Scale, model.Up));
        Assert.Empty(notes);
        Assert.Equal("models/my table2/model.glb", model.File);
        var wood = model.Materials.Single(m => m.Slot == "Wood marks");
        Assert.True(File.Exists(project.ScenePath(wood.Picture!)));
        Assert.Equal(("wod", "mtl"), (wood.Physics, model.Materials.Single(m => m.Slot == "Iron").Physics));

        // the middle of the bottom at the origin, 137 × 179 × 250 cm
        var (min, max) = OwnModels.Source(project, model).Bounds();
        Near(new Vector3(-68.3f, 0, -125f), min, 0.05f);
        Near(new Vector3(68.3f, 178.92f, 125f), max, 0.05f);

        var files = OwnModels.Show(game, project);
        Assert.Empty(files.Problems);
        Assert.Equal([GameData.OwnModels, GameData.OwnTextures], game.OwnPackages);
        var path = game.FurniturePath(model.Name);
        Assert.Equal(GameData.OwnModels, path.Package);
        Assert.Equal("Objlib.rpk", game.FurniturePath("my table").Package);
        Assert.Equal("Objlib.rpk", game.FurniturePath("nobody has it").Package);
        var rfc = game.ReadModel(path);
        // the wood's picture is found by its material as the game finds it, and is the same picture
        var own = rfc.Materials.Single(m => PhysicsCode(m) == "wod");
        var lookup = game.FindDiffuseTexture(own.Name.Text, rfc, path);
        Assert.Equal(GameData.OwnTextures, lookup!.Path.Package);
        var picture = game.ReadTexture(lookup.Path);
        Assert.Equal((64, 64, RfiPixelFormat.Bc1, 7), (picture.Width, picture.Height, picture.Format, picture.MipCount));
        var rgba = RfiTexture.FlipRows(picture.DecodeRgba(), 64, 64);
        Assert.True(rgba[(5 * 64 + 5) * 4] > 240 && rgba[(60 * 64 + 5) * 4 + 1] > 240 && rgba[(60 * 64 + 60) * 4 + 2] > 240);
        // metal without a picture gets a plain one: gloss 0.75, metal all over
        var iron = rfc.Materials.Single(m => PhysicsCode(m) == "mtl");
        var shine = game.ReadTexture(game.FindTextureFile(iron.Texture(RfcMaterialLayer.KindSpecular)!)!.Path).DecodeRgba();
        Assert.InRange(shine[1], 185, 197);
        Assert.InRange(shine[2], 247, 255);

        // the game's stone instead of the picture: laid by size, whatever the file's coordinates
        wood.Game = "ub6wl01";
        wood.Size = 100;
        model.Turn = 90;
        OwnModels.Update(project, model);
        Assert.Empty(OwnModels.Show(game, project).Problems);
        rfc = game.ReadModel(path);
        Assert.Contains(rfc.Nodes.Single().Mesh!.Groups, g => g.Material.Text == "ub6wl01");
        Assert.DoesNotContain(rfc.Materials, m => m.Name.Text == "ub6wl01"); // the libraries have it
        var data = ModelBuilder.Build(rfc);
        Near(new Vector3(250f, 178.92f, 136.6f), data.Size, 0.1f);
        var stone = data.Parts.Single().Surfaces.Single(s => s.Material == "ub6wl01");
        float across = stone.Uvs!.Max(u => u.X) - stone.Uvs!.Min(u => u.X);
        Assert.InRange(across, 0.8f, 2.1f);

        // the file changed: the settings of the materials stay, the old file is kept
        OwnModels.Refresh(game, project, model.Name, Fixture("fixture.fbx"), notes);
        var again = OwnModels.Load(project).Find(model.Name)!;
        Assert.Equal(("models/my table2/model.fbx", "ub6wl01"), (again.File, again.Materials.Single(m => m.Slot == "Wood marks").Game));
        Assert.Single(Directory.GetFiles(project.BackupDirectory, "my table2.*.glb"));

        Assert.True(OwnModels.Remove(project, model.Name));
        Assert.Empty(OwnModels.Load(project).Models);
        OwnModels.Show(game, project);
        Assert.Empty(game.OwnPackages);
        Assert.Equal("Objlib.rpk", game.FurniturePath(model.Name).Package);
        Assert.Single(Directory.GetDirectories(project.BackupDirectory, "my table2.*"));

        static string PhysicsCode(RfcMaterial m) => Physics.PhysicsMaterials.CodeOf(m);
    }

    /// <summary>
    /// The copy for a test and the player's copy of the mod: the kit's packages lie beside the game's, its Exanima.rfp lists
    /// them after the game's libraries, the player's game folder stays as it was.
    /// </summary>
    [SkippableFact]
    public void A_copy_of_the_game_and_a_mod_bring_own_models_in_packages_of_their_own()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = FakeGame(t, out var install);
        var rfpBefore = File.ReadAllBytes(install.RfpPath);
        var project = EckProject.Create(t.Sub("Project"), "Свои модели", null);
        var shape = OwnModels.AddShape(game, project, ShapeSizes.Default(ShapeKind.Stairs), "wodpl02", title: "Лестница");
        var table = OwnModels.Import(game, project, Fixture("fixture.glb"), title: "Table");
        var problems = new List<string>();
        var built = OwnModels.BuildModels(game, project, problems);
        Assert.Empty(problems);
        Assert.All(built, b => Assert.True(b.IsNew));
        // two models, the table's picture and the shine of its iron
        Assert.Equal(4, built.Count);

        var copy = t.Sub("Copy");
        var made = PlaytestBuilder.Prepare(install, copy, new PlaytestOptions(), LevelPlaytest.Overrides(built));
        Assert.Equal([GameData.OwnModels, GameData.OwnTextures], made.Rebuilt.Order());
        Check(copy);

        var file = t.Sub("models" + ModManifest.Extension);
        var content = ModBuilder.Collect(game, project);
        ModBuilder.Build(game, project.Id, new ModInfo("Модели"), content, file);
        var mod = ModPackage.Open(file);
        Assert.Equal(ModManifest.OwnFormat, mod.Manifest.Format);
        Assert.All(mod.Manifest.Changes, c => Assert.Equal(ModChangeKind.Add, c.Kind));
        Assert.Contains(mod.Lines, l => l.Contains("«Лестница»"));
        var player = t.Sub("Player");
        var installed = ModInstaller.Install(game, [mod], player);
        Assert.Empty(installed.Warnings);
        Check(player);
        Assert.Equal(rfpBefore, File.ReadAllBytes(install.RfpPath));
        Assert.False(File.Exists(Path.Combine(install.Directory, GameData.OwnModels)));

        // a mod may add only to the kit's packages
        var evil = mod.Manifest.Changes[0];
        Assert.Throws<InvalidDataException>(() => ModPackage.Read(Repack(file, m => m.Changes[0].Package = "Objlib.rpk"), "evil.eckmod"));
        Assert.NotNull(evil);

        void Check(string dir)
        {
            var rfp = RfpFile.Parse(File.ReadAllBytes(Path.Combine(dir, GameInstall.RfpName)));
            Assert.Equal(["Objlib", "EckModels"], rfp.ObjectLibraries);
            Assert.Equal(["Textures", "EckTextures"], rfp.TextureLibraries);
            using var models = RpkArchive.Open(Path.Combine(dir, GameData.OwnModels));
            Assert.True(models.IsSorted);
            Assert.Equal(new[] { shape.Name, table.Name }.Order(StringComparer.Ordinal), models.Entries.Select(e => e.Name));
            Assert.Equal(15 * 8 + 4 - 0, ModelBuilder.Build(RfcReader.Parse(models.Read(models.Find(shape.Name)!))).TriangleCount);
            using var textures = RpkArchive.Open(Path.Combine(dir, GameData.OwnTextures));
            Assert.Equal(2, textures.Entries.Count);
            Assert.All(textures.Entries, e => Assert.True(RfiHeader.LooksLikeRfi(textures.Read(e))));
        }
    }

    private static byte[] Repack(string file, Action<ModManifest> change)
    {
        using var ms = new MemoryStream(File.ReadAllBytes(file));
        using var to = new MemoryStream();
        using (var from = new System.IO.Compression.ZipArchive(ms))
        using (var zip = new System.IO.Compression.ZipArchive(to, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var e in from.Entries)
            {
                using var s = e.Open();
                using var d = zip.CreateEntry(e.FullName).Open();
                if (e.FullName != ModManifest.FileName)
                {
                    s.CopyTo(d);
                    continue;
                }
                var m = System.Text.Json.JsonSerializer.Deserialize<ModManifest>(s, EckJson.Options)!;
                change(m);
                System.Text.Json.JsonSerializer.Serialize(d, m, EckJson.Options);
            }
        return to.ToArray();
    }

    // ---------------------------------------------------------------- the real game

    /// <summary>The materials offered for own models are in the game: a record, a picture; the kit's own record has the constants of the game's.</summary>
    [SkippableFact]
    public void Every_material_offered_is_in_the_game()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var info in GameMaterials.All)
        {
            var m = GameMaterials.Find(game, info.Name);
            Assert.True(m != null, info.Name);
            Assert.True(m!.DiffuseTexture is { } picture && game.FindTextureFile(picture) != null, $"{info.Name}: {m.DiffuseTexture}");
            Assert.Null(m.BlendFactors);
        }
        Assert.Equal(GameMaterials.All.Count, GameMaterials.All.Select(m => m.Name).Distinct().Count());
        // the header beside that of a plinth of the game (colour, shine, normals): only a few numbers of taste differ
        var plinth = game.ReadModel(new AssetPath("Objlib.rpk", "catastatuea01")).Materials.Single(m => m.Name.Text == "catplintha01");
        var made = GameMaterials.Make("x", plinth.DiffuseColor.AsVector3(), new("PlinthCat01D", "PlinthCat01N", "PlinthCat01S"), plinth.Gloss, "");
        var odd = Enumerable.Range(0, RfcMaterial.HeaderSize / 4).Where(i => BitConverter.ToUInt32(plinth.Record, i * 4) != BitConverter.ToUInt32(made.Record, i * 4)).Select(i => i * 4).ToList();
        output.WriteLine($"header words that differ from catplintha01: {string.Join(", ", odd.Select(o => $"+{o:X2} {BitConverter.ToUInt32(plinth.Record, o):X8} → {BitConverter.ToUInt32(made.Record, o):X8}"))}");
        Assert.All(odd, o => Assert.Contains(o, new[] { 0x20, 0x24, 0x28, 0x5C, 0x60, 0x90 }));
        Assert.Equal(plinth.Layers.Select(l => (l.Kind, l.A, l.B, l.C, l.D)).Order(), made.Layers.Select(l => (l.Kind, l.A, l.B, l.C, l.D)).Order());
    }

    /// <summary>
    /// A chair of the game goes out as glTF and comes back as an own model: the same triangles to a hundredth of a
    /// centimetre, the same picture.
    /// </summary>
    [SkippableFact]
    public void A_model_of_the_game_survives_the_way_out_and_back()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var path = new AssetPath("Objlib.rpk", "chair a");
        var rfc = game.ReadModel(path);
        var chair = ModelBuilder.Build(rfc, objectSpace: true);
        var file = t.Sub("chair.glb");
        ModelExport.SaveGltf(chair, file, new GameTextureSource(game, rfc, path).Get);
        var project = EckProject.Create(t.Sub("Project"), "Стул", install);
        var own = OwnModels.Import(game, project, file);
        var problems = new List<string>();
        var (built, textures) = OwnModels.Build(game, project, own, problems);
        Assert.Empty(problems);
        var back = ModelBuilder.Build(RfcReader.Parse(RfcWriter.Write(built)));
        output.WriteLine($"chair: {chair.TriangleCount} → {back.TriangleCount} triangles, {chair.VertexCount} → {back.VertexCount} vertices, {string.Join(", ", back.MaterialNames)}; textures {string.Join(", ", textures.Select(x => $"{x.Name} {x.Data.Length:N0}"))}");
        Assert.Equal(chair.TriangleCount, back.TriangleCount);
        Near(chair.Size, back.Size, 0.02f);
        var (a, b) = (Measure(Corners(chair)), Measure(Corners(back)));
        Assert.Equal(a.Area, b.Area, a.Area * 0.0005f);
        Assert.Equal(a.Volume, b.Volume, MathF.Abs(a.Volume) * 0.002f + 1);
        Assert.NotEmpty(textures);
    }
}

internal static class VectorParts
{
    public static Vector3 AsVector3(this Vector4 v) => new(v.X, v.Y, v.Z);
}
