using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Characters;

/// <summary>
/// The bones of a body file (humanbase.rfc, skelbase.rfc …): nodes whose names start with two digits are body parts
/// 01…18 — the same numbers the motions use (the game pairs them by that prefix, FUN_100259480) [VERIFIED: code].
/// </summary>
public sealed class BodySkeleton
{
    /// <summary>Bone number → its rest world matrix in the file's space (row vectors, cm).</summary>
    public Dictionary<int, Matrix4x4> Rest { get; } = new();
    /// <summary>Bone number → the number of the nearest ancestor that is a bone (0 — the root).</summary>
    public Dictionary<int, int> Parent { get; } = new();
    /// <summary>Bone number → the points of its mesh in the file's space (for binding a skin).</summary>
    public Dictionary<int, Vector3[]> Points { get; } = new();
    /// <summary>
    /// The bone numbers in the file's node order: a lying body's sub-chunk E100 lists its matrices in this order
    /// (checked on the game's levels by the distances between joints; skelbase has the head after the right hand,
    /// humanbase at the end).
    /// </summary>
    public List<int> Order { get; } = new();
    /// <summary>Node index (file order) → the number of the bone it moves with: its own or its nearest ancestor's, 0 — none.</summary>
    public int[] NodeBone { get; private set; } = [];

    public static int Number(string name) =>
        name.Length >= 2 && char.IsAsciiDigit(name[0]) && char.IsAsciiDigit(name[1]) ? (name[0] - '0') * 10 + (name[1] - '0') : 0;

    public static BodySkeleton From(RfcFile rfc)
    {
        var s = new BodySkeleton();
        var model = ModelBuilder.Build(rfc);
        foreach (var chunk in rfc.Chunks.OfType<RfcNodesChunk>())
        {
            var nodes = chunk.Nodes;
            var world = new Matrix4x4?[nodes.Count];
            Matrix4x4 World(int i, int depth)
            {
                if (world[i] is { } w)
                    return w;
                int p = (int)nodes[i].Parent - 1;
                var m = p >= 0 && p < nodes.Count && p != i && depth < 64 ? nodes[i].LocalMatrix * World(p, depth + 1) : nodes[i].LocalMatrix;
                world[i] = m;
                return m;
            }
            s.NodeBone = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                for (int p = i, guard = 0; p >= 0 && p < nodes.Count && guard < 64; p = (int)nodes[p].Parent - 1, guard++)
                {
                    if (Number(nodes[p].Name.Text) is >= 1 and <= 64 and var owner)
                    {
                        s.NodeBone[i] = owner;
                        break;
                    }
                }
                int bone = Number(nodes[i].Name.Text);
                if (bone is < 1 or > 64 || s.Rest.ContainsKey(bone))
                    continue;
                s.Order.Add(bone);
                s.Rest[bone] = World(i, 0);
                int parentBone = 0;
                for (int p = (int)nodes[i].Parent - 1, guard = 0; p >= 0 && p < nodes.Count && guard < 64; p = (int)nodes[p].Parent - 1, guard++)
                {
                    parentBone = Number(nodes[p].Name.Text);
                    if (parentBone > 0)
                        break;
                }
                s.Parent[bone] = parentBone;
            }
            break;
        }
        foreach (var part in model.Parts)
        {
            int bone = Number(part.Name);
            if (bone < 1 || !s.Rest.ContainsKey(bone))
                continue;
            s.Points[bone] = part.Surfaces.SelectMany(x => x.Positions).Select(p => Vector3.Transform(p, part.World)).ToArray();
        }
        return s;
    }

    /// <summary>
    /// The skeleton of a body of another build: the joints moved by the skin's morphs, the parts' own axes kept
    /// (the game moves the parts the same way, FUN_1000dd1a0).
    /// </summary>
    public BodySkeleton With(BodyMorphs morphs, IReadOnlyList<float> weights)
    {
        var s = new BodySkeleton { NodeBone = NodeBone };
        foreach (var (bone, rest) in Rest)
        {
            var shift = morphs.JointShift(bone, weights);
            var moved = rest;
            moved.Translation += shift;
            s.Rest[bone] = moved;
        }
        foreach (var (bone, parent) in Parent)
            s.Parent[bone] = parent;
        foreach (var (bone, points) in Points)
            s.Points[bone] = points;
        s.Order.AddRange(Order);
        return s;
    }

    /// <summary>The posed world matrices of a motion key (<see cref="BodyPose.Pose"/>).</summary>
    public Dictionary<int, Matrix4x4> Pose(MotionKey key) => BodyPose.Pose(Rest, Parent, key);
}
