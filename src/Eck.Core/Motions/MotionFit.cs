using System.Numerics;

namespace Eck.Core.Motions;

/// <summary>
/// Fits a movement of another skeleton to the game's body (0.9.63): each bone of the game turns as the bone of the file turns from its rest, and where the two rest
/// differently (arms down, arms out) the difference is taken away by the way the bones point. The lengths are the game's; the pelvis goes by the height of the legs.
/// </summary>
public static class MotionFit
{
    /// <summary>The bones whose way is that to the next joint; the others keep how they rest.</summary>
    private static readonly IReadOnlyDictionary<int, int> Next = new Dictionary<int, int>
    {
        [MotionBody.RightArm] = MotionBody.RightForearm, [MotionBody.RightForearm] = MotionBody.RightHand, [MotionBody.LeftArm] = MotionBody.LeftForearm, [MotionBody.LeftForearm] = MotionBody.LeftHand,
        [MotionBody.RightThigh] = MotionBody.RightShin, [MotionBody.RightShin] = MotionBody.RightFoot, [MotionBody.LeftThigh] = MotionBody.LeftShin, [MotionBody.LeftShin] = MotionBody.LeftFoot,
    };

    internal static Quaternion Then(Quaternion first, Quaternion second) => Quaternion.Normalize(Quaternion.Concatenate(first, second));

    /// <summary>The turn that takes one way to another by the shortest road.</summary>
    internal static Quaternion Arc(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        float d = Vector3.Dot(from, to);
        if (d < -0.9999f)
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(MathF.Abs(from.X) < 0.9f ? Vector3.Cross(from, Vector3.UnitX) : Vector3.Cross(from, Vector3.UnitY)), MathF.PI);
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }

    internal static Quaternion Heading(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);

    public static MotionClip Fit(SourceMotion source, MotionBody body)
    {
        if (source.Frames.Count < 2)
            throw new InvalidDataException("в файле нет движения: меньше двух кадров");
        if (source.Frames.Count > MotionClip.MaxFrames)
            throw new InvalidDataException($"движение длиннее {MotionClip.MaxFrames} кадров: укоротите его в Блендере");
        var map = source.Match();
        Vector3 Rest(int bone) => source.Rest[map[bone]].Translation;
        // the file's man may look any way at rest: his left goes to +X, then he looks along +Z
        var left = (Rest(MotionBody.LeftThigh) - Rest(MotionBody.RightThigh)) with { Y = 0 };
        if (left.Length() < 1e-3f)
            throw new InvalidDataException("у скелета файла бёдра в одной точке");
        var ahead = Vector3.Cross(left, Vector3.UnitY);
        var turn = Heading(-MathF.Atan2(ahead.X, ahead.Z));
        float hip = (Rest(MotionBody.LeftThigh).Y + Rest(MotionBody.RightThigh).Y) / 2 - Math.Min(Rest(MotionBody.LeftFoot).Y, Rest(MotionBody.RightFoot).Y);
        float own = body.Hip - Math.Min(body.Place(MotionBody.LeftFoot).Y, body.Place(MotionBody.RightFoot).Y);
        if (!(hip > 1e-3f))
            throw new InvalidDataException("скелет файла в покое не стоит: поставьте его на ноги (Pose Position → Rest)");
        float scale = own / hip;
        // (the soles: how high the ankles are at rest is the body's own matter, so the floor is taken by the ankles)
        float under = Math.Min(Rest(MotionBody.LeftFoot).Y, Rest(MotionBody.RightFoot).Y), ankle = Math.Min(body.Place(MotionBody.LeftFoot).Y, body.Place(MotionBody.RightFoot).Y);

        var rest = new Dictionary<int, Quaternion>();
        var align = new Dictionary<int, Quaternion>();
        for (int b = 1; b <= MotionClip.Bones; b++)
        {
            rest[b] = Then(MotionBody.TurnOf(source.Rest[map[b]]), turn);
            align[b] = Next.TryGetValue(b, out int n)
                ? Arc(body.Place(n) - body.Place(b), Vector3.Transform(Rest(n) - Rest(b), turn))
                : Quaternion.Identity;
        }
        align[MotionBody.RightHand] = align[MotionBody.RightForearm];
        align[MotionBody.LeftHand] = align[MotionBody.LeftForearm];

        var from = source.Frames[0][map[MotionBody.Pelvis]].Translation;
        var frames = new List<MotionFrame>(source.Frames.Count);
        foreach (var f in source.Frames)
        {
            var p = f[map[MotionBody.Pelvis]].Translation;
            var root = Vector3.Transform(new Vector3(p.X - from.X, p.Y - under, p.Z - from.Z), turn) * scale + new Vector3(0, ankle, 0);
            var turns = new Quaternion[MotionClip.Bones];
            for (int b = 1; b <= MotionClip.Bones; b++)
            {
                var moved = Then(Quaternion.Conjugate(rest[b]), Then(MotionBody.TurnOf(f[map[b]]), turn));
                turns[b - 1] = Then(Then(body.RestTurn[b], align[b]), moved);
                // the same side of the sphere as the frame before: between two frames the module goes the short way
                if (frames.Count > 0 && Quaternion.Dot(turns[b - 1], frames[^1].Turns[b - 1]) < 0)
                    turns[b - 1] = Quaternion.Negate(turns[b - 1]);
            }
            frames.Add(new MotionFrame(root, turns));
        }
        return new MotionClip(source.Fps, OnFloor(frames, body, ankle));
    }

    /// <summary>
    /// Nobody's ankle is lower than at rest while he stands: legs of other proportions would sink the soles into the floor. One who lies stays as he lies.
    /// </summary>
    private static List<MotionFrame> OnFloor(List<MotionFrame> frames, MotionBody body, float ankle)
    {
        float lowest = float.MaxValue;
        foreach (var f in frames.Where(f => f.Root.Y > body.Hip * 0.6f))
        {
            var at = body.Places(f);
            lowest = Math.Min(lowest, Math.Min(at[MotionBody.RightFoot - 1].Y, at[MotionBody.LeftFoot - 1].Y));
        }
        float up = Math.Min(ankle - lowest, 12);
        if (lowest == float.MaxValue || up <= 0.1f)
            return frames;
        return frames.Select(f =>
        {
            float stands = Math.Clamp((f.Root.Y / body.Hip - 0.3f) / 0.3f, 0, 1);
            return f with { Root = f.Root + new Vector3(0, up * stands * stands * (3 - 2 * stands), 0) };
        }).ToList();
    }
}
