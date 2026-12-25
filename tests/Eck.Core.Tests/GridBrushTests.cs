using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Painting the level grid (<see cref="GridBrush"/>) and its edit in <see cref="LevelDocument"/>.</summary>
public sealed class GridBrushTests(ITestOutputHelper output)
{
    private const int W = StoryStart.GridWidth, H = StoryStart.GridHeight;
    private const int C0 = StartRoomLevel.FirstColumn, R0 = StartRoomLevel.FirstRow; // 28, 25

    /// <summary>GEWS_UWA02 as the game has it: walls 0–2, only doorway 1.</summary>
    private static GridSetPieces? Uwa02(string name) =>
        name.Equals(StartRoomLevel.WallSet, StringComparison.OrdinalIgnoreCase) ? new GridSetPieces([0, 1, 2], [1], []) : null;

    private static RfcGridChunk Empty()
    {
        var g = new RfcGridChunk { Width = W, Height = H, Marker = 600 };
        g.WallSets.Add(Name16.From(StartRoomLevel.WallSet));
        g.FloorSets.Add(Name16.From(StartRoomLevel.FloorSet));
        g.Walls = new uint[W * H];
        g.Variants = new uint[W * H];
        g.Sets = Enumerable.Repeat(0xFFu, W * H).ToArray();
        return g;
    }

    private static RfcGridChunk StartRoom() =>
        RoomGrid.Place(W, H, C0, R0, 3, 3, StartRoomLevel.WallSet, StartRoomLevel.FloorSet, seed: 7, wallVariants: 1);

    /// <summary>Every corner of every built cell with plain sides follows the rule (pillars aside).</summary>
    private static void AssertCornersFollowTheRule(GridState s, int w, int h)
    {
        bool Built(int c, int r) => c >= 0 && r >= 0 && c < w && r < h && (s.Walls[r * w + c] & GridBrush.Built) != 0;
        uint K(int c, int r, int side) => Built(c, r) ? (s.Walls[r * w + c] >> (4 * side)) & 0xF : 0;
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                if (!Built(c, r))
                    continue;
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    var (ac, ar) = RoomGrid.Neighbour(c, r, i);
                    var (bc, br) = RoomGrid.Neighbour(c, r, j);
                    uint want = GridBrush.CornerOf(K(c, r, i), K(c, r, j), K(ac, ar, j), K(bc, br, i));
                    uint now = (s.Walls[r * w + c] >> (16 + 4 * i)) & 7;
                    Assert.True(want == now, $"клетка ({c}, {r}), угол {i}: {now}, по правилу {want}");
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Painting_a_rectangle_gives_the_codes_of_the_start_room(bool backwards)
    {
        var brush = new GridBrush(Empty(), Uwa02);
        var cells = Enumerable.Range(0, 9).Select(k => (C0 + k % 3, R0 + k / 3)).ToList();
        if (backwards)
            cells.Reverse();
        foreach (var (c, r) in cells)
            Assert.True(brush.Paint(c, r));
        var room = StartRoom();
        var s = brush.State;
        Assert.Equal(room.Walls, s.Walls);
        Assert.Equal(room.Variants, s.Variants);
        // sets: wall set 0, floor set 0; the tile is the brush's own pick (an empty level uses none: 0)
        Assert.Equal(room.Sets.Select(x => x & ~0xFF00u), s.Sets.Select(x => x & ~0xFF00u));
        Assert.False(brush.Paint(C0 + 1, R0 + 1)); // built already
        Assert.False(brush.Paint(0, 5));           // the outer frame
        Assert.False(brush.Paint(W - 1, 5));
    }

    [Fact]
    public void A_cell_added_to_a_room_joins_its_floor_with_outer_corners_at_the_notch()
    {
        var room = StartRoom();
        var brush = new GridBrush(room, Uwa02);
        Assert.True(brush.Paint(C0 - 1, R0 + 1)); // (27, 26), to the −X of the room's middle row
        var s = brush.State;
        uint A(int c, int r) => s.Walls[r * W + c];
        uint Side(int c, int r, int side) => (A(c, r) >> (4 * side)) & 0xF;
        uint Corner(int c, int r, int i) => (A(c, r) >> (16 + 4 * i)) & 7;
        // the new cell: walls on −Z, −X, +Z, open on +X into the room
        Assert.Equal([7u, 7u, 7u, 0u], Enumerable.Range(0, 4).Select(k => Side(C0 - 1, R0 + 1, k)));
        Assert.Equal([3u, 3u, 1u, 2u], Enumerable.Range(0, 4).Select(k => Corner(C0 - 1, R0 + 1, k)));
        // the room's cell behind it opens on −X; its two corners there are outer corners (the walls of the cells beside)
        Assert.Equal(0u, Side(C0, R0 + 1, 1));
        Assert.Equal(4u, Corner(C0, R0 + 1, 0));
        Assert.Equal(4u, Corner(C0, R0 + 1, 1));
        AssertCornersFollowTheRule(s, W, H);
        // a sample of the floor tile the room uses
        Assert.Contains((s.Sets[(R0 + 1) * W + C0 - 1] >> 8) & 0xFF, room.Sets.Where(x => x != 0xFF).Select(x => (x >> 8) & 0xFF));
        Assert.Equal(room.Sets[(R0 + 1) * W + C0] & 0xFF, s.Sets[(R0 + 1) * W + C0 - 1] & 0xFF);

        // erasing it brings back the room exactly
        Assert.True(brush.Erase(C0 - 1, R0 + 1));
        Assert.True(GridState.Of(room).SameAs(brush.State));
        Assert.False(brush.Changed);
        Assert.False(brush.Erase(C0 - 1, R0 + 1));
    }

    [Fact]
    public void Erasing_the_middle_of_a_room_walls_it_off()
    {
        var brush = new GridBrush(StartRoom(), Uwa02);
        Assert.True(brush.Erase(C0 + 1, R0 + 1));
        var s = brush.State;
        int mid = (R0 + 1) * W + C0 + 1;
        Assert.Equal(0u, s.Walls[mid]);
        Assert.Equal(0xFFu, s.Sets[mid]);
        // the four cells round it have a wall toward it
        for (int side = 0; side < 4; side++)
        {
            var (c, r) = RoomGrid.Neighbour(C0 + 1, R0 + 1, side);
            Assert.Equal(7u, (s.Walls[r * W + c] >> (4 * ((side + 2) & 3))) & 0xF);
        }
        AssertCornersFollowTheRule(s, W, H);
    }

    [Fact]
    public void Walls_and_doorways_between_cells_go_into_both_cells_and_back()
    {
        var room = StartRoom();
        var brush = new GridBrush(room, Uwa02);
        int a = (R0 + 1) * W + C0, b = (R0 + 1) * W + C0 + 1; // (28, 26) and (29, 26), side 3 of the first
        Assert.True(brush.SetSide(C0, R0 + 1, 3, GridSide.Doorway));
        var s = brush.State;
        Assert.Equal(0xBu, (s.Walls[a] >> 12) & 0xF);
        Assert.Equal(0xBu, (s.Walls[b] >> 4) & 0xF);
        // GEWS_UWA02 has no doorway 0: the brush takes its first, 1 (the start room's arch)
        Assert.Equal(1u, (s.Variants[a] >> 12) & 0xF);
        Assert.Equal(1u, (s.Variants[b] >> 4) & 0xF);
        AssertCornersFollowTheRule(s, W, H);
        Assert.False(brush.SetSide(C0, R0 + 1, 3, GridSide.Doorway));

        Assert.True(brush.SetSide(C0 + 1, R0 + 1, 1, GridSide.Wall)); // the same boundary from the other cell
        s = brush.State;
        Assert.Equal(7u, (s.Walls[a] >> 12) & 0xF);
        Assert.Equal(0u, (s.Variants[a] >> 12) & 0xF);
        AssertCornersFollowTheRule(s, W, H);

        Assert.True(brush.SetSide(C0, R0 + 1, 3, GridSide.Open));
        Assert.True(GridState.Of(room).SameAs(brush.State));
        // toward the void only a wall or a doorway
        Assert.False(brush.SetSide(C0, R0, 0, GridSide.Open));
        Assert.True(brush.SetSide(C0, R0, 0, GridSide.Doorway));
    }

    [Fact]
    public void Points_and_sides_of_the_grid()
    {
        var g = Empty();
        var centre = g.CellCentre(C0 + 1, R0 + 1);
        Assert.Equal((C0 + 1, R0 + 1), GridBrush.CellAt(g, new Vector3(centre.X, 0, centre.Y)));
        Assert.Equal((C0 + 1, R0 + 1, 3), GridBrush.EdgeAt(g, new Vector3(centre.X + 250, 0, centre.Y + 20)));
        Assert.Equal((C0 + 1, R0 + 1, 0), GridBrush.EdgeAt(g, new Vector3(centre.X + 20, 0, centre.Y - 280)));
        Assert.Null(GridBrush.CellAt(g, new Vector3(-W * 600, 0, 0)));
        var (from, to) = GridBrush.SideEnds(g, C0, R0, 2);
        // cell (28, 25) of a 32 × 40 grid: centre (7500, 3300); its +Z side runs from x 7200 to 7800 at z 3600
        Assert.Equal(new Vector2(7200, 3600), from);
        Assert.Equal(new Vector2(7800, 3600), to);
    }

    [Fact]
    public void A_stroke_is_one_edit_that_undoes_to_the_byte()
    {
        var level = new RfcFile();
        level.Chunks.Add(StartRoom());
        level.Chunks.Add(new RfcPlacementsChunk());
        var bytes = RfcWriter.Write(level);
        var doc = new LevelDocument(StoryStart.Level, bytes);
        var brush = new GridBrush(doc.Grid!, Uwa02);
        brush.Paint(C0 - 1, R0);
        brush.Paint(C0 - 1, R0 + 1);
        brush.SetSide(C0 - 1, R0, 1, GridSide.Doorway);
        var changes = new List<LevelChange>();
        doc.Changed += c => changes.AddRange(c);
        doc.SetGrid(brush.State, "Стены и пол: 2 клетки");
        Assert.Equal(1, doc.Edits);
        Assert.Same(doc.Grid, Assert.Single(changes).Record);
        Assert.True(doc.Dirty);
        var edited = doc.Write();
        Assert.False(edited.AsSpan().SequenceEqual(bytes));
        var again = RfcReader.Parse(edited).Grid!;
        Assert.True(brush.State.SameAs(GridState.Of(again)));
        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(bytes));
        doc.Redo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(edited));
        // the same state again is not an edit
        doc.SetGrid(brush.State, "ничего");
        Assert.Equal(1, doc.Edits);
    }

    /// <summary>The start room's sets and two more: walls 3 and 4, doorways 2 and 5; floor tiles 4 and 6.</summary>
    private static GridSetPieces? Pieces(string name) => name.ToUpperInvariant() switch
    {
        StartRoomLevel.WallSet => new GridSetPieces([0, 1, 2], [1], []),
        "GEWS_TEST" => new GridSetPieces([3, 4], [2, 5], []),
        "GEFS_TEST" => new GridSetPieces([], [], [4, 6]),
        _ => null,
    };

    [Fact]
    public void Given_sets_join_the_grid_list_and_repaint_built_cells_and_undo_to_the_byte()
    {
        var level = new RfcFile();
        level.Chunks.Add(StartRoom());
        level.Chunks.Add(new RfcPlacementsChunk());
        var bytes = RfcWriter.Write(level);
        var doc = new LevelDocument(StoryStart.Level, bytes);
        var brush = new GridBrush(doc.Grid!, Pieces, Pieces);
        Assert.True(brush.SetSide(C0, R0, 0, GridSide.Doorway)); // a doorway of the room's own set first
        int i = R0 * W + C0;
        Assert.Equal(1u, brush.State.Variants[i] & 0xF);
        Assert.False(brush.Repaint(C0, R0)); // no set given: nothing to repaint

        brush.WallSet = "GEWS_TEST";
        brush.FloorSet = "gefs_test"; // any case: the name is the file's
        Assert.True(brush.Paint(C0, R0));  // a built cell: repainted
        Assert.False(brush.Paint(C0, R0)); // it has those sets now
        var s = brush.State;
        Assert.Equal([StartRoomLevel.WallSet, "GEWS_TEST"], s.WallSets.Select(n => n.Text));
        Assert.Equal([StartRoomLevel.FloorSet, "gefs_test"], s.FloorSets.Select(n => n.Text));
        Assert.Equal(1u, s.Sets[i] & 0xF);
        Assert.Equal(1u, (s.Sets[i] >> 4) & 0xF);
        Assert.Contains((s.Sets[i] >> 8) & 0xFF, new uint[] { 4, 6 });
        Assert.Equal(0xBu, s.Walls[i] & 0xF);                    // the doorway stays a doorway…
        Assert.Equal(2u, s.Variants[i] & 0xF);                   // …the new set's first one
        Assert.Equal(3u, (s.Variants[i] >> 4) & 0xF);            // the west wall: the new set's first wall
        Assert.Equal(0u, s.Variants[i] >> 16);                   // corners: variant 0
        Assert.Equal(StartRoom().Walls[i] & 0xFFF0, s.Walls[i] & 0xFFF0); // walls and corners themselves unchanged
        int next = R0 * W + C0 + 1;                              // the room's other cells keep their sets
        Assert.Equal(doc.Grid!.Sets[next], s.Sets[next]);

        // a new cell west of the repainted one: the sets given, the new set's wall outside
        Assert.True(brush.Paint(C0 - 1, R0));
        s = brush.State;
        int w0 = R0 * W + C0 - 1;
        Assert.Equal(0x11u, s.Sets[w0] & 0xFF);
        Assert.Equal(7u, s.Walls[w0] & 0xF);
        Assert.Equal(3u, s.Variants[w0] & 0xF);
        Assert.Equal(2, s.WallSets.Count); // listed once

        doc.SetGrid(s, "Кисть: перекрашено");
        var edited = doc.Write();
        var again = RfcReader.Parse(edited).Grid!;
        Assert.True(s.SameAs(GridState.Of(again)));
        Assert.Equal(["GEWS_UWA02", "GEWS_TEST"], again.WallSets.Select(n => n.Text));
        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(bytes));
        Assert.Single(doc.Grid!.WallSets);
        doc.Redo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(edited));
    }

    [Fact]
    public void Special_cells_are_not_repainted_and_a_full_set_list_stops_the_brush()
    {
        var room = StartRoom();
        int i = R0 * W + C0;
        room.Sets[i] |= 1u << 16; // a special piece: its number points into the old set
        var brush = new GridBrush(room, Pieces, Pieces) { WallSet = "GEWS_TEST" };
        Assert.False(brush.Paint(C0, R0));
        Assert.True(brush.Paint(C0 + 1, R0));
        Assert.Equal(room.Sets[i], brush.State.Sets[i]);

        var full = StartRoom();
        for (int k = 1; k < GridBrush.MaxSets; k++)
            full.WallSets.Add(Name16.From($"GEWS_X{k:D2}"));
        var stopped = new GridBrush(full, Pieces, Pieces) { WallSet = "GEWS_TEST" };
        var ex = Assert.Throws<InvalidOperationException>(() => stopped.Paint(C0 - 1, R0));
        Assert.Contains("15", ex.Message);
        Assert.False(stopped.Changed); // nothing half-done
        stopped.WallSet = "GEWS_X03";  // a set the grid lists already is fine
        Assert.True(stopped.Paint(C0 - 1, R0));
        Assert.Equal(GridBrush.MaxSets, stopped.State.WallSets.Count);
    }

    [SkippableFact]
    public void The_set_catalog_tells_where_the_game_uses_each_set()
    {
        using var game = GameData.Open(RealGame.Require());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sets = GridSets.Scan(game);
        output.WriteLine($"Наборов {sets.Count} (стен {sets.Count(s => s.Walls)}, пола {sets.Count(s => !s.Walls)}), " +
                         $"в уровнях не встречаются {sets.Count(s => s.Unused)}, {watch.ElapsedMilliseconds} мс");
        foreach (var s in sets.Where(s => s.Walls).Take(8))
            output.WriteLine($"  {s.Title}; пол: {s.UsualFloor ?? "-"}");
        Assert.True(sets.Count >= 40);
        var ubb = sets.Single(s => s.Name == "GEWS_UBB01");
        Assert.True(ubb.Walls);
        Assert.Equal("GEFS_UB06A1", ubb.UsualFloor);
        Assert.Contains("exanima05", ubb.Levels.Keys);
        Assert.StartsWith("GEWS_UBB01 — exanima05", ubb.Title);
        Assert.Equal("GEFS_UWA01", sets.Single(s => s.Name == "GEWS_UWA02").UsualFloor);
        var unused = sets.Single(s => s.Name == "GEWS_HTA01");
        Assert.True(unused.Unused);
        Assert.Equal("GEWS_HTA01 — в уровнях игры не встречается", unused.Title);
        Assert.False(sets.Single(s => s.Name == "GEFS_UWA01").Walls);
    }

    [SkippableFact]
    public void The_corner_rule_keeps_every_corner_of_the_game_levels()
    {
        using var game = GameData.Open(RealGame.Require());
        int levels = 0, cells = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var g = RfcReader.Parse(game.Read(path)).Grid;
            if (g == null)
                continue;
            levels++;
            var brush = new GridBrush(g);
            int changed = 0;
            for (int r = 0; r < g.Height; r++)
            {
                for (int c = 0; c < g.Width; c++)
                {
                    if (GridBrush.IsBuilt(g, c, r))
                        cells++;
                    changed += brush.Corners(c, r);
                }
            }
            Assert.True(changed == 0, $"{path}: правило меняет {changed} углов");
        }
        output.WriteLine($"Уровней с сеткой {levels}, построенных клеток {cells}: правило углов не меняет ни одного");
        Assert.True(levels >= 25);

        var uwa02 = new AssetPath("Resource.rpk", "gews_uwa02.rfc");
        var p = LevelGridBuilder.WallPieces("GEWS_UWA02", RfcReader.Parse(game.Read(uwa02)));
        Assert.Equal([1], p.Doorways);
        Assert.Contains(0, p.Walls);
        var floor = LevelGridBuilder.FloorPieces("GEFS_UWA01", RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "gefs_uwa01.rfc"))));
        output.WriteLine($"GEWS_UWA02: стены [{string.Join(", ", p.Walls)}], проёмы [{string.Join(", ", p.Doorways)}]; " +
                         $"GEFS_UWA01: простые плитки [{string.Join(", ", floor.FloorTiles)}]");
        Assert.Contains(0, floor.FloorTiles);
    }
}
