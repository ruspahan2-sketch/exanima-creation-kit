using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.IO;

namespace Eck.Core.Physics;

/// <summary>One collision sphere of a body (sub-chunk <c>0xCD00</c>): a centre in the node's coordinates and a radius (cm).</summary>
public readonly record struct CollisionSphere(Vector3 Centre, float Radius);

/// <summary>
/// One link of a body (sub-chunk <c>0xDDB0</c>; the game's array of 0x68-byte items at body +0x320). Point
/// <see cref="A"/> of the body is held to point <see cref="B"/> of what the body hangs on: a pin when
/// <see cref="MaxDistance"/> is 0 (two pins on one line make a hinge), a slack rope up to that distance otherwise
/// (a door's stop). Flag 4 adds <see cref="Axis"/> — the line a sliding door runs on, from where the model has it to its other end.
/// A is in the node's own axes; B and the axis — in its parent's, from the same place [VERIFIED: all 52 pins of the game's models on
/// nodes turned against their parents, 0.9.50]. So a door's rope is slack in the model and lets the leaf swing as far to both sides.
/// </summary>
public sealed record BodyLink(uint Flags, Vector3 A, Vector3 B, float MaxDistance, float Strength, float Softness, Vector3? Axis)
{
    public const uint AxisFlag = 4;
    public bool IsPin => MaxDistance <= 1e-4f;
    public bool Slides => (Flags & AxisFlag) != 0;
    /// <summary>A slack rope: the body's point stays within <see cref="MaxDistance"/> of the support's point (a door's stop).</summary>
    public bool IsRope => !IsPin && !Slides;
    public string KindText => IsPin ? "шарнир" : Slides ? "скольжение по оси" : "трос";
}

/// <summary>
/// The physics body of a model node (node sub-chunk <c>0x3DD0B001</c>, read by <c>FUN_1001c7fe0</c> into a
/// <c>TTetraRBD</c> — a rigid body carried by four particles at the corners of a tetrahedron).
/// <para>
/// Layout (VERIFIED by the reader): <c>u32 flags; f32 inverse mass; vec3 particle[4]; f32 factor[4];</c> 20 bytes the
/// game skips; then sub-chunks <c>{u32 tag; i32 size; data}</c>: <c>0xCD00</c> collision spheres
/// (<c>u32 0; u32 n; n × {vec3 centre; f32 radius}</c>), <c>0xDDB0</c> links (<c>u32 n</c>, 40 bytes each + 12 with flag 4),
/// <c>0xDDB3</c> joints (<c>u32 n</c>, 40 bytes each).
/// </para>
/// <para>
/// The centre of mass is the particles' mean weighted by 1/factor (<c>FUN_100088770</c>, VERIFIED); the game files
/// keep Σ 4/factor = 1, so 4/factor is a particle's share of the mass. The kit edits the header (mass and the
/// factors) and three numbers of each link (a rope's length, strength, softness); <see cref="ToBytes"/> is the
/// original bytes with those written over them — the size never changes.
/// </para>
/// </summary>
public sealed class PhysicsBody
{
    public const uint ChunkType = 0x3DD0B001;
    public const uint SpheresTag = 0xCD00, LinksTag = 0xDDB0, JointsTag = 0xDDB3;
    public const int HeaderSize = 92;
    /// <summary>The smallest share of the mass a particle may keep when the centre of mass moves (the body stays a body).</summary>
    public const float MinShare = 0.02f;
    public const float MinMass = 0.001f, MaxMass = 10000f;
    /// <summary>
    /// Limits of a link's numbers. The game's: strength 0, 0.1, 0.4 or 1 (1 in 856 of 895 links), softness
    /// −0.28…0.99 (0.2 in 553); slides keep 49 or 28900 in the length field — another meaning, not edited.
    /// </summary>
    public const float MaxStrength = 10f, MinSoftness = -1f, MaxSoftness = 1f, MaxRope = 10000f;

    private readonly byte[] _original;
    private readonly List<int> _linkOffsets = new();
    private readonly List<BodyLink> _originalLinks = new();

    private PhysicsBody(byte[] original) => _original = original;

    /// <summary>From the node's axes to its parent's, as the model has them: the points B of the links are in those (the model's reader sets it).</summary>
    public Matrix4x4 Turn { get; set; } = Matrix4x4.Identity;

    /// <summary>How far apart the two points of a link are as the model stands (cm).</summary>
    public float RestDistance(BodyLink link) => Vector3.Distance(Vector3.TransformNormal(link.A, Turn), link.B);

    public uint Flags { get; private set; }
    /// <summary>1 / mass. The game turns it into an integer field as round(100 / it), and the impact sound and the speed of a dragged body depend on it (<c>FUN_100088690</c>, <c>FUN_10008afe0</c>, <c>FUN_100089d80</c>).</summary>
    public float InverseMass { get; private set; }
    public Vector3[] Particles { get; } = new Vector3[4];
    public float[] Factors { get; } = new float[4];
    /// <summary>The 20 bytes the game's reader skips (usually <c>0.75, 1.0, 0, n, 0</c>).</summary>
    public ReadOnlyMemory<byte> Skipped => _original.AsMemory(72, 20);
    public uint SpheresReserved { get; private set; }
    public List<CollisionSphere> Spheres { get; } = new();
    public List<BodyLink> Links { get; } = new();
    /// <summary>Joints (<c>0xDDB3</c>, two bodies in the whole game): kept as 40 raw bytes each.</summary>
    public List<byte[]> Joints { get; } = new();
    /// <summary>Tags of the sub-chunks in file order (also those the kit does not read).</summary>
    public List<uint> SectionTags { get; } = new();

    /// <summary>Mass (1 / <see cref="InverseMass"/>; kilograms — a guess from the numbers: doors 26–87, swords 0.1–3).</summary>
    public float Mass => InverseMass > 0 ? 1f / InverseMass : float.PositiveInfinity;

    /// <summary>A particle's share of the mass: (1/factor) / Σ(1/factor).</summary>
    public float Share(int i)
    {
        float sum = 0;
        for (int k = 0; k < 4; k++)
            sum += Factors[k] > 0 ? 1f / Factors[k] : 0;
        return sum > 0 && Factors[i] > 0 ? 1f / Factors[i] / sum : 0.25f;
    }

    /// <summary>The centre of mass in the node's coordinates (the particles weighted by their shares).</summary>
    public Vector3 CentreOfMass
    {
        get
        {
            var c = Vector3.Zero;
            for (int i = 0; i < 4; i++)
                c += Particles[i] * Share(i);
            return c;
        }
    }

    /// <summary>The middle of the particles (where the centre of mass is when all four weigh the same).</summary>
    public Vector3 ParticleMiddle => (Particles[0] + Particles[1] + Particles[2] + Particles[3]) * 0.25f;

    /// <summary>The box round the collision spheres (node coordinates); null — no spheres.</summary>
    public (Vector3 Min, Vector3 Max)? SphereBounds
    {
        get
        {
            if (Spheres.Count == 0)
                return null;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var s in Spheres)
            {
                min = Vector3.Min(min, s.Centre - new Vector3(s.Radius));
                max = Vector3.Max(max, s.Centre + new Vector3(s.Radius));
            }
            return (min, max);
        }
    }

    public static PhysicsBody Parse(byte[] data)
    {
        if (data.Length < HeaderSize)
            throw new EckFormatException($"Физическое тело: {data.Length} байт, меньше заголовка ({HeaderSize})");
        var body = new PhysicsBody((byte[])data.Clone());
        var d = body._original;
        body.Flags = U(d, 0);
        body.InverseMass = F(d, 4);
        for (int i = 0; i < 4; i++)
        {
            body.Particles[i] = V(d, 8 + i * 12);
            body.Factors[i] = F(d, 56 + i * 4);
        }
        int o = HeaderSize;
        while (o + 8 <= d.Length)
        {
            uint tag = U(d, o);
            int size = (int)U(d, o + 4);
            int start = o + 8;
            if (size < 0 || start + size > d.Length)
                throw new EckFormatException($"Физическое тело: подблок {tag:X} размером {size} выходит за конец ({d.Length})");
            body.SectionTags.Add(tag);
            if (tag == SpheresTag && size >= 8)
            {
                body.SpheresReserved = U(d, start);
                int n = (int)U(d, start + 4);
                if (n < 0 || 8 + n * 16 > size)
                    throw new EckFormatException($"Физическое тело: {n} шаров не помещаются в {size} байт");
                for (int i = 0; i < n; i++)
                {
                    int p = start + 8 + i * 16;
                    body.Spheres.Add(new CollisionSphere(V(d, p), F(d, p + 12)));
                }
            }
            else if (tag == LinksTag && size >= 4)
            {
                int n = (int)U(d, start);
                int p = start + 4;
                for (int i = 0; i < n; i++)
                {
                    if (p + 40 > start + size)
                        throw new EckFormatException($"Физическое тело: связь {i} из {n} выходит за подблок");
                    uint flags = U(d, p);
                    Vector3? axis = null;
                    if ((flags & BodyLink.AxisFlag) != 0)
                    {
                        if (p + 52 > start + size)
                            throw new EckFormatException($"Физическое тело: ось связи {i} выходит за подблок");
                        axis = V(d, p + 40);
                    }
                    var link = new BodyLink(flags, V(d, p + 4), V(d, p + 16), F(d, p + 28), F(d, p + 32), F(d, p + 36), axis);
                    body.Links.Add(link);
                    body._originalLinks.Add(link);
                    body._linkOffsets.Add(p);
                    p += axis != null ? 52 : 40;
                }
            }
            else if (tag == JointsTag && size >= 4)
            {
                int n = (int)U(d, start);
                for (int i = 0; i < n && start + 4 + (i + 1) * 40 <= start + size; i++)
                    body.Joints.Add(d.AsSpan(start + 4 + i * 40, 40).ToArray());
            }
            o = start + size;
        }
        if (o != d.Length)
            throw new EckFormatException($"Физическое тело: {d.Length - o} байт после последнего подблока");
        return body;
    }

    /// <summary>The body's bytes: the original ones with the header (flags, inverse mass, particles, factors) and the links' numbers written over them.</summary>
    public byte[] ToBytes()
    {
        var d = (byte[])_original.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0), Flags);
        BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(4), InverseMass);
        for (int i = 0; i < 4; i++)
        {
            WriteV(d, 8 + i * 12, Particles[i]);
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(56 + i * 4), Factors[i]);
        }
        for (int i = 0; i < Links.Count && i < _linkOffsets.Count; i++)
        {
            if (Links[i] == _originalLinks[i])
                continue;
            int p = _linkOffsets[i];
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(p + 28), Links[i].MaxDistance);
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(p + 32), Links[i].Strength);
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(p + 36), Links[i].Softness);
        }
        return d;
    }

    /// <summary>Where a link's record starts in <see cref="Original"/> (its length, strength and softness are at +28, +32, +36).</summary>
    public int LinkOffset(int i) => _linkOffsets[i];

    /// <summary>A link as the game gave it.</summary>
    public BodyLink OriginalLink(int i) => _originalLinks[i];

    /// <summary>
    /// Changes a link's numbers (null — keep). The length only of a rope (a pin's is 0, a slide's means something
    /// else) and never shorter than the two points are apart as the model stands (the body would jerk at the start).
    /// Throws <see cref="ArgumentException"/> on a value outside the limits.
    /// </summary>
    public void SetLink(int i, float? length = null, float? strength = null, float? softness = null)
    {
        if (i < 0 || i >= Links.Count)
            throw new ArgumentOutOfRangeException(null, $"Связи {i + 1} нет (у тела {Links.Count})");
        var link = Links[i];
        if (length is { } len)
        {
            var game = _originalLinks[i];
            if (!game.IsRope)
                throw new ArgumentException($"Длина есть только у троса; связь {i + 1} — {game.KindText}");
            float min = MinRope(i);
            if (!float.IsFinite(len) || len < min - 0.005f || len > MaxRope)
                throw new ArgumentException($"Длина троса {len:0.##} см: можно от {min:0.##}{(min > ShortRope ? " (так точки стоят в модели — короче тело дёрнется)" : "")} до {MaxRope:0} см");
            link = link with { MaxDistance = len };
        }
        if (strength is { } s)
        {
            if (!float.IsFinite(s) || s < 0 || s > MaxStrength)
                throw new ArgumentException($"Сила связи {s:0.###}: можно от 0 до {MaxStrength:0}");
            link = link with { Strength = s };
        }
        if (softness is { } soft)
        {
            if (!float.IsFinite(soft) || soft < MinSoftness || soft > MaxSoftness)
                throw new ArgumentException($"Мягкость связи {soft:0.###}: можно от {MinSoftness:0} до {MaxSoftness:0}");
            link = link with { Softness = soft };
        }
        Links[i] = link;
    }

    /// <summary>A rope shorter than this is a pin, not a rope.</summary>
    public const float ShortRope = 1f;

    /// <summary>The shortest length a rope may get: the points' distance as the model stands (0 at the stops of doors), not under <see cref="ShortRope"/>.</summary>
    public float MinRope(int i) => MathF.Max(ShortRope, MathF.Min(RestDistance(_originalLinks[i]), _originalLinks[i].MaxDistance));

    /// <summary>Puts a link (or all, −1) back to the game's.</summary>
    public void ResetLinks(int i = -1)
    {
        for (int k = 0; k < Links.Count; k++)
            if (i < 0 || k == i)
                Links[k] = _originalLinks[k];
    }

    /// <summary>The bytes the game gave (before any change).</summary>
    public ReadOnlySpan<byte> Original => _original;

    /// <summary>A copy with the same state that still knows the game's bytes (<see cref="Original"/>, the "as in the game" values).</summary>
    public PhysicsBody Clone()
    {
        var copy = Parse(_original);
        copy.Turn = Turn;
        copy.Flags = Flags;
        copy.InverseMass = InverseMass;
        Array.Copy(Particles, copy.Particles, 4);
        Array.Copy(Factors, copy.Factors, 4);
        for (int i = 0; i < Links.Count && i < copy.Links.Count; i++)
            copy.Links[i] = Links[i];
        return copy;
    }

    /// <summary>Sets the mass (kg). Throws outside <see cref="MinMass"/>…<see cref="MaxMass"/>.</summary>
    public void SetMass(float mass)
    {
        if (float.IsNaN(mass) || mass < MinMass || mass > MaxMass)
            throw new ArgumentOutOfRangeException(null, $"Масса {mass:0.###} вне {MinMass}…{MaxMass} кг");
        InverseMass = 1f / mass;
    }

    /// <summary>
    /// The four shares that put the centre of mass at <paramref name="centre"/> (barycentric coordinates in the
    /// particles' tetrahedron); null — the point is outside it or so near its side that a particle would keep less
    /// than <see cref="MinShare"/>.
    /// </summary>
    public float[]? SharesFor(Vector3 centre)
    {
        var p = Particles;
        var e1 = p[0] - p[3];
        var e2 = p[1] - p[3];
        var e3 = p[2] - p[3];
        var m = new Matrix4x4(e1.X, e1.Y, e1.Z, 0, e2.X, e2.Y, e2.Z, 0, e3.X, e3.Y, e3.Z, 0, 0, 0, 0, 1);
        if (!Matrix4x4.Invert(m, out var inv))
            return null;
        var l = Vector3.Transform(centre - p[3], inv);
        var shares = new[] { l.X, l.Y, l.Z, 1 - l.X - l.Y - l.Z };
        return shares.All(s => s >= MinShare - 1e-5f) ? shares : null;
    }

    /// <summary>Moves the centre of mass (node coordinates) by changing the particles' factors (Σ 4/factor = 1, as in the game's files). False — outside the particles' tetrahedron.</summary>
    public bool SetCentreOfMass(Vector3 centre)
    {
        if (SharesFor(centre) is not { } shares)
            return false;
        for (int i = 0; i < 4; i++)
            Factors[i] = 4f / MathF.Max(shares[i], MinShare);
        return true;
    }

    /// <summary>Puts the factors back to the game's.</summary>
    public void ResetCentreOfMass()
    {
        for (int i = 0; i < 4; i++)
            Factors[i] = F(_original, 56 + i * 4);
    }

    /// <summary>The factors as the game gave them.</summary>
    public float OriginalFactor(int i) => F(_original, 56 + i * 4);
    public float OriginalInverseMass => F(_original, 4);
    public float OriginalMass => OriginalInverseMass > 0 ? 1f / OriginalInverseMass : float.PositiveInfinity;

    private static uint U(byte[] d, int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
    private static float F(byte[] d, int o) => BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(o));
    private static Vector3 V(byte[] d, int o) => new(F(d, o), F(d, o + 4), F(d, o + 8));

    private static void WriteV(byte[] d, int o, Vector3 v)
    {
        BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(o), v.X);
        BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(o + 4), v.Y);
        BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(o + 8), v.Z);
    }
}
