using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Physics;

namespace Eck.Core.Models;

/// <summary>
/// The physics body of an own model that can be pushed over (0.9.48), as the game's own furniture has it (1503 bodies of
/// Objlib.rpk compared): four particles at (−a, ±√2·c, 0) and (a, 0, ±√2·b) from the middle of the box — a, b, c its half
/// sizes from the longest to the shortest, none less than a fifth of the longest — so that their spread is the box's;
/// shares of the mass that put its centre where the solid's is;
/// collision spheres that touch the surface from inside, about a ninth of the longest half size each.
/// </summary>
public static class GameBody
{
    /// <summary>Type of a node with a body and its extra bit of flags2 (1335 of 1503 bodies: 0x08010089 / 0x00231010).</summary>
    public const uint NodeFlags = 0x08010089, Moves = 0x10;
    private const uint BodyFlags = 0x10000400;
    private const int MaxSpheres = 600;

    /// <summary>Kilograms such a thing of the game weighs: by the box round it — wood and metal ware is hollow, stone is not.</summary>
    public static float UsualMass(Vector3 size, string physics)
    {
        float box = size.X * size.Y * size.Z / 1e6f;
        float density = PhysicsMaterials.Normalize(physics) switch { "stn" or "cer" => 900f, "mtl" or "mtlm" or "mth" => 110f, "clt" or "wkr" => 40f, _ => 60f };
        return MathF.Max(0.1f, MathF.Round(box * density, box * density < 10 ? 1 : 0));
    }

    /// <summary>The body's sub-chunk for a mesh (centimetres, the node's coordinates).</summary>
    public static RfcRawChunk Build(IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangles, float mass)
    {
        var min = positions.Aggregate(Vector3.Min);
        var max = positions.Aggregate(Vector3.Max);
        var centre = (min + max) / 2;
        var half = (max - min) / 2;
        // a board or a rod still turns as a body, not as a sheet: as the game's lids and swords have it
        half = Vector3.Max(half, new Vector3(MathF.Max(half.X, MathF.Max(half.Y, half.Z)) * 0.2f));
        // the axes from the longest to the shortest
        var axes = new[] { (half.X, Vector3.UnitX), (half.Y, Vector3.UnitY), (half.Z, Vector3.UnitZ) }.OrderByDescending(a => a.Item1).ToArray();
        var (a, b, c) = (axes[0].Item2 * axes[0].Item1, axes[1].Item2 * axes[1].Item1 * MathF.Sqrt(2), axes[2].Item2 * axes[2].Item1 * MathF.Sqrt(2));
        if (a == Vector3.Zero)
            throw new InvalidDataException("У модели нет размера — телом она быть не может");
        var spheres = Spheres(positions, triangles, axes[0].Item1);
        var data = new byte[PhysicsBody.HeaderSize + 16 + spheres.Count * 16];
        void F(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(at), v);
        void V(int at, Vector3 v)
        {
            F(at, v.X);
            F(at + 4, v.Y);
            F(at + 8, v.Z);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(data, BodyFlags);
        F(4, 1f / Math.Clamp(mass, PhysicsBody.MinMass, PhysicsBody.MaxMass));
        V(8, centre - a + c);
        V(20, centre - a - c);
        V(32, centre + a + b);
        V(44, centre + a - b);
        for (int i = 0; i < 4; i++)
            F(56 + i * 4, 16f);
        F(72, 0.75f);
        F(76, 1f);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(92), PhysicsBody.SpheresTag);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(96), 8 + spheres.Count * 16);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(104), spheres.Count);
        for (int i = 0; i < spheres.Count; i++)
        {
            V(108 + i * 16, spheres[i].Centre);
            F(120 + i * 16, spheres[i].Radius);
        }
        var body = PhysicsBody.Parse(data);
        if (SolidCentre(positions, triangles, half) is { } heavy)
        {
            // a centre of mass near a side of the tetrahedron: as far as a particle may go
            for (float t = 1; t > 0.05f && !body.SetCentreOfMass(centre + (heavy - centre) * t); t -= 0.1f)
            {
            }
        }
        return new RfcRawChunk(PhysicsBody.ChunkType, body.ToBytes());
    }

    /// <summary>The middle of the solid inside the surface; null — the surface is open or encloses next to nothing.</summary>
    private static Vector3? SolidCentre(IReadOnlyList<Vector3> p, IReadOnlyList<int> t, Vector3 half)
    {
        double volume = 0;
        Vector3 sum = default;
        var origin = p[0];
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            var (a, b, c) = (p[t[i]] - origin, p[t[i + 1]] - origin, p[t[i + 2]] - origin);
            float v = Vector3.Dot(a, Vector3.Cross(b, c)) / 6;
            volume += v;
            sum += (a + b + c) * (v / 4);
        }
        double box = 8.0 * half.X * half.Y * half.Z;
        if (volume < box * 0.02)
            return null;
        var centre = origin + sum / (float)volume;
        return float.IsFinite(centre.X + centre.Y + centre.Z) ? centre : null;
    }

    /// <summary>
    /// Spheres that touch the surface from inside. Every bit of the surface gets the largest ball (up to a ninth of the
    /// longest half size) that touches it there and stays inside the thing — in a board, half its thickness; the largest are
    /// kept first, until no bit of the surface is farther from a ball than three quarters of that ninth (an edge of a box).
    /// </summary>
    internal static List<CollisionSphere> Spheres(IReadOnlyList<Vector3> p, IReadOnlyList<int> t, float longest)
    {
        double area = 0;
        for (int i = 0; i + 2 < t.Count; i += 3)
            area += Vector3.Cross(p[t[i + 1]] - p[t[i]], p[t[i + 2]] - p[t[i]]).Length() / 2;
        float most = MathF.Max(0.5f, MathF.Max(longest / 9, (float)Math.Sqrt(area / (MaxSpheres * 2.2)))), reach = most * 0.75f;
        var grid = new TriangleGrid(p, t, most);
        // one bit of the surface for a cell and a way it looks: a fine mesh does not ask a hundred times for the same
        var taken = new HashSet<(int, int, int, int)>();
        var found = new List<(Vector3 At, Vector3 Centre, float Radius)>();
        float step = most * 0.6f;
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            var (a, b, c) = (p[t[i]], p[t[i + 1]], p[t[i + 2]]);
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.LengthSquared() < 1e-12f)
                continue;
            var normal = Vector3.Normalize(cross);
            int way = (int)MathF.Round(normal.X * 1.4f) + 2 + 5 * ((int)MathF.Round(normal.Y * 1.4f) + 2) + 25 * ((int)MathF.Round(normal.Z * 1.4f) + 2);
            float edge = MathF.Sqrt(MathF.Max(Vector3.DistanceSquared(a, b), MathF.Max(Vector3.DistanceSquared(b, c), Vector3.DistanceSquared(a, c))));
            int n = Math.Clamp((int)MathF.Ceiling(edge / step), 1, 80);
            for (int u = 0; u <= n; u++)
                for (int v = 0; v <= n - u; v++)
                {
                    var at = a + (b - a) * (u / (float)n) + (c - a) * (v / (float)n);
                    if (!taken.Add(((int)MathF.Floor(at.X / step), (int)MathF.Floor(at.Y / step), (int)MathF.Floor(at.Z / step), way)))
                        continue;
                    // the largest ball that touches the surface here: it shrinks to every nearer bit of the surface it holds
                    float r = most;
                    for (int k = 0; k < 24; k++)
                    {
                        var centre = at - normal * r;
                        if (grid.Nearest(centre, r) is not { } q || Vector3.Distance(centre, q) > r - MathF.Max(0.002f, r * 0.004f))
                            break;
                        var d = at - q;
                        float along = Vector3.Dot(d, normal);
                        if (along < 1e-5f || d.LengthSquared() < 1e-8f)
                            break;
                        r = MathF.Min(r * 0.999f, d.LengthSquared() / (2 * along));
                    }
                    r = MathF.Max(r, 0.05f);
                    found.Add((at, at - normal * r, r));
                }
        }
        var kept = new List<CollisionSphere>();
        var cells = new Dictionary<(int, int, int), List<int>>();
        // a tiny ball in a corner says little: it is kept only where no larger one is anywhere near (the board's own are all small)
        float loose = most * 1.25f, size = most + loose;
        (int, int, int) Cell(Vector3 q) => ((int)MathF.Floor(q.X / size), (int)MathF.Floor(q.Y / size), (int)MathF.Floor(q.Z / size));
        foreach (var (at, centre, r) in found.OrderByDescending(f => f.Radius))
        {
            var (x, y, z) = Cell(at);
            float within = r < most * 0.1f ? loose : reach;
            bool near = false;
            for (int k = 0; k < 27 && !near; k++)
                if (cells.TryGetValue((x + k % 3 - 1, y + k / 3 % 3 - 1, z + k / 9 - 1), out var list))
                    near = list.Any(i => Vector3.Distance(kept[i].Centre, at) <= kept[i].Radius + within);
            if (near)
                continue;
            var cell = Cell(centre);
            (cells.TryGetValue(cell, out var here) ? here : cells[cell] = new()).Add(kept.Count);
            kept.Add(new CollisionSphere(centre, r));
        }
        return kept;
    }

    /// <summary>The triangles by cells: what is near a point without asking all of them.</summary>
    private sealed class TriangleGrid
    {
        private readonly IReadOnlyList<Vector3> _p;
        private readonly IReadOnlyList<int> _t;
        private readonly float _cell;
        private readonly Dictionary<(int, int, int), List<int>> _cells = new();

        public TriangleGrid(IReadOnlyList<Vector3> p, IReadOnlyList<int> t, float cell)
        {
            (_p, _t, _cell) = (p, t, cell);
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                var (a, b, c) = (p[t[i]], p[t[i + 1]], p[t[i + 2]]);
                var lo = Vector3.Min(a, Vector3.Min(b, c));
                var hi = Vector3.Max(a, Vector3.Max(b, c));
                var middle = new Vector3(0.5f);
                foreach (var key in Between(lo, hi))
                {
                    // a big triangle crosses few of the cells of its box
                    var centre = (new Vector3(key.Item1, key.Item2, key.Item3) + middle) * cell;
                    if (Vector3.Distance(OnTriangle(centre, a, b, c), centre) <= cell * 0.87f)
                        (_cells.TryGetValue(key, out var list) ? list : _cells[key] = new()).Add(i);
                }
            }
        }

        private IEnumerable<(int, int, int)> Between(Vector3 lo, Vector3 hi)
        {
            int I(float v) => (int)MathF.Floor(v / _cell);
            for (int x = I(lo.X); x <= I(hi.X); x++)
                for (int y = I(lo.Y); y <= I(hi.Y); y++)
                    for (int z = I(lo.Z); z <= I(hi.Z); z++)
                        yield return (x, y, z);
        }

        /// <summary>The nearest point of the surface within <paramref name="reach"/>; null — there is none.</summary>
        public Vector3? Nearest(Vector3 from, float reach)
        {
            float best = reach * reach;
            Vector3? found = null;
            foreach (var key in Between(from - new Vector3(reach), from + new Vector3(reach)))
            {
                if (!_cells.TryGetValue(key, out var list))
                    continue;
                foreach (int i in list)
                {
                    var q = OnTriangle(from, _p[_t[i]], _p[_t[i + 1]], _p[_t[i + 2]]);
                    float d = Vector3.DistanceSquared(q, from);
                    if (d < best)
                        (best, found) = (d, q);
                }
            }
            return found;
        }

        /// <summary>The point of a triangle nearest to <paramref name="p"/> (Ericson, «Real-Time Collision Detection», 5.1.5).</summary>
        private static Vector3 OnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var (ab, ac, ap) = (b - a, c - a, p - a);
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0)
                return a;
            var bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3)
                return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
                return a + ab * (d1 / (d1 - d3));
            var cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6)
                return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
                return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
                return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
            float whole = 1f / (va + vb + vc);
            return a + ab * (vb * whole) + ac * (vc * whole);
        }
    }
}
