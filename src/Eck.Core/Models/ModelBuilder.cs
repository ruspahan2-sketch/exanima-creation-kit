using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Models;

/// <summary>Triangles of one material inside a model part (game space: right-handed, Y up, centimetre-like units).</summary>
public sealed class ModelSurface
{
    public required string Material { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    /// <summary>Texture coordinates as stored (OpenGL convention: v = 0 at the first stored row).</summary>
    public Vector2[]? Uvs { get; init; }
    /// <summary>3 indices per triangle, counter-clockwise front faces.</summary>
    public required int[] Indices { get; init; }
}

/// <summary>One mesh node with its world transform.</summary>
public sealed class ModelPart
{
    public required string Name { get; init; }
    /// <summary>Index of the node among all nodes of the file (in file order).</summary>
    public int Node { get; init; } = -1;
    /// <summary>World transform, System.Numerics row-vector form (v' = v · M).</summary>
    public required Matrix4x4 World { get; init; }
    public List<ModelSurface> Surfaces { get; } = new();
}

/// <summary>Engine-independent model ready for display or export.</summary>
public sealed class ModelData
{
    public List<ModelPart> Parts { get; } = new();
    public Vector3 BoundsMin { get; internal set; }
    public Vector3 BoundsMax { get; internal set; }
    public int VertexCount { get; set; }
    public int TriangleCount { get; set; }
    public int NodeCount { get; set; }
    public List<string> Warnings { get; } = new();

    public bool IsEmpty => TriangleCount == 0;
    public Vector3 Size => BoundsMax - BoundsMin;
    public Vector3 Center => (BoundsMin + BoundsMax) * 0.5f;

    public IEnumerable<string> MaterialNames =>
        Parts.SelectMany(p => p.Surfaces).Select(s => s.Material).Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Builds display meshes from RFC nodes: world matrices through the parent chain, per-vertex positions/UVs
/// through index lists, smooth normals shared by index list 2 (the game stores no normals).
/// </summary>
public static class ModelBuilder
{
    /// <param name="objectSpace">
    /// Place the model the way a level placement does: the first root node's own matrix (an authoring offset — e.g.
    /// "chair a" is stored 16 m away from its origin) is replaced by identity; other nodes keep their positions
    /// relative to it. Off = the file's own coordinates.
    /// </param>
    public static ModelData Build(RfcFile rfc, bool objectSpace = false)
    {
        var model = new ModelData();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var chunk in rfc.Chunks.OfType<RfcNodesChunk>())
        {
            var world = WorldMatrices(chunk.Nodes, model.Warnings);
            if (objectSpace)
                ToObjectSpace(chunk.Nodes, world);
            int first = model.NodeCount;
            model.NodeCount += chunk.Nodes.Count;
            for (int i = 0; i < chunk.Nodes.Count; i++)
            {
                var node = chunk.Nodes[i];
                if (node.Mesh == null)
                    continue;
                var part = BuildPart(node, first + i, world[i], model.Warnings);
                if (part == null)
                    continue;
                model.Parts.Add(part);
                foreach (var s in part.Surfaces)
                {
                    model.VertexCount += s.Positions.Length;
                    model.TriangleCount += s.Indices.Length / 3;
                    foreach (var p in s.Positions)
                    {
                        var wp = Vector3.Transform(p, part.World);
                        min = Vector3.Min(min, wp);
                        max = Vector3.Max(max, wp);
                    }
                }
            }
        }
        if (model.VertexCount == 0)
            min = max = Vector3.Zero;
        model.BoundsMin = min;
        model.BoundsMax = max;
        return model;
    }

    /// <summary>
    /// Each node's matrix (node → model space), in the order of <see cref="RfcFile.Nodes"/>: the same matrices
    /// <see cref="Build"/> gives the meshes, so anything stored in a node's own coordinates (its physics body) lands
    /// where the node's mesh is drawn.
    /// </summary>
    public static Matrix4x4[] NodeMatrices(RfcFile rfc, bool objectSpace = false)
    {
        var all = new List<Matrix4x4>();
        var warnings = new List<string>();
        foreach (var chunk in rfc.Chunks.OfType<RfcNodesChunk>())
        {
            var world = WorldMatrices(chunk.Nodes, warnings);
            if (objectSpace)
                ToObjectSpace(chunk.Nodes, world);
            all.AddRange(world);
        }
        return all.ToArray();
    }

    private static Matrix4x4[] WorldMatrices(List<RfcNode> nodes, List<string> warnings)
    {
        var world = new Matrix4x4[nodes.Count];
        var state = new byte[nodes.Count]; // 0 = todo, 1 = in progress, 2 = done
        for (int i = 0; i < nodes.Count; i++)
            Resolve(i);
        return world;

        void Resolve(int i)
        {
            if (state[i] == 2)
                return;
            if (state[i] == 1)
            {
                warnings.Add($"Цикл родителей у узла {nodes[i].Name}");
                world[i] = nodes[i].LocalMatrix;
                state[i] = 2;
                return;
            }
            state[i] = 1;
            var local = nodes[i].LocalMatrix;
            int parent = (int)nodes[i].Parent - 1;
            if (parent >= 0 && parent < nodes.Count && parent != i)
            {
                Resolve(parent);
                world[i] = local * world[parent];
            }
            else
            {
                if (parent >= nodes.Count)
                    warnings.Add($"Узел {nodes[i].Name}: родитель {parent + 1} вне списка");
                world[i] = local;
            }
            state[i] = 2;
        }
    }

    /// <summary>Re-expresses world matrices relative to the first root node (index of the first node without a parent).</summary>
    private static void ToObjectSpace(List<RfcNode> nodes, Matrix4x4[] world)
    {
        int root = nodes.FindIndex(n => n.Parent == 0);
        if (root < 0 || !Matrix4x4.Invert(world[root], out var inv))
            return;
        for (int i = 0; i < world.Length; i++)
            world[i] *= inv;
    }

    private static ModelPart? BuildPart(RfcNode node, int index, Matrix4x4 world, List<string> warnings)
    {
        var mesh = node.Mesh!;
        var posStream = mesh.PositionStream;
        if (posStream == null || mesh.VertexCount == 0 || !mesh.HasTriangles)
            return null;
        int n = mesh.VertexCount;
        var posList = mesh.List(posStream.ListId)?.Indices;
        var positions = new Vector3[n];
        for (int v = 0; v < n; v++)
        {
            int k = posList?[v] ?? v;
            positions[v] = k < posStream.Count ? posStream.Vec3(k) : Vector3.Zero;
        }
        Vector2[]? uvs = null;
        var uvStream = mesh.UvStream;
        if (uvStream != null)
        {
            var uvList = mesh.List(uvStream.ListId)?.Indices;
            uvs = new Vector2[n];
            for (int v = 0; v < n; v++)
            {
                int k = uvList?[v] ?? v;
                uvs[v] = k < uvStream.Count ? uvStream.Vec2(k) : Vector2.Zero;
            }
        }
        var normals = SmoothNormals(mesh, positions, mesh.List(2)?.Indices ?? posList);
        var part = new ModelPart { Name = node.Name.Text, Node = index, World = world };
        var tris = mesh.Triangles;
        int triCount = tris.Length / 3;
        int bad = 0;
        var ranges = mesh.Groups.Count > 0
            ? mesh.Groups.Select(g => (g.Material.Text, g.FirstTriangle, g.LastTriangle)).ToList()
            : [("", 0, triCount - 1)];
        foreach (var (material, first, last) in ranges)
        {
            int a = Math.Max(0, first), b = Math.Min(triCount - 1, last);
            if (b < a)
                continue;
            var remap = new Dictionary<int, int>();
            var idx = new List<int>((b - a + 1) * 3);
            for (int t = a; t <= b; t++)
            {
                int i0 = tris[t * 3], i1 = tris[t * 3 + 1], i2 = tris[t * 3 + 2];
                if ((uint)i0 >= n || (uint)i1 >= n || (uint)i2 >= n)
                {
                    bad++;
                    continue;
                }
                idx.Add(Map(i0));
                idx.Add(Map(i1));
                idx.Add(Map(i2));
            }
            if (idx.Count == 0)
                continue;
            var order = new int[remap.Count];
            foreach (var (src, dst) in remap)
                order[dst] = src;
            part.Surfaces.Add(new ModelSurface
            {
                Material = material,
                Positions = order.Select(v => positions[v]).ToArray(),
                Normals = order.Select(v => normals[v]).ToArray(),
                Uvs = uvs == null ? null : order.Select(v => uvs[v]).ToArray(),
                Indices = idx.ToArray(),
            });

            int Map(int v)
            {
                if (!remap.TryGetValue(v, out int m))
                {
                    m = remap.Count;
                    remap[v] = m;
                }
                return m;
            }
        }
        if (bad > 0)
            warnings.Add($"{node.Name}: пропущено треугольников с неверными индексами: {bad}");
        return part.Surfaces.Count > 0 ? part : null;
    }

    /// <summary>Area-weighted face normals summed over vertices that share a normal group.</summary>
    internal static Vector3[] SmoothNormals(RfcMesh mesh, Vector3[] positions, int[]? groupOf)
    {
        int n = positions.Length;
        int groups = groupOf == null ? n : (groupOf.Length == 0 ? 0 : groupOf.Max() + 1);
        var acc = new Vector3[Math.Max(groups, 1)];
        var tris = mesh.Triangles;
        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
            if ((uint)a >= n || (uint)b >= n || (uint)c >= n)
                continue;
            var fn = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            acc[G(a)] += fn;
            acc[G(b)] += fn;
            acc[G(c)] += fn;
        }
        var result = new Vector3[n];
        for (int v = 0; v < n; v++)
        {
            var s = acc[G(v)];
            float len = s.Length();
            result[v] = len > 1e-12f ? s / len : Vector3.UnitY;
        }
        return result;

        int G(int v) => groupOf == null ? v : groupOf[v];
    }
}
