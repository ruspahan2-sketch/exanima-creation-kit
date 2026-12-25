using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>
/// A light node of a level or model file (chunk 0x3D06, "Omni Light"), read as the game reads it (exe: reader
/// FUN_1001c8e90, TLightSource constructor FUN_100051880; work/research/r4/REPORT.md §7.1, VERIFIED there).
/// Type data: u32 flags, colour sRGB (3 × f32), f32 (skipped, 1.0), f32 GI factor, f32 intensity, f32 range,
/// f32 (not traced), f32 shadow softness; a shaped light (node flags2 &amp; 0x300 == 0x200) then has two more f32: its
/// spread a and k − 1 (<see cref="Shape"/>).
/// <para>The direct light is linear(colour) × <see cref="Intensity"/>; the GI factor only scales the light the
/// game puts into its voxel light volume. Node flags2: 0x40000 the light has a range (else no falloff), 0x100000
/// casts shadows, 0x10000 no GI.</para>
/// </summary>
public sealed record LevelLight(string Name, Vector3 Position, Vector3 Color, float Intensity, float Range, uint Flags)
{
    public const uint HasRangeFlag = 0x40000, ShadowFlag = 0x100000, NoGiFlag = 0x10000;
    /// <summary>Node flags2 &amp; <see cref="ShapeMask"/> == <see cref="ShapedLight"/>: the light data has the shape's two floats.</summary>
    public const uint ShapeMask = 0x300, ShapedLight = 0x200;

    /// <summary>The shape of an ordinary light: the same in every direction.</summary>
    public static readonly Vector3 RoundShape = Vector3.One;

    /// <summary>Multiplies only the light injected into the game's voxel GI.</summary>
    public float GiFactor { get; init; } = 1f;
    /// <summary>Shadow softness (TLightSource default 0.25): blur radius (1 + softness) × 0.005.</summary>
    public float Softness { get; init; } = 0.25f;
    public bool CastsShadows { get; init; } = true;
    /// <summary>Without the range flag the game applies no falloff.</summary>
    public bool HasRange { get; init; } = true;
    public bool InGi { get; init; } = true;
    /// <summary>
    /// The light's shape as the game's shaders take it (Light[3i+2].yzw; derived by FUN_100052030 from the file's a and
    /// k − 1, constants read from the exe): y = 0.5·sin(a·π/2) for a ≥ 0, else 3 − 3/cos(a·π/2); z = k;
    /// w = 1/(2^k − 1). The light is multiplied by max((2^(k·(dy + (1 − dy)·y)) − 1)·w, 0), dy = the up part of the
    /// direction from the lit point to the light: a shaped light shines downwards, less to the sides, nothing up.
    /// (1, 1, 1) for ordinary lights.
    /// </summary>
    public Vector3 Shape { get; init; } = RoundShape;

    /// <summary>The shape vector of a shaped light from the file's spread <paramref name="a"/> and k − 1.</summary>
    public static Vector3 ShapeOf(float a, float kMinusOne)
    {
        if (!float.IsFinite(a) || !float.IsFinite(kMinusOne))
            return RoundShape;
        float k = kMinusOne + 1f;
        float y = a >= 0 ? 0.5f * MathF.Sin(a * MathF.PI * 0.5f) : 3f - 3f / MathF.Cos(a * MathF.PI * 0.5f);
        float twoK = MathF.Pow(2f, k);
        return MathF.Abs(twoK - 1f) < 1e-6f ? RoundShape : new Vector3(y, k, 1f / (twoK - 1f));
    }

    /// <summary>The shape factor for the up part <paramref name="dy"/> of the direction from a lit point to the light.</summary>
    public static float ShapeFactor(Vector3 shape, float dy) =>
        MathF.Max((MathF.Pow(2f, shape.Y * (dy + (1f - dy) * shape.X)) - 1f) * shape.Z, 0f);

    /// <summary>
    /// The light of a node; with <paramref name="nodes"/> (all nodes of its file, in order) the position goes through
    /// the node's parents (1-based <see cref="RfcNode.Parent"/>), without them only the node's own matrix counts.
    /// </summary>
    public static LevelLight? TryRead(RfcNode node, IReadOnlyList<RfcNode>? nodes = null)
    {
        // a node with a reference shares the data of another (1-based; one light of exanima01)
        var source = node.Ref != 0 && nodes != null && node.Ref <= nodes.Count ? nodes[(int)node.Ref - 1] : node;
        if (node.ChunkType != RfcChunkTypes.NodeLight || source.ChunkType != RfcChunkTypes.NodeLight || source.TypeData.Length < 4 + 7 * 4)
            return null;
        var d = source.TypeData;
        uint flags = BitConverter.ToUInt32(d, 0);
        float F(int i) => 4 + i * 4 + 4 <= d.Length ? BitConverter.ToSingle(d, 4 + i * 4) : float.NaN;
        var srgb = new Vector3(F(0), F(1), F(2));
        if (!float.IsFinite(srgb.X) || !float.IsFinite(srgb.Y) || !float.IsFinite(srgb.Z))
            return null;
        float gi = F(4), intensity = F(5), range = F(6), softness = F(8);
        if (!float.IsFinite(range) || range <= 0)
            range = node.Radius;
        if (!float.IsFinite(intensity) || intensity < 0)
            intensity = 1f;
        var m = nodes == null ? node.LocalMatrix : WorldMatrix(node, nodes);
        uint f2 = node.Flags2;
        return new LevelLight(node.Name.Text, new Vector3(m.M41, m.M42, m.M43), Srgb.ToLinear(srgb), intensity, range, flags)
        {
            GiFactor = float.IsFinite(gi) ? gi : 1f,
            Softness = float.IsFinite(softness) && softness >= 0 ? softness : 0.25f,
            // files of tests and old tools may leave flags2 empty: then the usual case (range, shadows, GI)
            CastsShadows = f2 == 0 || (f2 & ShadowFlag) != 0,
            HasRange = f2 == 0 || (f2 & HasRangeFlag) != 0,
            InGi = (f2 & NoGiFlag) == 0,
            Shape = (f2 & ShapeMask) == ShapedLight ? ShapeOf(F(9), F(10)) : RoundShape,
        };
    }

    // ---------------------------------------------------------------- editing (the kit's light records)

    /// <summary>Bytes of a round light's data (the shaped one has 8 more): flags, colour, 1, GI, intensity, range, 0, softness.</summary>
    public const int RoundDataSize = 40;
    /// <summary>Node flags of the game's level lights (all 1438 of the 29 levels): flags1 5; flags2 range + shadows + round.</summary>
    public const uint LevelFlags1 = 5, RoundFlags2 = HasRangeFlag | ShadowFlag | 0x100;
    /// <summary>A new light's colour, intensity and range: warm, as most of the game's room lights.</summary>
    public static readonly Vector3 DefaultSrgb = new(1f, 0.9f, 0.8f);
    public const float DefaultIntensity = 1.5f, DefaultRange = 1200f;

    /// <summary>A light the kit edits: a light node at the root of the level's nodes with its data inline (every light of the game's levels).</summary>
    public static bool IsEditable(RfcNode node) =>
        node.ChunkType == RfcChunkTypes.NodeLight && node.Parent == 0 && node.Ref == 0 && node.TypeData.Length >= RoundDataSize;

    /// <summary>Colour (sRGB, as the file has it), intensity and range of a light node's data.</summary>
    public static (Vector3 Srgb, float Intensity, float Range) ValuesOf(RfcNode node)
    {
        var d = node.TypeData;
        float F(int at) => BitConverter.ToSingle(d, at);
        return (new Vector3(F(4), F(8), F(12)), F(24), F(28));
    }

    /// <summary>A light node's data with another colour (sRGB), intensity and range; the other bytes as they were.</summary>
    public static byte[] WithValues(byte[] data, Vector3 srgb, float intensity, float range)
    {
        if (data.Length < RoundDataSize)
            throw new ArgumentException("Данные света короче 40 байт");
        var d = (byte[])data.Clone();
        BitConverter.TryWriteBytes(d.AsSpan(4), srgb.X);
        BitConverter.TryWriteBytes(d.AsSpan(8), srgb.Y);
        BitConverter.TryWriteBytes(d.AsSpan(12), srgb.Z);
        BitConverter.TryWriteBytes(d.AsSpan(24), intensity);
        BitConverter.TryWriteBytes(d.AsSpan(28), range);
        return d;
    }

    /// <summary>
    /// A new round light node at <paramref name="at"/> as the game's level lights are written: "Omni Light", flags 5 /
    /// range + shadows, radius = range, data: flags 0, colour, 1, GI 1, intensity, range, 0, softness 0.5
    /// (CONFIRMED in the game: two such lights added to the start room light it, light01).
    /// </summary>
    public static RfcNode NewNode(Vector3 at, Vector3? srgb = null, float intensity = DefaultIntensity, float range = DefaultRange)
    {
        var c = srgb ?? DefaultSrgb;
        var d = new byte[RoundDataSize];
        BitConverter.TryWriteBytes(d.AsSpan(16), 1f);
        BitConverter.TryWriteBytes(d.AsSpan(20), 1f);
        BitConverter.TryWriteBytes(d.AsSpan(36), 0.5f);
        return new RfcNode
        {
            ChunkType = RfcChunkTypes.NodeLight, Name = Eck.Core.IO.Name16.From("Omni Light"), Flags1 = LevelFlags1, Flags2 = RoundFlags2,
            Radius = range, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, at.X, at.Y, at.Z], TypeData = WithValues(d, c, intensity, range),
        };
    }

    /// <summary>A copy of a light node at <paramref name="at"/> (its turn, flags and data as they are).</summary>
    public static RfcNode CopyNode(RfcNode n, Vector3 at)
    {
        var copy = new RfcNode
        {
            ChunkType = n.ChunkType, Name = n.Name, Flags1 = n.Flags1, Flags2 = n.Flags2, Ref = n.Ref, Parent = 0,
            Matrix = (float[])n.Matrix.Clone(), BoundsHalf = n.BoundsHalf, BoundsCenter = n.BoundsCenter, Radius = n.Radius,
            Unknown190 = n.Unknown190, TypeData = (byte[])n.TypeData.Clone(), Mesh = n.Mesh,
        };
        copy.Matrix[9] = at.X;
        copy.Matrix[10] = at.Y;
        copy.Matrix[11] = at.Z;
        copy.SubChunks.AddRange(n.SubChunks.Select(c => new RfcRawChunk(c.Type, (byte[])c.Data.Clone())));
        return copy;
    }

    /// <summary>The node's matrix in the file's space: its own, then each parent's (row vectors: local · parent).</summary>
    public static Matrix4x4 WorldMatrix(RfcNode node, IReadOnlyList<RfcNode> nodes)
    {
        var world = node.LocalMatrix;
        var current = node;
        // a broken file could loop its parents: a chain longer than the file is cut
        for (int guard = 0; guard < nodes.Count; guard++)
        {
            int p = (int)current.Parent - 1;
            if (p < 0 || p >= nodes.Count || ReferenceEquals(nodes[p], current))
                break;
            current = nodes[p];
            world *= current.LocalMatrix;
        }
        return world;
    }
}
