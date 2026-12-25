using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The build of a character's body (<see cref="BodyBuild"/>, <see cref="BodyMorphs"/>, 0.9.45).</summary>
public class BodyShapeTests(ITestOutputHelper output)
{
    private static readonly AssetPath Skin = new("Resource.rpk", "humanmorph.rfc"), Body = new("Resource.rpk", "humanbase.rfc");

    /// <summary>
    /// The levels' lying bodies were left by the game itself, each with its own build: the distance from a joint to the
    /// next one must be the morphed skeleton's, not the plain one's.
    /// </summary>
    [SkippableFact]
    public void The_joints_of_the_lying_bodies_are_where_the_morphs_put_them()
    {
        using var game = GameData.Open(RealGame.Require());
        var morphs = BodyMorphs.From(game.ReadModel(Skin))!;
        var plain = BodySkeleton.From(game.ReadModel(Body));
        double plainSum = 0, ownSum = 0;
        int bodies = 0;
        foreach (var name in new[] { "exanima01.rfc", "exanima02.rfc", "exanima05_sw.rfc", "exanima07_sw.rfc" })
        {
            var level = game.ReadModel(new AssetPath("Resource.rpk", name));
            if (LevelCreatures.BaseChunk(level) is not { } chunk)
                continue;
            var cb = CreatureBase.Parse(chunk);
            foreach (var c in LevelCreatures.Records(level).Where(c => c.HasPose && c.FromLevelBase))
            {
                if (cb.Record(c.Template) is not { } r || CharacterLook.Read(r)?.RaceId != 1 || BodyBuild.Read(r) is not { } build || c.PoseBones(plain.Order) is not { } bones)
                    continue;
                float Gap(BodySkeleton s) => s.Parent.Where(kv => kv.Value > 0)
                    .Average(kv => MathF.Abs(Vector3.Distance(s.Rest[kv.Key].Translation, s.Rest[kv.Value].Translation) -
                                             Vector3.Distance(bones[kv.Key].Translation, bones[kv.Value].Translation)));
                float before = Gap(plain), after = Gap(plain.With(morphs, build.Weights()));
                plainSum += before;
                ownSum += after;
                bodies++;
                output.WriteLine($"{name} {CharacterRecord.Name(r),-14} рост {build.Height:0.00} полнота {build.Fat:0.00} мягкость {build.Soft:0.00} возраст {build.Age:0.00} " +
                                 $"гниль {build.Decay:0.00} {(build.Female ? "ж" : "м")}: кости {before:0.00} → {after:0.00} см");
            }
        }
        output.WriteLine($"тел {bodies}: в среднем {plainSum / bodies:0.000} → {ownSum / bodies:0.000} см");
        Assert.True(bodies >= 5);
        Assert.InRange(ownSum / bodies, 0, 0.08);       // 0.04 cm; the plain skeleton is 0.6 cm off
        Assert.True(plainSum > ownSum * 8);
    }

    [SkippableFact]
    public void The_skins_morphs_read_and_do_what_their_names_say()
    {
        using var game = GameData.Open(RealGame.Require());
        var morphs = BodyMorphs.From(game.ReadModel(Skin))!;
        Assert.Equal((18, 2286), (morphs.Joints.Length, morphs.Points.Length));
        Assert.NotNull(BodyMorphs.From(game.ReadModel(new AssetPath("Resource.rpk", "ancientmorph.rfc"))));
        Assert.Null(BodyMorphs.From(game.ReadModel(Body)));
        // the points of the block are the points of the drawn mesh
        var mesh = game.ReadModel(Skin).Nodes.First(n => n.Mesh != null).Mesh!.PositionStream!;
        for (int i = 0; i < morphs.Points.Length; i += 97)
            Assert.Equal(BitConverter.ToSingle(mesh.Data, 12 * i), morphs.Points[i].X);

        (float Tall, float Belly, float Arm) Shape(BodyBuild b)
        {
            var v = morphs.Morph(b.Weights());
            // the same points of the plain body: the crown and the heels, the front of the belly, an upper arm's girth
            int crown = Index(p => p.Y), heel = Index(p => -p.Y);
            int belly = Index(p => MathF.Abs(p.X) < 10 && MathF.Abs(p.Y - 8) < 8 ? p.Z : -99);
            var arm = Enumerable.Range(0, v.Length).Where(i => morphs.Points[i].X is > 24 and < 30).ToList();
            float girth = arm.Max(i => v[i].Z) - arm.Min(i => v[i].Z);
            return (v[crown].Y - v[heel].Y, v[belly].Z, girth);
        }
        int Index(Func<Vector3, float> of) => Enumerable.Range(0, morphs.Points.Length).MaxBy(i => of(morphs.Points[i]));

        var middle = new BodyBuild(0.5f, 0.5f, 0, 0, 0, false);
        var plain = Shape(BodyBuild.Plain);
        Assert.All(BodyBuild.Plain.Weights(), w => Assert.Equal(0, w, 5));
        var (tall, small, fat, thin, strong, old, woman) = (Shape(middle with { Height = -1 }), Shape(middle with { Height = 1 }), Shape(middle with { Fat = 1 }),
            Shape(middle with { Fat = 0 }), Shape(middle with { Soft = 0 }), Shape(middle with { Age = 1 }), Shape(middle with { Female = true }));
        var mid = Shape(middle);
        output.WriteLine($"рост {plain.Tall:0.0}: высокий {tall.Tall:0.0}, низкий {small.Tall:0.0}; живот: худой {thin.Belly:0.0}, средний {mid.Belly:0.0}, толстый {fat.Belly:0.0}, старый {old.Belly:0.0}; " +
                         $"рука: средняя {mid.Arm:0.0}, сильная {strong.Arm:0.0}, старая {old.Arm:0.0}, женская {woman.Arm:0.0}");
        Assert.InRange(tall.Tall - mid.Tall, 11, 16);
        Assert.InRange(mid.Tall - small.Tall, 11, 16);
        Assert.True(fat.Belly > mid.Belly + 4 && mid.Belly > thin.Belly && old.Belly > mid.Belly);
        Assert.True(strong.Arm > mid.Arm && mid.Arm > old.Arm && mid.Arm > woman.Arm);
    }

    [SkippableFact]
    public void A_build_is_written_into_the_record_and_nothing_else_changes()
    {
        using var game = GameData.Open(RealGame.Require());
        int people = 0;
        var level = new LevelDocument(new AssetPath("Resource.rpk", "exanima01.rfc"), game.Read(new AssetPath("Resource.rpk", "exanima01.rfc")));
        foreach (var e in level.CreatureBase!.Entries.Where(e => e.Size > 0))
        {
            var r = level.CreatureBase.Record(e.Id)!;
            if (BodyBuild.Read(r) is not { } build)
                continue;
            people++;
            Assert.Equal(r, build.Write(r));                        // the game's own numbers are within the limits
            Assert.Equal(build, CharacterLook.Read(r)!.Build);
            var other = build with { Height = -0.5f, Fat = 1, Female = !build.Female };
            var w = other.Write(r);
            Assert.Equal(other, BodyBuild.Read(w));
            Assert.True(CharacterRecord.IsValid(w));
            var changed = Enumerable.Range(0, r.Length).Where(i => r[i] != w[i]).ToList();
            Assert.All(changed, i => Assert.True(i is >= BodyBuild.FatAt and < BodyBuild.AgeAt or BodyBuild.SexAt, $"байт {i}"));
            var toned = CharacterLook.WithTone(r, 0.25f, 1);
            Assert.Equal((16384, 65535), (CharacterLook.Read(toned)!.Tone, CharacterLook.Read(toned)!.Shade));
        }
        output.WriteLine($"записей {people}");
        Assert.True(people > 30);
        Assert.Equal(-1, (BodyBuild.Plain with { Height = -7 }) is var b && BodyBuild.Read(b.Write(level.CreatureBase.Record(level.CreatureBase.Entries.First(e => e.Size > 0).Id)!)) is { } read ? read.Height : 0);
    }
}
