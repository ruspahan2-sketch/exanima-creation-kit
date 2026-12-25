using System.Numerics;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;

namespace Eck.Core.Models;

/// <summary>
/// glTF 2.0 (<c>.glb</c>, <c>.gltf</c> with its files) — the format Blender and most programs save best (0.9.48): every
/// mesh of the scene where it stands, materials with their pictures. Skeletons and motions are left out: a figure is
/// taken in the pose it was bound in.
/// </summary>
public static class GltfFile
{
    public static SourceModel Read(string path)
    {
        ModelRoot root;
        try
        {
            root = ModelRoot.Load(path, new ReadSettings { Validation = ValidationMode.TryFix });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not IOException)
        {
            // SharpGLTF names a packed mesh (Draco, meshopt) by the extension it needs
            var text = ex.Message;
            if (text.Contains("draco", StringComparison.OrdinalIgnoreCase) || text.Contains("meshopt", StringComparison.OrdinalIgnoreCase))
                text = "сетка сжата (Draco или meshopt) — сохраните файл без сжатия";
            throw new InvalidDataException("Файл glTF не читается: " + text, ex);
        }
        var scene = root.DefaultScene ?? root.LogicalScenes.FirstOrDefault() ?? throw new InvalidDataException("В файле glTF нет сцены");
        var model = new SourceModel { CentimetresPerUnit = 100f, Up = 'y' };
        var materials = new Dictionary<int, int>();
        var points = new Dictionary<Vector3, int>();
        int skins = 0, other = 0;
        foreach (var node in SharpGLTF.Schema2.Node.Flatten(scene))
        {
            if (node.Mesh is not { } mesh)
                continue;
            // a bound figure: the node's own place does not count (glTF 2.0, «Skinned Mesh»)
            var world = node.Skin == null ? node.WorldMatrix : Matrix4x4.Identity;
            if (node.Skin != null)
                skins++;
            var turn = world;
            turn.Translation = Vector3.Zero;
            var forNormals = Matrix4x4.Invert(turn, out var inverse) ? Matrix4x4.Transpose(inverse) : turn;
            bool mirrored = world.GetDeterminant() < 0;
            foreach (var prim in mesh.Primitives)
            {
                if (prim.DrawPrimitiveType is not (PrimitiveType.TRIANGLES or PrimitiveType.TRIANGLE_FAN or PrimitiveType.TRIANGLE_STRIP))
                {
                    other++;
                    continue;
                }
                if (prim.GetVertexAccessor("POSITION")?.AsVector3Array() is not { } positions)
                    continue;
                var normals = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var uvs = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                int material = Use(prim.Material);
                // glTF repeats a point at every seam: the same place is the same point again
                var corner = new SourceCorner[positions.Count];
                for (int i = 0; i < corner.Length; i++)
                {
                    var p = Vector3.Transform(positions[i], world);
                    if (!points.TryGetValue(p, out int at))
                    {
                        points[p] = at = model.Positions.Count;
                        model.Positions.Add(p);
                    }
                    int uv = -1, normal = -1;
                    if (uvs != null && i < uvs.Count)
                    {
                        uv = model.Uvs.Count;
                        // glTF counts v from the top of the picture
                        model.Uvs.Add(new Vector2(uvs[i].X, 1f - uvs[i].Y));
                    }
                    if (normals != null && i < normals.Count)
                    {
                        normal = model.Normals.Count;
                        var n = Vector3.TransformNormal(normals[i], forNormals);
                        model.Normals.Add(n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY);
                    }
                    corner[i] = new SourceCorner(at, uv, normal);
                }
                foreach (var (a, b, c) in prim.GetTriangleIndices())
                    model.Triangles.Add(mirrored ? new SourceTriangle(corner[a], corner[c], corner[b], material)
                        : new SourceTriangle(corner[a], corner[b], corner[c], material));
            }
        }
        if (skins > 0)
            model.Notes.Add("Скелет и движения не берутся: фигура стоит так, как была привязана к костям");
        if (other > 0)
            model.Notes.Add($"Линии и точки пропущены: {other}");
        return model;

        int Use(Material? m)
        {
            int key = m?.LogicalIndex ?? -1;
            if (materials.TryGetValue(key, out int i))
                return i;
            model.Materials.Add(m == null ? new SourceMaterial { Name = "" } : Describe(m));
            return materials[key] = model.Materials.Count - 1;
        }
    }

    private static SourceMaterial Describe(Material m)
    {
        var colour = Vector4.One;
        SourcePicture? picture = null, normal = null, rough = null;
        float roughness = 1f, metal = 0f;
        foreach (var channel in m.Channels)
        {
            switch (channel.Key)
            {
                case "BaseColor" or "Diffuse":
                    colour = channel.Color;
                    picture = Picture(channel.Texture, "цвет");
                    break;
                case "Normal":
                    normal = Picture(channel.Texture, "нормали");
                    break;
                case "MetallicRoughness":
                    rough = Picture(channel.Texture, "шероховатость");
                    foreach (var p in channel.Parameters)
                    {
                        if (p.Name == "RoughnessFactor" && p.Value is float r)
                            roughness = r;
                        else if (p.Name == "MetallicFactor" && p.Value is float f)
                            metal = f;
                    }
                    break;
            }
        }
        // the factor is linear light, the game's colours are sRGB as in pictures
        var stored = new Vector4(Srgb.FromLinear(colour.X), Srgb.FromLinear(colour.Y), Srgb.FromLinear(colour.Z), colour.W);
        return new SourceMaterial
        {
            Name = m.Name ?? "", Colour = stored, Picture = picture, Normal = normal, Rough = rough, Roughness = roughness, Metal = metal,
            Cutout = m.Alpha == AlphaMode.MASK, TwoSided = m.DoubleSided,
        };
    }

    private static SourcePicture? Picture(Texture? texture, string what)
    {
        var image = texture?.PrimaryImage ?? texture?.FallbackImage;
        if (image == null || image.Content.IsEmpty)
            return null;
        var name = image.Name is { Length: > 0 } own ? own : image.AlternateWriteFileName is { Length: > 0 } file ? file : what;
        if (Path.GetExtension(name).Length == 0)
            name += "." + image.Content.FileExtension;
        return new SourcePicture(Path.GetFileName(name), image.Content.Content.ToArray());
    }
}
