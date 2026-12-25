using System.Numerics;
using System.Runtime.InteropServices;
using Eck.Core.Diagnostics;

namespace Eck.Editor.Render;

/// <summary>
/// A model, or a part of one, with fewer triangles, for where it is small on the screen (0.9.76, the user's point 70). The whole island in view was twenty million triangles, two thirds of them on things of less than
/// thirty dots: the card shaded each dot many times over. The triangles are taken away by meshoptimizer (Arseny Kapoulkine, MIT) aside, on threads of their own; the corners stay those of the model, so only indices are added.
/// What is taken away moves no edge by more than <see cref="Dots"/> of a dot at the size a level is for.
/// </summary>
public sealed class Coarse
{
    public const int Levels = 4;
    /// <summary>A level is for things whose ball has a radius of fewer dots.</summary>
    private static readonly float[] Below = [96, 36, 12, 4.5f];
    private const float Dots = 0.4f;
    /// <summary>Models with fewer triangles are left as they are.</summary>
    private const int Least = 40;

    public uint[] Indices { get; private init; } = [];
    private (int First, int Count)[] _ranges = [];

    /// <summary>Which level is for a thing of this radius on the screen, dots; 0 — the model as it is.</summary>
    public static int LevelFor(float dots)
    {
        int level = 0;
        while (level < Levels && dots < Below[level])
            level++;
        return level;
    }

    /// <summary>The indices of a surface (by its number in the model, or in the part) at a level; null — it stays as it is in the model.</summary>
    public (int First, int Count)? RangeOf(int surface, int level) => _ranges[surface * Levels + level - 1] is var r && r.First >= 0 ? r : null;

    // ---------------------------------------------------------------- they are made aside

    /// <summary>Where a model keeps them: one for the whole, one for each part that is shown by itself.</summary>
    public sealed class Slot
    {
        public volatile Coarse? Ready;
        public bool Asked;
    }

    private static readonly Queue<(CpuModel Model, int Part, Slot Slot)> Jobs = new();
    private static readonly int Most = Math.Clamp(Environment.ProcessorCount / 2 - 1, 1, 6);
    private static int _workers;
    private static bool _broken;

    /// <summary>What there is for a model; the first who asks sets the work going. Null — not ready, or there is nothing to win.</summary>
    public static Coarse? Of(CpuModel model, int part, out bool never)
    {
        var slot = model.CoarseSlot(part);
        never = false;
        if (slot.Ready is { } ready)
        {
            never = ready.Indices.Length == 0;
            return never ? null : ready;
        }
        if (slot.Asked)
            return null;
        slot.Asked = true;
        lock (Jobs)
        {
            Jobs.Enqueue((model, part, slot));
            if (_workers >= Most)
                return null;
            _workers++;
        }
        new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "eck-coarse" }.Start();
        return null;
    }

    private static void Work()
    {
        for (;;)
        {
            (CpuModel Model, int Part, Slot Slot) job;
            lock (Jobs)
                if (!Jobs.TryDequeue(out job))
                {
                    _workers--;
                    return;
                }
            var made = new Coarse();
            if (!_broken)
                try { made = Make(job.Model, job.Part); }
                catch (Exception ex)
                {
                    // (without the library the view is as it was, only slower)
                    _broken = ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
                    Log.Warn("render", $"Упрощённая копия {job.Model.Key} не сделана: {ex.Message}");
                }
            job.Slot.Ready = made;
        }
    }

    /// <summary>For the checks: how many models wait for theirs.</summary>
    public static int Waiting
    {
        get
        {
            lock (Jobs)
                return Jobs.Count + _workers;
        }
    }

    // ---------------------------------------------------------------- how

    [DllImport("meshoptimizer", EntryPoint = "meshopt_simplifyWithAttributes", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe nuint Simplify(uint* destination, uint* indices, nuint count, float* positions, nuint corners, nuint stride, float* attributes, nuint attributesStride, float* weights, nuint attributeCount,
        byte* locked, nuint target, float error, uint options, float* result);

    private const uint LockBorder = 1, Sparse = 2, Absolute = 4, Prune = 8, Permissive = 32;

    /// <summary>All levels of a model (a part of it), each made of the last.</summary>
    public static unsafe Coarse Make(CpuModel model, int part)
    {
        int from = Math.Max(0, part), to = part >= 0 ? part + 1 : model.Parts.Count;
        var surfaces = model.Parts.Skip(from).Take(to - from).SelectMany(p => p.Surfaces.Select(s => (Part: p, Surface: s))).ToList();
        var ranges = new (int First, int Count)[surfaces.Count * Levels];
        Array.Fill(ranges, (-1, 0));
        var made = new List<uint>();
        var (lo, hi) = part >= 0 ? RenderItem.Transform(model.Parts[part].BoundsMin, model.Parts[part].BoundsMax, model.Parts[part].Transform) : (model.BoundsMin, model.BoundsMax);
        float radius = Vector3.Distance(lo, hi) / 2;
        bool ground = model.Shares != null && model.Kinds != null;
        int corners = model.Vertices.Length / CpuModel.Stride, total = surfaces.Sum(s => s.Surface.IndexCount) / 3;
        if (total < Least || corners == 0 || radius <= 0)
            return new Coarse { _ranges = ranges };
        // of the ground the shares of its materials matter as much as its shape
        int more = ground ? 7 : 5;
        var attributes = ground ? new float[corners * more] : null;
        for (int i = 0; attributes != null && i < corners; i++)
        {
            Array.Copy(model.Vertices, i * CpuModel.Stride + 3, attributes, i * more, 3);
            model.Shares![i].CopyTo(attributes, i * more + 3);
        }
        int longest = surfaces.Max(s => s.Surface.IndexCount);
        var (room, chain) = (new uint[longest], new uint[longest]);
        float* weights = stackalloc float[7];
        fixed (float* vertices = model.Vertices, own = attributes)
        fixed (uint* indices = model.Indices, result = room, before = chain)
            for (int n = 0; n < surfaces.Count; n++)
            {
                var (p, s) = surfaces[n];
                var m = s.Material;
                if (m.Hidden || m.Transparent || s.IndexCount < Least * 3 / 2)
                    continue;
                if (m.AlphaTest)
                {
                    Thin(new ReadOnlySpan<uint>(indices + s.FirstIndex, s.IndexCount), made, ranges.AsSpan(n * Levels, Levels));
                    continue;
                }
                float scale = MathF.Cbrt(MathF.Abs(p.Transform.GetDeterminant()));
                if (!(scale > 1e-4f))
                    continue;
                // (the library weighs all but the places by the size of what it is given)
                float extent = Extent(vertices, indices + s.FirstIndex, s.IndexCount), across = ground || m.WorldUv ? 0 : PictureSide(vertices, indices + s.FirstIndex, s.IndexCount);
                if (extent <= 0)
                    continue;
                uint options = Absolute | Sparse | (ground ? LockBorder : Prune | Permissive);
                // (each level is made of the last)
                var last = indices + s.FirstIndex;
                int count = s.IndexCount;
                (int First, int Count) range = (-1, 0);
                for (int level = 0; level < Levels; level++)
                {
                    if (count > 0)
                    {
                        float error = Dots / Below[level] * radius / scale;
                        // a normal may turn by some twenty degrees, a picture may move by two dots, the shares of the ground may change by a fifth
                        for (int k = 0; k < more; k++)
                            weights[k] = (k < 3 ? error / 0.35f : ground ? error / 0.2f : across * 0.2f) / extent;
                        int got = (int)Simplify(result, last, (nuint)count, vertices, (nuint)corners, CpuModel.Stride * sizeof(float), ground ? own : vertices + 3,
                            (nuint)((ground ? more : CpuModel.Stride) * sizeof(float)), weights, (nuint)more, null, 0, error, options, null);
                        if (got <= count * 0.85f)
                        {
                            range = (made.Count, got);
                            made.AddRange(new ReadOnlySpan<uint>(result, got));
                            new ReadOnlySpan<uint>(result, got).CopyTo(chain);
                            last = before;
                            count = got;
                        }
                    }
                    ranges[n * Levels + level] = range;
                }
            }
        return new Coarse { Indices = [.. made], _ranges = ranges };
    }

    /// <summary>
    /// Leaves are cards cut out by their pictures, nothing can be taken from a card: for a tree of a finger's height every second is left, for one of a nail's every fourth. The cards lie one behind another, the crown stays one.
    /// </summary>
    private static void Thin(ReadOnlySpan<uint> indices, List<uint> made, Span<(int First, int Count)> ranges)
    {
        // which triangles hang together
        var parent = new Dictionary<uint, uint>();
        uint Root(uint a)
        {
            uint r = a;
            while (parent.TryGetValue(r, out uint up) && up != r)
                r = up;
            while (parent.TryGetValue(a, out uint next) && next != r)
                (parent[a], a) = (r, next);
            return r;
        }
        foreach (uint i in indices)
            parent.TryAdd(i, i);
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            uint a = Root(indices[t]);
            parent[Root(indices[t + 1])] = a;
            parent[Root(indices[t + 2])] = a;
        }
        var cards = new Dictionary<uint, int>();
        for (int t = 0; t + 2 < indices.Length; t += 3)
            cards.TryAdd(Root(indices[t]), cards.Count);
        if (cards.Count < 48)
            return;
        for (int level = 2; level < Levels; level++)
        {
            int at = made.Count, every = level == 2 ? 2 : 4;
            for (int t = 0; t + 2 < indices.Length; t += 3)
                if (cards[Root(indices[t])] % every == 0)
                    made.AddRange(indices.Slice(t, 3));
            ranges[level] = (at, made.Count - at);
        }
    }

    private static unsafe float Extent(float* vertices, uint* indices, int count)
    {
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int i = 0; i < count; i++)
        {
            float* a = vertices + indices[i] * CpuModel.Stride;
            var v = new Vector3(a[0], a[1], a[2]);
            (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
        }
        var d = hi - lo;
        return MathF.Max(d.X, MathF.Max(d.Y, d.Z));
    }

    /// <summary>How many centimetres of a surface its picture covers from edge to edge, on the whole.</summary>
    private static unsafe float PictureSide(float* vertices, uint* indices, int count)
    {
        double surface = 0, picture = 0;
        for (int i = 0; i + 2 < count; i += 3)
        {
            float* a = vertices + indices[i] * CpuModel.Stride, b = vertices + indices[i + 1] * CpuModel.Stride, c = vertices + indices[i + 2] * CpuModel.Stride;
            surface += Vector3.Cross(new Vector3(b[0] - a[0], b[1] - a[1], b[2] - a[2]), new Vector3(c[0] - a[0], c[1] - a[1], c[2] - a[2])).Length();
            picture += Math.Abs((b[6] - a[6]) * (c[7] - a[7]) - (c[6] - a[6]) * (b[7] - a[7]));
        }
        return picture > 1e-9 ? (float)Math.Min(Math.Sqrt(surface / picture), 1e5) : 0;
    }
}
