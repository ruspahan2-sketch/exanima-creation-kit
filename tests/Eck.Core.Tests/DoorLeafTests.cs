using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Doors as they stand in the levels: the poses of their leaves (<see cref="NodePose"/>, <see cref="DoorLeaf"/>, 0.9.50).</summary>
public class DoorLeafTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_pose_of_the_levels_names_a_node_and_is_written_back_as_it_was()
    {
        using var game = GameData.Open(RealGame.Require());
        var models = new Dictionary<string, ModelNode[]?>(StringComparer.OrdinalIgnoreCase);
        ModelNode[]? Nodes(AssetPath path)
        {
            if (!models.TryGetValue(path.ToString(), out var n))
                models[path.ToString()] = n = game.FindEntry(path) == null ? null : ModelNode.Of(game.ReadModel(path));
            return n;
        }
        int poses = 0, moved = 0, missing = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            var globals = LevelObjects.Globals.Load(game);
            var objects = LevelObjects.Read(file, globals).Where(o => o.ModelPath != null).Select(o => (o.ModelPath!.Value, o.Instance.LocalMatrix, o.Instance.SubChunks));
            foreach (var (model, at, chunks) in objects.Concat(file.Placements.Select(p => (new AssetPath(LevelScene.Library, p.Name.Text), p.LocalMatrix, p.SubChunks))))
            {
                var own = NodePose.Read(chunks);
                if (own.Count == 0)
                    continue;
                foreach (var (p, raw) in own.Zip(chunks.Where(c => c.Type == TestFacilityLevel.PoseChunk)))
                {
                    poses++;
                    Assert.Equal(raw.Data, p.Write().Data);
                }
                if (Nodes(model) is not { } nodes)
                    continue;
                foreach (var p in own.Where(p => !nodes.Any(n => string.Equals(n.Name, p.Node, StringComparison.OrdinalIgnoreCase))))
                {
                    missing++;
                    output.WriteLine($"{path.Entry} {model}: узла «{p.Node}» нет");
                }
                if (NodePose.Moves(nodes, own, at) is { } moves)
                    moved++;
            }
        }
        output.WriteLine($"поз {poses}, объектов с ними {moved}, без узла {missing}");
        Assert.True(poses > 4500);
        Assert.True(missing < 5);
    }

    [SkippableFact]
    public void Leaves_of_the_game_s_doors_stand_between_shut_and_wide_open()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var models = new Dictionary<string, RfcFile>(StringComparer.OrdinalIgnoreCase);
        var seen = new SortedDictionary<string, (int All, int Shut, float Min, float Max, DoorLeaf Leaf)>();
        int outside = 0, all = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            foreach (var o in LevelObjects.Read(file, globals).Where(o => o is { Category: LevelObjectKind.Door, ModelPath: not null }))
            {
                var model = o.ModelPath!.Value;
                if (!models.TryGetValue(model.Entry, out var rfc))
                    models[model.Entry] = rfc = game.ReadModel(model);
                var poses = NodePose.Read(o.Instance.SubChunks);
                foreach (var (leaf, opening) in DoorLeaf.Read(rfc, o.Instance.LocalMatrix, o.Instance.SubChunks))
                {
                    if (!poses.Any(p => p.Node == leaf.Node))
                        continue;
                    all++;
                    var key = $"{model.Entry} · {leaf.Node}";
                    var v = seen.TryGetValue(key, out var x) ? x : (0, 0, 1f, 0f, leaf);
                    seen[key] = (v.Item1 + 1, v.Item2 + (MathF.Abs(opening) * leaf.Travel < 2 ? 1 : 0), MathF.Min(v.Item3, opening), MathF.Max(v.Item4, opening), leaf);
                    if (opening * leaf.Travel < -4 || (opening - 1) * leaf.Travel > 4)
                    {
                        outside++;
                        output.WriteLine($"  {path.Entry} {key}: {opening:0.00} × {leaf.Travel:0}");
                    }
                }
            }
        }
        foreach (var (key, v) in seen)
            output.WriteLine($"{key}: {v.All}, закрыто {v.Shut}, {v.Min:0.00}…{v.Max:0.00}, ход {v.Leaf.Travel:0.0} {(v.Leaf.Slides ? "см" : "°")}");
        output.WriteLine($"створок {all}, за пределами хода {outside}");
        Assert.True(all > 900);
        Assert.True(outside <= all / 50);
    }

    [SkippableFact]
    public void Doors_of_the_game_stand_in_its_doorways_as_the_kit_puts_them()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var fits = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        int inside = 0, exact = 0, fitting = 0, other = 0, otherFits = 0, found = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            if (file.Grid is not { } grid)
                continue;
            var places = Doorways.All(grid).ToHashSet();
            var doors = LevelObjects.Read(file, globals).Where(o => o is { Category: LevelObjectKind.Door, ModelPath: not null }).ToList();
            foreach (var o in doors)
            {
                bool fit = fits.TryGetValue(o.Model!, out var f) ? f : fits[o.Model!] = Doorways.Fits(game.ReadModel(o.ModelPath!.Value));
                var m = o.Instance.LocalMatrix;
                var spot = GridBrush.DoorwayOf(grid, m) is var (c, r, side) ? places.Where(p => p.Column == c && p.Row == r && p.Side == side).Cast<DoorwayPlace?>().FirstOrDefault() : null;
                if (spot is not { } place)
                {
                    other++;
                    otherFits += fit ? 1 : 0;
                    continue;
                }
                var cell = place.Cell;
                inside++;
                fitting += fit ? 1 : 0;
                if (!fit)
                    output.WriteLine($"{path.Entry} {o.Model}: стоит в проёме, а по модели — не дверь проёма");
                var d = place.Door;
                if (Vector3.Distance(d.Translation, m.Translation) < 6 && MathF.Abs(d.M11 - m.M11) + MathF.Abs(d.M13 - m.M13) < 0.05f)
                    exact++;
                // taken away, its doorway is the nearest free one from where it stood
                if (inside % 7 == 0 && Doorways.Nearest(grid, m.Translation + 0.4f * (place.Middle - cell), 600, doors.Where(x => x != o).Select(x => x.Instance.LocalMatrix)) is { } near &&
                    (near == place || near == place.Other))
                    found++;
                Assert.Equal(place, place.Other.Other);
            }
        }
        output.WriteLine($"в проёмах {inside}: точно там же, где ставит комплект, {exact}, по модели — двери проёма {fitting}; прочих {other} (из них дверей проёма {otherFits}); свой проём найден {found} из {inside / 7}");
        Assert.True(inside > 600 && exact > inside * 0.97 && fitting > inside * 0.97);
        Assert.True(found >= inside / 7 - 3);
    }

    [SkippableFact]
    public void Handles_of_the_game_s_levers_are_up_until_they_signal()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        int up = 0, down = 0, swappedUp = 0, swappedDown = 0, asPut = 0, all = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            var own = file.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;
            foreach (var o in LevelObjects.Read(file, globals).Where(o => o is { ModelPath: not null, Trigger: null }))
            {
                var part = (o.Instance.UsesLevelTemplate ? own! : globals.Database).Part(o.Instance.TemplateId, RdbPart.Operative);
                // levers of doors and mechanisms (class 3; 3/6 are the lamps' taps)
                if (part is not { Length: >= 16 } || part[0] != 3 || part[1] == 6 || OperativeFields.Target(part, LinkField.A) == 0)
                    continue;
                var model = game.ReadModel(o.ModelPath!.Value);
                if (LeverHandle.IsUp(model, o.Instance.LocalMatrix, o.Instance.SubChunks) is not { } high)
                    continue;
                all++;
                bool swapped = (OperativeFields.Flags(part) & 1) != 0;
                if (swapped) { if (high) swappedUp++; else swappedDown++; }
                else if (high) up++;
                else down++;
                // put by the kit to the same end it stands where the level has it
                var mine = NodePose.Read(LeverHandle.Pose(model, o.Instance.LocalMatrix, [], high))[0];
                var theirs = NodePose.Read(o.Instance.SubChunks).First(p => p.Node == mine.Node);
                if (Vector3.Distance(Vector3.Transform(new Vector3(0, 40, 0), mine.Place), Vector3.Transform(new Vector3(0, 40, 0), theirs.Place)) < 1.5f)
                    asPut++;
            }
        }
        output.WriteLine($"рычагов {all}: ручка вверху {up}, внизу {down}; с обратными концами: вверху {swappedUp}, внизу {swappedDown}; там же, где ставит комплект, {asPut}");
        Assert.True(up > 40 && down < 8);
        Assert.True(swappedDown > swappedUp);
        Assert.True(asPut >= all - 3);
    }

    [SkippableFact]
    public void A_door_is_opened_and_shut_by_its_pose_and_what_hangs_on_it_goes_along()
    {
        using var game = GameData.Open(RealGame.Require());
        var model = game.ReadModel(new AssetPath("Objects.rpk", "Door UW01A"));
        var at = Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(1200, 30, -400);
        // no pose: as in the model, half open
        var leaf = Assert.Single(DoorLeaf.Of(model));
        Assert.Equal(0.5f, Assert.Single(DoorLeaf.Read(model, at, [])).Opening, 2);
        var shut = DoorLeaf.Pose(model, at, [], _ => 0);
        var pose = Assert.Single(NodePose.Read(shut));
        Assert.Equal(("UW01_Door", "Knocker A"), (pose.Node, Assert.Single(pose.On).Node));
        Assert.Equal(0f, DoorLeaf.Read(model, at, shut)[0].Opening, 3);
        // shut, the leaf is square to the frame
        Matrix4x4.Invert(at, out var back);
        var inside = pose.Place * back;
        Assert.Equal(1f, inside.M11, 4);
        // other sub-chunks stay; the knocker keeps its place on the leaf
        var other = new RfcRawChunk(0x3DE0ECDB, [1, 2, 3]);
        var open = DoorLeaf.Pose(model, at, [other, .. shut], _ => 0.75f);
        Assert.Same(other, open[0]);
        Assert.Equal(0.75f, DoorLeaf.Read(model, at, open)[0].Opening, 3);
        var turned = Assert.Single(NodePose.Read(open));
        Assert.True(NodePose.Same(LevelDocument.Delta(pose.Place, pose.On[0].Place) , LevelDocument.Delta(pose.Place, pose.On[0].Place)));
        Assert.True(Vector3.Distance(Vector3.Transform(pose.On[0].Place.Translation, LevelDocument.Delta(pose.Place, turned.Place)), turned.On[0].Place.Translation) < 0.01f);
        // a leaf left alone keeps its bytes
        Assert.Equal(open[1].Data, DoorLeaf.Pose(model, at, open, _ => null)[1].Data);
        // a gate that slides: 170 cm aside
        var gate = Assert.Single(DoorLeaf.Of(game.ReadModel(new AssetPath("Objects.rpk", "PortCullis UWA"))));
        Assert.True(gate.Slides);
        Assert.Equal(170f, gate.Travel, 1);
        Assert.Equal(170f, gate.At(1).Translation.X - gate.At(0).Translation.X, 1);
        Assert.Equal(95.7f, leaf.Travel, 1);
    }
}
