using System.Numerics;
using Eck.Core.Export;

namespace Eck.Core.Motions;

/// <summary>How a movement is looked at: from which side, from how high, what is in the middle and how big (pixels a centimetre).</summary>
public readonly record struct MotionCamera(float Yaw, float Pitch, Vector3 Centre, float Scale);

/// <summary>
/// Draws a body of a movement as a mannequin of rounded sticks, lit from above: for the window of movements (some thirty pictures a second, no graphics card asked) and for the
/// icon of an ability.
/// </summary>
public static class MotionPicture
{
    private readonly record struct Limb(Vector3 A, Vector3 B, float Ra, float Rb, bool Strikes);

    /// <summary>The colours: of the body, of the light at its edge, of the round and the glow behind it.</summary>
    private readonly record struct Paint(Vector3 Skin, Vector3 Rim, Vector3 Back, Vector3 Glow, Vector3 Trail, Vector3 Limb);

    private static readonly Paint Icon = new(new(198, 186, 236), new(120, 84, 255), new(46, 26, 104), new(80, 44, 200), new(206, 190, 255), new(198, 186, 236));
    private static readonly Paint Window = new(new(196, 204, 214), new(90, 130, 170), new(20, 24, 30), new(0, 0, 0), new(230, 190, 120), new(240, 178, 96));

    /// <summary>From joint to joint, thicker or thinner at the ends.</summary>
    private static List<Limb> Body(MotionFrame f, MotionBody body, int strike)
    {
        var at = body.Places(f);
        Vector3 P(int b) => at[b - 1];
        Vector3 Off(int b, float x, float y, float z) => P(b) + Vector3.Transform(new Vector3(x, y, z), f.Turns[b - 1]);
        var neck = Vector3.Lerp(P(MotionBody.RightShoulder), P(MotionBody.LeftShoulder), 0.5f);
        List<Limb> list =
        [
            new(P(MotionBody.RightThigh), P(MotionBody.LeftThigh), 9, 9, false), new(P(MotionBody.Pelvis), P(MotionBody.Chest), 12.5f, 13, false), new(P(MotionBody.Chest), neck, 14, 12.5f, false),
            new(Vector3.Lerp(neck, P(MotionBody.RightArm), 0.4f), P(MotionBody.RightArm), 9, 7.5f, false), new(Vector3.Lerp(neck, P(MotionBody.LeftArm), 0.4f), P(MotionBody.LeftArm), 9, 7.5f, false),
            new(neck, Off(MotionBody.Head, 0, 2, 1), 5.5f, 5.5f, false), new(Off(MotionBody.Head, 0, 6, 1), Off(MotionBody.Head, 0, 14, 0.5f), 8, 9, false),
            // (the nose: where he looks)
            new(Off(MotionBody.Head, 0, 8, 7), Off(MotionBody.Head, 0, 8, 10), 2.2f, 1.6f, false),
        ];
        foreach (var (arm, fore, hand) in new[] { (MotionBody.RightArm, MotionBody.RightForearm, MotionBody.RightHand), (MotionBody.LeftArm, MotionBody.LeftForearm, MotionBody.LeftHand) })
        {
            bool s = strike == hand;
            list.Add(new Limb(P(arm), P(fore), 6, 4.8f, false));
            list.Add(new Limb(P(fore), P(hand), 4.8f, 3.5f, s));
            list.Add(new Limb(P(hand), P(hand) + Vector3.Normalize(P(hand) - P(fore)) * 7, 4.6f, 4.2f, s));
        }
        foreach (var (thigh, shin, foot) in new[] { (MotionBody.RightThigh, MotionBody.RightShin, MotionBody.RightFoot), (MotionBody.LeftThigh, MotionBody.LeftShin, MotionBody.LeftFoot) })
        {
            bool s = strike == foot;
            list.Add(new Limb(P(thigh), P(shin), 9.5f, 6.5f, false));
            list.Add(new Limb(P(shin), P(foot), 6.8f, 4.2f, s));
            list.Add(new Limb(Off(foot, 0, -3, -3), Off(foot, 0, -5.5f, 13), 4, 3.2f, s));
        }
        return list;
    }

    /// <summary>
    /// The mannequin at <paramref name="at"/> (frames from 0) over a floor with squares of half a metre, RGBA rows top-down into <paramref name="rgba"/>. The limb that
    /// strikes is of another colour while it does, and leaves its way behind.
    /// </summary>
    public static void Draw(byte[] rgba, int width, int height, MotionClip clip, MotionBody body, float at, OwnMotion m, MotionCamera camera)
    {
        // (of a series: the blow that is on its way, or has just gone by)
        var blow = m.Strikes.LastOrDefault(s => at + 1 >= s.From);
        bool strikes = blow != null && at + 1 <= blow.To;
        var trail = new List<Vector3>();
        if (blow != null)
            for (float i = Math.Max(blow.From - 1, at - clip.Fps * 0.25f); i <= Math.Min(at, blow.To - 1); i++)
                trail.Add(body.Places(clip.At(i))[blow.Bone - 1]);
        Render(rgba, width, height, Body(clip.At(at), body, strikes ? blow!.Bone : 0), trail, camera, Window, floor: true);
    }

    /// <summary>
    /// The picture for the icon of its ability, 512 pixels, PNG: the body as it is when the blow comes (one who rises — in the flight), on the dark round of the game's icons,
    /// with the way of the limb behind it.
    /// </summary>
    public static byte[] IconPng(MotionCut cut, MotionBody body)
    {
        const int side = 512;
        int moment = cut.Strike > 0 ? (int)cut.Moment : cut.Frames.Select((f, i) => (f, i)).MaxBy(x => Loft(x.f, body)).i;
        var limbs = Body(cut.Frames[moment], body, 0);
        // seen from where he is the widest: a quarter turn there and back in steps, never from behind
        float Width(float yaw)
        {
            var x = limbs.SelectMany(l => new[] { Vector3.Dot(l.A, Right(yaw)), Vector3.Dot(l.B, Right(yaw)) }).ToList();
            return x.Max() - x.Min();
        }
        float look = Enumerable.Range(-5, 11).Select(i => i * 0.26f).MaxBy(Width);
        var trail = new List<Vector3>();
        if (cut.Strike > 0)
            for (int i = Math.Max(cut.From, moment - (int)(cut.Fps * 0.28f)); i <= moment; i++)
                trail.Add(body.Places(cut.Frames[i])[cut.Strike - 1]);
        var xs = limbs.SelectMany(l => new[] { (X: Vector3.Dot(l.A, Right(look)), l.A.Y, R: l.Ra), (X: Vector3.Dot(l.B, Right(look)), l.B.Y, R: l.Rb) }).ToList();
        var centre = new Vector2((xs.Min(p => p.X - p.R) + xs.Max(p => p.X + p.R)) / 2, (xs.Min(p => p.Y - p.R) + xs.Max(p => p.Y + p.R)) / 2);
        float scale = 222 / xs.Max(p => Vector2.Distance(new Vector2(p.X, p.Y), centre) + p.R);
        var rgba = new byte[side * side * 4];
        Render(rgba, side, side, limbs, trail, new MotionCamera(look, 0, Right(look) * centre.X + new Vector3(0, centre.Y, 0), scale), Icon, floor: false);
        return TextureExport.EncodePng(rgba, side, side);
    }

    private static Vector3 Right(float yaw) => new(MathF.Cos(yaw), 0, -MathF.Sin(yaw));

    private static void Render(byte[] rgba, int width, int height, List<Limb> limbs, List<Vector3> trail, MotionCamera camera, Paint paint, bool floor)
    {
        var right = Right(camera.Yaw);
        var toward = new Vector3(MathF.Sin(camera.Yaw) * MathF.Cos(camera.Pitch), MathF.Sin(camera.Pitch), MathF.Cos(camera.Yaw) * MathF.Cos(camera.Pitch));
        var up = Vector3.Cross(toward, right);
        float scale = camera.Scale;
        Vector3 Seen(Vector3 p) => new Vector3(Vector3.Dot(p - camera.Centre, right), Vector3.Dot(p - camera.Centre, up), Vector3.Dot(p - camera.Centre, toward)) * scale;
        var middle = new Vector2((width - 1) / 2f, (height - 1) / 2f);
        Vector2 Screen(Vector3 seen) => new(middle.X + seen.X, middle.Y - seen.Y);
        var light = Vector3.Normalize(new Vector3(-0.45f, 0.75f, 0.55f));
        var flat = limbs.Select(l => (S: l, A: Seen(l.A), B: Seen(l.B))).Select(l => (A: Screen(l.A), B: Screen(l.B), Za: l.A.Z, Zb: l.B.Z, Ra: l.S.Ra * scale, Rb: l.S.Rb * scale, l.S.Strikes)).ToArray();
        var way = trail.Select(p => Screen(Seen(p))).ToArray();
        var under = limbs.Select(l => (l.A, l.B, R: Math.Max(l.Ra, l.Rb))).ToArray();
        float half = Math.Min(width, height) / 2f;
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                var p = new Vector2(x, y);
                float round = Vector2.Distance(p, middle) / half, near = float.MaxValue, front = float.MinValue, cover = 0;
                var normal = Vector3.UnitZ;
                bool strikes = false;
                foreach (var l in flat)
                {
                    var along = l.B - l.A;
                    float length = along.LengthSquared(), t = length < 1e-3f ? 0 : Math.Clamp(Vector2.Dot(p - l.A, along) / length, 0, 1), r = l.Ra + (l.Rb - l.Ra) * t;
                    var off = p - (l.A + along * t);
                    float d = off.Length() - r;
                    near = Math.Min(near, d);
                    if (d >= 0.75f)
                        continue;
                    float deep = MathF.Sqrt(Math.Max(0, r * r - off.LengthSquared())), z = l.Za + (l.Zb - l.Za) * t + deep;
                    cover = Math.Max(cover, Math.Clamp(0.75f - d, 0, 1));
                    if (z > front)
                        (front, normal, strikes) = (z, Vector3.Normalize(new Vector3(off.X, -off.Y, Math.Max(1, deep))), l.Strikes);
                }
                var c = paint.Back * Math.Clamp(1 - round * 0.78f, 0, 1) + paint.Glow * (MathF.Exp(-Math.Max(0, near) / 30) * 0.6f);
                if (floor && toward.Y > 0.02f)
                {
                    var from = camera.Centre + right * ((p.X - middle.X) / scale) + up * ((middle.Y - p.Y) / scale);
                    var on = from - toward * (from.Y / toward.Y);
                    float far = Math.Clamp(1 - Vector2.Distance(new(on.X, on.Z), new(camera.Centre.X, camera.Centre.Z)) / 260, 0, 1);
                    if (far > 0)
                    {
                        float Line(float v) => Math.Clamp(1.1f - MathF.Abs(v / 50 - MathF.Round(v / 50)) * 50 * scale, 0, 1);
                        // the shadow: how near the parts of him are over the place
                        float shade = 1;
                        foreach (var (a, b, r) in under)
                        {
                            var (a2, b2, o) = (new Vector2(a.X, a.Z), new Vector2(b.X, b.Z), new Vector2(on.X, on.Z));
                            var s = b2 - a2;
                            float t = s.LengthSquared() < 1e-3f ? 0 : Math.Clamp(Vector2.Dot(o - a2, s) / s.LengthSquared(), 0, 1), high = a.Y + (b.Y - a.Y) * t;
                            shade = Math.Min(shade, 1 - Math.Clamp(1 - (Vector2.Distance(o, a2 + s * t) - r) / (6 + high * 0.2f), 0, 1) * 0.6f / (1 + high * 0.03f));
                        }
                        c = Vector3.Lerp(c, new Vector3(52, 60, 70) * shade + new Vector3(34, 40, 48) * Math.Max(Line(on.X), Line(on.Z)), far * far * (3 - 2 * far));
                    }
                }
                float ribbon = 0;
                for (int i = 1; i < way.Length; i++)
                {
                    var (a, s) = (way[i - 1], way[i] - way[i - 1]);
                    float t = s.LengthSquared() < 1e-3f ? 0 : Math.Clamp(Vector2.Dot(p - a, s) / s.LengthSquared(), 0, 1), age = (i + t) / way.Length, broad = half / 256 * (4 + 13 * age);
                    ribbon = Math.Max(ribbon, Math.Clamp(1.2f - Vector2.Distance(p, a + s * t) / broad, 0, 1) * age * age);
                }
                c = Vector3.Lerp(c, paint.Trail, ribbon * 0.75f);
                if (cover > 0)
                {
                    float shade = 0.24f + 0.76f * MathF.Pow(Math.Max(0, Vector3.Dot(normal, light) * 0.6f + 0.4f), 1.6f), rim = MathF.Pow(1 - normal.Z, 3) * 0.5f;
                    c = Vector3.Lerp(c, (strikes ? paint.Limb : paint.Skin) * shade + paint.Rim * rim, cover);
                }
                int k = (y * width + x) * 4;
                rgba[k] = (byte)Math.Clamp(c.X, 0, 255);
                rgba[k + 1] = (byte)Math.Clamp(c.Y, 0, 255);
                rgba[k + 2] = (byte)Math.Clamp(c.Z, 0, 255);
                rgba[k + 3] = 255;
            }
        });
    }

    /// <summary>How far the feet and the hips are off the floor: one who jumps to his feet is shown in the flight.</summary>
    private static float Loft(MotionFrame f, MotionBody body)
    {
        var at = body.Places(f);
        return Math.Min(at[MotionBody.RightFoot - 1].Y, at[MotionBody.LeftFoot - 1].Y) + at[MotionBody.Pelvis - 1].Y;
    }
}
