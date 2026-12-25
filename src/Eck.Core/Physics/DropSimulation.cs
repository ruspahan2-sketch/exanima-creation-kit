using System.Numerics;

namespace Eck.Core.Physics;

/// <summary>A triangle of the level a dropped body can land on (level space, cm).</summary>
public readonly record struct DropTriangle(Vector3 A, Vector3 B, Vector3 C);

/// <summary>
/// A body to drop: its collision spheres and its centre of mass in the record's own space (what the record's matrix
/// carries into the level), and the record's matrix it starts at (a turn, a uniform scale, a place).
/// </summary>
public sealed record DropBody(IReadOnlyList<CollisionSphere> Spheres, Vector3 CentreOfMass, Matrix4x4 Start);

/// <summary>
/// What a drop came to: the record's last matrix, the matrices along the way (60 a second, for showing it), how long it
/// took, whether it came to rest, whether it touched anything at all, and how far its centre of mass went down.
/// </summary>
public sealed record DropResult(Matrix4x4 Final, IReadOnlyList<Matrix4x4> Frames, float Seconds, bool Settled, bool Supported, float Fell);

/// <summary>
/// The kit's own drop of a rigid body (ТЗ §10.2 «проверка падения», an approximation — NOT the game's solver): the body
/// is its collision spheres (sub-chunk <c>0xCD00</c>) round its centre of mass; gravity 981 cm/s² down −Y; contacts of
/// the spheres with the level's triangles and with fixed spheres (bodies dropped before) solved by impulses with
/// friction, a little bounce and some rolling resistance (the push out of the floor moves the place only, so a body
/// at rest does not tremble); it stops when no point of the body has moved 2 mm for half a second, after 6 s, or after
/// a 30 m fall with nothing under it. The mass does not change how a body falls on fixed ground, only the shape and the centre of
/// mass do. How the game's own particle solver (<c>TTetraRBD</c>) moves it may differ — the game decides at F5.
/// </summary>
public static class DropSimulation
{
    public const float Gravity = 981f;
    public const float Step = 1f / 240f;
    public const float MaxSeconds = 6f;
    public const float MaxFall = 3000f;
    public const float Restitution = 0.15f, Friction = 0.6f;
    /// <summary>At rest: no point of the body moved more than <see cref="RestDrift"/> cm for <see cref="RestSeconds"/>.</summary>
    public const float RestDrift = 0.2f, RestSeconds = 0.5f;
    /// <summary>How fast the turning of a body that touches something dies out (1/s): rolling resistance.</summary>
    public const float RollingDamping = 4f;
    /// <summary>Slower than this (cm/s, at the body's farthest point) while touching: the motion dies out at <see cref="SlowDamping"/> 1/s.</summary>
    public const float SlowSpeed = 4f, SlowDamping = 8f;
    private const int Iterations = 10;
    private const float Slop = 0.05f, MaxPush = 100f;

    private readonly record struct Contact(Vector3 Point, Vector3 Normal, float Depth);

    /// <summary>
    /// The drop body of a model's bodies, each with its node → record matrix: all their spheres as one rigid body, the
    /// centre of mass the bodies' centres weighted by their masses. Null with the reason when it cannot fall: no
    /// spheres, or a body hangs on links (a door, a hinge, a chain — the drop does not know what holds it).
    /// </summary>
    public static DropBody? BodyOf(IEnumerable<(PhysicsBody Body, Matrix4x4 ToRecord)> parts, Matrix4x4 start, out string why)
    {
        var spheres = new List<CollisionSphere>();
        var com = Vector3.Zero;
        float mass = 0;
        int count = 0;
        foreach (var (body, toRecord) in parts)
        {
            if (body.Links.Count > 0)
            {
                why = "висит на связях (дверь, петля, цепь) — такое не роняется";
                return null;
            }
            float scale = new Vector3(toRecord.M11, toRecord.M12, toRecord.M13).Length();
            spheres.AddRange(body.Spheres.Select(s => new CollisionSphere(Vector3.Transform(s.Centre, toRecord), s.Radius * scale)));
            if (body.Spheres.Count == 0)
                continue;
            float m = float.IsFinite(body.Mass) && body.Mass > 0 ? body.Mass : 1f;
            com += Vector3.Transform(body.CentreOfMass, toRecord) * m;
            mass += m;
            count++;
        }
        if (spheres.Count == 0 || mass <= 0)
        {
            why = "у модели нет шаров столкновений";
            return null;
        }
        why = count > 1 ? $"{count} тела как одно" : "";
        return new DropBody(spheres, com / mass, start);
    }

    public static DropResult Run(DropBody body, IReadOnlyList<DropTriangle> triangles, IReadOnlyList<(Vector3 Centre, float Radius)>? fixedSpheres = null)
    {
        if (body.Spheres.Count == 0)
            throw new ArgumentException("У тела нет шаров столкновений — падать нечем.");
        if (!Matrix4x4.Decompose(body.Start, out var scale3, out var q, out _))
            throw new ArgumentException("Матрица записи не раскладывается на поворот, масштаб и место.");
        float s = (scale3.X + scale3.Y + scale3.Z) / 3f;
        var com = body.CentreOfMass;
        var offsets = body.Spheres.Select(sp => (sp.Centre - com) * s).ToArray();
        var radii = body.Spheres.Select(sp => sp.Radius * s).ToArray();
        var invInertia = InverseInertia(offsets, radii);
        var grid = new TriangleGrid(triangles, 64f);
        var obstacles = fixedSpheres ?? [];

        var x = Vector3.Transform(com, body.Start);
        var start = x;
        Vector3 v = Vector3.Zero, w = Vector3.Zero;
        var frames = new List<Matrix4x4> { body.Start };
        var contacts = new List<Contact>();
        bool supported = false, settled = false;
        float still = 0, time = 0;
        int steps = (int)(MaxSeconds / Step);
        float reach = offsets.Select((o, i) => o.Length() + radii[i]).Max();
        var anchorX = x;
        var anchorQ = q;
        Matrix4x4 Pose() => Matrix4x4.CreateTranslation(-com) * Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(x);
        Vector3 InvI(Vector3 l) => Vector3.Transform(Mul(invInertia, Vector3.Transform(l, Quaternion.Conjugate(q))), q);
        float Effective(Vector3 arm, Vector3 dir) => 1f + Vector3.Dot(Vector3.Cross(InvI(Vector3.Cross(arm, dir)), arm), dir);

        for (int step = 1; step <= steps; step++)
        {
            time += Step;
            v.Y -= Gravity * Step;
            contacts.Clear();
            for (int i = 0; i < offsets.Length; i++)
            {
                var c = x + Vector3.Transform(offsets[i], q);
                float r = radii[i];
                foreach (int t in grid.Near(c, r))
                {
                    var tri = triangles[t];
                    var p = Closest(c, tri.A, tri.B, tri.C);
                    var d = c - p;
                    float dist = d.Length();
                    if (dist >= r)
                        continue;
                    Vector3 n;
                    if (dist > 1e-4f)
                    {
                        n = d / dist;
                    }
                    else
                    {
                        n = Vector3.Cross(tri.B - tri.A, tri.C - tri.A);
                        if (n.LengthSquared() < 1e-12f)
                            continue;
                        n = Vector3.Normalize(n);
                        if (Vector3.Dot(n, x - p) < 0)
                            n = -n;
                    }
                    contacts.Add(new Contact(p, n, r - dist));
                }
                foreach (var (oc, or) in obstacles)
                {
                    var d = c - oc;
                    float dist = d.Length();
                    if (dist >= r + or || dist < 1e-4f)
                        continue;
                    var n = d / dist;
                    contacts.Add(new Contact(oc + n * or, n, r + or - dist));
                }
            }
            Vector3 pv = Vector3.Zero;
            if (contacts.Count > 0)
            {
                supported = true;
                int n = contacts.Count;
                var normalSum = new float[n];
                var frictionSum = new Vector3[n];
                var bounce = new float[n];
                for (int k = 0; k < n; k++)
                {
                    var ct = contacts[k];
                    float vn = Vector3.Dot(v + Vector3.Cross(w, ct.Point - x), ct.Normal);
                    bounce[k] = vn < -60f ? -Restitution * vn : 0f;
                }
                for (int it = 0; it < Iterations; it++)
                {
                    for (int k = 0; k < n; k++)
                    {
                        var ct = contacts[k];
                        var arm = ct.Point - x;
                        var vel = v + Vector3.Cross(w, arm);
                        float jn = (bounce[k] - Vector3.Dot(vel, ct.Normal)) / Effective(arm, ct.Normal);
                        float sum = Math.Max(0, normalSum[k] + jn);
                        jn = sum - normalSum[k];
                        normalSum[k] = sum;
                        v += ct.Normal * jn;
                        w += InvI(Vector3.Cross(arm, ct.Normal * jn));

                        // friction against the slide: the whole friction impulse of a contact stays within μ × its push
                        vel = v + Vector3.Cross(w, arm);
                        var vt = vel - ct.Normal * Vector3.Dot(vel, ct.Normal);
                        float speed = vt.Length();
                        if (speed < 1e-5f)
                            continue;
                        var dir = vt / speed;
                        var total = frictionSum[k] - dir * (speed / Effective(arm, dir));
                        float limit = Friction * normalSum[k];
                        if (total.Length() > limit)
                            total = total.Length() > 0 ? total * (limit / total.Length()) : Vector3.Zero;
                        var jt = total - frictionSum[k];
                        frictionSum[k] = total;
                        v += jt;
                        w += InvI(Vector3.Cross(arm, jt));
                    }
                }
                // the push out of the floor moves the place only (split impulse, no turn — a turn would lift the centre
                // of mass and feed the body energy): it does not make the body jump or rock
                var pushSum = new float[n];
                for (int it = 0; it < Iterations; it++)
                {
                    for (int k = 0; k < n; k++)
                    {
                        var ct = contacts[k];
                        var arm = ct.Point - x;
                        float want = Math.Min(MaxPush, Math.Max(0, ct.Depth - Slop) * 0.4f / Step);
                        float jp = want - Vector3.Dot(pv, ct.Normal);
                        float sum = Math.Max(0, pushSum[k] + jp);
                        jp = sum - pushSum[k];
                        pushSum[k] = sum;
                        pv += ct.Normal * jp;
                    }
                }
                // rolling resistance: a ball or a bottle on the floor does not roll for ever; and a body that barely
                // moves any more loses that last motion fast (the solver's creep is not the body's)
                w *= 1f - RollingDamping * Step;
                if (v.Length() < SlowSpeed && w.Length() * reach < SlowSpeed)
                {
                    v *= 1f - SlowDamping * Step;
                    w *= 1f - SlowDamping * Step;
                }
            }
            x += (v + pv) * Step;
            var spin = new Quaternion(w * (0.5f * Step), 0f) * q;
            q = Quaternion.Normalize(new Quaternion(q.X + spin.X, q.Y + spin.Y, q.Z + spin.Z, q.W + spin.W));
            w *= 0.998f;
            if (step % 4 == 0)
                frames.Add(Pose());
            // at rest: touching something and every point of it stayed within 0.2 cm of where it was half a second
            var rel = q * Quaternion.Conjugate(anchorQ);
            float drift = Vector3.Distance(x, anchorX) + 2 * MathF.Asin(Math.Min(1f, new Vector3(rel.X, rel.Y, rel.Z).Length())) * reach;
            if (contacts.Count > 0 && drift < RestDrift)
            {
                still += Step;
                if (still >= RestSeconds)
                {
                    settled = true;
                    break;
                }
            }
            else
            {
                still = 0;
                anchorX = x;
                anchorQ = q;
            }
            if (start.Y - x.Y > MaxFall)
                break;
        }
        var final = Pose();
        frames.Add(final);
        return new DropResult(final, frames, time, settled, supported, start.Y - x.Y);
    }

    /// <summary>The body's inverse inertia per unit mass about its centre of mass: solid spheres weighted by volume.</summary>
    private static float[] InverseInertia(Vector3[] offsets, float[] radii)
    {
        double total = radii.Sum(r => (double)r * r * r);
        var m = new double[9];
        for (int i = 0; i < offsets.Length; i++)
        {
            double wgt = total > 0 ? radii[i] * radii[i] * radii[i] / total : 1.0 / offsets.Length;
            var d = offsets[i];
            double own = 0.4 * radii[i] * radii[i] + d.LengthSquared();
            double[] dv = [d.X, d.Y, d.Z];
            for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
                m[a * 3 + b] += wgt * ((a == b ? own : 0) - dv[a] * dv[b]);
        }
        for (int a = 0; a < 3; a++)
            m[a * 4] += 1e-3;
        double det = m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        var inv = new float[9];
        inv[0] = (float)((m[4] * m[8] - m[5] * m[7]) / det);
        inv[1] = (float)((m[2] * m[7] - m[1] * m[8]) / det);
        inv[2] = (float)((m[1] * m[5] - m[2] * m[4]) / det);
        inv[3] = (float)((m[5] * m[6] - m[3] * m[8]) / det);
        inv[4] = (float)((m[0] * m[8] - m[2] * m[6]) / det);
        inv[5] = (float)((m[2] * m[3] - m[0] * m[5]) / det);
        inv[6] = (float)((m[3] * m[7] - m[4] * m[6]) / det);
        inv[7] = (float)((m[1] * m[6] - m[0] * m[7]) / det);
        inv[8] = (float)((m[0] * m[4] - m[1] * m[3]) / det);
        return inv;
    }

    private static Vector3 Mul(float[] m, Vector3 v) =>
        new(m[0] * v.X + m[1] * v.Y + m[2] * v.Z, m[3] * v.X + m[4] * v.Y + m[5] * v.Z, m[6] * v.X + m[7] * v.Y + m[8] * v.Z);

    /// <summary>The point of triangle abc nearest to p (Ericson, «Real-Time Collision Detection» 5.1.5).</summary>
    public static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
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
        float denom = 1f / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    /// <summary>Triangles by cells of a grid (huge ones in a list of their own), for the spheres' nearby triangles.</summary>
    private sealed class TriangleGrid
    {
        private readonly float _cell;
        private readonly Dictionary<(int, int, int), List<int>> _cells = new();
        private readonly List<int> _big = new();
        private readonly (Vector3 Min, Vector3 Max)[] _bounds;
        private readonly int[] _seen;
        private int _stamp;
        private readonly List<int> _found = new();

        public TriangleGrid(IReadOnlyList<DropTriangle> triangles, float cell)
        {
            _cell = cell;
            _bounds = new (Vector3, Vector3)[triangles.Count];
            _seen = new int[triangles.Count];
            for (int t = 0; t < triangles.Count; t++)
            {
                var tri = triangles[t];
                var min = Vector3.Min(tri.A, Vector3.Min(tri.B, tri.C));
                var max = Vector3.Max(tri.A, Vector3.Max(tri.B, tri.C));
                _bounds[t] = (min, max);
                var (lo, hi) = (Cell(min), Cell(max));
                long n = (long)(hi.Item1 - lo.Item1 + 1) * (hi.Item2 - lo.Item2 + 1) * (hi.Item3 - lo.Item3 + 1);
                if (n > 512)
                {
                    _big.Add(t);
                    continue;
                }
                for (int i = lo.Item1; i <= hi.Item1; i++)
                for (int j = lo.Item2; j <= hi.Item2; j++)
                for (int k = lo.Item3; k <= hi.Item3; k++)
                {
                    if (!_cells.TryGetValue((i, j, k), out var list))
                        _cells[(i, j, k)] = list = new List<int>();
                    list.Add(t);
                }
            }
        }

        private (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / _cell), (int)MathF.Floor(p.Y / _cell), (int)MathF.Floor(p.Z / _cell));

        /// <summary>The triangles whose boxes touch the sphere's box.</summary>
        public List<int> Near(Vector3 c, float r)
        {
            _found.Clear();
            _stamp++;
            var min = c - new Vector3(r);
            var max = c + new Vector3(r);
            void Take(int t)
            {
                if (_seen[t] == _stamp)
                    return;
                _seen[t] = _stamp;
                var (bmin, bmax) = _bounds[t];
                if (bmin.X <= max.X && bmax.X >= min.X && bmin.Y <= max.Y && bmax.Y >= min.Y && bmin.Z <= max.Z && bmax.Z >= min.Z)
                    _found.Add(t);
            }
            var (lo, hi) = (Cell(min), Cell(max));
            for (int i = lo.Item1; i <= hi.Item1; i++)
            for (int j = lo.Item2; j <= hi.Item2; j++)
            for (int k = lo.Item3; k <= hi.Item3; k++)
            {
                if (_cells.TryGetValue((i, j, k), out var list))
                {
                    foreach (int t in list)
                        Take(t);
                }
            }
            foreach (int t in _big)
                Take(t);
            return _found;
        }
    }
}
