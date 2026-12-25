using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;

namespace Eck.Core.Tests;

public class LevelTests
{
    private static readonly AssetPath Source = AssetPath.Parse("Resource.rpk/testlevel.rfc");

    /// <summary>A level-like file: raw grid, two placements (one tilted with a flag and a sub-chunk), raw object base.</summary>
    private static RfcFile SyntheticLevel()
    {
        var file = new RfcFile();
        file.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(RfcChunkTypes.LevelGrid, [1, 2, 3, 4])));
        var pl = new RfcPlacementsChunk();
        pl.Items.Add(new RfcPlacement
        {
            Name = Name16.From("chair a"),
            Matrix = [-0.715f, 0.001f, 0.699f, 0.0003f, 1.0008f, -0.0012f, -0.699f, 0.0005f, -0.7151f, 379.3f, -0.9f, 248.1f],
        });
        var hanging = new RfcPlacement
        {
            Flags = 0x80000,
            Name = Name16.From("bucket wod a01"),
            Matrix = [0, 0, -1, 0, 1, 0, 1, 0, 0, 10, 20, 30],
            Unknown68 = 273,
        };
        hanging.SubChunks.Add(new RfcRawChunk(0x3DE0ECAC, [9, 8, 7, 6, 5]));
        pl.Items.Add(hanging);
        file.Chunks.Add(pl);
        file.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(RfcChunkTypes.ObjectDb, [5, 6, 7])));
        return file;
    }

    private static string? FindEntry(string name) => name;

    [Fact]
    public void Placements_round_trip_byte_for_byte_and_parse_typed()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var parsed = RfcReader.Parse(bytes);
        Assert.Equal(bytes, RfcWriter.Write(parsed));
        var items = parsed.Placements.ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal("chair a", items[0].Name.Text);
        Assert.Equal(new Vector3(379.3f, -0.9f, 248.1f), items[0].Position);
        Assert.Equal(0x80000u, items[1].Flags);
        Assert.Equal(273u, items[1].Unknown68);
        Assert.Equal(0x3DE0ECACu, Assert.Single(items[1].SubChunks).Type);
        Assert.Equal([RfcChunkTypes.LevelGrid, RfcChunkTypes.Placements, RfcChunkTypes.ObjectDb], RfcReader.ScanTopChunks(bytes));
    }

    [Fact]
    public void Odd_placements_chunk_is_kept_raw_and_still_round_trips()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        // Placements payload starts after magic+version (4), grid chunk (8+4), chunk header (8): bump the count.
        int countAt = 4 + 12 + 8;
        Assert.Equal(2u, BitConverter.ToUInt32(bytes, countAt));
        bytes[countAt] = 3;
        var parsed = RfcReader.Parse(bytes);
        Assert.Empty(parsed.Placements);
        Assert.Contains(parsed.Chunks, c => c is RfcRawTopChunk { Type: RfcChunkTypes.Placements });
        Assert.Equal(bytes, RfcWriter.Write(parsed));
        Assert.Throws<InvalidDataException>(() => LevelScene.Import(parsed, Source, "x", FindEntry));
    }

    [Fact]
    public void Grid_round_trips_typed_and_odd_sizes_stay_raw()
    {
        var grid = new RfcGridChunk { Width = 4, Height = 2 };
        grid.WallSets.Add(Name16.From("GEWS_UWA02"));
        grid.FloorSets.Add(Name16.From("GEFS_UWA01"));
        grid.Walls = [0, 0x80000 | 0x0101, 0, 0, 0, 0, 0x20010007, 0];
        grid.Variants = [0, 1, 2, 3, 4, 5, 6, 7];
        grid.Sets = [0xF, 0x10, 0x0300, 0, 0, 0, 0x10, 0];
        var file = new RfcFile();
        file.Chunks.Add(grid);
        var bytes = RfcWriter.Write(file);
        Assert.Equal(4 + 8 + 4 + 16 + 4 + 16 + 16 + 3 * 4 * 8, bytes.Length);
        var back = RfcReader.Parse(bytes).Grid;
        Assert.NotNull(back);
        Assert.Equal(("GEWS_UWA02", "GEFS_UWA01", 4, 2, 600u), (back.WallSets[0].Text, back.FloorSets[0].Text, back.Width, back.Height, back.Marker));
        Assert.Equal(grid.Walls, back.Walls);
        Assert.Equal(grid.Sets, back.Sets);
        Assert.Equal(bytes, RfcWriter.Write(RfcReader.Parse(bytes)));
        // cell borders on multiples of 600 around the origin: column 0 of 4 spans −1200…−600
        Assert.Equal(new Vector2(-900, -300), back.CellCentre(0, 0));
        Assert.Equal(new Vector2(900, 300), back.CellCentre(3, 1));

        // one byte missing from the cell arrays: kept raw, still written back as it was
        var odd = new RfcFile();
        var payload = bytes.AsSpan(4 + 8).ToArray()[..^1];
        odd.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(RfcChunkTypes.LevelGrid, payload)));
        var oddBytes = RfcWriter.Write(odd);
        var parsed = RfcReader.Parse(oddBytes);
        Assert.Null(parsed.Grid);
        Assert.Equal(oddBytes, RfcWriter.Write(parsed));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(10, 20, 30)]
    [InlineData(-45, 135.6f, 12)]
    [InlineData(89.9f, -170, 5)]
    [InlineData(-30, 0, 179)]
    [InlineData(120, 0, 0)]
    public void Euler_YXZ_compose_and_decompose_agree(float x, float y, float z)
    {
        var scale = new Vector3(1.5f, 0.5f, 2f);
        var m = SceneTransform.Compose(new Vector3(1, 2, 3), new Vector3(x, y, z), scale);
        var (pos, rot, s) = SceneTransform.Decompose(m);
        Assert.Equal(new Vector3(1, 2, 3), pos);
        Assert.True(Vector3.Distance(scale, s) < 1e-4f, $"scale {s}");
        var again = SceneTransform.Compose(pos, rot, s);
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
                Assert.True(MathF.Abs(m[i, j] - again[i, j]) < 1e-4f, $"[{i},{j}] {m[i, j]} vs {again[i, j]} (rot {rot})");
        }
    }

    [Fact]
    public void Euler_order_is_YXZ()
    {
        // basis = Ry · Rx · Rz (column vectors). Yaw 90° turns +X to −Z; pitch then tips forward.
        var m = SceneTransform.Compose(Vector3.Zero, new Vector3(0, 90, 0), Vector3.One);
        var x = Vector3.Transform(Vector3.UnitX, m);
        Assert.True(Vector3.Distance(x, -Vector3.UnitZ) < 1e-6f, x.ToString());
        var m2 = SceneTransform.Compose(Vector3.Zero, new Vector3(90, 90, 0), Vector3.One);
        // Rx(90) takes +Z to −Y, Ry keeps −Y.
        var z = Vector3.Transform(Vector3.UnitZ, m2);
        Assert.True(Vector3.Distance(z, -Vector3.UnitY) < 1e-6f, z.ToString());
    }

    [Fact]
    public void Unchanged_import_exports_the_same_bytes()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        Assert.Equal("Resource.rpk/testlevel.rfc", scene.Level!.Source);
        Assert.Equal("Objlib.rpk/chair a", scene.Objects[0].Asset);
        Assert.Equal(bytes, LevelScene.Export(scene, bytes));
    }

    [Fact]
    public void Scene_file_keeps_placement_data()
    {
        using var dir = new TempDir();
        var bytes = RfcWriter.Write(SyntheticLevel());
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        var path = dir.Sub("level.scene.json");
        scene.Save(path, null);
        var text = File.ReadAllText(path);
        Assert.Contains("\"position\": [379.3, -0.9, 248.1]", text);
        var loaded = SceneDocument.Load(path);
        Assert.Equal(bytes, LevelScene.Export(loaded, bytes));
    }

    [Fact]
    public void Moved_object_keeps_its_stored_rotation_exactly()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        var chair = scene.Objects[0];
        var stored = chair.Game!.Matrix!;
        chair.PositionV = new Vector3(-379.3f, -0.9f, 248.1f);
        var placed = RfcReader.Parse(LevelScene.Export(scene, bytes)).Placements.First();
        Assert.Equal(stored[..9], placed.Matrix[..9]);
        Assert.Equal(new Vector3(-379.3f, -0.9f, 248.1f), placed.Position);
        // Turning it composes a new matrix from the editor numbers.
        chair.RotationV += new Vector3(0, 90, 0);
        placed = RfcReader.Parse(LevelScene.Export(scene, bytes)).Placements.First();
        Assert.NotEqual(stored[..9], placed.Matrix[..9]);
    }

    [Fact]
    public void New_objects_and_duplicates_are_written()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        var copy = scene.Objects[1].Clone();
        copy.PositionV += new Vector3(100, 0, 0);
        scene.Objects.Add(copy);
        scene.Objects.Add(new SceneObject { Name = "клетка", Asset = "Objlib.rpk/cage_human a", PositionV = new Vector3(5, 0, 6), RotationV = new Vector3(0, 30, 0) });
        var items = RfcReader.Parse(LevelScene.Export(scene, bytes)).Placements.ToList();
        Assert.Equal(4, items.Count);
        Assert.Equal(0x80000u, items[2].Flags);
        Assert.Single(items[2].SubChunks);
        Assert.Equal(new Vector3(110, 20, 30), items[2].Position);
        var cage = items[3];
        Assert.Equal("cage_human a", cage.Name.Text);
        Assert.Equal(0u, cage.Flags);
        Assert.Empty(cage.SubChunks);
        Assert.Equal(new Vector3(5, 0, 6), cage.Position);
        Assert.True(MathF.Abs(cage.Matrix[0] - MathF.Cos(MathF.PI / 6)) < 1e-6f);
    }

    [Fact]
    public void Broken_matrix_is_written_back_bit_for_bit_also_after_saving_the_scene()
    {
        // like brick 4463 of exanima08: all nine rotation numbers are NaN (0x7FC00000) in the game's file
        var level = SyntheticLevel();
        var nan = BitConverter.UInt32BitsToSingle(0x7FC00000);
        var brick = new RfcPlacement
        {
            Name = Name16.From("brick ub06 a16"),
            Matrix = [nan, nan, nan, nan, nan, nan, nan, nan, nan, 5930.5f, 114.25f, -7480.75f],
        };
        level.Chunks.OfType<RfcPlacementsChunk>().Single().Items.Add(brick);
        var bytes = RfcWriter.Write(level);
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        var o = scene.Objects[^1];
        Assert.Equal((new Vector3(5930.5f, 114.25f, -7480.75f), Vector3.Zero, Vector3.One), (o.PositionV, o.RotationV, o.ScaleV));
        Assert.Equal(bytes, LevelScene.Export(scene, bytes));

        var dir = Path.Combine(Path.GetTempPath(), "eck-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "brick.scene.json");
            scene.Save(path, null);
            Assert.Contains("\"0x7FC00000\"", File.ReadAllText(path));
            var loaded = SceneDocument.Load(path);
            Assert.Equal(bytes, LevelScene.Export(loaded, bytes));
            // moved: the stored rotation numbers stay as they were, only the position changes
            loaded.Objects[^1].PositionV = new Vector3(1, 2, 3);
            var moved = RfcReader.Parse(LevelScene.Export(loaded, bytes)).Placements.Last();
            Assert.Equal(0x7FC00000u, BitConverter.SingleToUInt32Bits(moved.Matrix[0]));
            Assert.Equal(new Vector3(1, 2, 3), moved.Position);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Export_refuses_objects_outside_Objlib()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var scene = LevelScene.Import(RfcReader.Parse(bytes), Source, "Тест", FindEntry);
        scene.Objects.Add(new SceneObject { Name = "полка", Asset = "Objects.rpk/apothshelf01" });
        var ex = Assert.Throws<InvalidDataException>(() => LevelScene.Export(scene, bytes));
        Assert.Contains("apothshelf01", ex.Message);
    }

    [Fact]
    public void Format1_scene_upgrade_keeps_objects_where_they_were()
    {
        // Model stored 50 units up and 20 to the side of its origin, like the game's authoring offsets.
        var rfc = Synth.Cube(offset: new Vector3(20, 50, 0));
        var o = new SceneObject { Asset = "Objlib.rpk/cube", PositionV = new Vector3(100, 0, 40), RotationV = new Vector3(0, 30, 0), ScaleV = new Vector3(2, 2, 2) };
        var corner = new Vector3(21, 51, 1); // file-space vertex (+1,+1,+1 corner)
        var model = ModelBuilder.Build(rfc);
        var pivot = new Vector3(model.Center.X, model.BoundsMin.Y, model.Center.Z);
        var before = Vector3.Transform(corner - pivot, SceneTransform.Compose(Vector3.Zero, o.RotationV, o.ScaleV)) + o.PositionV;
        var scene = new SceneDocument { Format = 1, Objects = { o } };
        Assert.Equal(0, SceneUpgrade.ToCurrent(scene, _ => rfc));
        Assert.Equal(SceneDocument.CurrentFormat, scene.Format);
        var after = Vector3.Transform(new Vector3(1, 1, 1), o.ToMatrix()); // same vertex in object space
        Assert.True(Vector3.Distance(before, after) < 1e-3f, $"{before} → {after}");
    }

    [SkippableFact]
    public void Real_levels_parse_typed_and_import_export_byte_exact()
    {
        using var game = GameData.Open(RealGame.Require());
        var objlib = game.Package("Objlib.rpk").Entries.ToDictionary(e => e.Name, e => e.Name, StringComparer.OrdinalIgnoreCase);
        int levels = 0, records = 0, grids = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var data = game.Read(path);
            var rfc = RfcReader.Parse(data);
            Assert.DoesNotContain(rfc.Chunks, c => c is RfcRawTopChunk { Type: RfcChunkTypes.Placements or RfcChunkTypes.LevelGrid });
            Assert.Equal(data, RfcWriter.Write(rfc));
            if (rfc.Grid is { } g)
            {
                grids++;
                Assert.Equal((0u, 600u), (g.Reserved, g.Marker));
                Assert.True(g.Width % 2 == 0 && g.Height % 2 == 0, $"{path}: {g.Width}×{g.Height}");
            }
            var scene = LevelScene.Import(rfc, path, path.Entry, n => objlib.GetValueOrDefault(n));
            Assert.Equal(data, LevelScene.Export(scene, data));
            levels++;
            records += scene.Objects.Count;
        }
        Assert.True(levels >= 20, $"уровней {levels}");
        Assert.Equal(levels, grids);
        Assert.True(records > 10000, $"объектов {records}");
    }
}
