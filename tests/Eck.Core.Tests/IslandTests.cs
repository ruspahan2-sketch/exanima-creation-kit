using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Core.Levels.Island;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The island, made once for all of its tests: it takes some seconds.</summary>
public sealed class IslandOnce : IDisposable
{
    private readonly object _making = new();
    private Made? _made;

    public sealed record Made(GameData Game, LevelObjects.Globals Globals, IslandLevel Isle, RfcFile Level, Ground Ground, LevelTerrain Terrain, WalkMap Map, bool[] Reached);

    /// <summary>The island; the test is skipped where the game is not.</summary>
    public Made Get()
    {
        var install = RealGame.Require();
        lock (_making)
        {
            if (_made != null)
                return _made;
            var game = GameData.Open(install);
            var globals = LevelObjects.Globals.Load(game);
            var isle = IslandLevel.Make(game, globals);
            var level = RfcReader.Parse(isle.Level);
            var ground = Ground.Apply(null, isle.Ground);
            var terrain = LevelTerrain.Read(game, StoryStart.Level, ground.Write(), level.Grid);
            var map = WalkMap.Build(WalkMap.Collect(game, level, null, terrain), level.Grid!.Width, level.Grid.Height, LevelHeights.Read(level).WalkTop);
            return _made = new Made(game, globals, isle, level, ground, terrain, map, Walk(map, terrain, map.Under(isle.Start.Feet)!.Value));
        }
    }

    /// <summary>Everything one can walk to without swimming: people of the game go into water up to the chest (95 cm).</summary>
    private static bool[] Walk(WalkMap map, LevelTerrain terrain, (int X, int Z, int Layer) from)
    {
        var deep = new bool[map.Width * map.Height];
        Parallel.For(0, map.Height, z =>
        {
            for (int x = 0; x < map.Width; x++)
                deep[z * map.Width + x] = map.Centre(x, z) is var p && terrain.HeightAt(p.X, p.Y) is { } h && h < IslandLevel.Sea - 95;
        });
        var reached = new bool[map.Width * map.Height * 2];
        var queue = new Queue<(int X, int Z, int Layer)>([from]);
        reached[(from.Z * map.Width + from.X) * 2 + from.Layer] = true;
        while (queue.TryDequeue(out var at))
        {
            int height = map.Top(at.X, at.Z, at.Layer);
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int x = at.X + dx, z = at.Z + dz;
                if (x <= 0 || z <= 0 || x >= map.Width - 1 || z >= map.Height - 1 || deep[z * map.Width + x])
                    continue;
                var (layer, to) = map.Go(height, x, z);
                if (layer < 0 || to < height - WalkMap.StepDown || reached[(z * map.Width + x) * 2 + layer])
                    continue;
                reached[(z * map.Width + x) * 2 + layer] = true;
                queue.Enqueue((x, z, layer));
            }
        }
        return reached;
    }

    public void Dispose() => _made?.Game.Dispose();
}

/// <summary>The island the kit begins with (0.9.75, the user's point 59): one can walk it, what stands on it stands, it leads on into the story, and it is the same every time.</summary>
public class IslandTests(IslandOnce once, ITestOutputHelper output) : IClassFixture<IslandOnce>
{
    private const float Cell = RfcGridChunk.CellSize;

    private static (int C, int R) CellOf(Vector3 p) => ((int)MathF.Floor(p.X / Cell) + IslandLevel.Cells / 2, (int)MathF.Floor(p.Z / Cell) + IslandLevel.Cells / 2);

    /// <summary>Whether a place, or one within so many columns of the map round it, can be walked to.</summary>
    private static bool Reached(IslandOnce.Made m, Vector3 at, int round)
    {
        var (x, z) = m.Map.ColumnOf(at.X, at.Z);
        for (int dz = -round; dz <= round; dz++)
            for (int dx = -round; dx <= round; dx++)
                for (int layer = 0; layer < 2; layer++)
                    if (x + dx is > 0 and var cx && cx < m.Map.Width && z + dz is > 0 and var cz && cz < m.Map.Height && m.Reached[(cz * m.Map.Width + cx) * 2 + layer] &&
                        MathF.Abs(m.Map.HeightOf(m.Map.Top(cx, cz, layer)) - at.Y) < 90)
                        return true;
        return false;
    }

    [SkippableFact]
    public void From_the_beach_one_can_walk_to_every_place_and_into_every_house()
    {
        var m = once.Get();
        output.WriteLine(string.Join("; ", m.Isle.Notes));
        Assert.DoesNotContain(m.Isle.Notes, n => n.Contains("нет ") || n.Contains("не заперта"));
        var away = m.Isle.Places.Where(p => !Reached(m, p.At, 4)).Select(p => $"{p.Name} {p.At}").ToList();
        // the doors stand open here: the walk map of the game has none
        var closed = new List<string>();
        foreach (var piece in m.Isle.Maker.Pieces.Where(p => p.Name != "Башня"))
        {
            int cells = piece.Cells.Count;
            var not = piece.Cells.Values.Where(c => !Reached(m, m.Isle.Maker.Middle(c.Column, c.Row), 8)).ToList();
            output.WriteLine($"{piece.Name}: дойти можно до {cells - not.Count} клеток из {cells}{(not.Count > 0 ? ", кроме " + string.Join(" ", not) : "")}");
            // (the stage with the statue in the chapel is a scene of the game's own nobody climbs)
            if (not.Count > cells * 0.27f)
                closed.Add($"{piece.Name} {cells - not.Count}/{cells}");
        }
        // and the land itself: hardly anything of it is cut off
        int land = 0, walked = 0;
        for (int r = 1; r < IslandLevel.Cells - 1; r++)
            for (int c = 1; c < IslandLevel.Cells - 1; c++)
                if (m.Isle.Maker.OwnerOf(c, r) == -1 && m.Isle.Inland((c - 31.5f) * Cell, (r - 31.5f) * Cell) > 6)
                {
                    land++;
                    if (m.Terrain.HeightAt((c - 31.5f) * Cell, (r - 31.5f) * Cell) is { } h && Reached(m, new Vector3((c - 31.5f) * Cell, h, (r - 31.5f) * Cell), 9))
                        walked++;
                    else
                        output.WriteLine($"   не дойти: клетка {c}, {r}");
                }
        output.WriteLine($"клеток суши под открытым небом {land}, дойти можно до {walked}");
        Assert.True(away.Count == 0, "не дойти: " + string.Join("; ", away));
        Assert.True(closed.Count == 0, "в доме не пройти: " + string.Join("; ", closed));
        Assert.True(walked > land * 0.95, $"{walked} из {land}");
    }

    [SkippableFact]
    public void Everybody_stands_where_he_can_walk_and_none_of_the_dead_near_the_beach_or_the_trader()
    {
        var m = once.Get();
        var people = m.Isle.Maker.Creatures;
        Assert.InRange(people.Count, 40, 80);
        Assert.Equal(people.Count, people.Select(p => p.Template).Distinct().Count());
        string Name(RfcCreature c) => CharacterRecord.Name(m.Isle.Maker.RecordOf(c));
        var bad = new List<string>();
        foreach (var p in people)
        {
            string name = $"{Name(p)} {p.Position} клетка {CellOf(p.Position)}";
            if (m.Map.Under(p.Position) == null)
                bad.Add(name + ": не на полу");
            // (whoever trades stands behind his counter for good)
            else if (RuleEdits.NumberOf(p) != m.Isle.TraderNumber && !Reached(m, p.Position, 2))
                bad.Add(name + ": стоит там, куда не дойти");
            if (m.Isle.Maker.OwnerOf(CellOf(p.Position).C, CellOf(p.Position).R) == -1 && m.Terrain.HeightAt(p.Position.X, p.Position.Z) is { } h && h < IslandLevel.Sea - 40)
                bad.Add(name + ": в воде");
        }
        for (int i = 0; i < people.Count; i++)
            for (int k = 0; k < i; k++)
                if (Vector3.Distance(people[i].Position, people[k].Position) < 90)
                    bad.Add($"{Name(people[i])} и {Name(people[k])} стоят в одном месте");
        Assert.True(bad.Count == 0, string.Join("\n", bad));

        var trader = people.Single(p => RuleEdits.NumberOf(p) == m.Isle.TraderNumber);
        var roles = CharacterRoles.Parse(TalkEdits.Apply(m.Game.Read(TalkEdits.Target), [IslandLevel.Words()], ties: true));
        var record = m.Isle.Maker.RecordOf(trader);
        Assert.Null(TradeEdits.WhyNot(roles, record));
        Assert.Equal(IslandLevel.TalkId, TalkEdits.TalkOf(CharacterRecord.Roles(record)!));
        Assert.True(TradeEdits.Opens(IslandLevel.Words()));
        Assert.DoesNotContain(TalkEdits.Problems(IslandLevel.Words(), roles), p => p.Fatal);
        foreach (var place in new[] { trader.Position, m.Isle.Start.Feet })
            foreach (var p in people.Where(p => p != trader))
                Assert.True(Vector3.Distance(p.Position, place) > 30 * 100, $"{Name(p)} в {Vector3.Distance(p.Position, place) / 100:0} м");
        // from the free side of his counter one can trade with him (NEAR_BY of eck_trade.c)
        var counter = m.Isle.Places.Single(p => p.Name == "прилавок");
        Assert.InRange(Vector3.Distance(counter.At, trader.Position with { Y = 0 }), 100, 400);
    }

    [SkippableFact]
    public void What_stands_on_it_is_in_the_game_and_stands_on_the_ground()
    {
        var m = once.Get();
        var bad = new List<string>();
        var names = m.Level.Placements.Select(p => p.Name.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in names)
            if (m.Game.FindEntry(new AssetPath("Objlib.rpk", name)) == null && m.Game.FindEntry(new AssetPath("Objlib.rpk", name + ".rfc")) == null)
                bad.Add($"нет модели «{name}»");
        const float half = (IslandLevel.Cells / 2 - 0.5f) * Cell;
        int roots = 0;
        foreach (var p in m.Level.Placements)
        {
            var at = p.Position;
            if (MathF.Abs(at.X) > half || MathF.Abs(at.Z) > half)
                bad.Add($"{p.Name.Text} за краем: {at}");
            // trees and bushes have their roots in the ground
            if (!p.Name.Text.StartsWith("treedec", StringComparison.OrdinalIgnoreCase) && !p.Name.Text.StartsWith("bushdec", StringComparison.OrdinalIgnoreCase) && !p.Name.Text.StartsWith("brlf_", StringComparison.OrdinalIgnoreCase))
                continue;
            var (c, r) = CellOf(at);
            if (m.Isle.Maker.OwnerOf(c, r) != -1 || m.Terrain.HeightAt(at.X, at.Z) is not { } h)
                continue;
            roots++;
            // (small ones stand in pots and boxes too)
            if (at.Y - h is < -110 or > 25 && !p.Name.Text.StartsWith("brlf_plntgrnd", StringComparison.OrdinalIgnoreCase))
                bad.Add($"{p.Name.Text} {at}: земля {h:0}");
            if (h < IslandLevel.Sea + 5)
                bad.Add($"{p.Name.Text} {at}: растёт в море");
        }
        output.WriteLine($"моделей {names.Count}, растений {roots}, вещей {m.Level.ObjectDb!.Instances.Count}");
        Assert.True(bad.Count == 0, $"{bad.Count}: " + string.Join("\n", bad.Take(30)));
        Assert.True(roots > 700, roots.ToString());
    }

    [SkippableFact]
    public void It_leads_on_into_the_story_and_its_locks_have_their_keys()
    {
        var m = once.Get();
        var db = RdbDatabase.Parse(m.Level.ObjectDb!.Templates!);
        var all = m.Level.ObjectDb.Instances;
        LevelTrigger Trigger(string name) => all.Where(i => i.UsesLevelTemplate && db.Name(i.TemplateId) == name).Select(i => LevelTrigger.Parse(db.Part(i.TemplateId, RdbPart.Trigger)!)!).Single();
        Assert.Equal((0x1120u, 0u, 3u), (Trigger(">exanima02").Flags, Trigger(">exanima02").A, Trigger(">exanima02").B));
        Assert.Equal((0x1040u, 0u, 3u), (Trigger("Exanima02").Flags, Trigger("Exanima02").A, Trigger("Exanima02").B));

        // doors that are shut and what opens them
        var shut = all.Where(i => i.UsesLevelTemplate && db.Part(i.TemplateId, RdbPart.Door) is { } d && DoorPart.Key(d) != 0 && (i.Variant & 1) != 0).ToList();
        Assert.Equal(2, shut.Count);
        string House(RfcObjectInstance i) => m.Isle.Maker.OwnerOf(CellOf(i.Position).C, CellOf(i.Position).R) is > 0 and var of ? m.Isle.Maker.Pieces[of - 1].Name : "";
        int gates = 0, rooms = 0;
        foreach (var door in shut)
        {
            // shut as well as locked: every leaf has its place, square to the frame
            var leaves = DoorLeaf.Of(m.Game.ReadModel(m.Game.ItemModelPath(db.Model(door.TemplateId)!)));
            Assert.NotEmpty(leaves);
            Assert.True(door.SubChunks.Count >= leaves.Count, "у запертой двери нет позы створок");
            uint key = DoorPart.Key(db.Part(door.TemplateId, RdbPart.Door)!);
            Assert.NotEqual(0u, key & RfcObjectInstance.LevelTemplateBit);
            var what = db.Part(key & 0x3FFFFFFF, RdbPart.Operative)!;
            if (OperativePart.IsKey(what))
            {
                rooms++;
                // the key lies in one chest that stands in the level, and that chest is not behind the door
                var chests = all.Where(i => i.UsesLevelTemplate && db.Part(i.TemplateId, RdbPart.Container) is { } box && ContainerPart.Entries(box).Any(e => e.Ref == key)).ToList();
                Assert.Equal(("Усадьба", "Караульня"), (House(door), House(Assert.Single(chests))));
            }
            else
            {
                gates++;
                Assert.Equal(door.Ref, OperativeFields.Target(what, LinkField.A));
                Assert.NotEqual(0u, DoorPart.Flags(db.Part(door.TemplateId, RdbPart.Door)!) & DoorPart.Motor);
                Assert.Equal("Часовня", House(Assert.Single(all, i => i.Ref == key)));
            }
        }
        Assert.Equal((1, 1), (gates, rooms));
    }

    [SkippableFact]
    public void The_sea_lies_all_round_it_deep_and_wide()
    {
        var m = once.Get();
        var pools = m.Ground.Pools.ToDictionary(p => m.Ground.CellOf(m.Level.Grid!, p.Key.X, p.Key.Z), p => p.Value);
        Assert.Equal(IslandLevel.Sea, GroundWater.AtRim(m.Level.Grid!, pools)!.Value.Level);
        // no land in the three outer rows: past the edge of the grid the sheets of the far sea go on
        for (int r = 0; r < IslandLevel.Cells; r++)
            for (int c = 0; c < IslandLevel.Cells; c++)
                if (Math.Min(Math.Min(c, r), Math.Min(IslandLevel.Cells - 1 - c, IslandLevel.Cells - 1 - r)) <= 2)
                    Assert.True(m.Isle.Inland((c - 31.5f) * Cell, (r - 31.5f) * Cell) < -1, $"суша у края: {c}, {r}");
        // still water: the river and the pond; no surf in them
        int still = pools.Count(p => !p.Value.Sea);
        Assert.InRange(still, 30, 120);
        Assert.Equal(m.Isle.SeaCells, pools.Count - still);
        Assert.DoesNotContain(pools, p => p.Value.Sea && p.Key.Row is > 41 and < 53 && p.Key.Column is > 37 and < 43);
        // the houses are dry
        Assert.All(m.Isle.Maker.Pieces.SelectMany(p => p.Cells.Values), c => Assert.False(pools.ContainsKey(c)));
        output.WriteLine($"клеток моря {m.Isle.SeaCells}, стоячей воды {still}");

        // room for the sun and for torches among the lamps of every cell
        for (int r = 0; r < IslandLevel.Cells; r++)
            for (int c = 0; c < IslandLevel.Cells; c++)
                Assert.InRange(m.Isle.Maker.LampsOf(c, r).Count(), 0, IslandLevel.MostLamps);

        // the light from above reaches everything one walks on: it hangs from the top of the level so deep and no deeper
        var heights = LevelHeights.Read(m.Level);
        Assert.InRange(heights.Top - LevelHeights.LightDeep, -400, IslandLevel.Sea - 40);
        Assert.Null(LevelHeights.Needed(m.Game, m.Level, null, null, m.Terrain, laid: true));
    }

    [SkippableFact]
    public void The_module_is_told_of_the_open_sky_and_the_roofs()
    {
        var m = once.Get();
        Assert.True(OpenLevels.Is(m.Level.Grid));
        var lines = Encoding.ASCII.GetString(OpenLevels.Text([("exanima01.rfc", m.Isle.Level)])!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("eck-open 2", lines[0]);
        Assert.Contains("open exanima01", lines);
        // (what grows on the hill over the crypt is a roof of its own, over the same halls)
        var roofs = lines.Where(l => l.StartsWith("roof exanima01 Roof") && !l.Split(' ')[2].EndsWith('b')).ToList();
        var greens = Assert.Single(lines, l => l.StartsWith("roof exanima01 Roof") && l.Split(' ')[2].EndsWith('b'));
        var hill = Assert.Single(roofs, l => l.Contains(" over "));
        Assert.EndsWith($" over {Eck.Core.Levels.Island.HillMaker.Ceiling:0}", hill);
        Assert.Equal(hill.Split(' ')[2] + "b", greens.Split(' ')[2]);
        Assert.Equal(hill.Split(' ')[9..], greens.Split(' ')[9..]);
        var houses = m.Isle.Maker.Pieces.Where(p => p.Name != "Башня").ToList();
        Assert.Equal(houses.Count, roofs.Count);
        Assert.Equal(m.Isle.Maker.Pieces.Count - houses.Count, lines.Count(l => l.StartsWith("roof exanima01 Tower")));
        // every cell of a house is under its roof
        foreach (var piece in houses)
            Assert.Contains(roofs, l => piece.Cells.Values.All(c => (l + " ").Contains($" {c.Column},{c.Row} ")));
        // the levels of the game are left alone
        Assert.Null(OpenLevels.Text([("exanima01.rfc", m.Game.Read(StoryStart.Level))]));
        // the game hangs a mesh on the room the middle of its points lies in, and shows a roof whole only when that is the street
        var rooms = PieceSource.Rooms(m.Level.Grid!);
        int RoomOf(float x, float z) => rooms[(int)(MathF.Floor(z / Cell) + IslandLevel.Cells / 2) * IslandLevel.Cells + (int)MathF.Floor(x / Cell) + IslandLevel.Cells / 2];
        int street = RoomOf(m.Isle.Start.Feet.X, m.Isle.Start.Feet.Z);
        foreach (var node in m.Level.Nodes.Where(n => n.Name.Text.StartsWith("Roof") && n.Mesh?.PositionStream != null))
        {
            var points = Enumerable.Range(0, node.Mesh!.PositionStream!.Count).Select(node.Mesh.PositionStream.Vec3).ToList();
            var middle = (points.Aggregate(Vector3.Min) + points.Aggregate(Vector3.Max)) / 2;
            Assert.True(RoomOf(middle.X, middle.Z) == street, $"{node.Name.Text}: середина в клетке {CellOf(middle)}");
        }
    }

    [Fact]
    public void A_hill_goes_over_the_cells_between_the_rooms_too()
    {
        // a ring with nothing in its middle, a bay between two rooms; the nook of a corner stays outside
        (int, int)[] ring = [(1, 1), (2, 1), (3, 1), (1, 2), (3, 2), (1, 3), (2, 3), (3, 3)];
        Assert.Equal(ring.Append((2, 2)).Order(), HillMaker.Filled(ring).Order());
        (int, int)[] bay = [(1, 1), (1, 2), (1, 3), (2, 1), (2, 3), (3, 1)];
        Assert.Equal(bay.Append((2, 2)).Order(), HillMaker.Filled(bay).Order());
        // what is filled may make a bay of its neighbour
        (int, int)[] deep = [(1, 1), (1, 2), (1, 3), (2, 1), (2, 3), (3, 1), (3, 3)];
        Assert.Equal(deep.Concat([(2, 2), (3, 2)]).Order(), HillMaker.Filled(deep).Order());
    }

    /// <summary>The user's point 89: one fell through the hill over the crypt, was stopped by stones that stood out of it, fell into pits between the halls.</summary>
    [SkippableFact]
    public void One_hill_lies_over_the_crypt_without_pits_and_higher_than_any_of_its_stones()
    {
        var m = once.Get();
        var crypt = m.Isle.Maker.Pieces.Single(p => p.Name == "Склеп");
        var cells = crypt.Cells.Values.ToHashSet();
        var filled = HillMaker.Filled(cells);
        var node = m.Level.Nodes.Single(n => n.Name.Text.StartsWith("Roof") && (n.Flags2 & Eck.Core.Models.GameModel.Collides) != 0);
        var points = Enumerable.Range(0, node.Mesh!.PositionStream!.Count).Select(node.Mesh.PositionStream.Vec3).ToArray();
        var of = node.Mesh.List(node.Mesh.PositionStream.ListId)!.Indices;
        // (the game looks for what one stands on within the box of the mesh)
        Assert.All(points, p => Assert.True(MathF.Abs(p.X - node.BoundsCenter.X) <= node.BoundsHalf.X + 0.1f && MathF.Abs(p.Y - node.BoundsCenter.Y) <= node.BoundsHalf.Y + 0.1f && MathF.Abs(p.Z - node.BoundsCenter.Z) <= node.BoundsHalf.Z + 0.1f));
        var turf = new List<(Vector3 A, Vector3 B, Vector3 C)>[IslandLevel.Cells * IslandLevel.Cells];
        for (int t = 0; t + 2 < node.Mesh.Triangles.Length; t += 3)
        {
            var (a, b, c) = (points[of[node.Mesh.Triangles[t]]], points[of[node.Mesh.Triangles[t + 1]]], points[of[node.Mesh.Triangles[t + 2]]]);
            if (a.Y < 0)
                continue;
            for (int r = (int)MathF.Floor(MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) / Cell) + 32; r <= (int)MathF.Floor(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) / Cell) + 32; r++)
                for (int k = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) / Cell) + 32; k <= (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) / Cell) + 32; k++)
                    (turf[r * IslandLevel.Cells + k] ??= []).Add((a, b, c));
        }
        float? High(float x, float z)
        {
            float? best = null;
            foreach (var (a, b, c) in turf[((int)MathF.Floor(z / Cell) + 32) * IslandLevel.Cells + (int)MathF.Floor(x / Cell) + 32] ?? [])
            {
                float area = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (MathF.Abs(area) < 1)
                    continue;
                float u = ((x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z)) / area, v = ((b.X - a.X) * (z - a.Z) - (x - a.X) * (b.Z - a.Z)) / area;
                if (u >= -1e-3f && v >= -1e-3f && u + v <= 1.001f && a.Y + (b.Y - a.Y) * u + (c.Y - a.Y) * v is var y && (best == null || y > best))
                    best = y;
            }
            return best;
        }
        var doors = crypt.Doorways.Select(d => m.Isle.Maker.Middle(d.Column, d.Row) + TestFacilityLevel.Outward(d.Side) * (Cell / 2)).ToList();
        Assert.Single(doors);
        foreach (var (c, r) in filled)
            for (float dz = 25; dz < Cell; dz += 50)
                for (float dx = 25; dx < Cell; dx += 50)
                {
                    float x = (c - 32) * Cell + dx, z = (r - 32) * Cell + dz, edge = Enumerable.Range(-1, 3).SelectMany(j => Enumerable.Range(-1, 3).Select(i => (c + i, r + j))).Where(n => !filled.Contains(n))
                        .Select(n => Vector2.Distance(new Vector2(x, z), Vector2.Clamp(new Vector2(x, z), new Vector2((n.Item1 - 32) * Cell, (n.Item2 - 32) * Cell), new Vector2((n.Item1 - 31) * Cell, (n.Item2 - 31) * Cell)))).DefaultIfEmpty(Cell).Min();
                    // (the arch of the door stands out of it)
                    if (doors.Any(d => MathF.Abs(d.X - x) < 60 && MathF.Abs(d.Z - z) < 160))
                        continue;
                    var high = High(x, z);
                    Assert.True(high > (edge > 290 ? HillMaker.ArchTop + 12 : HillMaker.WallTop + 12), $"клетка {c}, {r}, место {x} {z}: {high}, до края {edge:0}");
                }
        // whatever of the halls stands in them is lower
        foreach (var f in m.Isle.Maker.Furniture.Where(f => CellOf(f.Position) is var at && cells.Contains(at)))
        {
            var lib = m.Game.ReadModel(new AssetPath("Objlib.rpk", f.Name.Text));
            foreach (var part in lib.Nodes.Where(n => n.Parent == 0 && n.Mesh?.PositionStream != null))
                foreach (var p in Enumerable.Range(0, part.Mesh!.PositionStream!.Count).Select(i => Vector3.Transform(part.Mesh.PositionStream.Vec3(i), f.LocalMatrix)))
                    if (p.Y > HillMaker.WallTop && High(p.X, p.Z) is { } over)
                        Assert.True(p.Y < over - 2, $"{f.Name.Text} {f.Position}: {p.Y:0} и дёрн {over:0}");
        }
        // under a hill there is a ceiling over every hall, and earth behind the holes of the walls
        Assert.Single(m.Level.Nodes, n => n.Name.Text.StartsWith("Lid"));
        Assert.Single(m.Level.Nodes, n => n.Name.Text.StartsWith("Soil"));
    }

    [SkippableFact]
    public void Its_set_of_grounds_names_pictures_the_game_has_and_brushes_it_can_reckon()
    {
        var m = once.Get();
        var set = FtbPalette.Read(IslandPalette.File(m.Game));
        Assert.Equal(IslandPalette.Name, set.Title);
        // the second input is a table the game never fills: whatever asks for it comes out black
        Assert.DoesNotContain(set.Brushes, b => b.Input == 2);
        Assert.Contains(FtbPalette.Read(m.Game.Read(new AssetPath("Resource.rpk", "uwb6g.ftb"))).Brushes, b => b.Input == 2);
        foreach (var name in new[] { "Mat Sand", "Mat Surf" })
        {
            var sand = set.Materials[set.MaterialIndex(name)];
            Assert.All(new[] { sand.Diffuse, sand.NormalMap, sand.Gloss, sand.Mask }, t => Assert.NotNull(m.Game.FindTextureFile(t)));
        }
        var file = RftFile.Read(m.Ground.Write());
        Assert.Equal(IslandPalette.Name, file.Palette);
        Assert.All(file.Blocks, b => Assert.InRange(b.Layers.Count, 1, LevelTerrain.MaxLayers));
        Assert.All(file.Blocks.SelectMany(b => b.Layers.Select(l => l.Name)).Distinct(StringComparer.OrdinalIgnoreCase), n => Assert.True(set.Knows(n), n));
        // out of the project's file the ground comes as it was made, the rows beyond the edges of its blocks too
        var made = m.Isle.Maker.Ground.ToFile([]);
        foreach (var b in made.Blocks)
        {
            var o = file.Blocks.Single(x => x.X == b.X && x.Y == b.Y);
            for (int z = b.Y == 0 ? 1 : 0; z < (b.Y == made.Height - 1 ? RftFile.Samples - 2 : RftFile.Samples); z++)
                for (int x = b.X == 0 ? 1 : 0; x < (b.X == made.Width - 1 ? RftFile.Samples - 2 : RftFile.Samples); x++)
                    if (MathF.Abs(b.Heights[z * RftFile.Samples + x] - o.Heights[z * RftFile.Samples + x]) * RftFile.HeightScale > 0.01f)
                        Assert.Fail($"кусок {b.X}, {b.Y}, точка {x}, {z}: {b.Heights[z * RftFile.Samples + x]} и {o.Heights[z * RftFile.Samples + x]}");
        }
    }

    [SkippableFact]
    public void A_project_gets_it_ready_made_and_keeps_what_it_had()
    {
        var m = once.Get();
        using var t = new TempDir();
        string was = IslandStore.Folder;
        IslandStore.Folder = t.Sub("ready");
        try
        {
            // made again, it is the same to the last byte
            var ready = IslandStore.Ready(m.Game, m.Globals);
            Assert.True(m.Isle.Level.AsSpan().SequenceEqual(IslandStore.File(m.Game, m.Globals)), "уровень вышел другим");
            Assert.True(m.Isle.Ground.AsSpan().SequenceEqual(LevelGrounds.Find(ready, StartLevels.Island)), "земля вышла другой");

            var project = EckProject.Create(t.Sub("p"), "p", m.Game.Install);
            Assert.Equal(StartLevels.Island, StartLevels.Of(project));
            Assert.False(IslandStore.In(project));
            LevelSkies.Keep(project, StartLevels.Island, new LevelSky { Hour = 22 });
            IslandStore.Lay(m.Game, m.Globals, project);
            Assert.True(IslandStore.In(project));
            Assert.Equal(22, LevelSkies.Find(project, StartLevels.Island)!.Hour);
            Assert.InRange(Vector3.Distance(m.Isle.Start.Feet, LevelStarts.Find(project, StartLevels.Island)!.Feet), 0, 0.01f);
            Assert.Equal("Гас", TradeEdits.Find(project, StartLevels.Island, m.Isle.TraderNumber)!.Name);
            Assert.Equal(IslandLevel.Money, TradeEdits.Load(project).Start);
            Assert.Single(TalkEdits.Load(project), k => k.Id == IslandLevel.TalkId);
            Assert.False(Hero.IsPlain(Hero.Load(project)));

            // laid once more it does not touch what the user has made of it; asked for anew, it comes back
            byte[] Kept() => File.ReadAllBytes(project.LevelPath(project.FindLevel(StartLevels.Island)!));
            var changed = new LevelDocument(StartLevels.Island, Kept());
            changed.AddPlacement("barrel wdo1 a01", Matrix4x4.CreateTranslation(-1200, 0, 5000));
            project.SaveLevel(StartLevels.Island, changed.Write(), 1);
            IslandStore.Lay(m.Game, m.Globals, project);
            Assert.False(m.Isle.Level.AsSpan().SequenceEqual(Kept()));
            IslandStore.Lay(m.Game, m.Globals, project, anew: true);
            Assert.True(m.Isle.Level.AsSpan().SequenceEqual(Kept()));

            // an island of an earlier build of the kit that nobody has touched makes room for the new one, its file goes to the backups; one that somebody has touched stays
            Assert.True(IslandStore.Untouched(project));
            Assert.False(IslandStore.Lay(m.Game, m.Globals, project));
            var earlier = changed.Write();
            project.SaveLevel(StartLevels.Island, earlier, 0);
            Assert.False(IslandStore.Untouched(project));
            Assert.False(IslandStore.Lay(m.Game, m.Globals, project));
            string Hash(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
            File.AppendAllText(Path.Combine(IslandStore.Folder, "made.txt"), $"{Hash(earlier)} {Hash(LevelGrounds.Find(project, StartLevels.Island)!)}\n");
            Assert.True(IslandStore.Untouched(project));
            LevelSkies.Keep(project, StartLevels.Island, new LevelSky { Hour = 21 });
            Assert.True(IslandStore.Lay(m.Game, m.Globals, project));
            Assert.True(m.Isle.Level.AsSpan().SequenceEqual(Kept()));
            Assert.Equal(21, LevelSkies.Find(project, StartLevels.Island)!.Hour);
            Assert.Contains(Directory.EnumerateFiles(Path.Combine(project.Directory, "backups"), "*", SearchOption.AllDirectories), f => File.ReadAllBytes(f).AsSpan().SequenceEqual(earlier));
        }
        finally
        {
            IslandStore.Folder = was;
        }
    }

    [SkippableFact]
    public void A_mod_with_it_holds_only_what_its_author_changed()
    {
        var m = once.Get();
        using var t = new TempDir();
        string was = IslandStore.Folder;
        IslandStore.Folder = t.Sub("ready");
        try
        {
            var project = EckProject.Create(t.Sub("p"), "Мой остров", m.Game.Install);
            IslandStore.Lay(m.Game, m.Globals, project);
            var doc = new LevelDocument(StartLevels.Island, File.ReadAllBytes(project.LevelPath(project.FindLevel(StartLevels.Island)!)));
            doc.AddPlacement("barrel wdo1 a01", Matrix4x4.CreateTranslation(-600, -90, 12_600));
            project.SaveLevel(StartLevels.Island, doc.Write(), 1);
            project.ModMoves = false;
            var content = ModBuilder.Collect(m.Game, project, startRoom: true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var mod = ModBuilder.Build(m.Game, project.Id, new ModInfo("Остров"), content, t.Sub("isle.eckmod"));
            output.WriteLine($"мод {mod.Bytes / 1024:N0} КБ за {clock.Elapsed.TotalSeconds:0.0} с: " + string.Join("; ", mod.Manifest.Changes.Select(c => $"{c.Kind} {c.Entry} {c.Made}")));
            Assert.Equal(ModManifest.IslandFormat, mod.Manifest.Format);
            Assert.Equal(["eckisle.ftb", "exanima01.rfc", "exanima01.rft"], mod.Manifest.Changes.Where(c => c.Made == ModChange.MadeIsland).Select(c => c.Entry).Order());
            Assert.Contains("Остров вместо первого уровня (exanima01)", mod.Manifest.Lines);
            // (its sky was looked for under the start room till 0.9.78: the island lay in the dark in every mod)
            var sky = Assert.Single(mod.Manifest.Skies!);
            Assert.Equal((StoryStart.Level.ToString(), true), (sky.Level, sky.Sky.OpenAir));
            // a level of five megabytes and a ground of forty-five: next to nothing of them goes along
            Assert.InRange(mod.Bytes, 1, 1_200_000);

            // what the player's installer makes of his own game is what the author has
            var plan = ModInstaller.Plan(m.Game, [ModPackage.Open(mod.File)]);
            Assert.Empty(plan.Problems);
            using var archive = Eck.Core.Formats.Rpk.RpkArchive.Open(Path.Combine(m.Game.Install.Directory, "Resource.rpk"));
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in plan.Overrides.Single(o => o.PackageFileName.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase)).BuildItems(archive))
                if (item.Name.StartsWith("exanima01.", StringComparison.OrdinalIgnoreCase) || item.Name.StartsWith("eckisle", StringComparison.OrdinalIgnoreCase))
                {
                    using var ms = new MemoryStream();
                    item.Data.CopyTo(ms);
                    files[item.Name] = ms.ToArray();
                }
            byte[] Of(string entry) => files[entry];
            var level = RfcReader.Parse(Of("exanima01.rfc"));
            Assert.Contains(level.Placements, p => p.Name.Text == "barrel wdo1 a01" && Vector3.Distance(p.Position, new(-600, -90, 12_600)) < 1);
            Assert.True(OpenLevels.Is(level.Grid));
            Assert.Equal(IslandPalette.File(m.Game), Of("eckisle.ftb"));
            Assert.True(Of("exanima01.rft").AsSpan().SequenceEqual(content.Levels.Single(l => l.Target.Entry == "exanima01.rft").Data));
            Assert.NotNull(plan.Open);
        }
        finally
        {
            IslandStore.Folder = was;
        }
    }

    /// <summary>
    /// In the game's walls a window is a hole with a black plate behind it (the user's point 75): on the island every one has a pane, the day in it for who is in the room; no two walls stand one through the other.
    /// </summary>
    [SkippableFact]
    public void The_houses_have_windows_where_the_games_walls_have_black_holes()
    {
        var m = once.Get();
        var (game, isle, level) = (m.Game, m.Isle, m.Level);
        var grid = level.Grid!;
        var look = new WallLook(game, grid);
        var panes = level.Nodes.Where(n => n.Name.Text.StartsWith("Pane", StringComparison.Ordinal)).Select(n =>
        {
            var stream = n.Mesh!.PositionStream!;
            var points = Enumerable.Range(0, stream.Count).Select(k => Vector3.Transform(stream.Vec3(k), n.LocalMatrix)).ToList();
            return (Min: points.Aggregate(Vector3.Min), Max: points.Aggregate(Vector3.Max), Material: n.Mesh.Groups[0].Material.Text);
        }).ToList();
        int holes = 0;
        var bare = new List<string>();
        var through = new List<string>();
        var houses = isle.Maker.Pieces.Where(p => p.Options.Facade != null && p.Name is not ("Склеп" or "Башня")).SelectMany(p => p.Cells.Values).ToHashSet();
        var fronts = houses.SelectMany(h => Enumerable.Range(0, 4).Select(s => RoomGrid.Neighbour(h.Column, h.Row, s))).Where(n => isle.Maker.OwnerOf(n.Column, n.Row) == -1).ToHashSet();
        foreach (var (c, r) in houses.Concat(fronts))
                for (int side = 0; side < 4; side++)
                {
                    int i = r * grid.Width + c;
                    var next = RoomGrid.Neighbour(c, r, side);
                    if ((grid.Walls[i] >> (4 * side) & 0xF) != 7 || !houses.Contains((c, r)) && !houses.Contains((next.Column, next.Row)))
                        continue;
                    foreach (var dark in look.DarkOf(c, r, side))
                    {
                        // (a cell with a round or a slanting wall is not seen whole from its middle)
                        if (dark.Dots > 1000 && !dark.Window && (grid.Sets[i] & 0x0FFF0000) == 0)
                            through.Add($"{c},{r}/{side} {dark}");
                        if (!dark.Window)
                            continue;
                        holes++;
                        var middle = grid.CellCentre(c, r);
                        var at = Vector3.Transform(new Vector3((dark.Left + dark.Right) / 2, (dark.Bottom + dark.Top) / 2, dark.Deep), LevelGridBuilder.SideRotation(side, new Vector3(middle.X, 0, middle.Y)));
                        if (!panes.Exists(p => Vector3.Distance(Vector3.Clamp(at, p.Min, p.Max), at) < 4))
                            bare.Add($"{c},{r}/{side} {dark}");
                    }
                }
        output.WriteLine($"holes {holes}, panes {panes.Count} ({panes.Count(p => p.Material == WindowMaker.Day)} with the day in them); through: {string.Join("; ", through)}");
        Assert.True(holes > 20);
        Assert.Equal(isle.Windows, panes.Count);
        Assert.InRange(panes.Count(p => p.Material == WindowMaker.Day), 12, panes.Count - 8);
        Assert.Empty(bare);
        Assert.Empty(through);
        var glass = level.Materials.Where(m => m.Name.Text.StartsWith("eckpane", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, glass.Count);
        Assert.All(glass, m => Assert.True(m.Shines && m.Layers.Count > 0));
    }

    [Fact]
    public void A_project_that_had_changed_the_room_goes_on_with_it()
    {
        using var t = new TempDir();
        Assert.Equal(StartLevels.Island, StartLevels.Of(null));
        var project = EckProject.Create(t.Sub("p"), "p", null);
        Assert.Equal(StartLevels.Island, StartLevels.Of(project));
        project.SaveLevel(StartLevels.Room, [1, 2, 3], 1);
        Assert.Equal(StartLevels.Room, StartLevels.Of(project));
        StartLevels.Choose(project, StartLevels.Island);
        Assert.Equal(StartLevels.Island, StartLevels.Of(EckProject.Load(t.Sub("p"))));
        StartLevels.Choose(project, StartLevels.Room);
        Assert.Equal(StartLevels.Room, StartLevels.Of(EckProject.Load(t.Sub("p"))));
        File.WriteAllText(project.ScenePath(StartLevels.RelativePath), "{");
        Assert.Equal(StartLevels.Room, StartLevels.Of(project));
        Assert.True(StartLevels.IsIsland(StartLevels.Island) && !StartLevels.IsRoom(StartLevels.Island) && StartLevels.IsRoom(StartLevels.Room));
    }

    [Fact]
    public void Bare_walls_of_earth_slide_and_what_may_not_move_stays()
    {
        var ground = new GroundCanvas(8, 8, "x", "a");
        for (int z = 0; z < ground.H; z++)
            for (int x = 0; x < ground.W; x++)
                ground.Heights[z * ground.W + x] = x < ground.W / 2 ? 0 : 300;
        double whole = ground.Heights.Sum(h => (double)h);
        ground.Ease(1.2f, (_, z) => z > 40);
        float steepest = 0;
        for (int x = 1; x < ground.W - 2; x++)
            steepest = MathF.Max(steepest, MathF.Abs(ground.Heights[120 * ground.W + x + 1] - ground.Heights[120 * ground.W + x]));
        Assert.InRange(steepest, 1, 1.2f * GroundCanvas.Step * 1.35f);
        Assert.Equal(300, ground.Heights[20 * ground.W + ground.W / 2]);
        Assert.Equal(0, ground.Heights[20 * ground.W + ground.W / 2 - 1]);
        // what falls from the top lies at the foot
        Assert.Equal(1, ground.Heights.Sum(h => (double)h) / whole, 2);
    }
}
