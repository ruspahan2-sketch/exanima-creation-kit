using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Characters;

namespace Eck.Core.Motions;

/// <summary>
/// One moment of a movement on the eighteen bones of the game's bodies: where the pelvis is — in the space of who moves (cm; his right -X, up +Y, forward +Z; the
/// floor at 0) — and how every bone is turned in that space (bone n at n − 1; rows of the turned axes, as <see cref="Matrix4x4.CreateFromQuaternion"/>).
/// </summary>
public sealed record MotionFrame(Vector3 Root, Quaternion[] Turns);

/// <summary>A movement fitted to the game's human body: all the frames of the file it was made of.</summary>
public sealed class MotionClip
{
    public const int Bones = 18, MaxFrames = 3000;
    private const uint Magic = 0x31434D45; // EMC1
    private const int FrameSize = 4 * (3 + 4 * Bones);

    public MotionClip(float fps, IReadOnlyList<MotionFrame> frames)
    {
        if (!(fps is > 0 and <= 1000) || frames.Count is < 2 or > MaxFrames || frames.Any(f => f.Turns.Length != Bones))
            throw new InvalidDataException($"движение: кадров {frames.Count} (нужно от 2 до {MaxFrames}), {fps} в секунду");
        Fps = fps;
        Frames = frames;
    }

    public float Fps { get; }
    public IReadOnlyList<MotionFrame> Frames { get; }
    public float Seconds => (Frames.Count - 1) / Fps;

    /// <summary>The moment between frames; <paramref name="at"/> counts from 0.</summary>
    public MotionFrame At(float at)
    {
        int i = Math.Clamp((int)at, 0, Frames.Count - 2);
        float u = Math.Clamp(at - i, 0, 1);
        var (a, b) = (Frames[i], Frames[i + 1]);
        return u <= 0 ? a : new MotionFrame(Vector3.Lerp(a.Root, b.Root, u), a.Turns.Zip(b.Turns, (x, y) => Quaternion.Slerp(x, y, u)).ToArray());
    }

    public byte[] Write()
    {
        var data = new byte[16 + Frames.Count * FrameSize];
        BinaryPrimitives.WriteUInt32LittleEndian(data, Magic);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), Frames.Count);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), Bones);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(12), Fps);
        for (int i = 0; i < Frames.Count; i++)
            WriteFrame(data.AsSpan(16 + i * FrameSize), Frames[i]);
        return data;
    }

    internal static int SizeOf(int frames) => frames * FrameSize;

    internal static void WriteFrame(Span<byte> to, MotionFrame f)
    {
        int at = 0;
        void F(Span<byte> s, float v)
        {
            BinaryPrimitives.WriteSingleLittleEndian(s[at..], v);
            at += 4;
        }
        F(to, f.Root.X);
        F(to, f.Root.Y);
        F(to, f.Root.Z);
        foreach (var q in f.Turns)
        {
            F(to, q.X);
            F(to, q.Y);
            F(to, q.Z);
            F(to, q.W);
        }
    }

    /// <summary>Reads what <see cref="Write"/> made; numbers no body could have are refused (the file of a mod is a stranger's).</summary>
    public static MotionClip Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic || BinaryPrimitives.ReadInt32LittleEndian(data[8..]) != Bones)
            throw new InvalidDataException("это не файл движения комплекта");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (count is < 2 or > MaxFrames || data.Length != 16 + (long)count * FrameSize)
            throw new InvalidDataException("файл движения повреждён");
        float fps = BinaryPrimitives.ReadSingleLittleEndian(data[12..]);
        var frames = new List<MotionFrame>(count);
        for (int i = 0; i < count; i++)
        {
            var s = data.Slice(16 + i * FrameSize, FrameSize);
            var root = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(s), BinaryPrimitives.ReadSingleLittleEndian(s[4..]), BinaryPrimitives.ReadSingleLittleEndian(s[8..]));
            var turns = new Quaternion[Bones];
            for (int b = 0; b < Bones; b++)
            {
                var q = s[(12 + b * 16)..];
                turns[b] = new Quaternion(BinaryPrimitives.ReadSingleLittleEndian(q), BinaryPrimitives.ReadSingleLittleEndian(q[4..]), BinaryPrimitives.ReadSingleLittleEndian(q[8..]), BinaryPrimitives.ReadSingleLittleEndian(q[12..]));
                float length = turns[b].Length();
                if (!(length is > 0.9f and < 1.1f))
                    throw new InvalidDataException($"кадр {i + 1}: поворот кости {b + 1} испорчен");
            }
            if (!(root.Length() < 5000))
                throw new InvalidDataException($"кадр {i + 1}: таз за пределами возможного");
            frames.Add(new MotionFrame(root, turns));
        }
        return new MotionClip(fps, frames);
    }
}

/// <summary>The body a movement is fitted to and measured on: humanbase.rfc's bones at rest.</summary>
public sealed class MotionBody
{
    /// <summary>The numbers of the bones that are asked for by name.</summary>
    public const int Pelvis = 1, RightThigh = 2, RightShin = 3, RightFoot = 4, LeftThigh = 5, LeftShin = 6, LeftFoot = 7, Belly = 8, Chest = 9, Head = 10, RightShoulder = 11, RightArm = 12, RightForearm = 13,
        LeftShoulder = 14, LeftArm = 15, LeftForearm = 16, RightHand = 17, LeftHand = 18;

    private readonly Dictionary<int, Vector3> _offset = new();
    private readonly List<int> _order = [];

    public MotionBody(BodySkeleton skeleton)
    {
        Skeleton = skeleton;
        for (int b = 1; b <= MotionClip.Bones; b++)
            if (!skeleton.Rest.ContainsKey(b))
                throw new InvalidDataException($"у тела нет кости {b}");
        foreach (var (b, m) in skeleton.Rest)
            RestTurn[b] = TurnOf(m);
        void Walk(int bone)
        {
            _order.Add(bone);
            foreach (int child in skeleton.Parent.Where(p => p.Value == bone).Select(p => p.Key).Order())
            {
                _offset[child] = Vector3.Transform(Place(child) - Place(bone), Quaternion.Conjugate(RestTurn[bone]));
                Walk(child);
            }
        }
        Walk(Pelvis);
        if (_order.Count != MotionClip.Bones)
            throw new InvalidDataException("кости тела связаны не так, как у человека");
        Leg = Vector3.Distance(Place(RightThigh), Place(RightShin)) + Vector3.Distance(Place(RightShin), Place(RightFoot));
        Hip = (Place(RightThigh).Y + Place(LeftThigh).Y) / 2;
    }

    public BodySkeleton Skeleton { get; }
    public Dictionary<int, Quaternion> RestTurn { get; } = new();
    /// <summary>The thigh and the shin together: by it the module of the game knows how much longer the legs of another body are.</summary>
    public float Leg { get; }
    /// <summary>How high the joints of the legs are when he stands.</summary>
    public float Hip { get; }
    public IReadOnlyList<int> Order => _order;

    public Vector3 Place(int bone) => Skeleton.Rest[bone].Translation;
    public int Parent(int bone) => Skeleton.Parent.GetValueOrDefault(bone);

    /// <summary>The turn of a matrix without its scale and slant.</summary>
    public static Quaternion TurnOf(Matrix4x4 m)
    {
        var x = Vector3.Normalize(new Vector3(m.M11, m.M12, m.M13));
        var y = new Vector3(m.M21, m.M22, m.M23);
        y = Vector3.Normalize(y - x * Vector3.Dot(x, y));
        var z = Vector3.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>Where the joints of the bones are at a moment (bone n at n − 1).</summary>
    public Vector3[] Places(MotionFrame f)
    {
        var at = new Vector3[MotionClip.Bones];
        foreach (int b in _order)
            at[b - 1] = b == Pelvis ? f.Root : at[Parent(b) - 1] + Vector3.Transform(_offset[b], f.Turns[Parent(b) - 1]);
        return at;
    }

    /// <summary>The same bone of the other side; one in the middle — itself.</summary>
    public static int Twin(int bone) => bone switch
    {
        >= RightThigh and <= RightFoot => bone + 3,
        >= LeftThigh and <= LeftFoot => bone - 3,
        >= RightShoulder and <= RightForearm => bone + 3,
        >= LeftShoulder and <= LeftForearm => bone - 3,
        RightHand => LeftHand,
        LeftHand => RightHand,
        _ => bone,
    };

    /// <summary>
    /// The moment as in a mirror: what the left does the right does (0.9.77). A bone turns from its rest as its twin did, seen in the mirror; so nothing is asked of the axes the two have.
    /// </summary>
    public MotionFrame Mirrored(MotionFrame f)
    {
        var turns = new Quaternion[MotionClip.Bones];
        for (int b = 1; b <= MotionClip.Bones; b++)
        {
            int twin = Twin(b);
            var from = MotionFit.Then(Quaternion.Conjugate(RestTurn[twin]), f.Turns[twin - 1]);
            turns[b - 1] = Quaternion.Normalize(MotionFit.Then(RestTurn[b], new Quaternion(from.X, -from.Y, -from.Z, from.W)));
        }
        return new MotionFrame(f.Root with { X = -f.Root.X }, turns);
    }

    /// <summary>The matrices of the bones at a moment: what <see cref="SkinBinding.SkinMatrices"/> bends a body by.</summary>
    public Dictionary<int, Matrix4x4> Pose(MotionFrame f)
    {
        var at = Places(f);
        return Enumerable.Range(1, MotionClip.Bones).ToDictionary(b => b, b => Matrix4x4.CreateFromQuaternion(f.Turns[b - 1]) with { M41 = at[b - 1].X, M42 = at[b - 1].Y, M43 = at[b - 1].Z });
    }
}
