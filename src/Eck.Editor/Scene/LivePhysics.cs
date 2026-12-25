using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;
using Eck.Editor.Render;
using Mesh = BepuPhysics.Collidables.Mesh;

namespace Eck.Editor.Scene;

/// <summary>
/// The level's things as rigid bodies in real time (0.9.50), for arranging them by hand: whatever is taken with the mouse hangs
/// on it, bumps into the walls and into other things, and falls when it is let go. The solver is BepuPhysics 2 (Apache-2.0); the
/// shapes are made of the models one sees (convex hulls of a thing's separate pieces, the triangles of whatever stands still), so
/// a thing lies on what it seems to lie on. It is the kit's physics, not the game's: after F5 the game holds everything itself.
/// <para>Everything sleeps until it is touched: turning this on moves nothing. Lengths outside are the level's centimetres,
/// inside — metres.</para>
/// </summary>
public sealed class LivePhysics : IDisposable
{
    private const float ToMetres = 0.01f, ToCentimetres = 100f;
    /// <summary>One step of the solver, seconds.</summary>
    public const float Step = 1f / 120f;
    /// <summary>Whoever stands weighs this much, kilograms.</summary>
    private const float ManMass = 80f;

    private readonly BufferPool _pool = new();
    private readonly Simulation _sim;
    private readonly Dictionary<object, Thing> _things = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<StaticHandle>> _statics = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(CpuModel, int, Vector3), TypedIndex> _meshes = new();
    private readonly Dictionary<(CpuModel, int), List<Vector3[]>> _pieces = new();
    private float _left;

    /// <summary>A body of the simulation and the record it stands for.</summary>
    public sealed class Thing
    {
        public required object Record { get; init; }
        internal BodyHandle Body;
        /// <summary>The record's sizes along its own axes (they stay).</summary>
        internal Vector3 Scale;
        /// <summary>The centre of the body in the record's scaled space, metres.</summary>
        internal Vector3 Centre;
        /// <summary>It stands (a creature, the player): it never leans; its turn is the record's own.</summary>
        public bool Stands { get; internal set; }
        internal Quaternion Turn;
        internal TypedIndex Shape;
        public float Mass { get; internal set; }
    }

    public LivePhysics()
    {
        _sim = Simulation.Create(_pool, new Contacts { Blows = _blows }, new Fall(), new SolveDescription(8, 1));
    }

    // ---------------------------------------------------------------- blows

    /// <summary>A thing struck against something: where (the level's centimetres), how fast it went against it (centimetres a second).</summary>
    public readonly record struct Blow(Thing Thing, Vector3 At, float Speed);

    /// <summary>The hardest blow of each body in the steps since they were last taken: the body → where, how fast (metres).</summary>
    private readonly Dictionary<int, (Vector3 At, float Speed)> _blows = new();

    /// <summary>What has struck since the last time this was asked.</summary>
    public List<Blow> TakeBlows()
    {
        var list = new List<Blow>();
        if (_blows.Count == 0)
            return list;
        foreach (var t in _things.Values)
            if (_blows.TryGetValue(t.Body.Value, out var b))
                list.Add(new Blow(t, b.At * ToCentimetres, b.Speed * ToCentimetres));
        _blows.Clear();
        return list;
    }

    public int Things => _things.Count;
    public int Statics => _statics.Count;
    public Thing? Find(object record) => _things.GetValueOrDefault(record);
    public bool HasStatic(object key) => _statics.ContainsKey(key);
    /// <summary>Whether something moves now.</summary>
    public bool Awake => _sim.Bodies.ActiveSet.Count > 0;
    public IEnumerable<Thing> Moving => _things.Values.Where(t => _sim.Bodies[t.Body].Awake);

    // ---------------------------------------------------------------- what is in it

    /// <summary>Something that stays where it is: a wall, the ground, furniture without a body, a door.</summary>
    public void AddStatic(object key, CpuModel model, int part, Matrix4x4 world)
    {
        if (!Split(world, out var scale, out var turn, out var at))
            return;
        var id = (model, part, scale);
        if (!_meshes.TryGetValue(id, out var shape))
        {
            var tris = TrianglesOf(model, part);
            if (tris.Count == 0)
                return;
            bool outward = FrontIsCross(model);
            _pool.Take<Triangle>(tris.Count, out var buffer);
            int n = 0;
            // the solver's front is where the corners go clockwise; a mirrored piece has it the other way round
            bool flip = outward ^ (scale.X * scale.Y * scale.Z < 0);
            foreach (var (a, b, c) in tris)
            {
                var (pa, pb, pc) = (a * scale * ToMetres, b * scale * ToMetres, c * scale * ToMetres);
                if (Vector3.Cross(pb - pa, pc - pa).LengthSquared() < 1e-12f)
                    continue;
                buffer[n++] = flip ? new Triangle(pa, pc, pb) : new Triangle(pa, pb, pc);
            }
            if (n == 0)
            {
                _pool.Return(ref buffer);
                return;
            }
            shape = _sim.Shapes.Add(new Mesh(buffer.Slice(n), Vector3.One, _pool));
            _meshes[id] = shape;
        }
        if (!_statics.TryGetValue(key, out var list))
            _statics[key] = list = new();
        // what sleeps beside it sleeps on
        var asleep = new NoWake();
        list.Add(_sim.Statics.Add(new StaticDescription(at * ToMetres, turn, shape), ref asleep));
    }

    private struct NoWake : IStaticChangeAwakeningFilter
    {
        public bool AllowAwakening => false;
        public bool ShouldAwaken(BodyReference body) => false;
    }

    /// <summary>
    /// A thing that can be taken: the pieces of its models as convex hulls round their common centre. It sleeps where it
    /// stands. Null — its models have no shape to take.
    /// </summary>
    public Thing? AddThing(object record, Matrix4x4 matrix, IEnumerable<(CpuModel Model, int Part, Matrix4x4 Local)> parts, float mass)
    {
        if (_things.ContainsKey(record) || !Split(matrix, out var scale, out var turn, out var at))
            return null;
        var hulls = new List<ConvexHull>();
        var centres = new List<Vector3>();
        foreach (var (model, part, local) in parts)
        {
            foreach (var piece in Pieces(model, part))
            {
                var points = new Vector3[piece.Length];
                for (int i = 0; i < piece.Length; i++)
                    points[i] = Vector3.Transform(piece[i], local) * scale * ToMetres;
                var hull = new ConvexHull(Rounded(points), _pool, out var centre);
                if (hull.FaceToVertexIndicesStart.Length < 4)
                {
                    hull.Dispose(_pool);
                    continue;
                }
                hulls.Add(hull);
                centres.Add(centre);
            }
        }
        if (hulls.Count == 0)
            return null;
        mass = Math.Clamp(float.IsFinite(mass) ? mass : 1f, 0.05f, 500f);
        TypedIndex shape;
        BodyInertia inertia;
        Vector3 middle;
        if (hulls.Count == 1)
        {
            shape = _sim.Shapes.Add(hulls[0]);
            inertia = hulls[0].ComputeInertia(mass);
            middle = centres[0];
        }
        else
        {
            using var builder = new CompoundBuilder(_pool, _sim.Shapes, hulls.Count);
            var sizes = hulls.Select(h =>
            {
                h.ComputeBounds(Quaternion.Identity, out var min, out var max);
                var d = max - min;
                return MathF.Max(1e-6f, d.X * d.Y * d.Z);
            }).ToList();
            float all = sizes.Sum();
            for (int i = 0; i < hulls.Count; i++)
                builder.Add(hulls[i], new RigidPose(centres[i]), mass * sizes[i] / all);
            builder.BuildDynamicCompound(out var children, out inertia, out middle);
            shape = _sim.Shapes.Add(new Compound(children));
        }
        var thing = new Thing { Record = record, Scale = scale, Centre = middle, Turn = turn, Shape = shape, Mass = mass };
        thing.Body = _sim.Bodies.Add(BodyDescription.CreateDynamic(new RigidPose(at * ToMetres + Vector3.Transform(middle, turn), turn), inertia,
            new CollidableDescription(shape, 0.1f), new BodyActivityDescription(0.02f)));
        return Asleep(thing);
    }

    /// <summary>Whoever stands: a capsule as high and as wide as the body, always upright.</summary>
    public Thing? AddStanding(object record, Matrix4x4 matrix, float height, float radius)
    {
        if (_things.ContainsKey(record) || !Split(matrix, out var scale, out var turn, out var at))
            return null;
        float r = Math.Clamp(radius * ToMetres, 0.12f, 1.2f), h = MathF.Max(height * ToMetres, 2.05f * r);
        var capsule = new Capsule(r, h - 2 * r);
        var shape = _sim.Shapes.Add(capsule);
        var middle = new Vector3(0, h / 2, 0);
        var thing = new Thing { Record = record, Scale = scale, Centre = middle, Turn = turn, Shape = shape, Mass = ManMass, Stands = true };
        // no turning at all: it stays upright whatever bumps into it
        thing.Body = _sim.Bodies.Add(BodyDescription.CreateDynamic(new RigidPose(at * ToMetres + middle), new BodyInertia { InverseMass = 1 / ManMass },
            new CollidableDescription(shape, 0.1f), new BodyActivityDescription(0.02f)));
        return Asleep(thing);
    }

    private Thing Asleep(Thing thing)
    {
        _things[thing.Record] = thing;
        var body = _sim.Bodies[thing.Body];
        body.Awake = false;
        return thing;
    }

    /// <summary>Forgets what a record or a key put in (it was moved by hand, taken away, made anew); whatever leaned on it wakes.</summary>
    public void Remove(object key)
    {
        if (_held?.Thing.Record == key)
            Let();
        if (_things.Remove(key, out var thing))
        {
            WakeRound(thing);
            _sim.Bodies.Remove(thing.Body);
            _sim.Shapes.RecursivelyRemoveAndDispose(thing.Shape, _pool);
        }
        if (_statics.Remove(key, out var list))
            foreach (var s in list)
                _sim.Statics.Remove(s);
    }

    /// <summary>Whatever lies on a thing wakes with it: otherwise it would hang in the air. What stands beside it sleeps on.</summary>
    private void WakeRound(Thing thing)
    {
        var b = _sim.Bodies[thing.Body];
        var (min, max) = (b.BoundingBox.Min, b.BoundingBox.Max);
        var margin = new Vector3(0.05f);
        foreach (var other in _things.Values)
        {
            var o = _sim.Bodies[other.Body];
            if (o.Awake || other == thing)
                continue;
            var (omin, omax) = (o.BoundingBox.Min, o.BoundingBox.Max);
            if (omin.X <= max.X + margin.X && omax.X >= min.X - margin.X && omin.Y <= max.Y + margin.Y && omin.Y >= (min.Y + max.Y) / 2 &&
                omin.Z <= max.Z + margin.Z && omax.Z >= min.Z - margin.Z)
                o.Awake = true;
        }
    }

    public void Wake(Thing thing)
    {
        var b = _sim.Bodies[thing.Body];
        b.Awake = true;
        WakeRound(thing);
    }

    // ---------------------------------------------------------------- the hand

    private sealed class Grip
    {
        public required Thing Thing;
        public Vector3 Local;
        public Quaternion Turn;
        public Vector3 Target;
        public ConstraintHandle Linear, Angular;
        public bool Turns;
    }

    /// <summary>
    /// Awake, and not about to sleep: what has hung still in the hand for half a second is a candidate for that already, and let go it could fall asleep before it fell - now and then a creature stayed in the air.
    /// </summary>
    private static void Rouse(BodyReference b)
    {
        b.Awake = true;
        ref var activity = ref b.Activity;
        activity.TimestepsUnderThresholdCount = 0;
        activity.SleepCandidate = false;
    }

    private Grip? _held;
    public Thing? Held => _held?.Thing;

    /// <summary>Takes a thing at a point of it (the level's centimetres): it hangs on the hand there.</summary>
    public void Grab(Thing thing, Vector3 at)
    {
        Let();
        Wake(thing);
        var b = _sim.Bodies[thing.Body];
        ref var pose = ref b.Pose;
        var g = new Grip { Thing = thing, Turn = pose.Orientation, Target = at * ToMetres, Turns = !thing.Stands };
        // whoever stands is held by the middle: held by a hand it would not hang straight
        g.Local = thing.Stands ? Vector3.Zero : Vector3.Transform(at * ToMetres - pose.Position, Quaternion.Conjugate(pose.Orientation));
        if (thing.Stands)
            g.Target = pose.Position;
        g.Linear = _sim.Solver.Add(thing.Body, LinearOf(g));
        if (g.Turns)
            g.Angular = _sim.Solver.Add(thing.Body, AngularOf(g));
        _held = g;
    }

    /// <summary>Where the hand is (centimetres).</summary>
    public Vector3 Hand => (_held?.Target ?? default) * ToCentimetres;

    /// <summary>The point of the thing that is held, where it is now (centimetres).</summary>
    public Vector3 HeldPoint
    {
        get
        {
            if (_held is not { } g)
                return default;
            var pose = _sim.Bodies[g.Thing.Body].Pose;
            return (pose.Position + Vector3.Transform(g.Local, pose.Orientation)) * ToCentimetres;
        }
    }

    /// <summary>How high the point held is over the lowest point of the thing (centimetres).</summary>
    public float HeldOver
    {
        get
        {
            if (_held is not { } g)
                return 0;
            return MathF.Max(0, HeldPoint.Y - _sim.Bodies[g.Thing.Body].BoundingBox.Min.Y * ToCentimetres);
        }
    }

    /// <summary>
    /// Where the hand is now (centimetres): the thing is drawn there, not put — it still bumps into what is in its way. Onto
    /// something higher it goes up first and then across, or it would only press against the side.
    /// </summary>
    public void MoveHand(Vector3 to)
    {
        if (_held is not { } g)
            return;
        var now = HeldPoint;
        float up = to.Y - now.Y;
        if (up > 8f)
        {
            float k = Math.Clamp(8f / up, 0.02f, 1);
            to = new Vector3(now.X + (to.X - now.X) * k, to.Y, now.Z + (to.Z - now.Z) * k);
        }
        g.Target = to * ToMetres;
        Follow(g);
    }

    /// <summary>Turns what is held about an axis of the level by so many degrees.</summary>
    public void TurnHeld(Vector3 axis, float degrees)
    {
        if (_held is not { } g)
            return;
        var q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180f);
        if (g.Turns)
        {
            g.Turn = Quaternion.Normalize(Quaternion.Concatenate(g.Turn, q));
            Follow(g);
        }
        else if (MathF.Abs(axis.Y) > 0.5f)
            g.Thing.Turn = Quaternion.Normalize(Quaternion.Concatenate(g.Thing.Turn, q));
    }

    private void Follow(Grip g)
    {
        var b = _sim.Bodies[g.Thing.Body];
        if (!b.Awake)
            b.Awake = true;
        _sim.Solver.ApplyDescription(g.Linear, LinearOf(g));
        if (g.Turns)
            _sim.Solver.ApplyDescription(g.Angular, AngularOf(g));
    }

    private static OneBodyLinearServo LinearOf(Grip g) => new()
    {
        LocalOffset = g.Local, Target = g.Target,
        ServoSettings = new ServoSettings(8f, 0f, 260f * g.Thing.Mass), SpringSettings = new SpringSettings(5f, 1.4f),
    };

    private static OneBodyAngularServo AngularOf(Grip g) => new()
    {
        TargetOrientation = g.Turn,
        ServoSettings = new ServoSettings(12f, 0f, 60f * g.Thing.Mass), SpringSettings = new SpringSettings(5f, 1.2f),
    };

    /// <summary>Lets go: the thing falls from where it is with what speed it has (not fast enough to go through a wall).</summary>
    public void Let()
    {
        if (_held is not { } g)
            return;
        _held = null;
        _sim.Solver.Remove(g.Linear);
        if (g.Turns)
            _sim.Solver.Remove(g.Angular);
        var b = _sim.Bodies[g.Thing.Body];
        Rouse(b);
        ref var v = ref b.Velocity;
        float speed = v.Linear.Length();
        if (speed > 5f)
            v.Linear *= 5f / speed;
        if (g.Thing.Stands)
            v.Linear = new Vector3(v.Linear.X * 0.2f, v.Linear.Y, v.Linear.Z * 0.2f);
    }

    // ---------------------------------------------------------------- time

    /// <summary>Goes on by the time of a frame; false — nothing moves.</summary>
    public bool Advance(float seconds)
    {
        if (!Awake)
        {
            _left = 0;
            return false;
        }
        _left = Math.Min(_left + seconds, 5 * Step);
        while (_left >= Step)
        {
            _left -= Step;
            _sim.Timestep(Step);
        }
        return true;
    }

    /// <summary>The record's matrix where its body is now (row vectors, centimetres).</summary>
    public Matrix4x4 MatrixOf(Thing t)
    {
        var pose = _sim.Bodies[t.Body].Pose;
        var turn = t.Stands ? t.Turn : pose.Orientation;
        var at = pose.Position - (t.Stands ? t.Centre : Vector3.Transform(t.Centre, turn));
        var m = Matrix4x4.CreateScale(t.Scale) * Matrix4x4.CreateFromQuaternion(turn);
        m.Translation = at * ToCentimetres;
        return m;
    }

    /// <summary>Puts a body where its record is (a cancelled grab) and lets it sleep there.</summary>
    public void Return(Thing t, Matrix4x4 matrix)
    {
        if (!Split(matrix, out _, out var turn, out var at))
            return;
        var b = _sim.Bodies[t.Body];
        b.Awake = true;
        t.Turn = turn;
        b.Pose = t.Stands ? new RigidPose(at * ToMetres + t.Centre) : new RigidPose(at * ToMetres + Vector3.Transform(t.Centre, turn), turn);
        b.Velocity = default;
        b.UpdateBounds();
        b.Awake = false;
    }

    public void Dispose()
    {
        _sim.Dispose();
        _pool.Clear();
    }

    // ---------------------------------------------------------------- shapes

    /// <summary>A matrix as sizes along its own axes, a turn and a place; false — it is no such thing (flattened, not finite).</summary>
    private static bool Split(Matrix4x4 m, out Vector3 scale, out Quaternion turn, out Vector3 at)
    {
        var x = new Vector3(m.M11, m.M12, m.M13);
        var y = new Vector3(m.M21, m.M22, m.M23);
        var z = new Vector3(m.M31, m.M32, m.M33);
        scale = new Vector3(x.Length(), y.Length(), z.Length());
        at = m.Translation;
        turn = Quaternion.Identity;
        if (!(scale.X > 1e-4f && scale.Y > 1e-4f && scale.Z > 1e-4f) || !float.IsFinite(at.X + at.Y + at.Z))
            return false;
        // a mirror image: one axis turned back
        if (Vector3.Dot(Vector3.Cross(x, y), z) < 0)
        {
            scale.X = -scale.X;
        }
        x /= scale.X;
        y /= scale.Y;
        z /= scale.Z;
        turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
        return true;
    }

    private static List<(Vector3 A, Vector3 B, Vector3 C)> TrianglesOf(CpuModel model, int part)
    {
        var list = new List<(Vector3, Vector3, Vector3)>(model.Triangles.Length / 3);
        for (int t = 0; t + 2 < model.Triangles.Length; t += 3)
            if (part < 0 || model.TrianglePart[t / 3] == part)
                list.Add((model.Triangles[t], model.Triangles[t + 1], model.Triangles[t + 2]));
        return list;
    }

    /// <summary>Which way the corners of a model's faces go: true — cross(b − a, c − a) looks out of the thing, as its normals do.</summary>
    private static bool FrontIsCross(CpuModel model)
    {
        double sum = 0;
        var v = model.Vertices;
        var ix = model.Indices;
        int step = Math.Max(1, ix.Length / 3 / 400);
        for (int t = 0; t * 3 + 2 < ix.Length; t += step)
        {
            int a = (int)ix[t * 3] * CpuModel.Stride, b = (int)ix[t * 3 + 1] * CpuModel.Stride, c = (int)ix[t * 3 + 2] * CpuModel.Stride;
            if (Math.Max(a, Math.Max(b, c)) + 5 >= v.Length)
                continue;
            Vector3 P(int i) => new(v[i], v[i + 1], v[i + 2]);
            Vector3 N(int i) => new(v[i + 3], v[i + 4], v[i + 5]);
            sum += Vector3.Dot(Vector3.Cross(P(b) - P(a), P(c) - P(a)), N(a) + N(b) + N(c));
        }
        return sum >= 0;
    }

    private const int MostPieces = 20, Directions = 72;
    private static readonly Vector3[] Round = Enumerable.Range(0, Directions).Select(i =>
    {
        float y = 1 - 2 * (i + 0.5f) / Directions, r = MathF.Sqrt(1 - y * y), a = i * 2.39996323f;
        return new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
    }).Concat([Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ]).ToArray();

    /// <summary>The corners of a cloud that matter to its hull, let out by 2 mm: a sheet of paper gets a thickness.</summary>
    private static Vector3[] Rounded(Vector3[] points)
    {
        var kept = new HashSet<Vector3>();
        foreach (var d in Round)
        {
            float best = float.MinValue;
            var at = Vector3.Zero;
            foreach (var p in points)
            {
                float s = Vector3.Dot(p, d);
                if (s > best)
                {
                    best = s;
                    at = p;
                }
            }
            kept.Add(at + d * 0.002f);
        }
        return kept.ToArray();
    }

    /// <summary>
    /// The separate pieces of a model's part (a table's top and legs, a weapon's blade and guard): corners that share a place
    /// belong together. The smallest of too many go into one.
    /// </summary>
    private List<Vector3[]> Pieces(CpuModel model, int part)
    {
        if (_pieces.TryGetValue((model, part), out var ready))
            return ready;
        var parent = new List<int>();
        var points = new List<Vector3>();
        var known = new Dictionary<(int, int, int), int>();
        int Find(int i)
        {
            while (parent[i] != i)
                i = parent[i] = parent[parent[i]];
            return i;
        }
        int Corner(Vector3 p)
        {
            var key = ((int)MathF.Round(p.X * 20), (int)MathF.Round(p.Y * 20), (int)MathF.Round(p.Z * 20));
            if (!known.TryGetValue(key, out int i))
            {
                known[key] = i = parent.Count;
                parent.Add(i);
                points.Add(p);
            }
            return i;
        }
        foreach (var (a, b, c) in TrianglesOf(model, part))
        {
            int i = Corner(a), j = Corner(b), k = Corner(c);
            parent[Find(j)] = Find(i);
            parent[Find(k)] = Find(i);
        }
        var groups = new Dictionary<int, List<Vector3>>();
        for (int i = 0; i < points.Count; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out var g))
                groups[root] = g = new();
            g.Add(points[i]);
        }
        static float Size(List<Vector3> g)
        {
            var d = g.Aggregate(Vector3.Max) - g.Aggregate(Vector3.Min);
            return d.Length();
        }
        var sorted = groups.Values.Where(g => g.Count >= 3).OrderByDescending(Size).ToList();
        var list = sorted.Take(MostPieces - 1).Select(g => g.ToArray()).ToList();
        if (sorted.Count >= MostPieces)
            list.Add(sorted.Skip(MostPieces - 1).SelectMany(g => g).ToArray());
        return _pieces[(model, part)] = list;
    }

    // ---------------------------------------------------------------- the solver's callbacks

    private struct Contacts : INarrowPhaseCallbacks
    {
        /// <summary>Slower than this nothing is said of it, metres a second: what lies has the weight of one step at every step.</summary>
        private const float Slow = 0.15f;
        public Dictionary<int, (Vector3 At, float Speed)> Blows;
        private Simulation _sim;

        public void Initialize(Simulation simulation) => _sim = simulation;

        /// <summary>How fast two bodies go against one another where they touch.</summary>
        private void Meet<TManifold>(CollidablePair pair, ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
        {
            var a = Of(pair.A);
            var b = Of(pair.B);
            float fastest = Slow;
            var where = Vector3.Zero;
            for (int i = 0; i < manifold.Count; i++)
            {
                manifold.GetContact(i, out var offset, out var normal, out float depth, out _);
                var at = a.At + offset;
                var apart = a.Linear + Vector3.Cross(a.Angular, offset) - b.Linear - Vector3.Cross(b.Angular, at - b.At);
                // the normal looks from the second to the first
                float speed = -Vector3.Dot(apart, normal);
                // (contacts are foretold: only what is met within this step)
                if (speed > fastest && depth + speed * Step > 0)
                    (fastest, where) = (speed, at);
            }
            if (fastest <= Slow)
                return;
            Keep(pair.A, where, fastest);
            Keep(pair.B, where, fastest);
        }

        private (Vector3 At, Vector3 Linear, Vector3 Angular) Of(CollidableReference c)
        {
            if (c.Mobility == CollidableMobility.Static)
                return (_sim.Statics[c.StaticHandle].Pose.Position, default, default);
            var b = _sim.Bodies[c.BodyHandle];
            return (b.Pose.Position, b.Velocity.Linear, b.Velocity.Angular);
        }

        private void Keep(CollidableReference c, Vector3 at, float speed)
        {
            if (c.Mobility == CollidableMobility.Dynamic && (!Blows.TryGetValue(c.BodyHandle.Value, out var had) || had.Speed < speed))
                Blows[c.BodyHandle.Value] = (at, speed);
        }

        public bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin) =>
            a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;

        public bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB) => true;

        public bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties material)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            Meet(pair, ref manifold);
            material.FrictionCoefficient = 0.8f;
            // things put into each other part slowly
            material.MaximumRecoveryVelocity = 0.8f;
            material.SpringSettings = new SpringSettings(30, 1);
            return true;
        }

        public bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold) => true;

        public void Dispose()
        {
        }
    }

    private struct Fall : IPoseIntegratorCallbacks
    {
        private Vector3Wide _gravity;
        private Vector<float> _linear, _angular;

        public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public bool AllowSubstepsForUnconstrainedBodies => false;
        public bool IntegrateVelocityForKinematics => false;

        public void Initialize(Simulation simulation)
        {
        }

        public void PrepareForIntegration(float dt)
        {
            _gravity = Vector3Wide.Broadcast(new Vector3(0, -9.81f, 0) * dt);
            _linear = new Vector<float>(MathF.Pow(0.95f, dt));
            _angular = new Vector<float>(MathF.Pow(0.25f, dt));
        }

        public void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia, Vector<int> integrationMask,
            int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
        {
            velocity.Linear = (velocity.Linear + _gravity) * _linear;
            velocity.Angular = velocity.Angular * _angular;
        }
    }
}
