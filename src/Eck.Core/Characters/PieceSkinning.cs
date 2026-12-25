using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Characters;

/// <summary>
/// How a piece — a part of a body or of a garment — bends with the bones next to its own (0.9.46). The files keep no
/// weights as such; the game works them out when it puts a body together [VERIFIED: code FUN_1000d6080, d42c0, d4910,
/// d4c70, d53e0, d5930, d5de0]:
/// <list type="bullet">
/// <item>a triangle's word in the sub-chunk 0x3DC3: bits 31–30 — a cap in the opening at a joint, its points go half
/// with the neighbour; bits 29–28 — a quarter, 27–26 — an eighth;</item>
/// <item>from the edges of the opening the pull of the neighbour falls off over 20, 15, 10 or 5 cm by the bits 0xC00000,
/// 0x300000, 0xC0000 and others of 0xFF0000 of the triangles at the edge;</item>
/// <item>cloth (mesh flag 0x100000) has no caps: its own open edges next to triangles with bits of 0xFF0000 serve;</item>
/// <item>the neighbour of an opening is the bone whose joint is nearest to its middle: the parent (the piece's own joint)
/// or a child.</item>
/// </list>
/// The game takes all open edges of one stretch of cloth as one opening; the kit takes every ring for itself, else a
/// sleeve would bend at one end only (the game's cloth simulation makes up for it).
/// </summary>
public static class PieceSkinning
{
    public const uint Cap = 0xC0000000, Quarter = 0x30000000, Eighth = 0x0C000000, Edges = 0xFF0000, ClothMesh = 0x100000;
    public const int PerPoint = SkinBinding.PerVertex;

    private readonly record struct Edge(Vector3 From, Vector3 Along, float Scale);

    private sealed class Opening
    {
        public readonly List<Edge> Edges = new();
        public readonly HashSet<int> Points = new();
        public Vector3 Middle;
        public int Neighbour = -1;
    }

    /// <summary>The words of a mesh's triangles (0x3DC3), empty when it has none.</summary>
    public static uint[] Words(RfcMesh mesh) =>
        mesh.TriangleSubChunks.FirstOrDefault(c => c.Type == 0x3DC3) is { } c && c.Data.Length >= 4 * mesh.TriangleCount
            ? Enumerable.Range(0, mesh.TriangleCount).Select(i => BitConverter.ToUInt32(c.Data, 4 * i)).ToArray() : [];

    /// <summary>
    /// The bones and weights of every point (position) of a piece, <see cref="PerPoint"/> each, its own bone first.
    /// <paramref name="neighbours"/> — bone and joint in the piece's own frame: the parent with (0, 0, 0), then the children.
    /// </summary>
    public static (int[] Bones, float[] Weights) Compute(RfcMesh mesh, int bone, IReadOnlyList<(int Bone, Vector3 Joint)> neighbours)
    {
        var stream = mesh.PositionStream;
        int count = stream?.Count ?? 0;
        var bones = new int[count * PerPoint];
        var weights = new float[count * PerPoint];
        for (int p = 0; p < count; p++)
        {
            bones[p * PerPoint] = bone;
            weights[p * PerPoint] = 1;
        }
        var words = Words(mesh);
        if (stream == null || neighbours.Count == 0 || words.Length == 0)
            return (bones, weights);
        var at = Enumerable.Range(0, count).Select(stream.Vec3).ToArray();
        var list = mesh.List(stream.ListId)?.Indices;
        int P(int triangle, int corner)
        {
            int v = mesh.Triangles[3 * triangle + corner];
            int p = list != null && v < list.Length ? list[v] : v;
            return p < count ? p : 0;
        }
        // the triangles round every point: (triangle, corner)
        var round = new List<(int Triangle, int Corner)>[count];
        for (int t = 0; t < words.Length; t++)
            for (int k = 0; k < 3; k++)
                (round[P(t, k)] ??= new()).Add((t, k));

        bool cloth = (mesh.Flags & ClothMesh) != 0;
        var openings = Capped(words, P, round, at);
        openings.AddRange(cloth ? Rings(mesh, words, P, round, at) : []);
        Match(openings, neighbours, cloth);
        openings.RemoveAll(o => o.Neighbour < 0);
        if (openings.Count == 0)
            return (bones, weights);

        // the pull of up to three nearest openings by the distance to their edges
        Span<(int Opening, float Value)> near = stackalloc (int, float)[3];
        for (int p = 0; p < count; p++)
        {
            int n = 0;
            for (int o = 0; o < openings.Count; o++)
            {
                float best = 1;
                foreach (var e in openings[o].Edges)
                {
                    var to = at[p] - e.From;
                    float length = e.Along.LengthSquared();
                    float t = length > 0 ? Math.Clamp(Vector3.Dot(to, e.Along) / length, 0, 1) : 0;
                    best = MathF.Min(best, Vector3.DistanceSquared(to, e.Along * t) * e.Scale);
                }
                if (best >= 0.999f)
                    continue;
                int place = n;
                while (place > 0 && near[place - 1].Value > best)
                    place--;
                if (place >= 3)
                    continue;
                n = Math.Min(n + 1, 3);
                for (int i = n - 1; i > place; i--)
                    near[i] = near[i - 1];
                near[place] = (o, best);
            }
            if (n == 0)
                continue;
            float sum = 0, squares = 0;
            for (int i = 0; i < n; i++)
            {
                float w = near[i].Value <= 1e-6f ? 1 : 1 - MathF.Sqrt(near[i].Value);
                near[i].Value = w;
                sum += w;
                squares += w * w;
            }
            sum = MathF.Min(sum, 1);
            float own = 1;
            int used = 0;
            for (int i = 0; i < n; i++)
            {
                float w = MathF.Min(near[i].Value, squares > 0 ? near[i].Value * near[i].Value * (sum / squares) : 0);
                if (w < 1e-6f)
                    continue;
                used++;
                bones[p * PerPoint + used] = neighbours[openings[near[i].Opening].Neighbour].Bone;
                weights[p * PerPoint + used] = w * 0.5f;
                own -= w * 0.5f;
            }
            weights[p * PerPoint] = own;
        }

        // the marked bands have their weights as they are
        var band = new float[count];
        for (int t = 0; t < words.Length; t++)
        {
            float w = (words[t] & Cap) != 0 ? 0.5f : (words[t] & Quarter) != 0 ? 0.25f : (words[t] & Eighth) != 0 ? 0.125f : 0;
            for (int k = 0; k < 3 && w > 0; k++)
                band[P(t, k)] = MathF.Max(band[P(t, k)], w);
        }
        foreach (var o in openings)
        {
            foreach (int p in o.Points)
            {
                Array.Clear(bones, p * PerPoint, PerPoint);
                Array.Clear(weights, p * PerPoint, PerPoint);
                bones[p * PerPoint] = bone;
                weights[p * PerPoint] = 1 - band[p];
                bones[p * PerPoint + 1] = neighbours[o.Neighbour].Bone;
                weights[p * PerPoint + 1] = band[p];
            }
        }
        return (bones, weights);
    }

    private static float ScaleOf(uint word) =>
        (word & 0xC00000) != 0 ? 1f / 400 : (word & 0x300000) != 0 ? 1f / 225 : (word & 0xC0000) != 0 ? 1f / 100 : 1f / 25;

    private static Vector3 MiddleOf(IEnumerable<Vector3> points)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min + max) / 2;
    }

    /// <summary>
    /// Openings closed by caps, and stretches with only the weaker bands. All caps come first, then their bands: a band
    /// may touch the next opening, whose rim must stay its own (the game goes opening by opening and would mix them).
    /// </summary>
    private static List<Opening> Capped(uint[] words, Func<int, int, int> point, List<(int Triangle, int Corner)>[] round, Vector3[] at)
    {
        var result = new List<Opening>();
        var seen = new bool[words.Length];
        var owner = new Opening?[at.Length];
        void Spread(Opening opening, List<int> queue, uint mask)
        {
            for (int q = 0; q < queue.Count; q++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int p = point(queue[q], k);
                    if (owner[p] == null)
                    {
                        owner[p] = opening;
                        opening.Points.Add(p);
                    }
                    else if (owner[p] != opening)
                    {
                        continue;
                    }
                    foreach (var (t, _) in round[p])
                    {
                        if (seen[t] || (words[t] & mask) == 0 || ((words[t] & Cap) != 0 && mask != Cap))
                            continue;
                        seen[t] = true;
                        queue.Add(t);
                    }
                }
            }
        }
        var caps = new List<(Opening Opening, List<int> Triangles)>();
        for (int first = 0; first < words.Length; first++)
        {
            if ((words[first] & Cap) == 0 || seen[first])
                continue;
            var opening = new Opening();
            var queue = new List<int> { first };
            seen[first] = true;
            Spread(opening, queue, Cap);
            // the rim: a cap's edge shared with a triangle of the piece itself, when either of them says how far it pulls
            foreach (int t in queue)
            {
                for (int k = 0; k < 3; k++)
                {
                    int p = point(t, k), before = point(t, (k + 2) % 3);
                    foreach (var (u, corner) in round[p])
                    {
                        uint both = words[u] | words[t];
                        if ((words[u] & Cap) == 0 && (both & Edges) != 0 && point(u, (corner + 1) % 3) == before)
                            opening.Edges.Add(new Edge(at[p], at[before] - at[p], ScaleOf(both)));
                    }
                }
            }
            opening.Middle = MiddleOf(opening.Edges.Count > 0
                ? opening.Edges.SelectMany(e => new[] { e.From, e.From + e.Along }) : opening.Points.Select(p => at[p]));
            caps.Add((opening, queue));
        }
        foreach (uint mask in new[] { Quarter, Quarter | Eighth })
            foreach (var (opening, triangles) in caps)
                Spread(opening, triangles, mask);
        result.AddRange(caps.Select(c => c.Opening));
        for (int first = 0; first < words.Length; first++)
        {
            if ((words[first] & Quarter) == 0 || seen[first])
                continue;
            var opening = new Opening();
            seen[first] = true;
            Spread(opening, [first], Quarter | Eighth);
            if (opening.Points.Count == 0)
                continue;
            opening.Middle = MiddleOf(opening.Points.Select(p => at[p]));
            result.Add(opening);
        }
        return result;
    }

    /// <summary>Cloth: rings of open edges beside marked triangles.</summary>
    private static List<Opening> Rings(RfcMesh mesh, uint[] words, Func<int, int, int> point, List<(int Triangle, int Corner)>[] round, Vector3[] at)
    {
        // a byte of a triangle: bits 8, 16, 32 — an edge that is not one (a seam of the picture)
        var bytes = mesh.TriangleSubChunks.FirstOrDefault(c => c.Type == 0x3DC2)?.Data;
        var edges = new List<(int From, int To, float Scale)>();
        for (int t = 0; t < words.Length; t++)
        {
            if ((words[t] & Edges) == 0)
                continue;
            for (int k = 0; k < 3; k++)
            {
                if (bytes != null && t < bytes.Length && (bytes[t] & (8 << k)) != 0)
                    continue;
                int p = point(t, k), before = point(t, (k + 2) % 3);
                if (!round[p].Any(u => point(u.Triangle, (u.Corner + 1) % 3) == before))
                    edges.Add((p, before, ScaleOf(words[t])));
            }
        }
        var ring = new Dictionary<int, int>();
        int Find(int p)
        {
            while (ring.TryGetValue(p, out int up) && up != p)
                p = up;
            return p;
        }
        foreach (var (a, b, _) in edges)
            ring[Find(a)] = Find(b);
        return edges.GroupBy(e => Find(e.From)).Select(g =>
        {
            var o = new Opening();
            foreach (var (a, b, scale) in g)
                o.Edges.Add(new Edge(at[a], at[b] - at[a], scale));
            o.Middle = MiddleOf(g.SelectMany(e => new[] { at[e.From], at[e.To] }));
            return o;
        }).ToList();
    }

    /// <summary>
    /// Openings and neighbours: caps — one neighbour each, the nearest pairs first; rings of cloth — each to its nearest.
    /// </summary>
    private static void Match(List<Opening> openings, IReadOnlyList<(int Bone, Vector3 Joint)> neighbours, bool cloth)
    {
        if (cloth)
        {
            foreach (var o in openings)
                o.Neighbour = Enumerable.Range(0, neighbours.Count).MinBy(i => Vector3.DistanceSquared(neighbours[i].Joint, o.Middle));
            return;
        }
        var free = Enumerable.Range(0, neighbours.Count).ToHashSet();
        foreach (var (o, i, _) in openings.SelectMany(o => Enumerable.Range(0, neighbours.Count)
                     .Select(i => (Opening: o, Neighbour: i, Distance: Vector3.DistanceSquared(neighbours[i].Joint, o.Middle)))).OrderBy(x => x.Distance))
        {
            if (o.Neighbour < 0 && free.Remove(i))
                o.Neighbour = i;
        }
    }

    /// <summary>The bones next to each bone of a body, as <see cref="Compute"/> takes them.</summary>
    public static IReadOnlyList<(int Bone, Vector3 Joint)> Neighbours(BodySkeleton body, int bone)
    {
        var list = new List<(int, Vector3)>();
        if (!body.Rest.TryGetValue(bone, out var rest) || !Matrix4x4.Invert(rest, out var inverse))
            return list;
        if (body.Parent.GetValueOrDefault(bone) is > 0 and var parent && body.Rest.ContainsKey(parent))
            list.Add((parent, Vector3.Zero));
        foreach (int child in body.Order.Where(b => body.Parent.GetValueOrDefault(b) == bone))
            list.Add((child, Vector3.Transform(body.Rest[child].Translation, inverse)));
        return list;
    }
}
