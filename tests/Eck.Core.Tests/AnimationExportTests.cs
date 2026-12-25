using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Export;
using SharpGLTF.Schema2;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Motions of people and creatures as a GLB (<see cref="AnimationExport"/>, 0.9.50).</summary>
public class AnimationExportTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void The_human_walks_in_the_file_as_the_game_s_keys_say()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var file = t.Sub("human.glb");
        var made = AnimationExport.Save(game, 1, file);
        var motions = HumanoidMotions.Load(game)!;
        Assert.Equal(48, motions.SlotNames.Count);
        var gltf = ModelRoot.Load(file);
        var skin = Assert.Single(gltf.LogicalSkins);
        Assert.Equal((18, made.Motions.Count), (skin.JointsCount, gltf.LogicalAnimations.Count));
        output.WriteLine($"{made.Race}: костей {made.Bones}, вершин {made.Vertices}, движений {made.Motions.Count}: {string.Join(", ", made.Motions.Select(m => m.Name))}; {new FileInfo(file).Length / 1024} КБ");
        Assert.Contains(made.Motions, m => m.Name == "Walk");

        // every key of the walk and of the lying pose: each joint where the game's own way of posing puts it
        var skeleton = BodySkeleton.From(game.ReadModel(new AssetPath("Resource.rpk", "humanbase.rfc")));
        foreach (var name in new[] { "Walk", "Idle", "Unconcious 1", "Run" })
        {
            var motion = made.Motions.First(m => m.Name == name).Motion;
            var animation = gltf.LogicalAnimations.First(a => a.Name == name);
            foreach (var key in motion.Keys)
            {
                var posed = skeleton.Pose(key);
                float time = (key.Time - motion.Keys[0].Time) / 100;
                for (int j = 0; j < skin.JointsCount; j++)
                {
                    var node = skin.GetJoint(j).Joint;
                    int bone = BodySkeleton.Number(node.Name);
                    var world = node.GetWorldMatrix(animation, time);
                    Assert.True(Vector3.Distance(world.Translation * 100, posed[bone].Translation) < 0.05f, $"{name} t {time} {node.Name}: {world.Translation * 100} вместо {posed[bone].Translation}");
                }
            }
            // it loops: the end is the beginning
            if (motion.Loops)
            {
                float end = (motion.Keys[^1].Time - motion.Keys[0].Time + motion.Keys[0].Time) / 100;
                var hand = skin.GetJoint(16).Joint;
                Assert.Equal(end, animation.Duration, 3);
                Assert.True(Vector3.Distance(hand.GetWorldMatrix(animation, 0).Translation, hand.GetWorldMatrix(animation, end).Translation) < 1e-3f);
            }
        }
    }

    [SkippableFact]
    public void Other_races_have_bodies_with_motions_too_and_the_whole_file_fits_one()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        Assert.All(RaceTable.Load(game).Values, r => Assert.True(AnimationExport.RaceOf(game, r.BodyPath) is { } first && RaceTable.Load(game)[first].Body == r.Body));
        foreach (var race in RaceTable.Load(game).Values.Where(r => r.Id is 2 or 12 or 15 or 17).OrderBy(r => r.Id))
        {
            var made = AnimationExport.Save(game, race.Id, t.Sub($"race{race.Id}.glb"), AnimationExport.MotionsOf(HumanoidMotions.Load(game)!, race.MotionSet).Take(3).ToList());
            var gltf = ModelRoot.Load(made.File);
            output.WriteLine($"{race.Name}: костей {made.Bones}, вершин {made.Vertices}, {string.Join(", ", made.Motions.Select(m => m.Name))}");
            Assert.Equal(3, gltf.LogicalAnimations.Count);
            Assert.True(made.Vertices > 300 && gltf.LogicalSkins[0].JointsCount == made.Bones);
        }
        var all = AnimationExport.All(HumanoidMotions.Load(game)!);
        Assert.Equal(369, all.Count);
        Assert.Equal(369, all.Select(m => m.Name).Distinct().Count());
        var whole = AnimationExport.Save(game, 1, t.Sub("all.glb"), all);
        output.WriteLine($"весь файл движений: {whole.Motions.Count}, {new FileInfo(whole.File).Length / 1024} КБ");
        // with a sword the walk is another one
        var motions = HumanoidMotions.Load(game)!;
        Assert.NotSame(AnimationExport.MotionsOf(motions, "Default").First(m => m.Name == "Idle").Motion, AnimationExport.MotionsOf(motions, "Default", 0x1).First(m => m.Name == "Idle").Motion);
    }
}
