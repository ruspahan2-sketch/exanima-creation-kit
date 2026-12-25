using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>
/// One creature of a level as an editable record 0xCAC0CA00: {u32 id; f32 x, y, z; f32 yaw; u32 state; sub-chunks}.
/// The bytes are kept as they are; place and turn are read and written in place, so a record nobody moved is
/// written back byte for byte. The turn is the record's yaw [assumption, as for the bodies: 0 faces +Z, the angle
/// grows towards +X], i.e. the matrix <c>RotationY(yaw) · Translation(x, y, z)</c>.
/// </summary>
public sealed class RfcCreature
{
    public const int HeaderSize = 24;

    public RfcCreature(byte[] body)
    {
        if (body.Length < HeaderSize)
            throw new InvalidDataException($"Запись существа короче {HeaderSize} байт");
        Body = body;
    }

    /// <summary>The record's data (without the chunk header).</summary>
    public byte[] Body { get; private set; }

    public uint Id => BinaryPrimitives.ReadUInt32LittleEndian(Body);
    /// <summary>Bit 31 of the id: a template of the level's own creature base.</summary>
    public bool FromLevelBase => (Id & 0x80000000) != 0 && (Id & 0x40000000) == 0;
    public uint Template => Id & 0x0FFFFFFF;
    public uint State => BinaryPrimitives.ReadUInt32LittleEndian(Body.AsSpan(20));
    /// <summary>Bytes of the sub-chunks after the header (lying bodies and others; not understood).</summary>
    public int Extra => Body.Length - HeaderSize;

    public Vector3 Position
    {
        get => new(F(4), F(8), F(12));
        set
        {
            Put(4, value.X);
            Put(8, value.Y);
            Put(12, value.Z);
        }
    }

    public float Yaw
    {
        get => F(16);
        set => Put(16, value);
    }

    public Matrix4x4 Matrix => Matrix4x4.CreateRotationY(Yaw) * Matrix4x4.CreateTranslation(Position);

    /// <summary>Sub-chunk of bone matrices: 20 entries of 12 floats (state 0xA00).</summary>
    public const uint BonesE100 = 0xCAC0E100;
    /// <summary>Sub-chunk of bone matrices: 18 entries of 12 floats + u32 bone + u32 (states 0xA00, 0x200).</summary>
    public const uint BonesEB00 = 0xCAC0EB00;

    /// <summary>
    /// The record carries a body pose: sub-chunks E100 / EB00 of bone matrices in world space (a lying body; 27 of the
    /// game's 477 creatures). The layout is read from the data: 3×3 + translation per bone, row vectors as the level's
    /// other matrices (a child bone sits at the same place in its parent's frame in every body, 1–3 cm).
    /// </summary>
    public bool HasPose => Bones().Any();

    /// <summary>Sub-chunks the kit does not move with the record (none in the game's levels).</summary>
    public bool HasUnknownParts => SubChunks().Any(s => s.Type is not (BonesE100 or BonesEB00) || Stride(s.Type, s.Size) == 0);

    /// <summary>
    /// Takes the place and the turn about the vertical of <paramref name="m"/> (a tilt is not kept: creatures stand);
    /// the bones of a lying body go with it by the same move.
    /// </summary>
    public void SetMatrix(Matrix4x4 m)
    {
        var from = Matrix;
        SetPlace(m);
        var to = Matrix;
        if (to != from && Matrix4x4.Invert(from, out var inverse))
            MoveBones(inverse * to);
    }

    /// <summary>Only the record's place and turn (the bones stay): a tool's preview, which ends by restoring them.</summary>
    public void SetPlace(Matrix4x4 m)
    {
        Position = m.Translation;
        float yaw = MathF.Atan2(m.M31, m.M33);
        // the same turn as now (atan2 gives it back a hair off): the bytes stay as they were
        if (MathF.Abs(Wrap(yaw - Yaw)) > 1e-6f)
            Yaw = yaw;
    }

    /// <summary>The world positions of the bones of a lying body (none for a standing creature).</summary>
    public IEnumerable<Vector3> BonePositions() => Bones().Select(at => new Vector3(F(at + 36), F(at + 40), F(at + 44)));

    /// <summary>
    /// The pose of a lying body: bone number → its world matrix (row vectors, the level's space). EB00 names each
    /// entry's bone (u32 1…18 after the matrix); E100 lists them in the node order of the creature's body file
    /// (<paramref name="nodeOrder"/>; its last two entries are zero) — read from the game's levels by the distances
    /// between joints. Null when the record has no pose (a standing creature).
    /// </summary>
    public Dictionary<int, Matrix4x4>? PoseBones(IReadOnlyList<int> nodeOrder)
    {
        Dictionary<int, Matrix4x4>? byNumber = null, byOrder = null;
        foreach (var (type, data, size) in SubChunks())
        {
            int stride = Stride(type, size);
            if (stride == 0)
                continue;
            for (int k = 0; k < size / stride; k++)
            {
                int at = data + k * stride;
                var m = MatrixAt(at);
                if (m.M11 == 0 && m.M22 == 0 && m.M33 == 0 && m.M12 == 0 && m.M21 == 0)
                    continue;
                if (type == BonesEB00)
                {
                    int bone = (int)BinaryPrimitives.ReadUInt32LittleEndian(Body.AsSpan(at + 48));
                    if (bone is >= 1 and <= 64)
                        (byNumber ??= new())[bone] = m;
                }
                else if (k < nodeOrder.Count)
                {
                    (byOrder ??= new())[nodeOrder[k]] = m;
                }
            }
        }
        return byNumber ?? byOrder;
    }

    private Matrix4x4 MatrixAt(int at) => new(F(at), F(at + 4), F(at + 8), 0,
                                               F(at + 12), F(at + 16), F(at + 20), 0,
                                               F(at + 24), F(at + 28), F(at + 32), 0,
                                               F(at + 36), F(at + 40), F(at + 44), 1);

    private void MoveBones(Matrix4x4 delta)
    {
        foreach (int at in Bones())
        {
            var m = MatrixAt(at) * delta;
            float[] v = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43];
            for (int k = 0; k < 12; k++)
                Put(at + 4 * k, v[k]);
        }
    }

    /// <summary>Offsets in <see cref="Body"/> of every bone matrix.</summary>
    private IEnumerable<int> Bones()
    {
        foreach (var (type, data, size) in SubChunks())
        {
            int stride = Stride(type, size);
            if (stride == 0)
                continue;
            for (int k = 0; k < size / stride; k++)
                yield return data + k * stride;
        }
    }

    private static int Stride(uint type, int size) => type switch
    {
        BonesE100 when size % 48 == 0 => 48,
        BonesEB00 when size % 56 == 0 => 56,
        _ => 0,
    };

    private IEnumerable<(uint Type, int Data, int Size)> SubChunks()
    {
        int pos = HeaderSize;
        while (pos + 8 <= Body.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(Body.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(Body.AsSpan(pos + 4));
            if (size < 0 || pos + 8 + size > Body.Length)
                yield break;
            yield return (type, pos + 8, size);
            pos += 8 + size;
        }
    }

    public RfcCreature Copy() => new((byte[])Body.Clone());

    /// <summary>A plain record of a template of the level's creature base (as the kit's start room writes it; state 0, no sub-chunks).</summary>
    public static RfcCreature Plain(uint template, Vector3 at, float yaw)
    {
        var w = new ByteWriter(HeaderSize);
        w.U32((template & 0x0FFFFFFF) | 0x80000000);
        w.F32(at.X);
        w.F32(at.Y);
        w.F32(at.Z);
        w.F32(yaw);
        w.U32(0);
        return new RfcCreature(w.ToArray());
    }

    /// <summary>Puts other bytes in (undo and redo).</summary>
    internal void Restore(byte[] body) => Body = (byte[])body.Clone();

    /// <summary>Another template of the same base: the low bits of the id; the base bits stay.</summary>
    internal void SetTemplate(uint template) =>
        BinaryPrimitives.WriteUInt32LittleEndian(Body, (Id & 0xF0000000) | (template & 0x0FFFFFFF));

    private float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(Body.AsSpan(at));
    private void Put(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(Body.AsSpan(at), v);

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }
}

/// <summary>
/// Chunk 0xCAC00001 split for editing: the leading count, the chunks before the first creature record (the
/// creature base 0xCECDDB00) and the records themselves; written back byte for byte while nothing changed. The count
/// grows and shrinks with the records (the kit's own levels write the number of creatures there and the game takes
/// them [checked in the game, 0.4]). Chunks between or after the records, or bytes it cannot place, make it refuse:
/// the creatures of such a level are not edited.
/// </summary>
internal sealed class CreatureChunk
{
    private readonly uint _count;
    private readonly int _records;

    private CreatureChunk(uint count, byte[] head, List<RfcCreature> creatures)
    {
        _count = count;
        Head = head;
        _records = creatures.Count;
        Creatures = creatures;
    }

    public List<RfcCreature> Creatures { get; }

    /// <summary>The chunks before the first record: the creature base 0xCECDDB00 with its header.</summary>
    public byte[] Head { get; set; }

    public static CreatureChunk? Parse(byte[] data)
    {
        if (data.Length < 4)
            return null;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        int pos = 4, headEnd = -1;
        var creatures = new List<RfcCreature>();
        while (pos < data.Length)
        {
            if (pos + 8 > data.Length)
                return null;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 4));
            if (size < 0 || pos + 8 + size > data.Length)
                return null;
            if (type == LevelCreatures.Record)
            {
                if (size < RfcCreature.HeaderSize)
                    return null;
                headEnd = headEnd < 0 ? pos : headEnd;
                creatures.Add(new RfcCreature(data.AsSpan(pos + 8, size).ToArray()));
            }
            else if (headEnd >= 0)
            {
                // something after the first creature: its place among them is not known
                return null;
            }
            pos += 8 + size;
        }
        if (headEnd < 0)
            headEnd = pos;
        return new CreatureChunk(count, data.AsSpan(4, headEnd - 4).ToArray(), creatures);
    }

    public byte[] Write()
    {
        var w = new ByteWriter(Head.Length + 4 + Creatures.Sum(c => c.Body.Length + 8));
        w.U32((uint)Math.Max(0, (long)_count + Creatures.Count - _records));
        w.Bytes(Head);
        foreach (var c in Creatures)
        {
            w.U32(LevelCreatures.Record);
            w.U32((uint)c.Body.Length);
            w.Bytes(c.Body);
        }
        return w.ToArray();
    }
}
