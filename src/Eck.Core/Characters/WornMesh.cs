using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Characters;

/// <summary>Triangles of one material of a worn piece.</summary>
public readonly record struct WornSurface(string Material, int[] Indices);

/// <summary>
/// A worn piece ready to be bent (0.9.46): its points in the rest pose of the body (model space), their bones and
/// weights, and the triangles that stay seen.
/// </summary>
public sealed record WornMesh(int Item, int Part, string Name, Vector3[] Points, Vector3[] Normals, Vector2[] Uvs, SkinBinding Binding,
    IReadOnlyList<WornSurface> Surfaces)
{
    /// <summary>
    /// The pieces of <see cref="Wardrobe.Dress"/> on a body: a piece's mesh is in its bone's own frame; stiff ones and
    /// those with caps bend by their own marks (<see cref="PieceSkinning"/>), cloth — with the body under it, so that
    /// pieces of one thing never part (in the game its cloth simulation holds them together) [the kit's choice].
    /// </summary>
    public static List<WornMesh> Build(DressedBody dressed, IReadOnlyList<RfcFile> models, BodySkeleton skeleton, BodyWeights body)
    {
        var result = new List<WornMesh>();
        var nodes = models.Select(m => m.Nodes.ToList()).ToList();
        foreach (var piece in dressed.Pieces)
        {
            var node = nodes[piece.Item][piece.Node];
            if (node.Mesh is not { PositionStream: { } stream, HasTriangles: true } mesh || !skeleton.Rest.TryGetValue(piece.Part, out var rest))
                continue;
            int n = mesh.VertexCount;
            var at = mesh.List(stream.ListId)?.Indices;
            int PointOf(int v) => at != null && v < at.Length ? at[v] : v;
            var local = Enumerable.Range(0, n).Select(v => PointOf(v) is var p && p < stream.Count ? stream.Vec3(p) : Vector3.Zero).ToArray();
            var normals = ModelBuilder.SmoothNormals(mesh, local, mesh.List(2)?.Indices ?? at);
            var uv = mesh.UvStream;
            var uvAt = uv == null ? null : mesh.List(uv.ListId)?.Indices;
            var words = PieceSkinning.Words(mesh);

            var used = new Dictionary<int, int>();
            var surfaces = new List<WornSurface>();
            var groups = mesh.Groups.Count > 0 ? mesh.Groups.Select(g => (g.Material.Text, g.FirstTriangle, g.LastTriangle)) : [("", 0, mesh.TriangleCount - 1)];
            foreach (var (material, first, last) in groups)
            {
                // the caps and other service faces are never seen
                if (material.StartsWith("_null", StringComparison.OrdinalIgnoreCase))
                    continue;
                var indices = new List<int>();
                for (int t = Math.Max(0, first); t <= Math.Min(mesh.TriangleCount - 1, last); t++)
                {
                    if (t < words.Length && (words[t] & piece.HiddenTriangles) != 0)
                        continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int v = mesh.Triangles[3 * t + k];
                        if (!used.TryGetValue(v, out int m))
                            used[v] = m = used.Count;
                        indices.Add(m);
                    }
                }
                if (indices.Count > 0)
                    surfaces.Add(new WornSurface(material, indices.ToArray()));
            }
            if (surfaces.Count == 0)
                continue;
            var order = used.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
            var points = order.Select(v => Vector3.Transform(local[v], rest)).ToArray();
            SkinBinding binding;
            if ((mesh.Flags & PieceSkinning.ClothMesh) != 0)
            {
                binding = body.Bind(points, out _);
            }
            else
            {
                const int per = PieceSkinning.PerPoint;
                var (bones, weights) = PieceSkinning.Compute(mesh, piece.Part, PieceSkinning.Neighbours(skeleton, piece.Part));
                binding = new SkinBinding(order.SelectMany(v => bones.AsSpan(PointOf(v) * per, per).ToArray()).ToArray(),
                                          order.SelectMany(v => weights.AsSpan(PointOf(v) * per, per).ToArray()).ToArray());
            }
            result.Add(new WornMesh(piece.Item, piece.Part, node.Name.Text, points,
                order.Select(v => Vector3.Normalize(Vector3.TransformNormal(normals[v], rest))).ToArray(),
                order.Select(v => uv == null ? Vector2.Zero : (uvAt != null && v < uvAt.Length ? uvAt[v] : v) is var u && u < uv.Count ? uv.Vec2(u) : Vector2.Zero).ToArray(),
                binding, surfaces));
        }
        return result;
    }
}
