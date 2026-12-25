using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Models;

/// <summary>How an own model stands in the game.</summary>
/// <param name="Solid">People and things stop at it (its own triangles, as the game's furniture).</param>
/// <param name="SmoothAngle">Without normals in the source: faces that meet flatter than this (degrees) look round.</param>
/// <param name="Mass">Kilograms of a thing that can be pushed and falls (<see cref="GameBody"/>); null — it stands as furniture.</param>
public sealed record GameModelOptions(bool Solid = true, float SmoothAngle = 40f, float? Mass = null);

/// <summary>
/// A model of the game (<c>.rfc</c>) out of a <see cref="SourceModel"/> (spec §5.2, 0.9.48), in the shape the game's own
/// exporter gives its furniture (FUN_1001cd320, FUN_1001cd990): one mesh node of type 0x89 with flags2 0x00231000,
/// positions, texture coordinates, the three index lists, groups by material, edge flags and smoothing groups per
/// triangle, and the cloud of points that shades what stands beside it and makes the walk map (0x3D0CEC05).
/// <para>
/// Whether a thing can be bumped into is bit 0x00200000 of flags2 [VERIFIED: code FUN_1001c8690 — the reader builds a
/// TkdTree over the mesh's own triangles, from 11 to 99 999 of them].
/// </para>
/// </summary>
public static class GameModel
{
    public const uint MeshNode = 0x89, Static = 0x00031000, Collides = 0x00200000;
    /// <summary>The point cloud: u32 40, u32 count, vec3 each (FUN_1001f4f30 darkens the light round them, FUN_1000ca1a0 fills the walk map).</summary>
    public const uint ShadePoints = 0x3D0CEC05;
    private const uint EdgeFlags = 0x3DC2, SmoothingGroups = 0x3DC3;
    private const float Cell = 20f;
    private const int MaxPoints = 12_000;

    /// <summary>
    /// The file of a model: <paramref name="source"/> in centimetres, Y up; <paramref name="materials"/> — for each of its
    /// materials the name in the game and the record to carry along (null — a material of the game's libraries).
    /// </summary>
    public static RfcFile Build(SourceModel source, string name, IReadOnlyList<(string Name, RfcMaterial? Record)> materials, GameModelOptions? options = null)
    {
        options ??= new GameModelOptions();
        if (source.Triangles.Count == 0)
            throw new InvalidDataException("В модели нет ни одного треугольника");
        if (source.Triangles.Count > ModelFiles.MaxTriangles)
            throw new InvalidDataException($"В модели {source.Triangles.Count:N0} треугольников, а игра берёт до {ModelFiles.MaxTriangles:N0}: упростите её (в Blender — модификатор Decimate)");
        var mesh = new RfcMesh();
        var positions = new List<Vector3>();
        var at = new Dictionary<Vector3, int>();
        int[] point = source.Positions.Select(p =>
        {
            // a thousandth of a millimetre: seams of the source close
            var key = new Vector3(MathF.Round(p.X, 3), MathF.Round(p.Y, 3), MathF.Round(p.Z, 3));
            if (!at.TryGetValue(key, out int i))
            {
                at[key] = i = positions.Count;
                positions.Add(key);
            }
            return i;
        }).ToArray();
        var triangles = source.Triangles
            .Where(t => point[t.A.Position] != point[t.B.Position] && point[t.B.Position] != point[t.C.Position] && point[t.A.Position] != point[t.C.Position])
            .OrderBy(t => t.Material).ToList();
        if (triangles.Count == 0)
            throw new InvalidDataException("Модель слишком мала: все её треугольники сошлись в точки (проверьте масштаб)");
        var groups = SmoothGroups(source, triangles, point, positions, options.SmoothAngle);
        var uvs = new List<Vector2>();
        var uvAt = new Dictionary<Vector2, int>();
        int Uv(int i)
        {
            var uv = i >= 0 ? source.Uvs[i] : Vector2.Zero;
            if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y))
                uv = Vector2.Zero;
            if (!uvAt.TryGetValue(uv, out int k))
            {
                uvAt[uv] = k = uvs.Count;
                uvs.Add(uv);
            }
            return k;
        }
        var positionOf = new List<int>();
        var uvOf = new List<int>();
        var normalOf = new List<int>();
        var indices = new List<int>(triangles.Count * 3);
        foreach (var run in triangles.Select((t, i) => (T: t, I: i)).GroupBy(x => x.T.Material))
        {
            int firstVertex = positionOf.Count, firstTriangle = indices.Count / 3;
            var known = new Dictionary<(int, int, int), int>();
            foreach (var (t, i) in run)
            {
                for (int k = 0; k < 3; k++)
                {
                    var c = k == 0 ? t.A : k == 1 ? t.B : t.C;
                    var key = (point[c.Position], Uv(c.Uv), groups[i * 3 + k]);
                    if (!known.TryGetValue(key, out int v))
                    {
                        known[key] = v = positionOf.Count;
                        positionOf.Add(key.Item1);
                        uvOf.Add(key.Item2);
                        normalOf.Add(key.Item3);
                    }
                    indices.Add(v);
                }
            }
            mesh.Groups.Add(new RfcMeshGroup
            {
                FirstVertex = firstVertex, LastVertex = positionOf.Count - 1, Material = Name16.From(materials[run.Key].Name),
                FirstTriangle = firstTriangle, LastTriangle = indices.Count / 3 - 1,
            });
        }
        // points no triangle uses any more are left out
        var usedPoints = Compact(positionOf, positions);
        mesh.Streams.Add(new RfcStream { Id = 1, Format = 0x00F30001, Count = usedPoints.Count, Data = Bytes(usedPoints) });
        mesh.Streams.Add(new RfcStream { Id = 0x10, Format = 0x00F20010, Count = uvs.Count, Data = Bytes(uvs) });
        mesh.VertexCount = positionOf.Count;
        mesh.Lists.Add(new RfcIndexList { Id = 0x10001, Indices = positionOf.ToArray() });
        mesh.Lists.Add(new RfcIndexList { Id = 0x10010, Indices = uvOf.ToArray() });
        mesh.Lists.Add(new RfcIndexList { Id = 2, Indices = normalOf.ToArray() });
        mesh.HasTriangles = true;
        mesh.Triangles = indices.ToArray();
        int count = mesh.TriangleCount;
        var edges = new byte[count];
        Array.Fill(edges, (byte)7);
        var smoothing = new byte[count * 4];
        for (int i = 0; i < count; i++)
            smoothing[i * 4] = 1;
        mesh.TriangleSubChunks.Add(new RfcRawChunk(EdgeFlags, edges));
        mesh.TriangleSubChunks.Add(new RfcRawChunk(SmoothingGroups, smoothing));

        var min = usedPoints.Aggregate(Vector3.Min);
        var max = usedPoints.Aggregate(Vector3.Max);
        var centre = (min + max) / 2;
        var node = new RfcNode
        {
            ChunkType = RfcChunkTypes.NodeMesh, Name = Name16.From(name.Length > 15 ? name[..15] : name), Flags1 = MeshNode, Flags2 = Static | (options.Solid ? Collides : 0),
            Matrix = RfcMatrix.FromMatrix(Matrix4x4.Identity), BoundsHalf = (max - min) / 2, BoundsCenter = centre,
            Radius = usedPoints.Max(p => Vector3.Distance(p, centre)), Mesh = mesh,
        };
        if (options.Mass is { } mass)
        {
            node.Flags1 = GameBody.NodeFlags;
            node.Flags2 |= GameBody.Moves;
            node.SubChunks.Add(GameBody.Build(usedPoints, indices.ConvertAll(i => positionOf[i]), mass));
        }
        // people stop before everything that has a cloud (Levels.WalkMap): what one can walk through has none
        var cloud = options.Solid ? Cloud(usedPoints, positionOf, indices, min, max) : [];
        if (cloud.Count > 0)
        {
            var data = new byte[8 + cloud.Count * 12];
            BinaryPrimitives.WriteUInt32LittleEndian(data, 40);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)cloud.Count);
            Bytes(cloud).CopyTo(data.AsSpan(8));
            node.SubChunks.Add(new RfcRawChunk(ShadePoints, data));
        }
        var file = new RfcFile();
        var carried = materials.Where((_, i) => triangles.Any(t => t.Material == i)).Select(m => m.Record).OfType<RfcMaterial>()
            .DistinctBy(m => m.Name.Text, StringComparer.OrdinalIgnoreCase).ToList();
        if (carried.Count > 0)
        {
            var chunk = new RfcMaterialsChunk();
            chunk.Children.AddRange(carried);
            file.Chunks.Add(chunk);
        }
        var nodes = new RfcNodesChunk();
        nodes.Nodes.Add(node);
        file.Chunks.Add(nodes);
        return file;
    }

    private static List<Vector3> Compact(List<int> positionOf, List<Vector3> positions)
    {
        var map = new int[positions.Count];
        Array.Fill(map, -1);
        var kept = new List<Vector3>();
        for (int v = 0; v < positionOf.Count; v++)
        {
            int p = positionOf[v];
            if (map[p] < 0)
            {
                map[p] = kept.Count;
                kept.Add(positions[p]);
            }
            positionOf[v] = map[p];
        }
        return kept;
    }

    /// <summary>
    /// The number of the shared normal for every corner: the game keeps no normals, it adds up the faces of the corners
    /// that share one (FUN_1001c83f0). With normals in the source corners of a point go together when theirs agree;
    /// without them — when their faces meet flatter than <paramref name="angle"/>.
    /// </summary>
    private static int[] SmoothGroups(SourceModel source, List<SourceTriangle> triangles, int[] point, List<Vector3> positions, float angle)
    {
        int corners = triangles.Count * 3;
        var direction = new Vector3[corners];
        var given = new bool[corners];
        var byPoint = new Dictionary<int, List<int>>();
        for (int i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            var (a, b, c) = (positions[point[t.A.Position]], positions[point[t.B.Position]], positions[point[t.C.Position]]);
            var face = Vector3.Cross(b - a, c - a);
            face = face.LengthSquared() > 1e-20f ? Vector3.Normalize(face) : Vector3.UnitY;
            for (int k = 0; k < 3; k++)
            {
                var corner = k == 0 ? t.A : k == 1 ? t.B : t.C;
                int n = i * 3 + k;
                given[n] = corner.Normal >= 0;
                direction[n] = given[n] ? source.Normals[corner.Normal] : face;
                int p = point[corner.Position];
                (byPoint.TryGetValue(p, out var list) ? list : byPoint[p] = new()).Add(n);
            }
        }
        float flat = MathF.Cos(angle * MathF.PI / 180f), same = MathF.Cos(3f * MathF.PI / 180f);
        var group = new int[corners];
        int next = 0;
        foreach (var list in byPoint.Values)
        {
            // corners linked one to the next, round the point
            var root = Enumerable.Range(0, list.Count).ToArray();
            int Find(int x)
            {
                while (root[x] != x)
                    x = root[x] = root[root[x]];
                return x;
            }
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var (x, y) = (list[i], list[j]);
                    if (Vector3.Dot(direction[x], direction[y]) >= (given[x] && given[y] ? same : flat))
                        root[Find(i)] = Find(j);
                }
            var number = new Dictionary<int, int>();
            for (int i = 0; i < list.Count; i++)
            {
                int r = Find(i);
                if (!number.TryGetValue(r, out int g))
                    number[r] = g = next++;
                group[list[i]] = g;
            }
        }
        return group;
    }

    /// <summary>
    /// Points of the solid on a grid of 20 cm (as the game's own tool takes them, FUN_100287570): the cells whose middle is
    /// inside, and those a surface crosses with a good part of its area (a wall thinner than a cell).
    /// </summary>
    internal static List<Vector3> Cloud(List<Vector3> positions, List<int> positionOf, List<int> triangles, Vector3 min, Vector3 max)
    {
        float cell = Cell;
        var size = max - min;
        while ((size.X / cell + 1) * (size.Y / cell + 1) * (size.Z / cell + 1) > 400_000)
            cell *= 1.5f;
        int nx = Math.Max(1, (int)MathF.Ceiling(size.X / cell)), ny = Math.Max(1, (int)MathF.Ceiling(size.Y / cell)), nz = Math.Max(1, (int)MathF.Ceiling(size.Z / cell));
        // the grid sits in the middle of the model
        var origin = (min + max) / 2 - new Vector3(nx, ny, nz) * cell / 2;
        var inside = new bool[nx * ny * nz];
        var area = new float[nx * ny * nz];
        var sum = new Vector3[nx * ny * nz];
        var hits = new List<(float Y, int Sign)>[nx * nz];
        int Cell3(int x, int y, int z) => (z * ny + y) * nx + x;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            var (a, b, c) = (positions[positionOf[triangles[i]]], positions[positionOf[triangles[i + 1]]], positions[positionOf[triangles[i + 2]]]);
            var cross = Vector3.Cross(b - a, c - a);
            // where vertical lines through the middles of the columns meet the triangle
            float ny2 = cross.Y;
            if (MathF.Abs(ny2) > 1e-6f)
            {
                var lo = Vector3.Min(a, Vector3.Min(b, c));
                var hi = Vector3.Max(a, Vector3.Max(b, c));
                int x0 = Math.Max(0, (int)MathF.Ceiling((lo.X - origin.X) / cell - 0.5f)), x1 = Math.Min(nx - 1, (int)MathF.Floor((hi.X - origin.X) / cell - 0.5f));
                int z0 = Math.Max(0, (int)MathF.Ceiling((lo.Z - origin.Z) / cell - 0.5f)), z1 = Math.Min(nz - 1, (int)MathF.Floor((hi.Z - origin.Z) / cell - 0.5f));
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        // a hair off the grid: lines do not run along edges
                        float px = origin.X + (x + 0.5f) * cell + 0.0137f, pz = origin.Z + (z + 0.5f) * cell + 0.0071f;
                        float w0 = Side(b, c, px, pz), w1 = Side(c, a, px, pz), w2 = Side(a, b, px, pz);
                        if (!(w0 >= 0 && w1 >= 0 && w2 >= 0) && !(w0 <= 0 && w1 <= 0 && w2 <= 0))
                            continue;
                        float y = a.Y - (cross.X * (px - a.X) + cross.Z * (pz - a.Z)) / ny2;
                        (hits[z * nx + x] ??= new()).Add((y, ny2 > 0 ? 1 : -1));
                    }
            }
            float whole = cross.Length() / 2;
            int n = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(whole / 25f)), 1, 200);
            // points spread evenly over the triangle
            for (int u = 0; u < n; u++)
                for (int v = 0; v < 2 * (n - u) - 1; v++)
                {
                    int row = v / 2;
                    float s = (u + (v % 2 == 0 ? 1f / 3 : 2f / 3)) / n, t = (row + (v % 2 == 0 ? 1f / 3 : 2f / 3)) / n;
                    var p = a + (b - a) * s + (c - a) * t;
                    var g = (p - origin) / cell;
                    int k = Cell3(Math.Clamp((int)g.X, 0, nx - 1), Math.Clamp((int)g.Y, 0, ny - 1), Math.Clamp((int)g.Z, 0, nz - 1));
                    area[k] += whole / (n * n);
                    sum[k] += p * (whole / (n * n));
                }
        }
        for (int c = 0; c < hits.Length; c++)
        {
            if (hits[c] is not { } list)
                continue;
            list.Sort((p, q) => q.Y.CompareTo(p.Y));
            for (int y = 0; y < ny; y++)
            {
                float middle = origin.Y + (y + 0.5f) * cell;
                int depth = 0;
                foreach (var (hy, sign) in list)
                {
                    if (hy < middle)
                        break;
                    depth += sign;
                }
                if (depth > 0)
                    inside[Cell3(c % nx, y, c / nx)] = true;
            }
        }
        var result = new List<Vector3>();
        for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int k = Cell3(x, y, z);
                    if (inside[k])
                        result.Add(origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * cell);
                    else if (area[k] > cell * cell / 2)
                        result.Add(sum[k] / area[k]);
                }
        // a small thing shades too
        if (result.Count == 0 && size.Length() > 8f)
            result.Add((min + max) / 2);
        if (result.Count > MaxPoints)
        {
            int step = result.Count / MaxPoints + 1;
            result = result.Where((_, i) => i % step == 0).ToList();
        }
        return result;

        static float Side(Vector3 p, Vector3 q, float x, float z) => (q.X - p.X) * (z - p.Z) - (q.Z - p.Z) * (x - p.X);
    }

    private static byte[] Bytes(IReadOnlyList<Vector3> list)
    {
        var data = new byte[list.Count * 12];
        for (int i = 0; i < list.Count; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12), list[i].X);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12 + 4), list[i].Y);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12 + 8), list[i].Z);
        }
        return data;
    }

    private static byte[] Bytes(IReadOnlyList<Vector2> list)
    {
        var data = new byte[list.Count * 8];
        for (int i = 0; i < list.Count; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 8), list[i].X);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 8 + 4), list[i].Y);
        }
        return data;
    }
}
