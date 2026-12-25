using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Models;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

public sealed class TestFacilityTests(ITestOutputHelper output)
{
    [Fact]
    public void Plan_joins_rooms_by_doorways_written_on_both_sides()
    {
        GridRoom[] rooms = [new("A", 2, 2, 2, 2), new("B", 4, 2, 2, 2)];
        var grid = RoomGrid.Plan(8, 6, rooms, [new GridDoorway(3, 3, 3, 1)], "GEWS_UWA01", "GEFS_UWA01");
        uint Side(int c, int r, int s) => (grid.Walls[r * 8 + c] >> (4 * s)) & 0xF;
        uint Variant(int c, int r, int s) => (grid.Variants[r * 8 + c] >> (4 * s)) & 0xF;
        uint Corner(int c, int r, int k) => (grid.Walls[r * 8 + c] >> (16 + 4 * k)) & 7;

        // the doorway: kind 0xB and the piece variant in both cells
        Assert.Equal((0xBu, 0xBu), (Side(3, 3, 3), Side(4, 3, 1)));
        Assert.Equal((1u, 1u), (Variant(3, 3, 3), Variant(4, 3, 1)));
        // the rest of the wall between the rooms: a wall in both cells
        Assert.Equal((7u, 7u), (Side(3, 2, 3), Side(4, 2, 1)));
        // inside a room the sides are open, at its edge they are walls
        Assert.Equal((0u, 0u, 0u), (Side(2, 2, 3), Side(3, 2, 1), Side(2, 2, 2)));
        Assert.Equal((7u, 7u), (Side(2, 2, 0), Side(2, 2, 1)));
        // corners of cell (3,3) — wall on side 2, doorway on side 3: CR before the wall, CI between them, CL after the doorway
        Assert.Equal((2u, 3u, 1u), (Corner(3, 3, 1), Corner(3, 3, 2), Corner(3, 3, 3)));
        Assert.True((grid.Walls[2 * 8 + 2] & RoomGrid.Built) != 0);
        // cells outside the rooms are empty
        Assert.Equal((0u, 0xFFu), (grid.Walls[0], grid.Sets[0]));

        Assert.Throws<ArgumentException>(() => RoomGrid.Plan(8, 6, [new("A", 2, 2, 2, 2), new("B", 3, 2, 2, 2)], [], "W", "F"));
        Assert.Throws<ArgumentException>(() => RoomGrid.Plan(8, 6, rooms, [new GridDoorway(2, 2, 3)], "W", "F"));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoomGrid.Plan(8, 6, [new("A", 0, 2, 2, 2)], [], "W", "F"));
    }

    [Fact]
    public void Quarter_turns_and_sides_agree()
    {
        for (int s = 0; s < 4; s++)
        {
            Assert.Equal(s, TestFacilityLevel.SideOf(TestFacilityLevel.Quarter(s)));
            // a piece made for side 0 (its edge at −Z) turned by s quarter turns lies on side s
            var edge = Vector3.Transform(new Vector3(0, 0, -300), TestFacilityLevel.Quarter(s));
            Assert.True(Vector3.Distance(edge, TestFacilityLevel.Outward(s) * 300) < 1e-3f);
        }
    }

    [Fact]
    public void Poses_move_with_their_object_nested_ones_too()
    {
        // 0x3DE0ECAC {node[16]; u32; m[12]} with a nested pose
        static byte[] Pose(Vector3 at, byte[]? nested = null)
        {
            var w = new Eck.Core.IO.ByteWriter();
            w.Bytes(new byte[16]);
            w.U32(0);
            foreach (var f in RfcMatrix.FromMatrix(Matrix4x4.CreateTranslation(at)))
                w.F32(f);
            if (nested != null)
            {
                w.U32(TestFacilityLevel.PoseChunk);
                w.U32((uint)nested.Length);
                w.Bytes(nested);
            }
            return w.ToArray();
        }
        var chunk = new RfcRawChunk(TestFacilityLevel.PoseChunk, Pose(new Vector3(10, 0, 0), Pose(new Vector3(20, 0, 0))));
        var move = TestFacilityLevel.Quarter(1) * Matrix4x4.CreateTranslation(100, 0, 0);
        var moved = TestFacilityLevel.MovePoses([chunk], move).Single().Data;
        Vector3 At(byte[] d, int pose) => new(BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(pose + 20 + 36)),
            BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(pose + 20 + 40)), BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(pose + 20 + 44)));
        Assert.True(Vector3.Distance(At(moved, 0), Vector3.Transform(new Vector3(10, 0, 0), move)) < 1e-3f);
        Assert.True(Vector3.Distance(At(moved, 68 + 8), Vector3.Transform(new Vector3(20, 0, 0), move)) < 1e-3f);
        Assert.Equal(10f, At(chunk.Data, 0).X); // the source is left as it was
    }

    [SkippableFact]
    public void Facility_builds_from_the_game_and_reads_back()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var facility = TestFacilityLevel.Build(game, globals);
        foreach (var n in facility.Notes)
            output.WriteLine("NOTE " + n);
        foreach (var p in facility.Plan)
            output.WriteLine($"PLAN {p.Zone} {p.Kind}: {p.What} @ {p.Position}");
        Assert.Empty(facility.Notes);

        var bytes = facility.Write();
        var back = RfcReader.Parse(bytes);
        Assert.Equal(bytes, RfcWriter.Write(back));
        var grid = back.Grid!;
        Assert.Equal((StoryStart.GridWidth, StoryStart.GridHeight), (grid.Width, grid.Height));
        foreach (var d in TestFacilityLevel.Doorways)
        {
            var (nc, nr) = RoomGrid.Neighbour(d.Column, d.Row, d.Side);
            Assert.Equal(0xBu, (grid.Walls[d.Row * grid.Width + d.Column] >> (4 * d.Side)) & 0xF);
            Assert.Equal(0xBu, (grid.Walls[nr * grid.Width + nc] >> (4 * ((d.Side + 2) % 4))) & 0xF);
        }

        // every object's template is there: the level's own (bit 31) or objdb.rdb's
        var db = back.ObjectDb!;
        var templates = RdbDatabase.Parse(db.Templates!);
        foreach (var i in db.Instances)
            Assert.True(i.UsesLevelTemplate ? templates.Contains(i.TemplateId) : globals.Database.Contains(i.TemplateId), i.ToString());
        // the portcullis and its lever still point at each other, the locked door at its key
        uint Ref(uint id, uint part, int at) => BinaryPrimitives.ReadUInt32LittleEndian(templates.Part(id, part)!.AsSpan(at)) & 0x3FFFFFFF;
        Assert.Equal(TestFacilityLevel.LeverTemplate, Ref(TestFacilityLevel.PortcullisTemplate, RdbPart.Door, 4));
        Assert.Equal(TestFacilityLevel.PortcullisTemplate, Ref(TestFacilityLevel.LeverTemplate, RdbPart.Operative, 8));
        Assert.Equal(TestFacilityLevel.KeyTemplate, Ref(TestFacilityLevel.LockedDoorTemplate, RdbPart.Door, 4));
        foreach (uint t in new[] { TestFacilityLevel.PortcullisTemplate, TestFacilityLevel.LeverTemplate, TestFacilityLevel.LockedDoorTemplate,
                     TestFacilityLevel.KeyTemplate, TestFacilityLevel.ChestTemplate, TestFacilityLevel.CheckpointTemplate, TestFacilityLevel.MemoryTemplate })
            Assert.Single(db.Instances, i => i.UsesLevelTemplate && i.TemplateId == t);
        // the gate starts locked, so the lever's first pull opens it; the locked door is locked too
        Assert.Equal(TestFacilityLevel.GateLocked, db.Instances.Single(i => i.UsesLevelTemplate && i.TemplateId == TestFacilityLevel.PortcullisTemplate).Variant & 1);
        Assert.Equal(1u, db.Instances.Single(i => i.UsesLevelTemplate && i.TemplateId == TestFacilityLevel.LockedDoorTemplate).Variant & 1);
        // and goes by itself: the motor, shut by the end of the signal; the lever's handle stands «off», up
        Assert.Equal(DoorPart.Motor | DoorPart.ShutsOnEnd, DoorPart.Flags(templates.Part(TestFacilityLevel.PortcullisTemplate, RdbPart.Door)!) & (DoorPart.Motor | DoorPart.ShutsOnEnd));
        var lever = db.Instances.Single(i => i.UsesLevelTemplate && i.TemplateId == TestFacilityLevel.LeverTemplate);
        Assert.True(LeverHandle.IsUp(game.ReadModel(game.ItemModelPath(templates.Model(TestFacilityLevel.LeverTemplate)!)), lever.LocalMatrix, lever.SubChunks));

        // everything stands in its zone, the start point in E
        foreach (var p in facility.Plan)
            Assert.True(TestFacilityLevel.ZoneAt(p.Position)?.Code == p.Zone, $"{p.What} @ {p.Position} не в зоне {p.Zone}");
        Assert.Equal("E", TestFacilityLevel.ZoneAt(StoryStart.Player)?.Code);

        // doors at the centre of their doorway's cell; the poses of their parts moved with them
        foreach (var i in db.Instances.Where(i => i.SubChunks.Any(c => c.Type == TestFacilityLevel.PoseChunk)))
        {
            foreach (var c in i.SubChunks.Where(c => c.Type == TestFacilityLevel.PoseChunk))
            {
                var d = c.Data;
                var pose = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(56)), BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(60)),
                    BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(64)));
                output.WriteLine($"POSE {i} part at {pose} ({Vector3.Distance(pose, i.Position):F0} from the object)");
                Assert.True(Vector3.Distance(pose, i.Position) < 400, $"{i}: часть осталась на старом месте {pose}");
            }
        }

        var creatures = LevelCreatures.Read(back);
        Assert.Equal(4, creatures.Count);
        Assert.All(creatures, c => Assert.Equal("B", TestFacilityLevel.ZoneAt(c.Position)?.Code));
        Assert.Equal(new[] { "Zombie01", "zombie02", "zombie03", "zombie04" }, creatures.Select(c => c.Name));
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32LittleEndian(back.Chunks.OfType<RfcRawTopChunk>().Single(c => c.Type == LevelCreatures.Chunk).Chunk.Data));

        var objects = LevelObjects.Read(back, globals);
        output.WriteLine("OBJECTS " + string.Join(", ", objects.GroupBy(o => o.Category).Select(g => $"{g.Key} {g.Count()}")));
        Assert.Equal(2, objects.Count(o => o.Trigger != null));
        Assert.All(objects.Where(o => o.Trigger == null), o => Assert.True(o.HasModel, o.Name));
        var lights = back.Nodes.Count(n => n.ChunkType == RfcChunkTypes.NodeLight);
        output.WriteLine($"LIGHTS {lights}: " + string.Join("; ", back.Nodes.Select(n => LevelLight.TryRead(n)).OfType<LevelLight>()
            .Select(l => $"{l.Position} colour {l.Color} x{l.Intensity:F2} range {l.Range:F0}")));
        Assert.Equal(5, lights);
        Assert.Equal(23, back.Placements.Count(p => p.Name.Text == StartRoomLevel.HolderName));

        var without = TestFacilityLevel.Build(game, globals, new TestFacilityOptions(Creatures: false, Lights: false));
        Assert.Empty(LevelCreatures.Read(without.Level));
        Assert.Empty(without.Level.Nodes);
    }

    /// <summary>The wall faces the torch holders hang on: plain walls and doorway pieces of GEWS_UWA01, measured on the geometry.</summary>
    [SkippableFact]
    public void Holders_hang_on_the_wall_faces()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var facility = TestFacilityLevel.Build(game, globals, new TestFacilityOptions(Creatures: false, Lights: false));
        RfcFile? Load(string name)
        {
            var path = new AssetPath("Resource.rpk", name + ".rfc");
            return game.FindEntry(path) == null ? null : RfcReader.Parse(game.Read(path));
        }
        var builder = new LevelGridBuilder(facility.Grid, Load).Build();
        var models = new Dictionary<string, ModelData>();
        // insets of the faces (distance from the cell border into the cell) at the holder's height, by vertex count
        List<(float Inset, int Count)> Faces(int column, int row, int side, GridPieceKind kind)
        {
            var centre = TestFacilityLevel.Centre(column, row);
            var border = centre + TestFacilityLevel.Outward(side) * 300;
            var insets = new List<float>();
            foreach (var m in builder.Meshes.Where(m => m.Row == row && m.Column == column && m.Kind == kind && !m.Helper))
            {
                if (!models.TryGetValue(m.Set, out var model))
                    models[m.Set] = model = ModelBuilder.Build(builder.SetFileOf(m.Set)!);
                foreach (var part in model.Parts.Where(p => p.Node == m.Node))
                {
                    foreach (var p in part.Surfaces.SelectMany(s => s.Positions))
                    {
                        var w = Vector3.Transform(p, m.World);
                        // only the side's own piece: near the border, at holder height
                        if (w.Y < 120 || w.Y > 280 || Vector3.Dot(w - border, -TestFacilityLevel.Outward(side)) > 250)
                            continue;
                        insets.Add(Vector3.Dot(w - border, -TestFacilityLevel.Outward(side)));
                    }
                }
            }
            return insets.GroupBy(i => MathF.Round(i)).OrderByDescending(g => g.Count()).Take(6).Select(g => (g.Key, g.Count())).ToList();
        }
        var wall = Faces(24, 19, 0, GridPieceKind.Wall);            // arena, north wall (plain)
        var doorway = Faces(25, 28, 2, GridPieceKind.Door);         // hall, the doorway to C (piece 1, where the lever hangs)
        var arch = Faces(27, 26, 3, GridPieceKind.Door);            // hall, the doorway to E (piece 0)
        output.WriteLine("WALL " + string.Join(" ", wall.Select(f => $"{f.Inset}x{f.Count}")));
        output.WriteLine("DOORWAY1 " + string.Join(" ", doorway.Select(f => $"{f.Inset}x{f.Count}")));
        output.WriteLine("DOORWAY0 " + string.Join(" ", arch.Select(f => $"{f.Inset}x{f.Count}")));
        Assert.NotEmpty(wall);
        // the most common inset of each piece is its face; the holder hangs just in front of it
        Assert.Equal(TestFacilityLevel.WallFaceInset, wall[0].Inset);
        Assert.Equal(TestFacilityLevel.WallFaceInset, doorway[0].Inset);
        Assert.Equal(TestFacilityLevel.WallFaceInset, arch[0].Inset);
        var holders = facility.Level.Placements.Where(p => p.Name.Text == StartRoomLevel.HolderName).ToList();
        foreach (var h in holders)
        {
            var at = h.LocalMatrix.Translation;
            var zone = TestFacilityLevel.ZoneAt(at)!.Room;
            // distance to the nearest border of its cell
            float cx = at.X / 600f + 16, cz = at.Z / 600f + 20;
            float inset = MathF.Min(MathF.Min(cx - MathF.Floor(cx), MathF.Ceiling(cx) - cx), MathF.Min(cz - MathF.Floor(cz), MathF.Ceiling(cz) - cz)) * 600;
            Assert.InRange(inset - TestFacilityLevel.WallFaceInset, 0f, 3f);
        }
        output.WriteLine($"HOLDERS {holders.Count} at {TestFacilityLevel.WallFaceInset}+");
    }
}
