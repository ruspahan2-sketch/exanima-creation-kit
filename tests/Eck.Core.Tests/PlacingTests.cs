using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit;

namespace Eck.Core.Tests;

/// <summary>Things that know their place (0.9.50): the plate in its hole of the floor, levers and holders on the walls, driven gates.</summary>
public class PlacingTests
{
    [SkippableFact]
    public void The_plates_of_the_first_level_lie_in_their_tiles_and_a_plain_cell_gets_one()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = RfcReader.Parse(game.Read(StoryStart.Level));
        var table = RdbDatabase.Parse(level.ObjectDb!.Templates!);
        var plates = level.ObjectDb.Instances.Where(i => i.UsesLevelTemplate && FloorPlates.Fits(table.Model(i.TemplateId))).ToList();
        Assert.Equal(2, plates.Count);
        Assert.All(plates, p => Assert.True(FloorPlates.In(level.Grid!, p.LocalMatrix), p.ToString()));

        // the start room: the same floor set, plain tiles
        var room = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)));
        var grid = room.Grid!;
        var at = StoryStart.Player + new Vector3(120, 0, 40);
        var cell = FloorPlates.Cell(grid, at);
        Assert.NotNull(cell);
        var place = FloorPlates.Place(grid, cell.Value);
        Assert.False(FloorPlates.In(grid, place));
        var before = GridState.Of(grid);
        room.SetGrid(FloorPlates.WithTile(grid, cell.Value), "плитка");
        Assert.True(FloorPlates.In(room.Grid!, place));
        Assert.False(FloorPlates.In(room.Grid!, place * Matrix4x4.CreateTranslation(10, 0, 0)));
        Assert.False(FloorPlates.In(room.Grid!, Matrix4x4.CreateRotationY(MathF.PI / 2) * place));
        room.Undo();
        Assert.True(before.SameAs(GridState.Of(room.Grid!)));
        // no floor out there
        Assert.Null(FloorPlates.Cell(grid, new Vector3(-9000, 0, -9000)));
    }

    [Fact]
    public void A_thing_on_a_wall_has_its_back_to_it()
    {
        // a lever, a shelf, a hook hang where they are put; a cupboard and a post stand on the floor before the wall
        var (leverMin, leverMax) = (new Vector3(-15, -28, -17), new Vector3(15, 28, 51));
        var (boxMin, boxMax) = (new Vector3(-40, 0, -30), new Vector3(40, 90, 30));
        var (postMin, postMax) = (new Vector3(-15, 0, -15), new Vector3(15, 322, 46));
        Assert.True(WallMount.MadeForWall(leverMin, leverMax));
        Assert.False(WallMount.Stands(leverMin, leverMax));
        Assert.False(WallMount.MadeForWall(boxMin, boxMax));
        Assert.True(WallMount.MadeForWall(postMin, postMax) && WallMount.Stands(postMin, postMax));

        var at = new Vector3(1000, 130, 400);
        foreach (var wall in new[] { Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX, Vector3.Normalize(new Vector3(1, 0, 1)) })
        {
            var lever = WallMount.Place(leverMin, leverMax, at, wall, 0);
            Assert.True(Vector3.Distance(at, lever.Translation) < 0.01f);
            Assert.True(Vector3.Distance(wall, Vector3.TransformNormal(Vector3.UnitZ, lever)) < 0.001f);
            Assert.Equal(1f, lever.GetDeterminant(), 0.001f);
            var box = WallMount.Place(boxMin, boxMax, at, wall, 5);
            // its back touches the wall, its foot — the floor
            Assert.Equal(0, Vector3.Dot(Vector3.Transform(new Vector3(0, 0, boxMin.Z), box) - at, wall), 0.01f);
            Assert.Equal(5, box.M42, 0.01f);
        }
    }

    [Fact]
    public void The_stones_of_a_wall_do_not_turn_what_hangs_on_it()
    {
        var grid = new RfcGridChunk { Width = 4, Height = 4, Walls = new uint[16], Variants = new uint[16], Sets = new uint[16] };
        Array.Fill(grid.Walls, 0x80000u);
        var c = grid.CellCentre(2, 1);
        // a stone of the wall on the −X side stands out by 6 cm, its face looks aside
        var hit = new Vector3(c.X - 225 + 6, 140, c.Y + 80);
        var (at, wall) = WallMount.OnGrid(grid, hit, Vector3.Normalize(new Vector3(0.8f, 0.2f, 0.5f)))!.Value;
        Assert.Equal(Vector3.UnitX, wall);
        Assert.Equal(new Vector3(c.X - 225, 140, c.Y + 80), at);
        // a pillar in the middle of the cell is no wall of the cell
        Assert.Null(WallMount.OnGrid(grid, new Vector3(c.X, 100, c.Y), Vector3.UnitX));
    }

    [SkippableFact]
    public void Everything_that_hangs_by_a_wall_in_the_first_level_looks_away_from_it()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var level = RfcReader.Parse(game.Read(StoryStart.Level));
        var table = RdbDatabase.Parse(level.ObjectDb!.Templates!);
        int levers = 0;
        foreach (var i in level.ObjectDb.Instances)
        {
            var db = i.UsesLevelTemplate ? table : globals.Database;
            if (db.Part(i.TemplateId, RdbPart.Operative) is not { Length: >= 16 } op || op[0] != 3 || op[1] == 6)
                continue;
            // the kit would put it where the game has it: from a point on the wall before it
            var wall = Vector3.TransformNormal(Vector3.UnitZ, i.LocalMatrix);
            if (WallMount.OnGrid(level.Grid!, i.Position + wall * 3, wall) is not var (at, away))
                continue;
            var place = WallMount.Place(new Vector3(-15, -28, -17), new Vector3(15, 28, 51), at, away, 0);
            Assert.True(Vector3.Distance(place.Translation, i.Position) < 8, $"{i}: {place.Translation}");
            Assert.True(Vector3.Dot(wall, away) > 0.99f, i.ToString());
            levers++;
        }
        Assert.True(levers >= 8, $"{levers}");
    }

    [Fact]
    public void A_driven_gate_has_the_motor_and_shuts_by_the_end_of_the_signal()
    {
        var part = new byte[20];
        BitConverter.TryWriteBytes(part, 0x204u);
        Assert.Equal(0x254u, DoorPart.Flags(DoorPart.Driven(part, slides: true)));
        Assert.Equal(0x214u, DoorPart.Flags(DoorPart.Driven(part, slides: false)));
    }
}
