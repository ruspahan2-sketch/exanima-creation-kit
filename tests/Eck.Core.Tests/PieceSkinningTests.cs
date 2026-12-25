using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>How the pieces of a body bend with their neighbours (<see cref="PieceSkinning"/>, 0.9.46).</summary>
public class PieceSkinningTests(ITestOutputHelper output)
{
    private sealed record Point(int Part, Vector3 Rest, Vector3 Posed);

    private static List<Point> Posed(BodySkeleton skeleton, RfcFile body, IReadOnlyDictionary<int, Matrix4x4> pose, bool weighted)
    {
        var skin = SkinBinding.SkinMatrices(skeleton.Rest, pose);
        var result = new List<Point>();
        foreach (var node in body.Nodes.Where(n => n.Mesh?.PositionStream != null))
        {
            int bone = BodySkeleton.Number(node.Name.Text);
            if (bone == 0 || !skeleton.Rest.TryGetValue(bone, out var rest))
                continue;
            var mesh = node.Mesh!;
            var (bones, weights) = PieceSkinning.Compute(mesh, bone, weighted ? PieceSkinning.Neighbours(skeleton, bone) : []);
            for (int p = 0; p < mesh.PositionStream!.Count; p++)
            {
                var at = Vector3.Transform(mesh.PositionStream.Vec3(p), rest);
                var to = Vector3.Zero;
                float sum = 0;
                for (int j = 0; j < PieceSkinning.PerPoint; j++)
                {
                    float w = weights[p * PieceSkinning.PerPoint + j];
                    Assert.InRange(w, 0, 1.0001f);
                    if (w > 0)
                        to += Vector3.Transform(at, skin[bones[p * PieceSkinning.PerPoint + j]]) * w;
                    sum += w;
                }
                Assert.Equal(1, sum, 3);
                result.Add(new Point(bone, at, to));
            }
        }
        return result;
    }

    /// <summary>
    /// The skins of humans and ancients have the points of the parts under them: each finds its bones and its part, and
    /// every part has some of the skin.
    /// </summary>
    [SkippableFact]
    public void The_skins_take_the_bones_and_parts_of_the_body_under_them()
    {
        using var game = GameData.Open(RealGame.Require());
        foreach (var race in new[] { "human", "ancient" })
        {
            var body = game.ReadModel(new AssetPath("Resource.rpk", race + "base.rfc"));
            var skin = Eck.Core.Models.ModelBuilder.Build(game.ReadModel(new AssetPath("Resource.rpk", race + "morph.rfc")));
            var weights = BodyWeights.From(body, BodySkeleton.From(body));
            var points = new List<Vector3>();
            var indices = new List<uint>();
            foreach (var part in skin.Parts)
                foreach (var s in part.Surfaces)
                {
                    uint first = (uint)points.Count;
                    points.AddRange(s.Positions.Select(p => Vector3.Transform(p, part.World)));
                    indices.AddRange(s.Indices.Select(i => first + (uint)i));
                }
            var binding = weights.Bind(points, out int apart);
            var skeleton = BodySkeleton.From(body);
            var own = body.Nodes.Where(n => n.Mesh?.PositionStream != null && skeleton.Rest.ContainsKey(BodySkeleton.Number(n.Name.Text)))
                .SelectMany(n => Enumerable.Range(0, n.Mesh!.PositionStream!.Count).Select(p => Vector3.Transform(n.Mesh.PositionStream.Vec3(p), skeleton.Rest[BodySkeleton.Number(n.Name.Text)]))).ToList();
            var off = points.Select(p => own.Min(q => Vector3.Distance(p, q))).ToList();
            output.WriteLine($"{race}: дальше 2 мм {off.Count(d => d > 0.2f)}, дальше 5 мм {off.Count(d => d > 0.5f)}, дальше 1 см {off.Count(d => d > 1)}, самая дальняя {off.Max():F2} см");
            var parts = weights.PartsOf(points, indices);
            var by = parts.GroupBy(p => p).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
            output.WriteLine($"{race}: точек кожи {points.Count}, без пары {apart}; треугольники по частям {string.Join(" ", by)}");
            Assert.True(apart < points.Count / 10 && off.Max() < 2, $"{race}: {apart} точек без пары, до {off.Max():F2} см");
            Assert.Equal(points.Count, binding.Count);
            Assert.Equal(Enumerable.Range(1, 18), parts.Distinct().OrderBy(p => p));
        }
    }

    /// <summary>
    /// Where two parts of a body meet, both have the same points: bent in the game's stance they must still meet — with
    /// the weights read from the triangles, not without them.
    /// </summary>
    [SkippableFact]
    public void The_parts_of_the_bodies_still_meet_when_bent()
    {
        using var game = GameData.Open(RealGame.Require());
        var motions = HumanoidMotions.Load(game)!;
        foreach (var (file, set) in new[] { ("humanbase.rfc", "Default"), ("ancientbase.rfc", "Default"), ("ogrebase.rfc", "Ogre"), ("gobblerbase.rfc", "Default"), ("golembase.rfc", "Golem") })
        {
            var path = new AssetPath("Resource.rpk", file);
            if (game.FindEntry(path) == null)
                continue;
            var body = game.ReadModel(path);
            var skeleton = BodySkeleton.From(body);
            var pose = skeleton.Pose(motions.Idle(set) ?? motions.Idle()!);
            (double Mean, double Worst, int Count) Gap(bool weighted)
            {
                var points = Posed(skeleton, body, pose, weighted);
                double sum = 0, worst = 0;
                int n = 0;
                var bad = new SortedDictionary<string, (int, double)>();
                foreach (var g in points.GroupBy(p => ((int)MathF.Round(p.Rest.X * 20), (int)MathF.Round(p.Rest.Y * 20), (int)MathF.Round(p.Rest.Z * 20))))
                {
                    var first = g.First();
                    foreach (var other in g.Where(p => p.Part != first.Part))
                    {
                        double d = Vector3.Distance(first.Posed, other.Posed);
                        sum += d;
                        worst = Math.Max(worst, d);
                        n++;
                        var key = $"{first.Part}-{other.Part}";
                        var was = bad.GetValueOrDefault(key);
                        bad[key] = (was.Item1 + 1, Math.Max(was.Item2, d));
                    }
                }
                if (weighted)
                    output.WriteLine($"   {file} стыки: {string.Join(", ", bad.Select(b => $"{b.Key} ×{b.Value.Item1} до {b.Value.Item2:0.00}"))}");
                return (n == 0 ? 0 : sum / n, worst, n);
            }
            var (rigid, rigidWorst, _) = Gap(false);
            var (mean, most, count) = Gap(true);
            output.WriteLine($"{file}: общих точек {count}; разрыв жёстких кусков {rigid:0.00} (до {rigidWorst:0.0}) см, с весами {mean:0.000} (до {most:0.00}) см");
            if (count == 0)
                continue;
            // the gobbler's arms and the golems have joints without marks: stiff in the game too
            if (file is "gobblerbase.rfc" or "golembase.rfc")
                Assert.True(mean < rigid * 0.5, $"{file}: {mean}");
            else
                Assert.True(most < 0.05, $"{file}: {most}");
        }
    }
}
