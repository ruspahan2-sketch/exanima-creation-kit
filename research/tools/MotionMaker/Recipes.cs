using System.Numerics;
using Eck.Core.Motions;

namespace MotionMaker;

/// <summary>Some frames of a movement, at thirty a second, turned so that he looks along +Z when the take begins.</summary>
internal sealed record Piece(List<MotionFrame> Frames);

/// <summary>What pieces are cut and joined with.</summary>
internal sealed class Maker(MotionBody body, Func<string, MotionClip> clip)
{
    public const float Fps = 30;

    /// <summary>
    /// Frames of a file, from 1. The man of these takes has his right foot before him, the fighter of the game (as most) his left: <paramref name="mirror"/> takes left for right. <paramref name="looks"/> — the frame
    /// he looks ahead in, when it is not the first one.
    /// </summary>
    public Piece Cut(string name, int from, int to, bool mirror = true, int looks = 0)
    {
        var all = clip(name).Frames;
        var frames = Recipes.Turned(all.Skip(from - 1).Take(to - from + 1), -MotionFacts.Looks(all[(looks > 0 ? looks : from) - 1], body, false));
        return new Piece(mirror ? frames.Select(body.Mirrored).ToList() : frames);
    }

    /// <summary>So many times quicker.</summary>
    public Piece Quicker(Piece p, float times)
    {
        int n = Math.Max(2, (int)MathF.Round((p.Frames.Count - 1) / times) + 1);
        var c = new MotionClip(Fps, p.Frames);
        return new Piece(Enumerable.Range(0, n).Select(i => c.At(Math.Min(i * (p.Frames.Count - 1f) / (n - 1), p.Frames.Count - 1))).ToList());
    }

    public Piece Sweep() => new Sweep(body).Frames();

    private Vector3 Flat(MotionFrame f, int bone) => body.Places(f)[bone - 1] with { Y = 0 };

    /// <summary>
    /// One piece goes over into another: the last <paramref name="over"/> frames of the first and the first of the second are one. The foot <paramref name="stands"/> stays where it is meanwhile.
    /// </summary>
    public Piece Join(Piece a, Piece b, int over, int stands)
    {
        int at = a.Frames.Count - over;
        var move = Flat(a.Frames[at + over / 2], stands) - Flat(b.Frames[over / 2], stands);
        var next = b.Frames.Select(f => f with { Root = f.Root + move }).ToList();
        var frames = a.Frames.Take(at).ToList();
        for (int i = 0; i < over; i++)
        {
            float u = (i + 1f) / (over + 1), s = u * u * (3 - 2 * u);
            frames.Add(Between(a.Frames[at + i], next[i], s));
        }
        frames.AddRange(next.Skip(over));
        return new Piece(frames);
    }

    public static MotionFrame Between(MotionFrame a, MotionFrame b, float u) => new(Vector3.Lerp(a.Root, b.Root, u), a.Turns.Zip(b.Turns, (x, y) => Quaternion.Slerp(x, y, u)).ToArray());

    /// <summary>In these frames (from 1) he goes so many times as far: a leap, while no foot is on the ground. It begins and ends little by little.</summary>
    public Piece Farther(Piece p, int from, int to, float times)
    {
        var frames = new List<MotionFrame> { p.Frames[0] };
        var more = Vector3.Zero;
        for (int i = 1; i < p.Frames.Count; i++)
        {
            float u = Math.Clamp((i + 1 - from) / (float)(to - from), 0, 1), k = MathF.Min(1, MathF.Sin(u * MathF.PI) * 1.6f) * (times - 1);
            more += (p.Frames[i].Root - p.Frames[i - 1].Root) with { Y = 0 } * k;
            frames.Add(p.Frames[i] with { Root = p.Frames[i].Root + more });
        }
        return new Piece(frames);
    }

    /// <summary>
    /// A foot that stands stays where it is: in these frames (from 1) the leg is bent and stretched for it, coming and going little by little. (Two pieces that go over into one another, or a pelvis that goes
    /// farther, would drag it over the floor)
    /// </summary>
    public Piece Stand(Piece p, int foot, int from, int to, int soft = 3)
    {
        var place = body.Places(p.Frames[(from + to) / 2 - 1])[foot - 1];
        int shin = body.Parent(foot), thigh = body.Parent(shin);
        var frames = p.Frames.ToList();
        for (int i = Math.Max(1, from - soft); i <= Math.Min(p.Frames.Count, to + soft); i++)
        {
            float u = i < from ? 1 - (from - i) / (soft + 1f) : i > to ? 1 - (i - to) / (soft + 1f) : 1;
            var f = p.Frames[i - 1];
            var at = body.Places(f);
            var want = Vector3.Lerp(at[foot - 1], place with { Y = at[foot - 1].Y }, u * u * (3 - 2 * u));
            frames[i - 1] = Reach(f, at, thigh, shin, foot, want);
        }
        return new Piece(frames);
    }

    private static float Soft(float u) => Math.Clamp(u, 0, 1) is var v ? v * v * (3 - 2 * v) : 0;

    /// <summary>He goes down so much lower between two frames (from 1), the deepest at <paramref name="deepest"/>; the feet stay where they are.</summary>
    public Piece Lower(Piece p, int from, int deepest, int to, float cm) =>
        Legs(p, i => (new Vector3(0, -cm * (i <= deepest ? Soft((i - from) / (float)(deepest - from)) : Soft((to - i) / (float)(to - deepest))), 0), Vector3.Zero, Vector3.Zero));

    /// <summary>
    /// A step made into a lunge: the foot before him lands so much farther, the body goes with it, the foot behind is drawn after it — each in its own frames (from 1), as they move in the step itself.
    /// </summary>
    public Piece Lunge(Piece p, float far, (int From, int To) front, (int From, int To) body, (int From, int To) back, float down)
    {
        Vector3 On(int i, (int From, int To) when) => new(0, 0, far * Soft((i - when.From) / (float)(when.To - when.From)));
        return Legs(p, i => (On(i, body) - new Vector3(0, down * MathF.Sin(MathF.PI * Math.Clamp((i - front.From) / (float)(back.To + 4 - front.From), 0, 1)), 0), On(i, front), On(i, back)));
    }

    /// <summary>The body and the two feet (left, right) moved, each by its own way; the legs are bent to it.</summary>
    private Piece Legs(Piece p, Func<int, (Vector3 Body, Vector3 Left, Vector3 Right)> move) => new(p.Frames.Select((f, k) =>
    {
        var (by, left, right) = move(k + 1);
        var was = body.Places(f);
        var g = f with { Root = f.Root + by };
        foreach (var (foot, off) in new[] { (MotionBody.LeftFoot, left), (MotionBody.RightFoot, right) })
            g = Reach(g, body.Places(g), body.Parent(body.Parent(foot)), body.Parent(foot), foot, was[foot - 1] + off);
        return g;
    }).ToList());

    /// <summary>Between two frames (from 1) he turns so many degrees to his left, on a foot.</summary>
    public Piece Turn(Piece p, int from, int to, float degrees, int foot)
    {
        var pivot = Flat(p.Frames[from - 1], foot);
        return new Piece(p.Frames.Select((f, k) =>
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180 * Soft((k + 1 - from) / (float)(to - from)));
            return new MotionFrame(pivot + Vector3.Transform(f.Root - pivot, turn), f.Turns.Select(q => Recipes.Then(q, turn)).ToArray());
        }).ToList());
    }

    /// <summary>The leg (or the arm) bent so that its end comes to a place; the knee stays on its side, the foot as it is turned.</summary>
    private MotionFrame Reach(MotionFrame f, Vector3[] at, int upper, int lower, int end, Vector3 want)
    {
        var (a, b, c) = (at[upper - 1], at[lower - 1], at[end - 1]);
        float ab = Vector3.Distance(a, b), bc = Vector3.Distance(b, c), ac = Math.Clamp(Vector3.Distance(a, want), MathF.Abs(ab - bc) + 1, ab + bc - 0.3f);
        var way = Vector3.Normalize(want - a);
        var side = b - a - way * Vector3.Dot(b - a, way);
        side = side.LengthSquared() > 0.01f ? Vector3.Normalize(side) : Vector3.UnitZ;
        float along = (ab * ab + ac * ac - bc * bc) / (2 * ac), off = MathF.Sqrt(Math.Max(0, ab * ab - along * along));
        var knee = a + way * along + side * off;
        var ankle = a + way * ac;
        var turns = f.Turns.ToArray();
        turns[upper - 1] = Recipes.Then(turns[upper - 1], Recipes.Arc(b - a, knee - a));
        turns[lower - 1] = Recipes.Then(turns[lower - 1], Recipes.Arc(c - b, ankle - knee));
        return f with { Turns = turns };
    }

    public MotionClip Done(Piece p)
    {
        // it begins at nought
        var from = p.Frames[0].Root with { Y = 0 };
        var frames = new List<MotionFrame>();
        foreach (var f in p.Frames)
        {
            var turns = f.Turns.ToArray();
            for (int b = 0; b < turns.Length && frames.Count > 0; b++)
                if (Quaternion.Dot(turns[b], frames[^1].Turns[b]) < 0)
                    turns[b] = Quaternion.Negate(turns[b]);
            frames.Add(new MotionFrame(f.Root - from, turns));
        }
        return new MotionClip(Fps, frames);
    }
}

/// <summary>What each movement of the kit is made of.</summary>
internal static class Recipes
{
    internal static Quaternion Then(Quaternion first, Quaternion second) => Quaternion.Normalize(Quaternion.Concatenate(first, second));

    internal static Quaternion Arc(Vector3 from, Vector3 to)
    {
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        float d = Vector3.Dot(from, to);
        return d < -0.9999f ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI) : Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + d));
    }

    internal static List<MotionFrame> Turned(IEnumerable<MotionFrame> frames, float angle)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        return frames.Select(f => new MotionFrame(Vector3.Transform(f.Root, turn), f.Turns.Select(q => Then(q, turn)).ToArray())).ToList();
    }

    public static IReadOnlyList<(string Key, Func<Maker, MotionClip> Make)> All { get; } =
    [
        // the leap of a karate form: the right knee goes up, the left foot strikes at the height of a head; in the air he flies farther than the man did over his mat
        ("flykick", m => m.Done(m.Farther(m.Cut("Form_1", 357, 394, looks: 352), 8, 26, 2.2f))),
        // where he stands: a jab with the left, then from below with the right
        ("uppercut", m => m.Done(m.Stand(m.Join(m.Cut("E2_JabRight", 18, 32, looks: 14), m.Cut("E7_UppercutLeft", 16, 42, looks: 12), 6, MotionBody.LeftFoot), MotionBody.LeftFoot, 9, 30))),
        // a jab at the body in a lunge, then up with the right
        ("synced", m => m.Done(m.Lunge(m.Join(m.Cut("E15_BodyJabRight", 13, 28, looks: 5), m.Cut("E7_UppercutLeft", 17, 42, looks: 12), 5, MotionBody.LeftFoot), 45, (4, 11), (2, 12), (9, 16), 14))),
        // a quick step, long as a lunge, and a hook with the hand before; from lower than the man had it: it is for the ribs
        ("hook", m => m.Done(m.Lower(m.Stand(m.Lunge(m.Join(m.Cut("E4_QuickAdvance", 20, 36, looks: 10), m.Cut("E10_BodyHookRight", 15, 38, looks: 10), 6, MotionBody.LeftFoot), 35, (2, 8), (2, 13), (9, 17), 8), MotionBody.LeftFoot, 9, 30), 9, 20, 33, 15))),
        // no take has it: put together out of numbers
        ("sweep", m => m.Done(m.Sweep())),
        // a step aside to the right, and round the foot that has made it a hook with the left from his flank
        ("counter", m => m.Done(m.Turn(m.Join(m.Quicker(m.Cut("E9_SideStepLeft", 17, 33, looks: 10), 1.35f), m.Cut("E6_HookRight", 27, 44, looks: 12), 5, MotionBody.RightFoot), 10, 17, 45, MotionBody.RightFoot))),
        // down under a leg and out to the side; deeper than the man went: it is a foot that flies at the head
        ("evade", m => m.Done(m.Lower(m.Cut("E21_DuckLeft", 24, 48, looks: 20), 2, 12, 23, 24))),
        // the forearms before the face, held: the game takes the arms alone, and he breathes with them
        ("guard", m => m.Done(m.Quicker(m.Cut("E17_BlockMiddleHigh", 25, 36, looks: 10), 0.23f))),
    ];
}
