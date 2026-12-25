using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Physics;

/// <summary>
/// The space a part of a model takes, for its density (spec §10.1, 0.9.49). The game keeps only the mass of a body: the
/// density is the kit's way to set it — mass = density × the volume of the part's own mesh.
/// </summary>
public static class PhysicsVolume
{
    /// <summary>
    /// Litres inside the mesh of the part's node: the sum of the pyramids from a point to its triangles. Not closed — some
    /// edge has no neighbour (a sheet, a shell with a hole): then the number is only near. Null — no mesh or next to nothing in it.
    /// </summary>
    public static (float Litres, bool Closed)? Of(RfcFile rfc, PhysicsPart part)
    {
        var nodes = rfc.Nodes.ToList();
        if (part.NodeIndex < 0 || part.NodeIndex >= nodes.Count || nodes[part.NodeIndex].Mesh is not { PositionStream: { } stream } mesh || mesh.Triangles.Length < 3)
            return null;
        var points = Enumerable.Range(0, stream.Count).Select(stream.Vec3).ToArray();
        var list = mesh.List(stream.ListId)?.Indices;
        int At(int vertex) => list != null && vertex < list.Length ? list[vertex] : vertex;
        var middle = points.Length > 0 ? points[0] : Vector3.Zero;
        double volume = 0;
        // the same place may be stored twice: edges are told by the place
        var place = new Dictionary<(int, int, int), int>();
        int Place(int p)
        {
            var v = points[p] * 100;
            var key = ((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
            return place.TryGetValue(key, out int k) ? k : place[key] = place.Count;
        }
        var edges = new Dictionary<(int, int), int>();
        for (int t = 0; t + 2 < mesh.Triangles.Length; t += 3)
        {
            int a = At(mesh.Triangles[t]), b = At(mesh.Triangles[t + 1]), c = At(mesh.Triangles[t + 2]);
            if (a >= points.Length || b >= points.Length || c >= points.Length)
                return null;
            volume += Vector3.Dot(points[a] - middle, Vector3.Cross(points[b] - middle, points[c] - middle)) / 6.0;
            var (x, y, z) = (Place(a), Place(b), Place(c));
            foreach (var (from, to) in new[] { (x, y), (y, z), (z, x) })
            {
                if (from == to)
                    continue;
                edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
            }
        }
        bool closed = edges.All(e => edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) == e.Value);
        float litres = (float)(Math.Abs(volume) / 1000);
        return litres < 1e-4f || !float.IsFinite(litres) ? null : (litres, closed);
    }

    /// <summary>Kilograms a cubic metre: what a body of this mass is made of, were it solid.</summary>
    public static float Density(float mass, float litres) => mass / (litres / 1000);

    public static float Mass(float density, float litres) => density * litres / 1000;
}
