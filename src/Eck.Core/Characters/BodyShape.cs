using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// The build of one character — what its record says of its body (0.9.45): how fat, how soft, how tall, how old, how
/// rotten, woman or man. The game turns it into weights of the skin's 11 morphs (FUN_1000ec050, FUN_100292c60) for the
/// races drawn as a skin (humans and ancients); <see cref="Weights"/> is that code [VERIFIED: code; the joints of the
/// levels' lying bodies agree].
/// </summary>
/// <param name="Fat">Record +0x2c (file 40), 0…1: 0 — thin, 0.5 — middle, 1 — fat.</param>
/// <param name="Soft">Record +0x30 (file 44), 0…1: 0 — muscular, 1 — without muscles.</param>
/// <param name="Height">Record +0x34 (file 48), −1…1: −1 — tall, 1 — short (13.5 cm each way).</param>
/// <param name="Age">Record +0x38 (file 52), 0…1: slack belly, thin arms.</param>
/// <param name="Decay">Record +0x90 (the first number after the worn list), 0…1: rot.</param>
public readonly record struct BodyBuild(float Fat, float Soft, float Height, float Age, float Decay, bool Female)
{
    public const int FatAt = 40, SoftAt = 44, HeightAt = 48, AgeAt = 52, SexAt = 92;

    /// <summary>How many centimetres a whole unit of <see cref="Height"/> takes off the top of the head (morph 10).</summary>
    public const float HeightCm = 13.5f;

    /// <summary>The body as the skin file has it: no morph at all.</summary>
    public static BodyBuild Plain { get; } = new(0.5f, 1, 0, 0, 0, false);

    /// <summary>The build of a record, clamped as the game does on spawn; null when it is not a character record.</summary>
    public static BodyBuild? Read(byte[] r)
    {
        if (r.Length < SexAt + 4 || !CharacterRecord.IsValid(r))
            return null;
        int decayAt = CharacterRecord.WornAt + 8 * CharacterRecord.WornCount(r);
        if (decayAt + 4 > r.Length)
            return null;
        float F(int at, float min) => float.IsNaN(BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(at))) ? 0
            : Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(at)), min, 1);
        return new BodyBuild(F(FatAt, 0), F(SoftAt, 0), F(HeightAt, -1), F(AgeAt, 0), F(decayAt, 0),
                             (BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(SexAt)) & 1) != 0);
    }

    /// <summary>A copy of a record with this build (every other byte as it was).</summary>
    public byte[] Write(byte[] record)
    {
        if (Read(record) == null)
            throw new InvalidDataException("Запись существа не разбирается: телосложение менять нельзя");
        var r = (byte[])record.Clone();
        void Put(int at, float v, float min) => BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(at), Math.Clamp(v, min, 1));
        Put(FatAt, Fat, 0);
        Put(SoftAt, Soft, 0);
        Put(HeightAt, Height, -1);
        Put(AgeAt, Age, 0);
        Put(CharacterRecord.WornAt + 8 * CharacterRecord.WornCount(r), Decay, 0);
        uint f = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(SexAt));
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(SexAt), Female ? f | 1 : f & ~1u);
        return r;
    }

    /// <summary>
    /// The weights of the skin's morphs: 0 thin and soft, 1 fat, 2 muscles, 3 thin and wiry, 4 age, 5 a woman's body, 6 a
    /// woman wasted by rot, 7–9 not used by this code, 10 height.
    /// </summary>
    public float[] Weights()
    {
        var w = new float[BodyMorphs.Count];
        float x = Math.Clamp(Fat, 0, 1), muscle = 1 - Math.Clamp(Soft, 0, 1), rot = Decay * Decay;
        if (x > 0.5f)
            x = (x - 0.5f) * 0.8f + 0.5f;
        if (x > 0)
            x = (1 - Height) * 0.05f + x * 0.9f;
        float waste = x >= 0.5f ? 1.5f : x * 2 + 0.5f;
        x -= rot * 0.25f;
        if (x > 0.5f)
        {
            float fat = x * 2 - 1;
            w[1] = (1 - muscle * 0.25f) * fat;
            w[2] = (1 - fat * 0.5f) * muscle;
        }
        else
        {
            float middle = x * 2;
            w[0] = (1 - muscle) * (1 - middle);
            w[2] = middle * muscle;
            w[3] = (1 - middle) * muscle;
        }
        if (Female)
        {
            w[5] = 1;
            w[6] = rot * waste * 0.5f;
        }
        w[4] = (1 - (w[6] + w[0]) * 0.3f) * Age;
        w[0] *= 1 - Age * 0.3f;
        w[4] = w[4] * (1 - Age * 0.3f) + rot * 0.5f;
        w[10] = Height;
        return w;
    }

    /// <summary>A short key of the build: equal builds share one drawn body.</summary>
    public string Key => $"{Fat:0.###},{Soft:0.###},{Height:0.###},{Age:0.###},{Decay:0.###},{(Female ? "f" : "m")}";
}

/// <summary>
/// The morphs of a skin file (humanmorph.rfc, ancientmorph.rfc): block 0xEDC0C589 of its mesh node — u32 joints (18),
/// the joints, the mesh's points, u32 morphs (11), and for every morph the shifts of the joints and of the points
/// [VERIFIED: the size agrees to the byte, the points are the mesh's own]. Joint k is the bone k + 1.
/// </summary>
public sealed class BodyMorphs
{
    public const uint Block = 0xEDC0C589;
    public const int Count = 11;

    public Vector3[] Joints { get; }
    public Vector3[] Points { get; }
    private readonly Vector3[][] _joints, _points;

    /// <summary>The node's place in the file (joints and points are in its space).</summary>
    public Matrix4x4 Node { get; }

    private BodyMorphs(Vector3[] joints, Vector3[] points, Vector3[][] jointShifts, Vector3[][] pointShifts, Matrix4x4 node)
    {
        Joints = joints;
        Points = points;
        _joints = jointShifts;
        _points = pointShifts;
        Node = node;
    }

    public IReadOnlyList<Vector3> PointShifts(int morph) => _points[morph];

    /// <summary>The morphs of a skin file; null when it has none or they do not read.</summary>
    public static BodyMorphs? From(RfcFile skin)
    {
        foreach (var node in skin.Nodes)
        {
            if (node.Mesh == null || node.SubChunks.FirstOrDefault(c => c.Type == Block) is not { } chunk)
                continue;
            var data = chunk.Data;
            int at = 0;
            int U32()
            {
                at += 4;
                return at <= data.Length ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at - 4)) : -1;
            }
            Vector3[]? Vectors(int n)
            {
                if (n < 0 || at + 12L * n > data.Length)
                    return null;
                var v = new Vector3[n];
                for (int i = 0; i < n; i++, at += 12)
                    v[i] = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at)), BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at + 4)),
                                       BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at + 8)));
                return v;
            }
            int bones = U32(), points = node.Mesh.PositionStream?.Count ?? 0;
            if (bones is < 1 or > 64 || Vectors(bones) is not { } joints || Vectors(points) is not { } rest || U32() != Count)
                return null;
            var jointShifts = new Vector3[Count][];
            var pointShifts = new Vector3[Count][];
            for (int m = 0; m < Count; m++)
            {
                if (Vectors(bones) is not { } j || Vectors(points) is not { } p)
                    return null;
                jointShifts[m] = j;
                pointShifts[m] = p;
            }
            return at == data.Length ? new BodyMorphs(joints, rest, jointShifts, pointShifts, node.LocalMatrix) : null;
        }
        return null;
    }

    /// <summary>How far a bone's joint moves (the file's space), zero for a bone the file does not name.</summary>
    public Vector3 JointShift(int bone, IReadOnlyList<float> weights)
    {
        var sum = Vector3.Zero;
        if (bone >= 1 && bone <= Joints.Length)
            for (int m = 0; m < Count; m++)
                sum += _joints[m][bone - 1] * weights[m];
        return Vector3.TransformNormal(sum, Node);
    }

    /// <summary>The mesh's points under the weights (the node's space).</summary>
    public Vector3[] Morph(IReadOnlyList<float> weights)
    {
        var v = (Vector3[])Points.Clone();
        for (int m = 0; m < Count; m++)
        {
            if (MathF.Abs(weights[m]) < 1e-6f)
                continue;
            var d = _points[m];
            for (int i = 0; i < v.Length; i++)
                v[i] += d[i] * weights[m];
        }
        return v;
    }
}

/// <summary>
/// How the surface of a body of its own build moved from the plain one, for the things lying on it (0.9.46): a garment's
/// point goes with the skin next to it. The game takes the triangle of the skin under the point (FUN_1000dbdc0); the kit
/// — the four nearest points of the skin by their distance.
/// </summary>
public sealed class MorphField
{
    private const int Near = 4;
    private readonly Vector3[] _at, _shift;

    public MorphField(BodyMorphs morphs, IReadOnlyList<float> weights)
    {
        var moved = morphs.Morph(weights);
        _at = morphs.Points.Select(p => Vector3.Transform(p, morphs.Node)).ToArray();
        _shift = moved.Select((p, i) => Vector3.TransformNormal(p - morphs.Points[i], morphs.Node)).ToArray();
    }

    /// <summary>The shift at a point of the plain rest pose (model space).</summary>
    public Vector3 At(Vector3 p)
    {
        Span<int> near = stackalloc int[Near];
        Span<float> d = stackalloc float[Near];
        d.Fill(float.MaxValue);
        for (int i = 0; i < _at.Length; i++)
        {
            float dd = Vector3.DistanceSquared(_at[i], p);
            if (dd >= d[Near - 1])
                continue;
            int k = Near - 1;
            for (; k > 0 && d[k - 1] > dd; k--)
                (d[k], near[k]) = (d[k - 1], near[k - 1]);
            (d[k], near[k]) = (dd, i);
        }
        var sum = Vector3.Zero;
        float total = 0;
        for (int k = 0; k < Near && d[k] < float.MaxValue; k++)
        {
            float w = 1 / (d[k] + 0.01f);
            sum += _shift[near[k]] * w;
            total += w;
        }
        return total > 0 ? sum / total : Vector3.Zero;
    }
}
