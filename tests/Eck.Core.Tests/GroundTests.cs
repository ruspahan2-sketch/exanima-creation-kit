using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Xunit;

namespace Eck.Core.Tests;

public class GroundTests
{
    /// <summary>A grid of cells all built; those of <paramref name="ground"/> show the ground.</summary>
    private static RfcGridChunk Grid(int size, Func<int, int, bool> ground, Func<int, int, bool>? built = null)
    {
        var g = new RfcGridChunk { Width = size, Height = size, Walls = new uint[size * size], Variants = new uint[size * size], Sets = new uint[size * size] };
        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++)
                g.Walls[r * size + c] = (built?.Invoke(c, r) != false ? GridBrush.Built : 0) | (ground(c, r) ? LevelTerrain.TerrainCell : 0);
        return g;
    }

    [SkippableFact]
    public void The_grounds_of_the_game_come_out_byte_for_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var names = game.Package("Resource.rpk").Entries.Where(e => e.Name.EndsWith(".rft", StringComparison.OrdinalIgnoreCase)).Select(e => e.Name).ToList();
        Assert.Equal(17, names.Count);
        foreach (var name in names)
        {
            var data = game.Read(new AssetPath("Resource.rpk", name));
            Assert.True(RftFile.Read(data).Write().AsSpan().SequenceEqual(data), name);
        }
    }

    [SkippableFact]
    public void Of_a_level_of_the_game_the_project_keeps_only_what_it_changed()
    {
        using var game = GameData.Open(RealGame.Require());
        var path = new AssetPath("Resource.rpk", "exanima01.rft");
        var file = game.Read(path);
        var grid = game.ReadModel(StoryStart.Level).Grid!;
        var ground = Ground.Of(file);
        Assert.Empty(ground.Changes(file));
        var stroke = new GroundStroke(ground, grid);
        // at the start of the story: the edge of two blocks is near
        var at = new Vector2(8100, 3920);
        float was = ground.HeightAt(at.X, at.Y);
        stroke.Touch(GroundAct.Raise, at, 300, 60);
        stroke.Touch(GroundAct.Paint, at + new Vector2(200, 0), 250, 1, "Mat Pvmnt");
        var change = stroke.End()!;
        Assert.InRange(ground.HeightAt(at.X, at.Y) - was, 55, 61);
        Assert.Equal(1, ground.PaintOf("mat pvmnt", ground.VertexAt(at.X + 200, at.Y).X, ground.VertexAt(at.X + 200, at.Y).Z));
        var changes = ground.Changes(file);
        Assert.InRange(changes.Length, 500, 40_000);
        // put back over the game's file — the same ground to the byte
        var again = Ground.Apply(file, changes);
        Assert.True(again.Write().AsSpan().SequenceEqual(ground.Write()));
        // the undo gives the game's own
        change.Put(ground, undo: true);
        Assert.Empty(ground.Changes(file));
        change.Put(ground, undo: false);
        Assert.True(ground.Changes(file).AsSpan().SequenceEqual(changes));
        // another build of the game, a level without ground: told, not put
        var other = (byte[])file.Clone();
        other[60] ^= 1;
        Assert.Throws<InvalidDataException>(() => Ground.Apply(other, changes));
        Assert.Throws<InvalidDataException>(() => Ground.Apply(null, changes));
        Assert.Throws<InvalidDataException>(() => Ground.Apply(file, changes[..(changes.Length / 2)]));
        Assert.Throws<InvalidDataException>(() => Ground.Apply(file, [1, 2, 3]));
    }

    [Fact]
    public void A_new_ground_is_flat_and_a_vertex_on_an_edge_is_one_for_all_blocks()
    {
        var grid = Grid(16, (_, _) => true);
        var ground = Ground.New(grid, "GrassLand B")!;
        Assert.Equal((2, 2, true), (ground.Width, ground.Height, ground.IsNew));
        Assert.Empty(ground.Changes(null));
        // the middle of the level is the corner of all four blocks
        Assert.Equal((Ground.Q, Ground.Q), ground.VertexAt(0, 0));
        ground.SetHeight(Ground.Q, Ground.Q, 50);
        ground.Paint("Grass", Ground.Q, Ground.Q, 1);
        Assert.Equal(4, ground.File.Blocks.Count);
        foreach (var b in ground.File.Blocks)
        {
            int r = b.Y == 0 ? Ground.Q : 0, c = b.X == 0 ? Ground.Q : 0;
            Assert.Equal(50, b.VertexY(r, c));
            Assert.Equal(255, b.Layer("grass")!.Weights[r * Ground.V + c]);
        }
        // the row beyond the edge, which the slopes are read by, is the neighbour's
        ground.SetHeight(Ground.Q + 1, 10, 30);
        Assert.Equal(15, ground.Block(0, 0)!.Heights[11 * Ground.S + Ground.Q + 2]);
        var again = Ground.Apply(null, ground.Changes(null));
        Assert.Equal(50, again.HeightOf(Ground.Q, Ground.Q));
        Assert.Equal("GrassLand B", again.File.Palette);
        Assert.Null(Ground.New(Grid(15, (_, _) => true), "x"));
    }

    [Fact]
    public void A_stroke_moves_the_ground_of_its_own_cells_and_leaves_floors_and_the_foot_of_walls()
    {
        // the left half of a room is ground, the right one a floor
        var grid = Grid(8, (c, _) => c < 4);
        var ground = Ground.New(grid, "UWA1")!;
        var stroke = new GroundStroke(ground, grid);
        stroke.Touch(GroundAct.Raise, new Vector2(-100, 0), 400, 100);
        // the edge between them is at x = 0: there and beyond nothing moves, a metre off it does
        for (int x = 0; x <= 400; x += 20)
            Assert.Equal(0, ground.HeightAt(x, 0));
        Assert.InRange(ground.HeightAt(-100, 0), 95, 101);
        // a wall on the side −X of the cells of the first column
        for (int r = 0; r < 8; r++)
            grid.Walls[r * 8] |= 7u << 4;
        stroke.Touch(GroundAct.Lower, new Vector2(-2400, 0), 300, 80);
        Assert.Equal(0, ground.HeightAt(-2400, 0));
        Assert.True(ground.HeightAt(-2300, 0) < -40);
        stroke.Touch(GroundAct.Raise, new Vector2(-2400, 0), 300, 80);
        Assert.InRange(ground.HeightAt(-2400, 0), 75, 81);
        var change = stroke.End()!;
        change.Put(ground, undo: true);
        Assert.Empty(ground.Changes(null));
    }

    [Fact]
    public void Level_smooth_and_bumps_do_what_they_say()
    {
        var grid = Grid(8, (_, _) => true);
        var ground = Ground.New(grid, "UWA1")!;
        var stroke = new GroundStroke(ground, grid);
        stroke.Touch(GroundAct.Rough, new Vector2(0, 0), 600, 20);
        var once = Enumerable.Range(-20, 41).Select(i => ground.HeightAt(i * 20, 0)).ToList();
        Assert.True(once.Max() > 3 && once.Min() < -3 && once.All(h => Math.Abs(h) <= 20.01f), string.Join(" ", once));
        // rubbing on does not heap them up
        stroke.Touch(GroundAct.Rough, new Vector2(0, 0), 600, 20);
        Assert.Equal(once, Enumerable.Range(-20, 41).Select(i => ground.HeightAt(i * 20, 0)).ToList());
        float Rise() => Enumerable.Range(-10, 20).Sum(i => Math.Abs(ground.HeightAt(i * 20 + 20, 0) - ground.HeightAt(i * 20, 0)));
        float rough = Rise();
        for (int k = 0; k < 6; k++)
            stroke.Touch(GroundAct.Smooth, new Vector2(0, 0), 600, 1);
        Assert.True(Rise() < rough * 0.6f, $"{rough} → {Rise()}");
        stroke.Touch(GroundAct.Level, new Vector2(0, 0), 600, 1, level: 35);
        Assert.Equal(35, ground.HeightAt(0, 0), 3);
        Assert.Equal(35, ground.HeightAt(240, 0), 3);
    }

    [Fact]
    public void Paint_gives_way_to_paint_and_a_block_has_as_many_layers_as_the_game_counts()
    {
        var grid = Grid(8, (_, _) => true);
        var ground = Ground.New(grid, "UWB6G")!;
        var stroke = new GroundStroke(ground, grid);
        stroke.Touch(GroundAct.Paint, Vector2.Zero, 300, 1, "Grass");
        stroke.Touch(GroundAct.Paint, Vector2.Zero, 300, 0.5f, "Mat Rock");
        var (x, z) = ground.VertexAt(0, 0);
        Assert.InRange(ground.PaintOf("grass", x, z), 0.49f, 0.51f);
        Assert.InRange(ground.PaintOf("mat rock", x, z), 0.49f, 0.51f);
        stroke.Touch(GroundAct.Paint, Vector2.Zero, 600, 1, null);
        Assert.Equal(0, ground.PaintOf("grass", x, z) + ground.PaintOf("mat rock", x, z));
        for (int k = 0; k < LevelTerrain.MaxLayers; k++)
            stroke.Touch(GroundAct.Paint, new Vector2(-2000 + k * 300, 1000), 120, 1, "layer" + k);
        // (the two that are empty by now have given their places)
        Assert.False(stroke.Full);
        stroke.Touch(GroundAct.Paint, new Vector2(0, -1000), 120, 1, "one more");
        Assert.True(stroke.Full);
    }

    [Fact]
    public void Holes_are_cut_and_filled_and_kept()
    {
        var grid = Grid(8, (_, _) => true);
        var ground = Ground.New(grid, "UWA1")!;
        var stroke = new GroundStroke(ground, grid);
        stroke.Touch(GroundAct.Hole, new Vector2(500, 500), 100, 1);
        var (x, z) = ground.VertexAt(500, 500);
        Assert.True(ground.IsHole(x, z));
        Assert.False(ground.IsHole(x + 6, z));
        Assert.True(Ground.Apply(null, ground.Changes(null)).IsHole(x, z));
        stroke.Touch(GroundAct.Fill, new Vector2(500, 500), 150, 1);
        Assert.False(ground.IsHole(x, z));
        Assert.Null(stroke.End());
    }

    [SkippableFact]
    public void The_start_room_gets_a_ground_and_the_copy_of_the_game_its_file()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var globals = LevelObjects.Globals.Load(game);
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.Build(game, globals).Write());
        var project = EckProject.Create(t.Sub("p"), "Земля", game.Install);
        doc.TakeGround(Ground.New(doc.Grid!, "UWB6G"), null);
        var brush = new GridBrush(doc.Grid!);
        var cells = Enumerable.Range(0, doc.Grid!.CellCount).Select(i => (Column: i % doc.Grid.Width, Row: i / doc.Grid.Width)).Where(c => brush.IsBuilt(c.Column, c.Row)).ToList();
        Assert.Equal(9, cells.Count);
        Assert.True(brush.MakeGround(cells[4].Column, cells[4].Row));
        Assert.False(brush.MakeGround(0, 0));
        doc.SetGrid(brush.State, "Земля вместо пола");
        var middle = doc.Grid.CellCentre(cells[4].Column, cells[4].Row);
        var stroke = new GroundStroke(doc.Ground!, doc.Grid);
        stroke.Touch(GroundAct.Raise, middle, 250, 40);
        stroke.Touch(GroundAct.Paint, middle, 250, 1, "Grass");
        doc.SetGround(stroke.End()!, "Холм");
        doc.Join(2, "Холм с травой");
        Assert.Equal((1, "Холм с травой"), (doc.Edits, doc.UndoText));
        LevelGrounds.Keep(project, project.SaveLevel(doc.Source, doc.Write(), 1), doc.GroundChanges());
        // the copy: the room in the place of exanima01, its ground in the place of the ground of that
        var built = new List<BuiltLevel> { LevelPlaytest.StartRoomFrom(game, globals, project, true).ToBuiltLevel() };
        var problems = new List<string>();
        LevelGrounds.AddTo(game, project, built, problems);
        Assert.Empty(problems);
        var rft = built.Single(b => b.Target.Equals(StoryStart.Terrain));
        Assert.False(rft.Adds);
        var ground = RftFile.Read(rft.Data);
        Assert.Equal((4, 5, "UWB6G"), (ground.Width, ground.Height, ground.Palette));
        var shown = LevelTerrain.Create(ground, RfcReader.Parse(built[0].Data).Grid, null);
        Assert.Single(shown.Tiles);
        Assert.InRange(shown.HeightAt(middle.X, middle.Y)!.Value, 38, 41);
        // an undo takes both back
        doc.Undo();
        Assert.Empty(doc.GroundChanges());
        Assert.False(Ground.IsGround(doc.Grid, cells[4].Column, cells[4].Row));
        doc.Redo();
        Assert.True(Ground.IsGround(doc.Grid, cells[4].Column, cells[4].Row));
        Assert.NotEmpty(doc.GroundChanges());
        // the level goes out of the project with its ground
        Assert.True(project.RemoveLevel(doc.Source));
        Assert.Null(LevelGrounds.Find(project, doc.Source));
        Assert.Empty(Directory.GetFiles(Path.Combine(project.Directory, "levels")));
    }

    // ---------------------------------------------------------------- what the game makes of the paint: numbers out of the memory of the running game (24.12.2026)

    [Fact]
    public void The_noise_is_the_games()
    {
        Assert.Equal(new byte[] { 137, 128, 117, 131 }, GroundNoise.First[..4]);
        Assert.Equal(new byte[] { 156, 161, 159, 167 }, GroundNoise.Second[..4]);
        Assert.Equal(new byte[] { 118, 125, 126, 137 }, GroundNoise.Third[..4]);
    }

    [SkippableFact]
    public void Rock_lifts_the_ground_as_in_the_game()
    {
        using var game = GameData.Open(RealGame.Require());
        var ground = Ground.New(Grid(8, (_, _) => true), "UWB6G")!;
        for (int gz = 80; gz <= 130; gz++)
            for (int gx = 110; gx <= 160; gx++)
                ground.Paint("Mat Rock", gx, gz, 1);
        var terrain = LevelTerrain.Read(game, StoryStart.Level, ground.Write(), null);
        foreach (var (r, c, d) in new[] { (100, 120, 133), (101, 121, 149), (110, 130, 156), (120, 140, 134), (90, 140, 137), (95, 150, 144) })
        {
            var tile = terrain.Tiles.Single(t => t.Tx == c / Ground.T && t.Ty == r / Ground.T);
            // (a step of the picture is 1.25 cm: the GPU of the game rounds as it likes)
            Assert.Equal((d - 127) * 1.25f, terrain.Heights(tile)[(r - tile.Ty * Ground.T) * (Ground.T + 1) + c - tile.Tx * Ground.T], 1.26f);
        }
        // bare earth stays where it is
        Assert.Equal(0, terrain.HeightAt(-2000, -2000));
    }

    [SkippableFact]
    public void The_plants_stand_where_the_game_puts_them()
    {
        var (points, first) = GroundPlants.Places;
        Assert.Equal((21035, 328, 655, 21035), (points.Length, first[1], first[2], first[64]));
        Assert.Equal("67CFEB7C1AF21930", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan())))[..16]);
        using var game = GameData.Open(RealGame.Require());
        var level = new AssetPath("Resource.rpk", "exanima67.rfc");
        var terrain = LevelTerrain.Load(game, level, game.ReadModel(level).Grid)!;
        var plants = GroundPlants.Of(game, terrain.Palette!)!;
        var block = terrain.File.Block(7, 5)!;
        Assert.Equal(0x38F5A1u, block.Seed);
        var shown = terrain.Tiles.Where(t => t.Block == block).Select(t => (t.Tx, t.Ty)).ToHashSet();
        var on = plants.On(terrain, block, 1, 0, (x, z) => shown.Contains((x, z)));
        Assert.InRange(on.Count, 252, 258);         // 255 in the game
        foreach (var (place, kind, size) in new[] { (0, 0, 0.685f), (1, 0, 0.538f), (2, 0, 0.628f), (3, 0, 0.475f), (6, 0, 0.689f), (8, 0, 0.56f), (9, 14, 0.45f), (10, 0, 0.746f), (13, 0, 0.735f) })
        {
            var p = on.Single(p => p.At == points[first[1] + place]);
            Assert.Equal(kind, p.Kind);
            Assert.Equal(size, p.Size, 0.03f);
        }
        var shapes = GroundPlants.Shapes(game)!;
        Assert.Equal(GroundPlants.Kinds, shapes.Length);
        var tile = terrain.Tiles.Single(t => t.Block == block && t.Tx == 1 && t.Ty == 0);
        var mesh = plants.MeshOf(on, shapes, terrain, tile, terrain.Heights(tile))!;
        Assert.Equal(on.Sum(p => shapes[p.Kind].Positions.Length), mesh.Positions.Length);
        Assert.Null(GroundPlants.Of(game, LevelTerrain.LoadPalette(game, level, "UWSwrA1")!) is { } none ? none.MeshOf([], shapes, terrain, tile, []) : null);
    }

    // ---------------------------------------------------------------- water, the mod

    [Fact]
    public void Water_fills_a_hollow_and_goes_away_with_the_undo()
    {
        var grid = Grid(8, (_, _) => true);
        var ground = Ground.New(grid, "UWB6G")!;
        var stroke = new GroundStroke(ground, grid);
        stroke.Pour(new Vector2(-300, -300), 250, 60, -12, "River");
        // the middle of a cell: the pool is that cell's alone
        Assert.Equal([((Ground.Tiles / 2) - 1, (Ground.Tiles / 2) - 1)], ground.Pools.Keys);
        Assert.InRange(ground.HeightAt(-300, -300), -73, -71);
        Assert.Equal(0, ground.HeightAt(-300, -40));
        var change = stroke.End()!;
        var again = Ground.Apply(null, ground.Changes(null));
        Assert.True(again.SameAs(ground));
        Assert.Equal(new Pool(-12), again.Pools.Values.Single());
        var dry = new GroundStroke(ground, grid);
        dry.Dry(new Vector2(-300, -300), 100);
        Assert.Empty(ground.Pools);
        Assert.InRange(ground.HeightAt(-300, -300), -73, -71);
        dry.End()!.Put(ground, undo: true);
        Assert.Single(ground.Pools);
        change.Put(ground, undo: true);
        Assert.Empty(ground.Pools);
        Assert.Empty(ground.Changes(null));
    }

    [SkippableFact]
    public void A_hill_higher_than_people_walk_makes_the_level_higher()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: false)).Write());
        doc.TakeGround(Ground.New(doc.Grid!, "UWB6G"), null);
        var brush = new GridBrush(doc.Grid!);
        foreach (int i in Enumerable.Range(0, doc.Grid!.CellCount))
            brush.MakeGround(i % doc.Grid.Width, i / doc.Grid.Width);
        doc.SetGrid(brush.State, "Земля");
        BuiltLevel Room() => LevelPlaytest.StartRoomFrom(game, globals, null, false, doc.Write()).ToBuiltLevel() with { Ground = doc.GroundChanges() };
        List<BuiltLevel> Built()
        {
            var built = new List<BuiltLevel> { Room() };
            LevelGrounds.AddTo(game, null, built, []);
            return built;
        }
        var stroke = new GroundStroke(doc.Ground!, doc.Grid);
        stroke.Touch(GroundAct.Raise, new Vector2(7600, 4400), 620, 100);
        Assert.Empty(LevelHeights.Fit(game, Built()));
        stroke.Touch(GroundAct.Raise, new Vector2(7600, 4400), 620, 230);
        var high = Built();
        Assert.Contains("(было 190)", Assert.Single(LevelHeights.Fit(game, high)));
        Assert.InRange(LevelHeights.Read(RfcReader.Parse(high[0].Data)).Walkable, 325, 420);
    }

    /// <summary>A save keeps the whole file of a level he has been in, and nothing of its ground: who was saved where a hill has been raised since was inside of it, and fell out of the world (0.9.71).</summary>
    [SkippableFact]
    public void A_level_the_save_has_been_in_keeps_the_ground_it_had_then()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: false)).Write());
        doc.TakeGround(Ground.New(doc.Grid!, "UWB6G"), null);
        var brush = new GridBrush(doc.Grid!);
        foreach (int i in Enumerable.Range(0, doc.Grid!.CellCount))
            brush.MakeGround(i % doc.Grid.Width, i / doc.Grid.Width);
        doc.SetGrid(brush.State, "Земля");
        var place = new Vector2(8400, 3920);
        byte[] Raised(float by)
        {
            new GroundStroke(doc.Ground!, doc.Grid!).Touch(GroundAct.Raise, place, 300, by);
            return doc.GroundChanges();
        }
        var (then, now) = (Raised(40), Raised(200));
        (Dictionary<string, byte[]> Used, List<string> Old, float High) Copy(SavedGame? goOn, bool room = true)
        {
            var built = new List<BuiltLevel>();
            if (room)
                built.Add(LevelPlaytest.StartRoomFrom(game, globals, null, false, doc.Write()).ToBuiltLevel() with { Ground = now });
            List<string> problems = [], old = [];
            var used = LevelGrounds.AddTo(game, null, built, problems, goOn, old);
            Assert.Empty(problems);
            var file = built.SingleOrDefault(b => b.Target.Equals(StoryStart.Terrain));
            return (used, old, file == null ? 0 : LevelTerrain.Create(RftFile.Read(file.Data), RfcReader.Parse(built[0].Data).Grid, null).HeightAt(place.X, place.Y) ?? -1000);
        }
        SavedGame Save(Dictionary<string, byte[]>? grounds, params string[] been) =>
            new("Exanima001.rsg", 1, DateTime.Now, "exanima01", default, 60, new SavesOf(false, "Room") { Grounds = grounds }) { Been = been };
        // a new game: the ground as it is now, and the saves of it say so
        var fresh = Copy(null);
        Assert.InRange(fresh.High, 230, 245);
        Assert.Equal(now, fresh.Used["exanima01"]);
        // on from a save: the one it was played on
        var on = Copy(Save(new() { ["exanima01"] = then }, "exanima01"));
        Assert.InRange(on.High, 38, 42);
        Assert.Equal(then, on.Used["exanima01"]);
        Assert.Equal(["стартовая комната"], on.Old);
        // there was none of its own
        var none = Copy(Save([], "Exanima01"));
        Assert.Equal(0, none.High);
        Assert.Empty(none.Used);
        // he has not been there; nobody has written down what ground it was; it is the same one
        Assert.InRange(Copy(Save(new() { ["exanima01"] = then }, "exanima02")).High, 230, 245);
        Assert.InRange(Copy(Save(null, "exanima01")).High, 230, 245);
        Assert.Empty(Copy(Save(new() { ["exanima01"] = now }, "exanima01")).Old);
    }

    [SkippableFact]
    public void A_level_out_of_the_project_still_has_the_ground_of_the_save()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = new AssetPath("Resource.rpk", "arena7.rfc");
        var doc = new LevelDocument(level, game.Read(level));
        doc.TakeGround(LevelGrounds.Load(game, level, null, out var file, out _), file);
        var grid = doc.Grid!;
        int cell = Enumerable.Range(0, grid.CellCount).First(i => Ground.IsGround(grid, i % grid.Width, i / grid.Width));
        var stroke = new GroundStroke(doc.Ground!, grid);
        stroke.Touch(GroundAct.Raise, grid.CellCentre(cell % grid.Width, cell / grid.Width), 200, 50);
        var then = doc.GroundChanges();
        Assert.NotEmpty(then);
        var built = new List<BuiltLevel>();
        var save = new SavedGame("Exanima001.rsg", 1, DateTime.Now, "arena7", default, 60, new SavesOf(true) { Grounds = new() { ["arena7"] = then } }) { Been = ["arena7"] };
        var used = LevelGrounds.AddTo(game, null, built, [], save);
        Assert.Equal(["arena7.rfc", "arena7.rft"], built.Select(b => b.Target.Entry).Order());
        Assert.Equal(then, Assert.Single(used).Value);
        Assert.True(Ground.Of(built.Single(b => b.Target.Entry == "arena7.rft").Data).SameAs(doc.Ground!));
    }

    [SkippableFact]
    public void A_mod_brings_the_ground_and_the_water_into_the_players_game()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Земля", game.Install);
        // a small level: its file of the ground goes as a patch, and that takes a while of a large one
        var level = new AssetPath("Resource.rpk", "arena7.rfc");
        var doc = new LevelDocument(level, game.Read(level));
        doc.TakeGround(LevelGrounds.Load(game, level, null, out var file, out _), file);
        var grid = doc.Grid!;
        int cell = Enumerable.Range(0, grid.CellCount).First(i => Ground.IsGround(grid, i % grid.Width, i / grid.Width));
        var at = grid.CellCentre(cell % grid.Width, cell / grid.Width);
        var stroke = new GroundStroke(doc.Ground!, grid);
        stroke.Touch(GroundAct.Raise, at, 200, 50);
        stroke.Pour(at, 120, 40, doc.Ground!.HeightAt(at.X, at.Y) - 10, null);
        doc.SetGround(stroke.End()!, "Холм и лужа");
        LevelGrounds.Keep(project, project.SaveLevel(level, doc.Write(), 1), doc.GroundChanges());
        var content = ModBuilder.Collect(game, project);
        Assert.Empty(content.Notes);
        var made = ModBuilder.Build(game, "test-ground", new ModInfo("Земля"), content, Path.Combine(t.Path, "Земля.eckmod"));
        Assert.InRange(made.Bytes, 1000, 200_000);
        Assert.Contains(made.Manifest.Changes, c => c is { Kind: ModChangeKind.Patch, Entry: "arena7.rft" });
        Assert.Contains(made.Manifest.Changes, c => c is { Kind: ModChangeKind.Add } && GroundWater.IsSea(c.Entry) == false);
        var plan = ModInstaller.Plan(game, [ModPackage.Open(made.File)]);
        Assert.Empty(plan.Problems);
        var items = plan.Overrides.Single(o => o.PackageFileName == "Resource.rpk").BuildItems(game.Package("Resource.rpk")).ToList();
        byte[] Of(string name)
        {
            using var to = new MemoryStream();
            items.Single(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Data.CopyTo(to);
            return to.ToArray();
        }
        Assert.True(Of("arena7.rft").AsSpan().SequenceEqual(doc.Ground.Write()));
        Assert.Equal(doc.Ground.Pools.Count, new LevelDocument(level, Of("arena7.rfc")).Placements.Count(p => GroundWater.IsSea(p.Name.Text) != null));
    }
}
