using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>Where things that stand still cut the surface of the water (0.9.72): walls, piers, rocks, wrecks — there is foam round them.</summary>
public static class WaterRims
{
    /// <summary>How far from the place of its record a thing may reach into the water.</summary>
    private const float Reach = 1500;

    /// <summary>The corners of models that were read, for one who asks again and again (the editor).</summary>
    public sealed class Known
    {
        internal readonly Dictionary<string, Vector3[]> Models = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<(string, int), Vector3[]> Pieces = [];
    }

    public static List<Vector2> Of(GameData game, RfcFile level, RfcGridChunk grid, IReadOnlyDictionary<(int Column, int Row), Pool> pools) =>
        Of(game, level.Placements.Select(p => (p.Name.Text, p.LocalMatrix)), grid, pools);

    /// <summary>Points on the surface (X, Z), ten centimetres apart along every cut. <paramref name="things"/> — the furniture of the level: names of models, where they stand.</summary>
    public static List<Vector2> Of(GameData game, IEnumerable<(string Name, Matrix4x4 At)> things, RfcGridChunk grid, IReadOnlyDictionary<(int Column, int Row), Pool> pools, Known? known = null)
    {
        known ??= new Known();
        var points = new List<Vector2>();
        Pool? PoolAt(float x, float z) =>
            pools.TryGetValue(((int)MathF.Floor(x / RfcGridChunk.CellSize) + grid.Width / 2, (int)MathF.Floor(z / RfcGridChunk.CellSize) + grid.Height / 2), out var p) ? p : null;
        void Cut(Vector3[] corners, Matrix4x4 at)
        {
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                var (a, b, c) = (Vector3.Transform(corners[i], at), Vector3.Transform(corners[i + 1], at), Vector3.Transform(corners[i + 2], at));
                if (PoolAt((a.X + b.X + c.X) / 3, (a.Z + b.Z + c.Z) / 3) is not { } pool)
                    continue;
                float y = pool.Level;
                if (MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) >= y || MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) <= y)
                    continue;
                Vector2 from = default, to = default;
                int n = 0;
                void End(Vector3 p, Vector3 q)
                {
                    if (p.Y > y == q.Y > y)
                        return;
                    var m = Vector3.Lerp(p, q, (y - p.Y) / (q.Y - p.Y));
                    if (n++ == 0)
                        from = new Vector2(m.X, m.Z);
                    else
                        to = new Vector2(m.X, m.Z);
                }
                End(a, b);
                End(b, c);
                End(c, a);
                if (n < 2)
                    continue;
                int steps = Math.Clamp((int)(Vector2.Distance(from, to) / 10) + 1, 1, 200);
                for (int k = 0; k <= steps; k++)
                    points.Add(Vector2.Lerp(from, to, k / (float)steps));
            }
        }

        var files = new Dictionary<AssetPath, RfcFile?>();
        RfcFile? Read(AssetPath path)
        {
            if (files.TryGetValue(path, out var read))
                return read;
            try
            {
                return files[path] = game.FindEntry(path) == null ? null : game.ReadModel(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
            {
                return files[path] = null;
            }
        }
        // the furniture: not the leaves of what stands there, and not what moves
        var models = known.Models;
        Vector3[] Corners(string name)
        {
            if (models.TryGetValue(name, out var read))
                return read;
            if (Read(new AssetPath("Objlib.rpk", name)) is not { } file)
                return models[name] = [];
            var nodes = file.Nodes.ToList();
            return models[name] = ModelBuilder.Build(file, objectSpace: true).Parts.Where(p => p.Node < 0 || p.Node >= nodes.Count || WalkMap.StandsStill(nodes[p.Node]))
                .SelectMany(p => p.Surfaces.SelectMany(s => s.Indices.Select(i => Vector3.Transform(s.Positions[i], p.World)))).ToArray();
        }
        foreach (var (name, place) in things)
        {
            var at = place.Translation;
            if (GroundWater.IsSea(name) == null && (PoolAt(at.X, at.Z) ?? PoolAt(at.X - Reach, at.Z) ?? PoolAt(at.X + Reach, at.Z) ?? PoolAt(at.X, at.Z - Reach) ?? PoolAt(at.X, at.Z + Reach)) != null)
                Cut(Corners(name), place);
        }
        // the walls that stand in the water
        if (pools.Keys.Any(p => (grid.Walls[p.Row * grid.Width + p.Column] & 0x7777FFFF) != 0))
        {
            var builder = new LevelGridBuilder(grid, name => Read(new AssetPath("Resource.rpk", name + ".rfc"))).Build();
            var pieces = known.Pieces;
            foreach (var m in builder.Meshes)
            {
                if (m.Kind is GridPieceKind.Ceiling or GridPieceKind.Floor || m.Helper || !pools.ContainsKey((m.Column, m.Row)) || builder.SetFileOf(m.Set) is not { } file)
                    continue;
                if (!pieces.TryGetValue((m.Set, m.Node), out var corners))
                    pieces[(m.Set, m.Node)] = corners = ModelBuilder.Build(file).Parts.Where(p => p.Node == m.Node).SelectMany(p => p.Surfaces.SelectMany(s => s.Indices.Select(i => s.Positions[i]))).ToArray();
                Cut(corners, m.World);
            }
        }
        return points;
    }
}
