using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Half walls, special pieces and doors in doorways under the grid brush (0.9.8).</summary>
public sealed class GridPiecesTests(ITestOutputHelper output)
{
    private const int W = StoryStart.GridWidth, H = StoryStart.GridHeight;
    private const int C0 = StartRoomLevel.FirstColumn, R0 = StartRoomLevel.FirstRow;

    /// <summary>The start room's set with half walls 0 and 2 and special pieces: corner cuts 0 and 1, a corridor, a dead end, arches 6 and 8 (no 7, no 9).</summary>
    private static GridSetPieces? Pieces(string name) =>
        name.Equals(StartRoomLevel.WallSet, StringComparison.OrdinalIgnoreCase)
            ? new GridSetPieces([0, 1, 2], [1], [], [2],
                [new(3, 0, "+TCD00."), new(3, 1, "+TCR01."), new(4, 0, "+TPP02."), new(5, 0, "+TNS03."), new(6, 0, "+TAW04."), new(8, 0, "+TAL05.")])
            : null;

    private static RfcGridChunk Room() =>
        RoomGrid.Place(W, H, C0, R0, 3, 3, StartRoomLevel.WallSet, StartRoomLevel.FloorSet, seed: 7, wallVariants: 1);

    private static uint Kind(GridState s, int c, int r, int side) => (s.Walls[r * W + c] >> (4 * side)) & 0xF;

    /// <summary>Every corner of every built cell follows the rule with half walls (no pillars here).</summary>
    private static void AssertCorners(GridState s)
    {
        bool Built(int c, int r) => c >= 0 && r >= 0 && c < W && r < H && (s.Walls[r * W + c] & GridBrush.Built) != 0;
        uint K(int c, int r, int side) => Built(c, r) ? Kind(s, c, r, side) : 0;
        for (int r = 0; r < H; r++)
        {
            for (int c = 0; c < W; c++)
            {
                if (!Built(c, r))
                    continue;
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    var (ac, ar) = RoomGrid.Neighbour(c, r, i);
                    var (bc, br) = RoomGrid.Neighbour(c, r, j);
                    uint want = GridBrush.CornerWithHalves(K(c, r, i), K(c, r, j), K(ac, ar, j), K(bc, br, i));
                    uint now = (s.Walls[r * W + c] >> (16 + 4 * i)) & 7;
                    Assert.True(want == now, $"клетка ({c}, {r}), угол {i}: {now}, по правилу {want}");
                }
            }
        }
    }

    [Fact]
    public void Half_walls_go_into_both_cells_mirrored_and_come_off_to_the_byte()
    {
        var room = Room();
        var start = GridState.Of(room);
        var brush = new GridBrush(room, Pieces, Pieces);
        // side 3 (+X) of the left middle cell: the piece's −x turned to side 3 is −z of the level (its left end)
        int c = C0, r = R0 + 1;
        var centre = room.CellCentre(c, r);
        Assert.Equal(1, GridBrush.EndAt(room, c, r, 3, new Vector3(centre.X + 280, 0, centre.Y - 200)));
        Assert.Equal(2, GridBrush.EndAt(room, c, r, 3, new Vector3(centre.X + 280, 0, centre.Y + 200)));
        Assert.Equal(1, GridBrush.EndAt(room, c, r, 0, new Vector3(centre.X - 200, 0, centre.Y - 280)));
        Assert.Equal(1, GridBrush.EndAt(room, c, r, 1, new Vector3(centre.X - 280, 0, centre.Y + 200)));

        Assert.True(brush.Stub(c, r, 3, 1, on: true));
        var s = brush.State;
        Assert.Equal(1u, Kind(s, c, r, 3));
        Assert.Equal(2u, Kind(s, c + 1, r, 1));                   // the same piece seen from the other cell: its right one
        Assert.Equal(2u, (s.Variants[r * W + c] >> 12) & 0xF);    // the set's half-wall variant
        AssertCorners(s);
        Assert.True(brush.Stub(c, r, 3, 2, on: true));            // both pieces: a wide opening between them
        Assert.Equal(3u, Kind(brush.State, c, r, 3));
        Assert.Equal(3u, Kind(brush.State, c + 1, r, 1));
        Assert.False(brush.Stub(c, r, 3, 2, on: true));
        AssertCorners(brush.State);
        Assert.True(brush.Stub(c, r, 3, 1, on: false));
        Assert.True(brush.Stub(c, r, 3, 2, on: false));
        Assert.True(brush.State.SameAs(start), "простенки поставлены и убраны — сетка та же до байта");

        // toward the void: no half wall (it would leave a hole); out of a wall between cells: the other piece stays
        Assert.False(brush.Stub(c, r, 1, 1, on: true));
        Assert.True(brush.SetSide(c, r, 3, GridSide.Wall));
        Assert.True(brush.Stub(c, r, 3, 1, on: false));
        Assert.Equal(2u, Kind(brush.State, c, r, 3));
        Assert.Equal(1u, Kind(brush.State, c + 1, r, 1));
        Assert.False(brush.Stub(c, r, 3, 2, on: true));                 // the right piece is there already
        AssertCorners(brush.State);
    }

    [Fact]
    public void Special_pieces_go_where_the_sides_fit_and_leave_when_a_side_changes()
    {
        var room = Room();
        var brush = new GridBrush(room, Pieces, Pieces);
        var near = (int c, int r, float dx, float dz) => room.CellCentre(c, r) + new Vector2(dx, dz);
        uint Sets(int c, int r) => brush.State.Sets[r * W + c];

        // the room's corner cells: walls on two sides meeting at a corner
        Assert.True(brush.PutSpecial(C0, R0, GridBrush.CornerCut, 1, near(C0, R0, -250, -250), out var why), why);
        Assert.Equal((3u, 0u, 1u), ((Sets(C0, R0) >> 16) & 0x1F, (Sets(C0, R0) >> 21) & 3, (Sets(C0, R0) >> 23) & 0x1F));
        Assert.True(brush.PutSpecial(C0 + 2, R0, GridBrush.CornerCut, 0, near(C0 + 2, R0, 250, -250), out why), why);
        Assert.Equal((3, 0), (brush.SpecialAt(C0 + 2, R0), brush.SpecialPlace(C0 + 2, R0).Number));
        Assert.Equal(3, brush.SpecialPlace(C0 + 2, R0).Turn);      // corner 3: between side 3 (+X) and side 0
        Assert.False(brush.PutSpecial(C0 + 2, R0, GridBrush.CornerCut, 0, near(C0 + 2, R0, 250, -250), out why));
        Assert.Null(why);                                          // there already
        Assert.Equal(room.Walls, brush.State.Walls);               // sides and corners as they were: only the sets field

        // the middle of the room: no corner to cut, no corridor
        Assert.False(brush.PutSpecial(C0 + 1, R0 + 1, GridBrush.CornerCut, 0, near(C0 + 1, R0 + 1, 0, 0), out why));
        Assert.Contains("угол комнаты", why);
        Assert.False(brush.PutSpecial(C0 + 1, R0, GridBrush.Corridor, 0, near(C0 + 1, R0, 0, 0), out why));

        // a dead end: walls on three sides
        Assert.True(brush.SetSide(C0 + 1, R0, 1, GridSide.Wall));
        Assert.True(brush.SetSide(C0 + 1, R0, 3, GridSide.Wall));
        Assert.Equal(0, brush.SpecialAt(C0, R0));                  // its side changed: the corner cut is gone
        Assert.Equal(0, brush.SpecialAt(C0 + 2, R0));
        Assert.Equal(2, brush.SpecialsUndone);
        Assert.True(brush.PutSpecial(C0 + 1, R0, GridBrush.DeadEnd, 0, near(C0 + 1, R0, 0, 0), out why), why);
        Assert.Equal(3, brush.SpecialPlace(C0 + 1, R0).Turn);      // piece sides 0, 1, 2 = cell sides 3, 0, 1

        // a big arch over a doorway: walls on both sides — type 7, which this set lacks; one side open — type 8
        Assert.True(brush.SetSide(C0 + 1, R0, 0, GridSide.Doorway));
        Assert.Equal(0, brush.SpecialAt(C0 + 1, R0));
        Assert.False(brush.PutSpecial(C0 + 1, R0, GridBrush.Arch, 0, near(C0 + 1, R0, 0, -250), out why));
        Assert.Contains("арки между стенами", why);
        Assert.True(brush.SetSide(C0 + 1, R0, 3, GridSide.Open));
        Assert.True(brush.PutSpecial(C0 + 1, R0, GridBrush.Arch, 0, near(C0 + 1, R0, 0, -250), out why), why);
        Assert.Equal((8, 0), (brush.SpecialAt(C0 + 1, R0), brush.SpecialPlace(C0 + 1, R0).Turn));
        Assert.True(brush.ClearSpecial(C0 + 1, R0));
        Assert.False(brush.ClearSpecial(C0 + 1, R0));
        AssertCorners(brush.State);
    }

    [SkippableFact]
    public void The_game_builds_the_pieces_where_the_brush_put_them_and_doors_stand_in_doorways()
    {
        using var game = GameData.Open(RealGame.Require());
        RfcFile? Load(string name)
        {
            var path = new AssetPath("Resource.rpk", name.ToLowerInvariant() + ".rfc");
            return game.FindEntry(path) == null ? null : RfcReader.Parse(game.Read(path));
        }
        GridSetPieces? Set(string name) =>
            Load(name) is { } f ? name.StartsWith("GEWS", StringComparison.OrdinalIgnoreCase) ? LevelGridBuilder.WallPieces(name, f) : LevelGridBuilder.FloorPieces(name, f) : null;

        var ubb = Set("GEWS_UBB01")!;
        output.WriteLine($"GEWS_UBB01: простенки [{string.Join(", ", ubb.Halves)}], особые куски {ubb.Specials.Count}: " +
                         string.Join(", ", ubb.Specials.Take(12).Select(p => $"{p.Type}/{p.Number} {p.Name}")));
        Assert.NotEmpty(ubb.Halves);
        Assert.All(new[] { 3, 5, 6, 7, 8, 9 }, t => Assert.Contains(ubb.Specials, p => p.Type == t));
        Assert.All(ubb.Specials, p => Assert.StartsWith("+T", p.Name));
        Assert.Empty(Set("GEWS_UWA02")!.Specials);

        var room = RoomGrid.Place(W, H, C0, R0, 3, 3, "GEWS_UBB01", "GEFS_UB06A1", seed: 7, wallVariants: 1);
        var brush = new GridBrush(room, Set, Set);
        int c = C0, r = R0 + 1;
        var centre = room.CellCentre(c, r);
        var click = new Vector3(centre.X + 290, 0, centre.Y + 220);   // by the left end of side 3
        int end = GridBrush.EndAt(room, c, r, 3, click);
        Assert.True(brush.Stub(c, r, 3, end, on: true));
        Assert.True(brush.PutSpecial(C0 + 2, R0 + 2, GridBrush.CornerCut, 0, room.CellCentre(C0 + 2, R0 + 2) + new Vector2(250, 250), out var why), why);
        brush.State.Put(room);
        var built = new LevelGridBuilder(room, Load).Build();
        // the half wall: the left piece in this cell, the right one in the next, both by the clicked end
        var halves = built.Meshes.Where(m => m.Kind == GridPieceKind.Wall && built.NodeName(m) is var n && (n.StartsWith("+WL") || n.StartsWith("+WR"))).ToList();
        Assert.Equal(2, halves.Count);
        foreach (var m in halves)
        {
            var at = Vector3.Transform(new Vector3(-110, 0, -260), m.World); // the middle of the left piece as modelled
            if (built.NodeName(m).StartsWith("+WR"))
                at = Vector3.Transform(new Vector3(110, 0, -260), m.World);
            output.WriteLine($"{built.NodeName(m)} в клетке ({m.Column}, {m.Row}): середина ({at.X:F0}, {at.Z:F0}), щелчок ({click.X:F0}, {click.Z:F0})");
            Assert.True(Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(click.X, click.Z)) < 150, built.NodeName(m));
        }
        Assert.Equal(1, built.SpecialCells);
        Assert.Contains(built.Meshes, m => m.Kind == GridPieceKind.Special && built.NodeName(m).StartsWith("+TC"));

        // doors of exanima01 at the centre of a cell face a doorway
        var level = RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "exanima01.rfc")));
        var globals = LevelObjects.Globals.Load(game);
        var doors = LevelObjects.Read(level, globals).Where(o => o.Category == LevelObjectKind.Door).ToList();
        var grid = level.Grid!;
        int placed = 0, inDoorway = 0, inWall = 0;
        foreach (var d in doors)
        {
            if (GridBrush.DoorwayOf(grid, d.Matrix) is not var (dc, dr, ds))
                continue;
            placed++;
            uint kind = (grid.Walls[dr * grid.Width + dc] >> (4 * ds)) & 0xF;
            if (kind == 0xB)
                inDoorway++;
            else if (kind == 7)
                inWall++;
            if (kind != 0xB)
                output.WriteLine($"  {d.Name} в клетке ({dc}, {dr}) смотрит на сторону {ds} вида {kind:X}, особая клетка {(grid.Sets[dr * grid.Width + dc] >> 16) & 0x1F}");
        }
        // the rest are set into walls on purpose (latrine cubicles, pit doors): the brush leaves those alone
        output.WriteLine($"exanima01: дверей {doors.Count}, в центре клетки на четверть оборота {placed}, из них к проёму {inDoorway}, в стену {inWall}");
        Assert.True(placed >= 20);
        Assert.True(inDoorway >= placed * 9 / 10, $"{inDoorway} из {placed}");
        Assert.Equal(placed, inDoorway + inWall);
    }
}
