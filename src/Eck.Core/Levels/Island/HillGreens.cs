using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>
/// What grows and lies on the hill over the crypt (0.9.79): plants and stones of the game. One that stood in the level by itself would hang over the halls when the hill has melted away over whoever is in them;
/// so the plants are put together into one mesh that melts with it, and the stones are a part of the hill itself — one walks round them.
/// </summary>
internal sealed class HillGreens(GameData game, Random random)
{
    private sealed record Kind(int Many, float Apart, float Least, float Most, float Sunk, string[] Models);

    /// <summary>How many of a kind, how far from everything else (cm), how large, how deep in the ground (a part of its height).</summary>
    private static readonly Kind Stones = new(9, 420, 0.16f, 0.42f, 0.3f, ["rock_a01 ha07", "rock_a01 ha09", "rock_a02 la10", "rock_a02 la16"]);
    private static readonly Kind[] Plants =
    [
        new(11, 330, 0.8f, 1.15f, 0.06f, ["bushdeciduous01a", "bushdeciduous02a", "bushdeciduous03a", "bushdeciduous04a", "bushdeciduous05a"]),
        new(26, 150, 0.7f, 1.2f, 0.02f, ["fern_lady_a01", "fern_lady_a03", "bilberry_vld_a01", "bilberry_vld_a02"]),
        new(60, 90, 0.6f, 1.1f, 0.02f, ["blueweed02_a01", "blueweed02_a02", "blueweed02_a01", "brlf_plntgrnd2e3"]),
        new(26, 60, 0.05f, 0.11f, 0.35f, ["rock_a01 ha07", "rock_a01 ha09"]),
    ];

    private readonly List<(Vector2 At, float Round)> _stands = [];
    /// <summary>The records of the materials of what has been laid, by their names.</summary>
    public Dictionary<string, RfcMaterial> Records { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Stones on the turf, into its own mesh. <paramref name="turf"/> — how high it lies at a place, null where there is none; <paramref name="field"/> — the corners of the box round it.</summary>
    public void LayStones(SourceModel into, Func<float, float, float?> turf, (Vector2 Lo, Vector2 Hi) field) => Lay(into, Stones, turf, field);

    /// <summary>The plants, a mesh of their own.</summary>
    public SourceModel Grow(Func<float, float, float?> turf, (Vector2 Lo, Vector2 Hi) field)
    {
        var model = new SourceModel();
        foreach (var kind in Plants)
            Lay(model, kind, turf, field);
        return model;
    }

    private void Lay(SourceModel into, Kind kind, Func<float, float, float?> turf, (Vector2 Lo, Vector2 Hi) field)
    {
        var models = kind.Models.Where(m => game.FindEntry(new AssetPath("Objlib.rpk", m)) != null).ToArray();
        for (int tries = 0, done = 0; models.Length > 0 && tries < 4000 && done < kind.Many; tries++)
        {
            var p = field.Lo + (field.Hi - field.Lo) * new Vector2(random.NextSingle(), random.NextSingle());
            var (which, turn, size) = (random.Next(models.Length), random.NextSingle() * MathF.Tau, kind.Least + (kind.Most - kind.Least) * random.NextSingle());
            if (_stands.Any(s => Vector2.DistanceSquared(s.At, p) < MathF.Pow(MathF.Max(s.Round, kind.Apart), 2)) || turf(p.X, p.Y) is not { } high)
                continue;
            // nothing on a slope or at an edge
            const float near = 60;
            if (new[] { turf(p.X + near, p.Y), turf(p.X - near, p.Y), turf(p.X, p.Y + near), turf(p.X, p.Y - near) } is var round && round.Any(r => r is not { } v || MathF.Abs(v - high) > 34))
                continue;
            _stands.Add((p, MathF.Min(kind.Apart, 220)));
            Add(into, models[which], Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(turn), new Vector3(p.X, high, p.Y), kind.Sunk);
            done++;
        }
    }

    /// <summary>A model of the game among the triangles of a mesh: its lowest point goes into the ground by a part of its height.</summary>
    private void Add(SourceModel into, string name, Matrix4x4 turned, Vector3 at, float sunk)
    {
        var file = game.ReadModel(new AssetPath("Objlib.rpk", name));
        foreach (var node in file.Nodes)
        {
            if (node.Parent != 0 || node.Mesh is not { PositionStream: { } points, UvStream: { } uvs, HasTriangles: true } mesh || mesh.List(points.ListId)?.Indices is not { } pointOf || mesh.List(uvs.ListId)?.Indices is not { } uvOf)
                continue;
            var normalOf = mesh.List(2)?.Indices ?? pointOf;
            var places = Enumerable.Range(0, points.Count).Select(i => Vector3.Transform(points.Vec3(i), turned)).ToArray();
            float low = places.Min(p => p.Y), high = places.Max(p => p.Y);
            var move = at - new Vector3(0, low + (high - low) * sunk, 0);
            int firstPoint = into.Positions.Count, firstUv = into.Uvs.Count, firstNormal = into.Normals.Count;
            into.Positions.AddRange(places.Select(p => p + move));
            into.Uvs.AddRange(Enumerable.Range(0, uvs.Count).Select(uvs.Vec2));
            // (the game keeps no normals: it adds up the faces of the corners that share one)
            var normals = new Vector3[normalOf.Max() + 1];
            for (int t = 0; t + 2 < mesh.Triangles.Length; t += 3)
            {
                var (a, b, c) = (mesh.Triangles[t], mesh.Triangles[t + 1], mesh.Triangles[t + 2]);
                var face = Vector3.Cross(places[pointOf[b]] - places[pointOf[a]], places[pointOf[c]] - places[pointOf[a]]);
                foreach (int corner in new[] { a, b, c })
                    normals[normalOf[corner]] += face;
            }
            into.Normals.AddRange(normals.Select(n => n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY));
            foreach (var group in mesh.Groups)
            {
                string material = group.Material.Text;
                int number = into.Materials.FindIndex(m => m.Name.Equals(material, StringComparison.OrdinalIgnoreCase));
                if (number < 0)
                {
                    number = into.Materials.Count;
                    into.Materials.Add(new SourceMaterial { Name = material });
                    if (game.FindMaterial(material, null).Material == null && file.FindMaterial(material) is { } record)
                        Records[material] = record;
                }
                for (int t = group.FirstTriangle; t <= group.LastTriangle; t++)
                {
                    SourceCorner C(int k) => mesh.Triangles[t * 3 + k] is var v ? new SourceCorner(firstPoint + pointOf[v], firstUv + uvOf[v], firstNormal + normalOf[v]) : default;
                    into.Triangles.Add(new SourceTriangle(C(0), C(1), C(2), number));
                }
            }
        }
    }
}
