using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The ship the player came with, as the storm has left it on the beach (0.9.75, the user's point 59): a hull on its side with holes where the planks are gone, its ribs, some of the deck, a mast broken off. The
/// game has no ship, so it is a mesh of the level's own; the wood on it is the game's.
/// </summary>
public static class WreckMaker
{
    private const string Wood = "wod dark a01";
    /// <summary>Its length, half its breadth, its depth, cm.</summary>
    private const float Long = 1380, Half = 226, Deep = 232;
    private const int Strakes = 9, Parts = 20;

    /// <summary>How broad it is at a place of its length: 0 — the stern, 1 — the bow.</summary>
    private static float Breadth(float t) => Half * (t < 0.55f ? 0.7f + 0.3f * MathF.Sin(t / 0.55f * MathF.PI / 2) : MathF.Pow(MathF.Max(0, 1 - MathF.Pow((t - 0.55f) / 0.45f, 2.3f)), 0.62f));
    private static float Keel(float t) => 78 * MathF.Pow(MathF.Max(0, (t - 0.74f) / 0.26f), 2) + 16 * MathF.Pow(MathF.Max(0, (0.14f - t) / 0.14f), 2);
    private static float Rail(float t) => Deep + 96 * MathF.Pow(MathF.Abs(t - 0.45f) / 0.55f, 2.4f);

    /// <summary>A place of the skin: along the ship, up the side from the keel (0) to the rail (1), which side.</summary>
    private static Vector3 Skin(float t, float s, int side)
    {
        float a = Math.Clamp(s, 0, 1.2f) * MathF.PI / 2, up = MathF.Pow(1 - MathF.Cos(MathF.Min(a, MathF.PI / 2)), 0.92f) + MathF.Max(0, s - 1);
        return new Vector3(side * Breadth(t) * MathF.Pow(MathF.Sin(MathF.Min(a, MathF.PI / 2)), 0.72f), Keel(t) + (Rail(t) - Keel(t)) * up, (t - 0.5f) * Long);
    }

    private static Vector3 Out(float t, float s, int side)
    {
        const float e = 0.01f;
        var n = Vector3.Cross(Skin(Math.Min(t + e, 1), s, side) - Skin(Math.Max(t - e, 0), s, side), Skin(t, MathF.Min(s + e, 1), side) - Skin(t, MathF.Max(s - e, 0), side)) * -side;
        return n.LengthSquared() < 1e-6f ? new Vector3(side, 0, 0) : Vector3.Normalize(n);
    }

    /// <summary>Where the sea has taken the planks.</summary>
    private static bool Gone(int side, int strake, int part)
    {
        float t = (part + 0.5f) / Parts, s = (strake + 0.5f) / Strakes, wild = IslandLevel.Rough(part * 90 + side * 5000, strake * 170, 300, 141);
        bool Hole(float ct, float cs, float rt, float rs) => (t - ct) * (t - ct) / (rt * rt) + (s - cs) * (s - cs) / (rs * rs) + wild * 0.6f < 1;
        return side > 0 ? Hole(0.56f, 0.62f, 0.13f, 0.3f) || Hole(0.2f, 0.95f, 0.12f, 0.2f) || strake >= 8 && part is > 8 and < 15
            : Hole(0.34f, 0.86f, 0.16f, 0.24f) || Hole(0.8f, 0.4f, 0.06f, 0.16f) || strake == 8 && part is > 3 and < 10;
    }

    /// <summary>The wreck as a node of a level: <paramref name="place"/> — where the middle of its keel lies and how it leans.</summary>
    public static (RfcNode Node, List<RfcMaterial> Materials) Make(GameData game, string name, Matrix4x4 place, IReadOnlyList<(Vector3 From, Vector3 To, float Thick, float Thin)> spars)
    {
        var model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = Wood });
        float size = GameMaterials.Of(Wood)?.Size ?? GameMaterials.DefaultSize;
        SourceCorner V(Vector3 p, Vector2 uv)
        {
            model.Positions.Add(p);
            // (the grain runs up the picture)
            model.Uvs.Add(new Vector2(uv.Y, uv.X) / size);
            return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
        }
        // a face, its corners against the clock for whoever looks at it
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 at, float along, float across)
        {
            var (i, j, k, l) = (V(a, at), V(b, at + new Vector2(along, 0)), V(c, at + new Vector2(along, across)), V(d, at + new Vector2(0, across)));
            model.Triangles.Add(new SourceTriangle(i, j, k, 0));
            model.Triangles.Add(new SourceTriangle(i, k, l, 0));
        }
        Vector3 On(Vector3 p) => Vector3.Transform(p, place);

        // the planks
        const float gap = 0.006f, thick = 5;
        foreach (int side in new[] { -1, 1 })
            for (int j = 0; j < Strakes; j++)
                for (int i = 0; i < Parts; i++)
                {
                    if (Gone(side, j, i))
                        continue;
                    float t0 = i / (float)Parts, t1 = (i + 1) / (float)Parts, s0 = j / (float)Strakes + gap, s1 = (j + 1) / (float)Strakes - gap;
                    // a plank that has lost its neighbour stands off a little
                    bool loose = i + 1 < Parts && Gone(side, j, i + 1) || i > 0 && Gone(side, j, i - 1);
                    Vector3 P(float t, float s, float off) => On(Skin(t, s, side) + Out(t, s, side) * off);
                    float end = loose && i + 1 < Parts && Gone(side, j, i + 1) ? 9 : 0, begin = loose && i > 0 && Gone(side, j, i - 1) ? 9 : 0;
                    var (a, b, c, d) = (P(t0, s0, begin), P(t1, s0, end), P(t1, s1, end), P(t0, s1, begin));
                    var (ai, bi, ci, di) = (P(t0, s0, begin - thick), P(t1, s0, end - thick), P(t1, s1, end - thick), P(t0, s1, begin - thick));
                    float along = Long / Parts, across = Vector3.Distance(a, d);
                    var at = new Vector2(i * along, j * 31.7f + side * 11);
                    if (side > 0)
                    {
                        Face(b, a, d, c, at, along, across);
                        Face(ai, bi, ci, di, at, along, across);
                        Face(a, b, bi, ai, at, along, thick);
                        Face(c, d, di, ci, at, along, thick);
                    }
                    else
                    {
                        Face(a, b, c, d, at, along, across);
                        Face(bi, ai, di, ci, at, along, across);
                        Face(b, a, ai, bi, at, along, thick);
                        Face(d, c, ci, di, at, along, thick);
                    }
                    if (i == 0 || Gone(side, j, i - 1))
                        if (side > 0) Face(a, ai, di, d, at, thick, across); else Face(ai, a, d, di, at, thick, across);
                    if (i == Parts - 1 || Gone(side, j, i + 1))
                        if (side > 0) Face(bi, b, c, ci, at, thick, across); else Face(b, bi, ci, c, at, thick, across);
                }

        // a squared timber from a place to a place
        void Timber(Vector3 from, Vector3 to, Vector3 broad, float halfBroad, float halfDeep, float shift = 0)
        {
            var f = Vector3.Normalize(to - from);
            var x = Vector3.Normalize(broad - f * Vector3.Dot(broad, f)) * halfBroad;
            var y = Vector3.Normalize(Vector3.Cross(f, x)) * halfDeep;
            float along = Vector3.Distance(from, to);
            Vector3 C(Vector3 p, float u, float v) => On(p + x * u + y * v);
            // (the grain goes along: the pictures of the four sides are laid by hand)
            void Side(float u0, float v0, float u1, float v1, float wide, float row)
            {
                var (i, j, k, l) = (V(C(from, u0, v0), new Vector2(shift, row)), V(C(from, u1, v1), new Vector2(shift, row + wide)), V(C(to, u1, v1), new Vector2(shift + along, row + wide)), V(C(to, u0, v0), new Vector2(shift + along, row)));
                model.Triangles.Add(new SourceTriangle(i, j, k, 0));
                model.Triangles.Add(new SourceTriangle(i, k, l, 0));
            }
            Side(-1, 1, 1, 1, halfBroad * 2, 3);
            Side(1, -1, -1, -1, halfBroad * 2, 37);
            Side(1, 1, 1, -1, halfDeep * 2, 71);
            Side(-1, -1, -1, 1, halfDeep * 2, 103);
            Face(C(from, -1, -1), C(from, 1, -1), C(from, 1, 1), C(from, -1, 1), new Vector2(shift, 5), halfBroad * 2, halfDeep * 2);
            Face(C(to, 1, -1), C(to, -1, -1), C(to, -1, 1), C(to, 1, 1), new Vector2(shift, 5), halfBroad * 2, halfDeep * 2);
        }

        // the ribs: every other part of the length, a little over the rail where the planks are gone
        for (int i = 1; i < Parts; i += 2)
            foreach (int side in new[] { -1, 1 })
            {
                float t = i / (float)Parts, top = 1 + 0.1f * (0.5f + 0.5f * IslandLevel.Rough(i * 77, side * 300, 200, 142));
                if (Breadth(t) < 50)
                    continue;
                const int bends = 7;
                Vector3 R(int k) => Skin(t, 0.03f + (top - 0.03f) * k / bends, side) - Out(t, 0.03f + (top - 0.03f) * MathF.Min(k, bends - 1) / bends, side) * (thick + 6);
                for (int k = 0; k < bends; k++)
                    Timber(R(k), R(k + 1), Vector3.UnitZ, 6.5f, 6, i * 13 + k * 40);
            }
        // the keel, the posts at its ends
        for (int i = 0; i < 10; i++)
            Timber(Skin(i / 10f, 0, 1) - new Vector3(0, 9, 0), Skin((i + 1) / 10f, 0, 1) - new Vector3(0, 9, 0), Vector3.UnitX, 9, 11, i * 90);
        Timber(new Vector3(0, Keel(1) - 14, Long / 2 - 4), new Vector3(0, Rail(1) + 74, Long / 2 + 46), Vector3.UnitX, 9, 12);
        Timber(new Vector3(0, Keel(0) - 14, -Long / 2 + 2), new Vector3(0, Rail(0) + 34, -Long / 2 - 22), Vector3.UnitX, 9, 12);
        // the stern is shut by boards across
        for (int k = 2; k < 8; k++)
        {
            if (k is 5)
                continue;
            float s = (k + 0.5f) / 9f;
            var (l, r) = (Skin(0, s, -1), Skin(0, s, 1));
            Timber(l - new Vector3(0, 0, 4), (k == 7 ? Vector3.Lerp(l, r, 0.62f) : r) - new Vector3(0, 0, 4), Vector3.UnitY, 12, 2.5f, k * 57);
        }
        // the beams of the deck, and what is left of its boards at the bow
        foreach (float t in new[] { 0.14f, 0.3f, 0.68f, 0.78f, 0.88f })
            Timber(Skin(t, 0.86f, -1) * new Vector3(0.97f, 1, 1), Skin(t, 0.86f, 1) * new Vector3(0.97f, 1, 1), Vector3.UnitY, 8, 8, t * 700);
        for (int k = -3; k <= 3; k++)
        {
            if (k is -1 or 2)
                continue;
            float y = Skin(0.78f, 0.86f, 1).Y + 11, x = k * 34f, from = k is 0 or 3 ? 0.7f : 0.66f, to = MathF.Abs(k) > 2 ? 0.82f : 0.9f;
            Timber(new Vector3(x, y - 2, (from - 0.5f) * Long), new Vector3(x * 0.92f, y + 9, (to - 0.5f) * Long), Vector3.UnitX, 15, 2.5f, k * 61);
        }
        // round wood: the stump of the mast in its place, the rest beside the ship (places of the level, not of the ship)
        void Spar(Vector3 a, Vector3 b, float ra, float rb, bool own)
        {
            const int sides = 9;
            var f = Vector3.Normalize(b - a);
            var x = Vector3.Normalize(Vector3.Cross(f, MathF.Abs(f.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
            var y = Vector3.Cross(f, x);
            Vector3 P(Vector3 p, float r, int k)
            {
                var (sin, cos) = MathF.SinCos(k * MathF.Tau / sides);
                var q = p + (x * cos + y * sin) * r;
                return own ? On(q) : q;
            }
            float along = Vector3.Distance(a, b);
            for (int k = 0; k < sides; k++)
            {
                var (i, j, m, l) = (V(P(a, ra, k), new Vector2(0, k * 9)), V(P(a, ra, k + 1), new Vector2(0, k * 9 + 9)), V(P(b, rb, k + 1), new Vector2(along, k * 9 + 9)), V(P(b, rb, k), new Vector2(along, k * 9)));
                model.Triangles.Add(new SourceTriangle(i, j, m, 0));
                model.Triangles.Add(new SourceTriangle(i, m, l, 0));
                // the ends: one torn to a point, one sawn
                var (tip, foot) = (own ? On(b + f * rb * 2.4f) : b + f * rb * 2.4f, own ? On(a) : a);
                model.Triangles.Add(new SourceTriangle(V(P(b, rb, k), new Vector2(0, 0)), V(P(b, rb, k + 1), new Vector2(9, 0)), V(tip, new Vector2(4, rb * 2.4f)), 0));
                model.Triangles.Add(new SourceTriangle(V(P(a, ra, k + 1), new Vector2(9, 0)), V(P(a, ra, k), new Vector2(0, 0)), V(foot, new Vector2(4, ra)), 0));
            }
        }
        Spar(new Vector3(0, Keel(0.47f) + 4, -0.03f * Long), new Vector3(8, Rail(0.47f) + 86, -0.03f * Long - 14), 15, 14, true);
        foreach (var (from, to, wide, thin) in spars)
            Spar(from, to, wide, thin, false);

        var record = RoofMaker.Record(game, Wood);
        var node = GameModel.Build(model, name, [(Wood, record)], new GameModelOptions(Solid: true, SmoothAngle: 32)).Nodes.First(n => n.Mesh != null);
        return (node, record == null ? [] : [record]);
    }
}
