using System.Numerics;
using Eck.Core.Motions;

namespace MotionMaker;

/// <summary>
/// The leg sweep. No take of the open motion capture has one, so it is put together out of numbers: he steps in and drops onto his left foot, turns once round to his right on its ball — the head before the
/// shoulders, the shoulders before the hips, the leg last — with the right leg stretched out over the floor, and rises into the stance he has begun in. The hands are on the floor while he winds up.
/// Centimetres and degrees at thirty frames a second; +X is his left, +Z ahead of him; a turn to the right counts down.
/// </summary>
internal sealed class Sweep(MotionBody body)
{
    private const int Last = 34;
    /// <summary>How far the left foot steps in; where its ball is before that; the ball under the ankle and before it.</summary>
    private const float Step = 30, Ball = 36, Under = 6.6f, Before = 13;

    private static readonly (float At, float Is)[]
        // how the hips look, the leg lies (from the hips), the head looks
        Hips = [(0, -30), (3, -48), (5, -78), (7, -105), (9, -131), (11, -158), (13, -189), (15, -224), (17, -262), (19, -298), (21, -330), (23, -356), (25, -374), (27, -384), (30, -390)],
        Leg = [(0, 195), (5, 192), (7, 176), (9, 142), (11, 98), (13, 50), (15, 0), (17, -48), (19, -90), (21, -122), (23, -145), (25, -158), (27, -164), (30, -165)],
        Head = [(0, 0), (3, -2), (5, -25), (7, -85), (9, -165), (11, -220), (13, -262), (15, -297), (17, -325), (19, -345), (21, -356), (24, -360)],
        // how high the hips are, how far from them the right foot is
        High = [(0, 90), (3, 78), (5, 62), (7, 51), (9, 46.5f), (11, 45.5f), (17, 45.5f), (19, 47), (21, 51), (23, 60), (25, 72), (27, 82), (30, 89), (34, 90)],
        Far = [(0, 36), (5, 60), (7, 72), (9, 78.5f), (11, 80), (17, 80), (19, 79), (21, 74), (23, 62), (25, 50), (27, 42), (30, 37), (34, 36)],
        // the trunk: how the hips lean ahead, how much more the chest does, how much farther to the left it looks
        Lean = [(0, 4), (3, 14), (5, 28), (7, 40), (9, 47), (11, 50), (15, 48), (19, 40), (21, 32), (23, 23), (25, 14), (27, 8), (30, 4)],
        Bend = [(0, 8), (3, 14), (5, 22), (9, 30), (13, 30), (17, 24), (21, 18), (25, 12), (30, 8)],
        Twist = [(0, 8), (3, -8), (5, -20), (7, -25), (9, -22), (13, -8), (17, 6), (21, 10), (25, 10), (34, 8)],
        Nod = [(0, 6), (9, 30), (17, 22), (25, 8), (34, 6)],
        // the feet: where they point, how high the heels are
        LeftToe = [(0, -6), (5, -45), (7, -70), (9, -95), (11, -122), (13, -153), (15, -188), (17, -226), (19, -262), (21, -294), (23, -321), (25, -341), (27, -354), (30, -364), (34, -366)],
        LeftHeel = [(0, 0), (2, 12), (4, 0), (6, 22), (9, 42), (19, 42), (23, 28), (27, 8), (30, 0)],
        RightToe = [(0, -48), (5, -70), (7, -84), (9, -112), (11, -152), (13, -198), (15, -248), (17, -296), (19, -336), (21, -366), (23, -388), (25, -402), (27, -407), (34, -408)],
        RightHeel = [(0, 18), (4, 30), (7, 12), (9, 4), (21, 4), (24, 12), (27, 18)],
        Clear = [(0, 0), (5, 1), (8, 2), (21, 2), (24, 1), (27, 0)],
        // the hands: on the floor, then thrown round with the body
        Floor = [(0, 0), (3, 0.25f), (7, 1), (12.5f, 1), (16.5f, 0)],
        Thrown = [(0, 0), (12, 0), (16, 1), (20, 1), (26, 0)];

    public Piece Frames() => new(Enumerable.Range(0, Last + 1).Select(i => At(i)).ToList());

    /// <summary>Smoothly through the keys, never beyond them.</summary>
    private static float On((float At, float Is)[] keys, float t)
    {
        int n = keys.Length;
        if (t <= keys[0].At || t >= keys[^1].At)
            return t <= keys[0].At ? keys[0].Is : keys[^1].Is;
        int i = Enumerable.Range(0, n - 1).Last(k => keys[k].At <= t);
        float Long(int k) => keys[k + 1].At - keys[k].At;
        float Slope(int k) => (keys[k + 1].Is - keys[k].Is) / Long(k);
        float Way(int k)
        {
            if (k == 0 || k == n - 1 || Slope(k - 1) * Slope(k) <= 0)
                return 0;
            float a = 2 * Long(k) + Long(k - 1), b = Long(k) + 2 * Long(k - 1);
            return (a + b) / (a / Slope(k - 1) + b / Slope(k));
        }
        float s = (t - keys[i].At) / Long(i), r = 1 - s;
        return (1 + 2 * s) * r * r * keys[i].Is + s * r * r * Long(i) * Way(i) + s * s * (3 - 2 * s) * keys[i + 1].Is - s * s * r * Long(i) * Way(i + 1);
    }

    private static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
    private static Quaternion Right(float degrees) => About(Vector3.UnitY, degrees);
    private static Quaternion Down(float degrees) => About(Vector3.UnitX, degrees);
    private static Vector3 Ahead(float degrees) => Vector3.Transform(Vector3.UnitZ, Right(degrees));
    private static Vector3 Aside(float degrees) => Vector3.Transform(Vector3.UnitX, Right(degrees));

    private MotionFrame At(float t)
    {
        float hips = On(Hips, t), leg = On(Leg, t), chest = hips + On(Twist, t), high = On(High, t), lean = On(Lean, t), floor = On(Floor, t), thrown = On(Thrown, t);
        // how each bone is turned from its rest, and where it is
        var turn = new Quaternion[MotionClip.Bones + 1];
        var at = new Vector3[MotionClip.Bones + 1];
        void Put(int bone, Quaternion q)
        {
            (turn[bone], int on) = (q, body.Parent(bone));
            if (bone != MotionBody.Pelvis)
                at[bone] = at[on] + Vector3.Transform(body.Place(bone) - body.Place(on), turn[on]);
        }

        // the ball of the left foot: a step, then all goes round it
        float gone = On([(0, 0), (1, 0), (5, 1)], t);
        var ball = new Vector3(6, 3 + (t < 5 ? 7 * MathF.Sin(MathF.PI * gone) : 0), Ball + Step * gone);
        var left = Recipes.Then(Down(On(LeftHeel, t)), Right(On(LeftToe, t)));
        var leftAnkle = ball + Vector3.Transform(new Vector3(0, Under, -Before), left);

        // the pelvis: between the feet as he stands, over the heel of the left one when he is down
        float down = Math.Clamp((90 - high) / 44, 0, 1);
        var stands = new Vector3(0, high, On([(0, 0), (5, 24), (9, 30)], t));
        var low = ball with { Y = high } - Ahead(hips) * 10 - Aside(hips) * 5 + Ahead(leg) * 7;
        at[MotionBody.Pelvis] = Vector3.Lerp(stands, low, down);
        Put(MotionBody.Pelvis, Recipes.Then(Down(lean), Right(hips)));
        Put(MotionBody.Belly, Recipes.Then(Down(lean + On(Bend, t) * 0.5f), Right((hips + chest) / 2)));
        Put(MotionBody.Chest, Recipes.Then(Down(lean + On(Bend, t)), Right(chest)));
        Put(MotionBody.Head, Recipes.Then(Down(On(Nod, t)), Right(On(Head, t))));

        // the legs
        float heel = On(RightHeel, t) * MathF.PI / 180;
        var right = Recipes.Then(Down(On(RightHeel, t)), Right(On(RightToe, t)));
        var rightAnkle = at[MotionBody.Pelvis] + Ahead(leg) * On(Far, t);
        rightAnkle.Y = 3 + On(Clear, t) + Under * MathF.Cos(heel) + Before * MathF.Sin(heel);
        Limb(MotionBody.LeftThigh, MotionBody.LeftShin, MotionBody.LeftFoot, leftAnkle, Vector3.Transform(new Vector3(0.15f, 0.25f, 1), left), Vector3.UnitZ);
        Put(MotionBody.LeftFoot, left);
        Limb(MotionBody.RightThigh, MotionBody.RightShin, MotionBody.RightFoot, rightAnkle, Vector3.Transform(new Vector3(-0.1f, 0.45f, 1), right), Vector3.UnitZ);
        Put(MotionBody.RightFoot, right);

        // the arms: before the face; on the floor beside the left foot; before the chest while he flies round
        var neck = at[MotionBody.Chest] + Vector3.Transform(new Vector3(0, 148, -2.6f) - body.Place(MotionBody.Chest), turn[MotionBody.Chest]);
        foreach (var (k, shoulder, arm, forearm, hand) in new[] { (1, MotionBody.LeftShoulder, MotionBody.LeftArm, MotionBody.LeftForearm, MotionBody.LeftHand), (-1, MotionBody.RightShoulder, MotionBody.RightArm, MotionBody.RightForearm, MotionBody.RightHand) })
        {
            Put(shoulder, Recipes.Then(Recipes.Then(About(Vector3.UnitZ, -k * 4), Right(-k * 10)), turn[MotionBody.Chest]));
            Vector3 Of(float x, float y, float z) => neck + Vector3.Transform(new Vector3(x, y, z), Right(chest));
            var guard = k > 0 ? Of(9, -6, 39) : Of(-9, -7, 25);
            var round = k > 0 ? Of(15, -22, 32) : Of(-22, -24, 28);
            var ground = ball with { Y = 9 } + Ahead(-150) * 42 + Aside(-150) * (k > 0 ? 15 : -23);
            var elbow = Vector3.Lerp(Vector3.Transform(new Vector3(k * 0.55f, -1, -0.25f), turn[MotionBody.Chest]), Aside(hips) * k * 0.8f + new Vector3(0, 0.25f, 0) - Ahead(hips) * 0.6f, floor);
            Limb(arm, forearm, hand, Vector3.Lerp(Vector3.Lerp(guard, round, thrown), ground, floor), elbow, -Vector3.UnitZ);
            // the palm lies down on the floor
            var flat = Recipes.Then(Recipes.Arc(body.Place(hand) - body.Place(forearm), new Vector3(k, 0, 0)), Right(chest - k * 65));
            Put(hand, Quaternion.Slerp(turn[forearm], Quaternion.Dot(turn[forearm], flat) < 0 ? Quaternion.Negate(flat) : flat, 0.75f * floor));
        }
        return new MotionFrame(at[MotionBody.Pelvis], Enumerable.Range(1, MotionClip.Bones).Select(b => Recipes.Then(body.RestTurn[b], turn[b])).ToArray());

        // two bones reach for a place, their joint bent towards a side; at rest it bends towards another
        void Limb(int upper, int lower, int end, Vector3 want, Vector3 side, Vector3 rests)
        {
            Put(upper, Quaternion.Identity);
            var from = at[upper];
            float a = Vector3.Distance(body.Place(upper), body.Place(lower)), b = Vector3.Distance(body.Place(lower), body.Place(end)), c = Math.Clamp(Vector3.Distance(from, want), MathF.Abs(a - b) + 2, (a + b) * 0.995f);
            var way = Vector3.Normalize(want - from);
            side = Vector3.Normalize(side - way * Vector3.Dot(side, way));
            float along = (a * a - b * b + c * c) / (2 * c);
            var joint = from + way * along + side * MathF.Sqrt(Math.Max(0, a * a - along * along));
            Put(upper, Turned(body.Place(lower) - body.Place(upper), rests, joint - from, side));
            Put(lower, Turned(body.Place(end) - body.Place(lower), rests, from + way * c - joint, side));
        }
    }

    /// <summary>The turn that takes a bone and the side its joint bends to at rest to where they are wanted.</summary>
    private static Quaternion Turned(Vector3 bone, Vector3 bends, Vector3 to, Vector3 side)
    {
        static Quaternion Frame(Vector3 a, Vector3 b)
        {
            a = Vector3.Normalize(a);
            b = Vector3.Normalize(b - a * Vector3.Dot(a, b));
            var c = Vector3.Cross(a, b);
            return Quaternion.CreateFromRotationMatrix(new Matrix4x4(a.X, a.Y, a.Z, 0, b.X, b.Y, b.Z, 0, c.X, c.Y, c.Z, 0, 0, 0, 0, 1));
        }
        return Recipes.Then(Quaternion.Conjugate(Frame(bone, bends)), Frame(to, side));
    }
}
