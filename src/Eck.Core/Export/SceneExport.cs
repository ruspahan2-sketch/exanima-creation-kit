using System.Numerics;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace Eck.Core.Export;

/// <summary>A picture of an exported material, upright, PNG (made a little later than the material: many pictures at once).</summary>
public sealed class ExportImage(string name, byte[]? png = null)
{
    public string Name { get; } = name;
    public byte[] Png { get; set; } = png ?? [];
}

/// <summary>A material as Blender's Principled shader takes it. Colours are linear.</summary>
public sealed class ExportMaterial
{
    public required string Name { get; init; }
    public Vector4 Color { get; init; } = Vector4.One;
    public ExportImage? BaseColor { get; init; }
    /// <summary>x, y, z of the surface's relief, up is towards the top of the picture.</summary>
    public ExportImage? Normal { get; init; }
    /// <summary>Green — roughness, blue — metal.</summary>
    public ExportImage? MetalRough { get; init; }
    public float Metal { get; init; }
    public float Rough { get; init; } = 0.9f;
    public ExportImage? Emissive { get; init; }
    public Vector3 Glow { get; init; }
    /// <summary>Cut out where the picture's alpha is below half.</summary>
    public bool Cut { get; init; }
    /// <summary>Seen through, by the picture's alpha.</summary>
    public bool Blend { get; init; }
    public bool TwoSided { get; init; }
}

/// <summary>Vertices as the editor's views keep them — place, normal, uv from the bottom (8 numbers) — and the triangles of each material.</summary>
public sealed record ExportMesh(string Name, float[] Vertices, IReadOnlyList<(ExportMaterial Material, ArraySegment<uint> Indices)> Surfaces);

/// <summary>An object of the exported scene: where it is in its parent (game units), its mesh, what hangs on it.</summary>
public sealed record ExportNode(string Name, Matrix4x4 Place, ExportMesh? Mesh, IReadOnlyList<ExportNode> Children);

/// <summary>
/// What stands in the editor's view as a GLB for Blender (user's point 38, 0.9.58): every object under its own name with its zero where the game has it, its
/// parts under it, materials with colour, relief, gloss, metal and glow. Centimetres of the game become metres; Blender turns «up» to its Z by itself.
/// </summary>
public static class SceneExport
{
    public sealed record Result(string File, int Objects, int Triangles, int Pictures, long Bytes);

    public static Result SaveGlb(IReadOnlyList<ExportNode> roots, string path, float scale = ModelExport.DefaultScale)
    {
        SafeFiles.EnsureWritable(path);
        var scene = new SceneBuilder();
        var materials = new Dictionary<ExportMaterial, MaterialBuilder>(ReferenceEqualityComparer.Instance);
        var pictures = new Dictionary<ExportImage, ImageBuilder>(ReferenceEqualityComparer.Instance);
        var meshes = new Dictionary<ExportMesh, (IMeshBuilder<MaterialBuilder>? Mesh, int Triangles)>(ReferenceEqualityComparer.Instance);
        int objects = 0, triangles = 0;

        ImageBuilder? Picture(ExportImage? image)
        {
            if (image == null)
                return null;
            if (!pictures.TryGetValue(image, out var b))
                pictures[image] = b = ImageBuilder.From(new SharpGLTF.Memory.MemoryImage(image.Png), image.Name);
            return b;
        }

        MaterialBuilder Material(ExportMaterial m)
        {
            if (materials.TryGetValue(m, out var b))
                return b;
            b = new MaterialBuilder(m.Name).WithMetallicRoughnessShader().WithDoubleSide(m.TwoSided);
            var color = Vector4.Clamp(m.Color, Vector4.Zero, Vector4.One);
            if (Picture(m.BaseColor) is { } albedo)
                b.WithBaseColor(albedo, color);
            else
                b.WithBaseColor(color);
            if (Picture(m.MetalRough) is { } mr)
                b.WithMetallicRoughness(mr, m.Metal, m.Rough);
            else
                b.WithMetallicRoughness(m.Metal, m.Rough);
            if (Picture(m.Normal) is { } normal)
                b.WithNormal(normal);
            if (m.Glow != Vector3.Zero)
            {
                // a glow above 1 goes as its colour and a strength (KHR_materials_emissive_strength)
                float most = MathF.Max(1, MathF.Max(m.Glow.X, MathF.Max(m.Glow.Y, m.Glow.Z)));
                if (Picture(m.Emissive) is { } glow)
                    b.WithEmissive(glow, m.Glow / most, most);
                else
                    b.WithEmissive(m.Glow / most, most);
            }
            if (m.Blend)
                b.WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
            else if (m.Cut)
                b.WithAlpha(SharpGLTF.Materials.AlphaMode.MASK, 0.5f);
            materials[m] = b;
            return b;
        }

        IMeshBuilder<MaterialBuilder>? Mesh(ExportMesh mesh)
        {
            if (meshes.TryGetValue(mesh, out var ready))
            {
                triangles += ready.Triangles;
                return ready.Mesh;
            }
            var b = new MeshBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty>(mesh.Name);
            int n = 0;
            foreach (var (material, indices) in mesh.Surfaces)
            {
                var prim = b.UsePrimitive(Material(material));
                VertexBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty> V(uint i)
                {
                    var v = mesh.Vertices.AsSpan((int)i * 8, 8);
                    var normal = new Vector3(v[3], v[4], v[5]);
                    float length = normal.Length();
                    normal = float.IsFinite(length) && length > 1e-6f ? normal / length : Vector3.UnitY;
                    return new(new VertexPositionNormal(new Vector3(v[0], v[1], v[2]) * scale, normal), new VertexTexture1(new Vector2(v[6], 1f - v[7])));
                }
                for (int t = 0; t + 2 < indices.Count; t += 3)
                {
                    // (a triangle with two corners in one place is not taken by the format)
                    if (prim.AddTriangle(V(indices[t]), V(indices[t + 1]), V(indices[t + 2])) is not (-1, -1, -1))
                        n++;
                }
            }
            triangles += n;
            meshes[mesh] = (n > 0 ? b : null, n);
            return n > 0 ? b : null;
        }

        void Add(ExportNode node, NodeBuilder? parent)
        {
            var b = parent == null ? new NodeBuilder(node.Name) : parent.CreateNode(node.Name);
            var place = node.Place;
            place.Translation *= scale;
            b.LocalMatrix = place;
            if (node.Mesh is { } m && Mesh(m) is { } mesh)
                scene.AddRigidMesh(mesh, b);
            else
                scene.AddNode(b);
            objects++;
            foreach (var c in node.Children)
                Add(c, b);
        }
        foreach (var r in roots)
            Add(r, null);

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".{Guid.NewGuid():N}.glb");
        try
        {
            scene.ToGltf2().SaveGLB(tmp);
            File.Move(tmp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
        var result = new Result(full, objects, triangles, pictures.Count, new FileInfo(full).Length);
        Log.Info("export", $"Сцена для Блендера: {full} — объектов {objects}, треугольников {triangles:N0}, картинок {pictures.Count}, {result.Bytes / 1048576.0:0.0} МБ");
        return result;
    }
}
