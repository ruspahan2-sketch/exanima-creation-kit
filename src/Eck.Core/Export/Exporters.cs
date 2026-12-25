using System.Globalization;
using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Models;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using StbImageWriteSharp;

namespace Eck.Core.Export;

/// <summary>PNG output of RFI textures (rows turned top-down so the picture is upright).</summary>
public static class TextureExport
{
    public static byte[] ToPng(RfiTexture texture, int level = 0)
    {
        var (_, _, w, h) = texture.Level(level);
        var rgba = RfiTexture.FlipRows(texture.DecodeRgba(level), w, h);
        return EncodePng(rgba, w, h);
    }

    public static byte[] EncodePng(byte[] rgbaTopDown, int width, int height)
    {
        using var ms = new MemoryStream();
        new ImageWriter().WritePng(rgbaTopDown, width, height, ColorComponents.RedGreenBlueAlpha, ms);
        return ms.ToArray();
    }
}

/// <summary>Diffuse texture of a material as PNG, for exporters.</summary>
public sealed record MaterialImage(string Name, byte[] Png, bool HasAlpha);

/// <summary>Finds the diffuse texture of a model's materials through <see cref="GameData"/>.</summary>
public sealed class GameTextureSource
{
    private readonly GameData _game;
    private readonly RfcFile? _owner;
    private readonly AssetPath? _model;
    private readonly Dictionary<string, MaterialImage?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public GameTextureSource(GameData game, RfcFile? owner, AssetPath? model)
    {
        _game = game;
        _owner = owner;
        _model = model;
    }

    public MaterialImage? Get(string material)
    {
        if (_cache.TryGetValue(material, out var img))
            return img;
        try
        {
            var found = _game.FindDiffuseTexture(material, _owner, _model);
            if (found != null && _game.DetectKind(found.Path) == AssetKind.Texture)
            {
                var tex = _game.ReadTexture(found.Path);
                img = new MaterialImage(SafeFiles.SafeFileName(found.Path.Name), TextureExport.ToPng(tex), RfiFormats.HasAlpha(tex.Format));
            }
        }
        catch (Exception ex) when (ex is EckFormatException or IOException or NotSupportedException)
        {
            Log.Warn("export", $"Текстура материала {material}: {ex.Message}");
        }
        _cache[material] = img;
        return img;
    }
}

/// <summary>
/// Model export. Geometry is baked into world space and scaled (default 0.01: game units ≈ cm → metres).
/// Game space is right-handed, Y up, CCW front faces — the same as glTF, so no axis or winding change.
/// UV: glTF counts v from the top of the image, so v' = 1 − v; OBJ keeps v (counted from the bottom).
/// </summary>
public static class ModelExport
{
    public const float DefaultScale = 0.01f;

    public static void SaveGltf(ModelData model, string path, Func<string, MaterialImage?>? textures, float scale = DefaultScale)
    {
        SafeFiles.EnsureWritable(path);
        var scene = new SceneBuilder();
        var materials = new Dictionary<string, MaterialBuilder>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in model.Parts)
        {
            var mesh = new MeshBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty>(part.Name);
            var normalMatrix = NormalMatrix(part.World);
            foreach (var s in part.Surfaces)
            {
                var prim = mesh.UsePrimitive(Material(s.Material));
                var verts = new VertexBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty>[s.Positions.Length];
                for (int i = 0; i < verts.Length; i++)
                {
                    var p = Vector3.Transform(s.Positions[i], part.World) * scale;
                    var n = Vector3.Normalize(Vector3.TransformNormal(s.Normals[i], normalMatrix));
                    var uv = s.Uvs?[i] ?? Vector2.Zero;
                    verts[i] = new(new VertexPositionNormal(p, float.IsFinite(n.X) ? n : Vector3.UnitY), new VertexTexture1(new Vector2(uv.X, 1f - uv.Y)));
                }
                for (int t = 0; t + 2 < s.Indices.Length; t += 3)
                    prim.AddTriangle(verts[s.Indices[t]], verts[s.Indices[t + 1]], verts[s.Indices[t + 2]]);
            }
            scene.AddRigidMesh(mesh, Matrix4x4.Identity);
        }
        var gltf = scene.ToGltf2();
        var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Guid.NewGuid():N}{Path.GetExtension(path)}");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try
        {
            if (path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase))
            {
                // .gltf writes side files (bin, png): write straight to the target folder.
                gltf.SaveGLTF(path);
            }
            else
            {
                gltf.SaveGLB(tmp);
                File.Move(tmp, path, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
        Log.Info("export", $"Модель сохранена: {path} ({model.VertexCount} вершин, {model.TriangleCount} треугольников)");

        MaterialBuilder Material(string name)
        {
            if (materials.TryGetValue(name, out var m))
                return m;
            m = new MaterialBuilder(name.Length > 0 ? name : "default").WithDoubleSide(true).WithMetallicRoughnessShader()
                .WithMetallicRoughness(0f, 0.9f);
            var img = textures?.Invoke(name);
            if (img != null)
            {
                m.WithChannelImage(KnownChannel.BaseColor, ImageBuilder.From(new SharpGLTF.Memory.MemoryImage(img.Png), img.Name));
                if (img.HasAlpha)
                    m.WithAlpha(SharpGLTF.Materials.AlphaMode.MASK, 0.5f);
            }
            else
            {
                m.WithBaseColor(ColorFor(name));
            }
            materials[name] = m;
            return m;
        }
    }

    public static void SaveObj(ModelData model, string path, Func<string, MaterialImage?>? textures, float scale = DefaultScale)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var inv = CultureInfo.InvariantCulture;
        var obj = new StringBuilder();
        var mtl = new StringBuilder();
        obj.AppendLine($"# {Projects.KitInfo.Name} {Projects.KitInfo.Version}: game units x {scale.ToString(inv)}, Y up");
        obj.AppendLine($"mtllib {stem}.mtl");
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int baseIndex = 1;
        foreach (var part in model.Parts)
        {
            obj.AppendLine($"o {Clean(part.Name)}");
            var nm = NormalMatrix(part.World);
            foreach (var s in part.Surfaces)
            {
                foreach (var p0 in s.Positions)
                {
                    var p = Vector3.Transform(p0, part.World) * scale;
                    obj.AppendLine(string.Format(inv, "v {0:0.######} {1:0.######} {2:0.######}", p.X, p.Y, p.Z));
                }
                foreach (var n0 in s.Normals)
                {
                    var n = Vector3.Normalize(Vector3.TransformNormal(n0, nm));
                    obj.AppendLine(string.Format(inv, "vn {0:0.####} {1:0.####} {2:0.####}", n.X, n.Y, n.Z));
                }
                for (int i = 0; i < s.Positions.Length; i++)
                {
                    var uv = s.Uvs?[i] ?? Vector2.Zero;
                    obj.AppendLine(string.Format(inv, "vt {0:0.######} {1:0.######}", uv.X, uv.Y));
                }
                var matName = Clean(s.Material.Length > 0 ? s.Material : "default");
                obj.AppendLine($"usemtl {matName}");
                for (int t = 0; t + 2 < s.Indices.Length; t += 3)
                {
                    int a = s.Indices[t] + baseIndex, b = s.Indices[t + 1] + baseIndex, c = s.Indices[t + 2] + baseIndex;
                    obj.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
                }
                baseIndex += s.Positions.Length;
                if (written.Add(matName))
                {
                    mtl.AppendLine($"newmtl {matName}");
                    var col = ColorFor(s.Material);
                    var img = textures?.Invoke(s.Material);
                    mtl.AppendLine(img != null ? "Kd 1 1 1" : string.Format(inv, "Kd {0:0.###} {1:0.###} {2:0.###}", col.X, col.Y, col.Z));
                    if (img != null)
                    {
                        var texName = $"{stem}_tex/{img.Name}.png";
                        SafeFiles.WriteAllBytes(Path.Combine(dir, texName), img.Png);
                        mtl.AppendLine($"map_Kd {texName}");
                    }
                    mtl.AppendLine();
                }
            }
        }
        SafeFiles.WriteAllText(Path.Combine(dir, stem + ".mtl"), mtl.ToString());
        SafeFiles.WriteAllText(path, obj.ToString());
        Log.Info("export", $"Модель сохранена: {path}");

        static string Clean(string s) => string.IsNullOrEmpty(s) ? "_" : s.Replace(' ', '_');
    }

    /// <summary>Stable, readable colour for a material without a texture (preview and export).</summary>
    public static Vector4 ColorFor(string material)
    {
        uint h = 2166136261;
        foreach (char c in material.ToLowerInvariant())
            h = (h ^ c) * 16777619;
        float hue = (h % 360) / 360f;
        var rgb = Hsv(hue, 0.35f, 0.8f);
        return new Vector4(rgb, 1f);
    }

    private static Vector3 Hsv(float h, float s, float v)
    {
        float r = Math.Abs(h * 6 - 3) - 1, g = 2 - Math.Abs(h * 6 - 2), b = 2 - Math.Abs(h * 6 - 4);
        var c = Vector3.Clamp(new Vector3(r, g, b), Vector3.Zero, Vector3.One);
        return ((c - Vector3.One) * s + Vector3.One) * v;
    }

    private static Matrix4x4 NormalMatrix(Matrix4x4 world)
    {
        var m = world;
        m.Translation = Vector3.Zero;
        return Matrix4x4.Invert(m, out var inv) ? Matrix4x4.Transpose(inv) : m;
    }
}
