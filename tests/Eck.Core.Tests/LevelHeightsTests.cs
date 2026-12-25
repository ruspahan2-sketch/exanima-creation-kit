using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;
using Xunit;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>How high people walk in a level: the numbers of its environment block, the walk map, a second floor of one's own.</summary>
public sealed class LevelHeightsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("eck_heights_").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
    }

    private static readonly string[] Story = ["exanima01", "exanima02", "exanima03", "exanima04", "exanima05", "exanima06", "exanima07", "exanima08", "exanima67"];

    [SkippableFact]
    public void Every_level_of_the_game_says_how_high_people_walk()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var name in Story)
        {
            var file = game.ReadModel(new AssetPath("Resource.rpk", name + ".rfc"));
            var h = LevelHeights.Read(file);
            output.WriteLine($"{name}: {h}, ходить до {h.Walkable}");
            Assert.InRange(h.Walkable, 190, 250);
            // written back as it was: the file stays the same
            var before = RfcWriter.Write(file);
            Assert.True(h.Write(file));
            Assert.Equal(before, RfcWriter.Write(file));
        }
        Assert.Equal(950, LevelHeights.Read(game.ReadModel(new AssetPath("Resource.rpk", "arenao3.rfc"))).Walkable);
        // 0 — the level's top counts
        Assert.Equal(190, LevelHeights.Read(game.ReadModel(new AssetPath("Resource.rpk", "arena1.rfc"))).Walkable);
    }

    [SkippableFact]
    public void A_floor_at_the_top_of_stairs_makes_the_level_higher_and_a_shelf_does_not()
    {
        using var game = GameData.Open(RealGame.Require());
        var project = EckProject.Create(Path.Combine(_dir, "p"), "Второй этаж", game.Install);
        var stairs = OwnModels.AddShape(game, project, new ShapeSizes { Kind = ShapeKind.Stairs, Width = 200, Height = 300, Depth = 450, Steps = 15 });
        var floor = OwnModels.AddShape(game, project, new ShapeSizes { Kind = ShapeKind.Box, Width = 320, Height = 25, Depth = 800 });
        var steep = OwnModels.AddShape(game, project, new ShapeSizes { Kind = ShapeKind.Stairs, Width = 200, Height = 300, Depth = 150, Steps = 5 });
        var problems = new List<string>();

        int? Fit(params (OwnModel Model, float X, float Y, float Z, float Turn)[] things)
        {
            var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)));
            foreach (var t in things)
                doc.AddPlacement(t.Model.Name, Matrix4x4.CreateRotationY(t.Turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(t.X, t.Y, t.Z));
            project.SaveLevel(StartRoomLevel.ProjectSource, doc.Write(), 1);
            var built = OwnModels.BuildModels(game, project, problems);
            built.Add(LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent: false).ToBuiltLevel());
            var said = LevelHeights.Fit(game, built);
            output.WriteLine(string.Join("; ", said));
            var h = LevelHeights.Read(RfcReader.Parse(built[^1].Data));
            Assert.Equal(said.Count == 0, h.Walkable == 190);
            if (said.Count > 0)
                Assert.Equal(600, h.Top);
            return said.Count == 0 ? null : h.Walkable;
        }

        // the stairs of the check in the game: they start at the player's place and end at the edge of the floor
        Assert.InRange(Fit((stairs, 7825, 0, 3902, 90), (floor, 7440, 275, 3900, 0)) ?? 0, 310, 330);
        // the floor alone: nobody gets there, the level stays the game's
        Assert.Null(Fit((floor, 7440, 275, 3900, 0)));
        // steps of 60 cm: too high to step up
        Assert.Null(Fit((steep, 7675, 0, 3902, 90), (floor, 7440, 275, 3900, 0)));
        Assert.Empty(problems);
    }

    [SkippableFact]
    public void The_walk_map_of_the_start_room_is_the_games()
    {
        using var game = GameData.Open(RealGame.Require());
        var room = StartRoomLevel.Build(game, LevelObjects.Globals.Load(game), new StartRoomOptions(Opponent: false));
        var things = WalkMap.Collect(game, room.Level);
        var map = WalkMap.Build(things, room.Level.Grid!.Width, room.Level.Grid.Height, 340);
        Assert.Equal((640, 800), (map.Width, map.Height));
        // the floor of the running game: the first step under zero (measured 22.12.2026: 208 with the base −2080)
        var (x, z) = map.ColumnOf(8100, 3800);
        Assert.Equal(map.StepOf(-5), map.Top(x, z, 0));
        Assert.Equal(-0f, map.HeightOf(map.Top(x, z, 0)), 5f);
        // the whole room is one place to walk, wall to wall
        var reached = map.Reach([(x, z, 0)]);
        int all = 0, seen = 0;
        for (int c = 0; c < map.Width * map.Height; c++)
            if (map.Top(c % map.Width, c / map.Width, 0) is not 0 and not WalkMap.Closed)
            {
                all++;
                if (reached[c * 2])
                    seen++;
            }
        output.WriteLine($"столбцов с полом {all}, дойти можно до {seen}");
        Assert.InRange(all, 2900, 3200);
        Assert.True(seen > all * 0.97, $"{seen} из {all}");
    }

    [SkippableFact]
    public void An_untouched_level_keeps_its_heights()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var name in new[] { "exanima01", "exanima03", "exanima67" })
        {
            var path = new AssetPath("Resource.rpk", name + ".rfc");
            var data = game.Read(path);
            var built = new List<BuiltLevel> { new("проверка", path, data, 0) };
            Assert.Empty(LevelHeights.Fit(game, built));
            Assert.Same(data, built[0].Data);
        }
    }
}
