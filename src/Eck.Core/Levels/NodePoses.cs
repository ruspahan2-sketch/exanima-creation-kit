using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>A node of a model: its name, its parent among the file's nodes (−1 — none), where it is in the model's own space (cm).</summary>
public readonly record struct ModelNode(string Name, int Parent, Matrix4x4 Place)
{
    /// <summary>The nodes of a model file in their order, placed as a level shows the model (the first root node at the origin).</summary>
    public static ModelNode[] Of(RfcFile model, bool objectSpace = true)
    {
        var places = ModelBuilder.NodeMatrices(model, objectSpace);
        var nodes = model.Nodes.ToList();
        return nodes.Select((n, i) => new ModelNode(n.Name.Text, (int)n.Parent - 1 is var p && p >= 0 && p < nodes.Count && p != i ? p : -1, places[i])).ToArray();
    }
}

/// <summary>
/// Where a level keeps a moving node of an object: a door's leaf, a lever's handle, a sack on its rope (sub-chunk
/// <c>0x3DE0ECAC {char node[16]; u32 0; f32 m[12]; sub-chunks}</c>: the matrix is in the level's own coordinates, the poses of
/// what hangs on the node are inside it). 4641 of them in the game's levels. The model of a door has its leaf half open —
/// 48° of the 96° it swings, in the middle of its stop's rope — so the pose is what closes a door [VERIFIED: data, 0.9.50].
/// </summary>
public sealed record NodePose(string Node, uint Word, Matrix4x4 Place, IReadOnlyList<NodePose> On)
{
    /// <summary>The bytes of a pose without those inside it.</summary>
    private const int Size = 68;

    /// <summary>The poses among the sub-chunks of an object (others are left out).</summary>
    public static List<NodePose> Read(IEnumerable<RfcRawChunk> chunks)
    {
        var list = new List<NodePose>();
        foreach (var c in chunks)
            if (c.Type == TestFacilityLevel.PoseChunk && c.Data.Length >= Size)
                list.Add(Parse(c.Data));
        return list;
    }

    private static NodePose Parse(ReadOnlySpan<byte> data)
    {
        int zero = data[..16].IndexOf((byte)0);
        var m = new float[12];
        for (int i = 0; i < 12; i++)
            m[i] = BinaryPrimitives.ReadSingleLittleEndian(data[(20 + 4 * i)..]);
        var on = new List<NodePose>();
        int at = Size;
        while (at + 8 <= data.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
            int size = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 4)..]);
            if (size < 0 || at + 8 + size > data.Length)
                break;
            if (type == TestFacilityLevel.PoseChunk && size >= Size)
                on.Add(Parse(data.Slice(at + 8, size)));
            at += 8 + size;
        }
        return new NodePose(Encoding.Latin1.GetString(zero < 0 ? data[..16] : data[..zero]), BinaryPrimitives.ReadUInt32LittleEndian(data[16..]), RfcMatrix.ToMatrix(m), on);
    }

    public RfcRawChunk Write() => new(TestFacilityLevel.PoseChunk, Bytes());

    private byte[] Bytes()
    {
        var w = new ByteWriter(Size + On.Count * (8 + Size));
        var name = new byte[16];
        Encoding.Latin1.GetBytes(Node.Length > 16 ? Node[..16] : Node).CopyTo(name, 0);
        w.Bytes(name);
        w.U32(Word);
        foreach (var v in RfcMatrix.FromMatrix(Place))
            w.F32(v);
        foreach (var p in On)
        {
            var inside = p.Bytes();
            w.U32(TestFacilityLevel.PoseChunk);
            w.U32((uint)inside.Length);
            w.Bytes(inside);
        }
        return w.ToArray();
    }

    /// <summary>
    /// How the nodes of a model are moved by the poses of an object standing at <paramref name="instance"/>: for each node the
    /// matrix from where the model has it to where the level keeps it, in the model's space; a node on a moved one goes along.
    /// Null — no pose names a node of the model (or none moves it).
    /// </summary>
    public static Matrix4x4[]? Moves(IReadOnlyList<ModelNode> nodes, IReadOnlyList<NodePose> poses, Matrix4x4 instance)
    {
        if (poses.Count == 0 || !Matrix4x4.Invert(instance, out var back))
            return null;
        var own = new Matrix4x4?[nodes.Count];
        bool any = false;
        Take(poses, -1);
        if (!any)
            return null;
        var moves = new Matrix4x4[nodes.Count];
        var done = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
            Resolve(i, 0);
        return moves;

        void Take(IReadOnlyList<NodePose> list, int on)
        {
            foreach (var p in list)
            {
                int k = Find(p.Node, on);
                if (k >= 0 && Matrix4x4.Invert(nodes[k].Place, out var rest))
                {
                    own[k] = rest * p.Place * back;
                    any = true;
                }
                Take(p.On, k);
            }
        }

        // the first node of the name not posed yet: below the node the pose is inside of, else anywhere
        int Find(string name, int on)
        {
            int other = -1;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (own[i] != null || !string.Equals(nodes[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (on < 0 || nodes[i].Parent == on)
                    return i;
                if (other < 0)
                    other = i;
            }
            return other;
        }

        Matrix4x4 Resolve(int i, int depth)
        {
            if (done[i])
                return moves[i];
            int parent = nodes[i].Parent;
            var m = own[i] ?? (parent >= 0 && parent < nodes.Count && depth < 64 ? Resolve(parent, depth + 1) : Matrix4x4.Identity);
            moves[i] = m;
            done[i] = true;
            return m;
        }
    }

    /// <summary>Two matrices that put a thing in the same place (0.05 cm, 0.02°).</summary>
    public static bool Same(Matrix4x4 a, Matrix4x4 b) =>
        Vector3.DistanceSquared(a.Translation, b.Translation) < 0.0025f &&
        MathF.Abs(a.M11 - b.M11) + MathF.Abs(a.M12 - b.M12) + MathF.Abs(a.M13 - b.M13) +
        MathF.Abs(a.M21 - b.M21) + MathF.Abs(a.M22 - b.M22) + MathF.Abs(a.M23 - b.M23) +
        MathF.Abs(a.M31 - b.M31) + MathF.Abs(a.M32 - b.M32) + MathF.Abs(a.M33 - b.M33) < 0.002f;
}
