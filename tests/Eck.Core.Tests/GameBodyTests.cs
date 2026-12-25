using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;
using Eck.Core.Physics;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The body the kit makes for a model beside the one the game's authors gave the same model (<see cref="GameBody"/>, 0.9.48).</summary>
public sealed class GameBodyTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void The_kits_body_of_the_games_own_furniture_is_like_the_games()
    {
        using var game = GameData.Open(RealGame.Require());
        int bodies = 0, particles = 0, centres = 0, boxes = 0;
        var worst = new List<string>();
        foreach (var name in new[] { "crate mtob a01", "crate mtob a02", "crate mtob a04", "crate mtob a06", "crate rusty a1", "box_iron a01", "box_iron b02", "box_brass a", "box_brass b", "box_brass lid b", "box_brass_top a", "box_iron op 1" })
        {
            var file = game.ReadModel(new AssetPath("Objlib.rpk", name));
            var node = file.Nodes.First(n => n.Mesh != null && n.SubChunks.Any(c => c.Type == PhysicsBody.ChunkType));
            var theirs = PhysicsBody.Parse(node.SubChunks.First(c => c.Type == PhysicsBody.ChunkType).Data);
            var mesh = node.Mesh!;
            var stream = mesh.PositionStream!;
            var points = Enumerable.Range(0, stream.Count).Select(stream.Vec3).ToList();
            var list = mesh.List(stream.ListId)!.Indices;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var ours = PhysicsBody.Parse(GameBody.Build(points, mesh.Triangles.Select(i => list[i]).ToList(), theirs.Mass).Data);
            clock.Stop();
            var size = node.BoundsHalf * 2;
            float longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            // the four particles in any order (the authors' tool may take the two shorter sides the other way round)
            bool same = theirs.Particles.All(p => ours.Particles.Any(q => Vector3.Distance(p, q) < longest * 0.02f));
            float off = Vector3.Distance(theirs.CentreOfMass, ours.CentreOfMass);
            var (a, b) = (theirs.SphereBounds!.Value, ours.SphereBounds!.Value);
            // the spheres reach the sides of the mesh as near as the game's
            float theirGap = Gap(a, node), ourGap = Gap(b, node);
            bodies++;
            particles += same ? 1 : 0;
            centres += off < longest * 0.08f ? 1 : 0;
            boxes += ourGap <= MathF.Max(theirGap, 1.5f) ? 1 : 0;
            output.WriteLine($"{name,-18} particles {(same ? "same" : "differ")}, centre of mass off {off:0.0} cm of {longest:0}, spheres {theirs.Spheres.Count} / {ours.Spheres.Count}, " +
                             $"gap to the sides {theirGap:0.0} / {ourGap:0.0} cm, {clock.ElapsedMilliseconds} ms ({mesh.TriangleCount} triangles)");
            Assert.InRange(ours.Spheres.Count, 20, 1200);
        }
        output.WriteLine($"of {bodies}: particles {particles}, centre {centres}, spheres reach the sides {boxes}");
        Assert.True(particles >= bodies - 2 && centres >= bodies - 3 && boxes >= bodies - 1);

        static float Gap((Vector3 Min, Vector3 Max) spheres, RfcNode node)
        {
            var lo = Vector3.Abs(spheres.Min - (node.BoundsCenter - node.BoundsHalf));
            var hi = Vector3.Abs(spheres.Max - (node.BoundsCenter + node.BoundsHalf));
            return MathF.Max(MathF.Max(lo.X, MathF.Max(lo.Y, lo.Z)), MathF.Max(hi.X, MathF.Max(hi.Y, hi.Z)));
        }
    }
}
