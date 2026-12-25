using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Characters;

/// <summary>
/// How every point of a race's body bends and which part it belongs to (0.9.46), from the body file's parts
/// (<see cref="PieceSkinning"/>). A skin drawn over the parts (<c>…morph.rfc</c>) has the same points: it takes theirs.
/// </summary>
public sealed class BodyWeights
{
    private const float Cell = 2f;
    private readonly record struct Point(Vector3 At, int Part, int[] Bones, float[] Weights);
    private readonly List<Point> _points = new();
    private readonly Dictionary<(int, int, int), List<int>> _cells = new();

    public int Count => _points.Count;

    public static BodyWeights From(RfcFile body, BodySkeleton skeleton)
    {
        var result = new BodyWeights();
        foreach (var node in body.Nodes)
        {
            int bone = BodySkeleton.Number(node.Name.Text);
            if (node.Mesh?.PositionStream is not { } stream || !skeleton.Rest.TryGetValue(bone, out var rest))
                continue;
            var (bones, weights) = PieceSkinning.Compute(node.Mesh, bone, PieceSkinning.Neighbours(skeleton, bone));
            for (int p = 0; p < stream.Count; p++)
            {
                const int n = PieceSkinning.PerPoint;
                var at = Vector3.Transform(stream.Vec3(p), rest);
                int index = result._points.Count;
                result._points.Add(new Point(at, bone, bones[(p * n)..(p * n + n)], weights[(p * n)..(p * n + n)]));
                (result._cells.TryGetValue(CellOf(at), out var list) ? list : result._cells[CellOf(at)] = new()).Add(index);
            }
        }
        return result;
    }

    private static (int, int, int) CellOf(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));

    /// <summary>The body's point nearest to one of the rest pose; −1 — the body has none.</summary>
    private int Nearest(Vector3 p, out float distance, int part = 0)
    {
        int best = -1;
        float d = float.MaxValue;
        var (x, y, z) = CellOf(p);
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
                for (int k = -1; k <= 1; k++)
                    if (_cells.TryGetValue((x + i, y + j, z + k), out var list))
                        foreach (int q in list)
                            if ((part == 0 || _points[q].Part == part) && Vector3.DistanceSquared(_points[q].At, p) is var dd && dd < d)
                                (best, d) = (q, dd);
        // the cells round it are sure only for one cell's distance: a loose skirt or robe is farther from the body
        for (int q = 0; q < _points.Count && d > Cell * Cell; q++)
            if ((part == 0 || _points[q].Part == part) && Vector3.DistanceSquared(_points[q].At, p) is var dd && dd < d)
                (best, d) = (q, dd);
        distance = best < 0 ? float.MaxValue : MathF.Sqrt(d);
        return best;
    }

    /// <summary>
    /// The bending of points of the rest pose (model space), each as the body's point next to it.
    /// <paramref name="apart"/> — how many lie farther than 2 mm from it. <paramref name="partOf"/> — the body part of a
    /// point when it is known (0 — not): only that part's points serve, so a joint the file leaves stiff stays stiff.
    /// </summary>
    public SkinBinding Bind(IReadOnlyList<Vector3> points, out int apart, Func<int, int>? partOf = null)
    {
        const int n = SkinBinding.PerVertex;
        var bones = new int[points.Count * n];
        var weights = new float[points.Count * n];
        int none = 0;
        for (int v = 0; v < points.Count; v++)
        {
            int near = Nearest(points[v], out float distance, partOf?.Invoke(v) ?? 0);
            if (distance > 0.2f)
                none++;
            if (near < 0)
                continue;
            Array.Copy(_points[near].Bones, 0, bones, v * n, n);
            Array.Copy(_points[near].Weights, 0, weights, v * n, n);
        }
        apart = none;
        return new SkinBinding(bones, weights);
    }

    /// <summary>
    /// The part of the body each triangle lies on (0 — unknown): the one all its three points belong to; points at a
    /// joint belong to both sides.
    /// </summary>
    public int[] PartsOf(IReadOnlyList<Vector3> points, IReadOnlyList<uint> indices)
    {
        var parts = new uint[points.Count];
        var own = new int[points.Count];
        for (int v = 0; v < points.Count; v++)
        {
            var p = points[v];
            var (x, y, z) = CellOf(p);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    for (int k = -1; k <= 1; k++)
                        if (_cells.TryGetValue((x + i, y + j, z + k), out var list))
                            foreach (int q in list)
                                if (Vector3.DistanceSquared(_points[q].At, p) < 0.04f)
                                    parts[v] |= 1u << _points[q].Part;
            int near = Nearest(p, out _);
            own[v] = near < 0 ? 0 : _points[near].Part;
        }
        var result = new int[indices.Count / 3];
        for (int t = 0; t < result.Length; t++)
        {
            uint a = indices[3 * t], b = indices[3 * t + 1], c = indices[3 * t + 2];
            uint all = parts[a] & parts[b] & parts[c];
            result[t] = all != 0 ? BitOperations.TrailingZeroCount(all) : own[a] == own[b] || own[a] == own[c] ? own[a] : own[b];
        }
        return result;
    }
}
