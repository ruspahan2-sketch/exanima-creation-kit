using System.Numerics;
using Eck.Core.Export;
using Eck.Core.Formats.Rfi;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>An object of the view to export: its name, where its own zero is, what it is drawn with.</summary>
public sealed record ExportThing(string Name, Matrix4x4 Zero, IReadOnlyList<RenderItem> Items);

/// <summary>
/// Things of the view turned into the export's scene (<see cref="SceneExport"/>): whatever the view shows — a chair, an assembled sword, a dressed ogre, a piece
/// of wall — comes out as it is shown. The pictures are read from the card first (<see cref="Renderer.ReadPicture"/>), the rest is made on a worker.
/// </summary>
public sealed class SceneForExport
{
    private sealed record Pixels(int Width, int Height, byte[] Rgba);

    private readonly IReadOnlyList<ExportThing> _things;
    private readonly Dictionary<CpuTexture, Pixels?> _pixels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(CpuMaterial, Vector3), ExportMaterial> _materials = new();
    private readonly Dictionary<(CpuTexture, string), ExportImage?> _images = new();
    private readonly Dictionary<(CpuModel, int, CpuMaterial?, CpuMaterial?, Vector3), ExportMesh?> _meshes = new();
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action> _todo = new();

    public SceneForExport(IReadOnlyList<ExportThing> things) => _things = things;

    /// <summary>The materials an item is drawn with, by surface; hidden ones are left out.</summary>
    private static IEnumerable<(CpuPart Part, CpuSurface Surface, CpuMaterial Material)> Drawn(RenderItem item)
    {
        var parts = item.Part >= 0 ? [item.Model.Parts[item.Part]] : (IEnumerable<CpuPart>)item.Model.Parts;
        foreach (var part in parts)
            foreach (var s in part.Surfaces)
                if (!s.Material.Hidden)
                    yield return (part, s, item.FloorOverride != null && s.Material.WorldUv ? item.FloorOverride
                        : item.MaterialOverride is { } own && own.Name.Equals(s.Material.Name, StringComparison.OrdinalIgnoreCase) ? own : s.Material);
    }

    /// <summary>The pictures to read from the card.</summary>
    public IReadOnlyList<CpuTexture> Textures => _things.SelectMany(t => t.Items).SelectMany(Drawn).SelectMany(d => new[] { d.Material.Albedo, d.Material.Normal, d.Material.Specular, d.Material.Emissive })
        .OfType<CpuTexture>().Distinct(ReferenceEqualityComparer.Instance as IEqualityComparer<CpuTexture>).ToList();

    public void Give(CpuTexture texture, (int Width, int Height, byte[] Rgba)? pixels) =>
        _pixels[texture] = pixels is { } p ? new Pixels(p.Width, p.Height, p.Rgba) : null;

    /// <summary>The scene of the export; on a worker.</summary>
    public List<ExportNode> Build()
    {
        var roots = new List<ExportNode>();
        foreach (var thing in _things)
        {
            if (!Matrix4x4.Invert(thing.Zero, out var back))
                back = Matrix4x4.Identity;
            var children = new List<ExportNode>();
            foreach (var item in thing.Items)
            {
                var parts = item.Part >= 0 ? [item.Part] : Enumerable.Range(0, item.Model.Parts.Count);
                foreach (int p in parts)
                    if (Mesh(item, p) is { } mesh)
                        children.Add(new ExportNode(Unique(item.Model.Parts[p].Name.Trim()), item.Model.Parts[p].Transform * item.World * back, mesh, []));
            }
            if (children.Count == 0)
                continue;
            // one part is the object itself
            roots.Add(children.Count == 1 ? children[0] with { Name = Unique(thing.Name), Place = children[0].Place * thing.Zero }
                : new ExportNode(Unique(thing.Name), thing.Zero, null, children));
        }
        // a big picture takes a second to pack: all the cores but one
        Parallel.ForEach(_todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, make => make());
        return roots;
    }

    /// <summary>Blender numbers names that repeat by itself, but then nobody knows which is which: the kit does it in order.</summary>
    private string Unique(string name)
    {
        if (name.Length == 0)
            name = "часть";
        for (int n = 1; ; n++)
            if (_names.Add(n == 1 ? name : $"{name} {n}"))
                return n == 1 ? name : $"{name} {n}";
    }

    private ExportMesh? Mesh(RenderItem item, int index)
    {
        var part = item.Model.Parts[index];
        var drawn = Drawn(item).Where(d => ReferenceEquals(d.Part, part)).ToList();
        if (drawn.Count == 0)
            return null;
        // floors take their pattern from the place they lie at: such a mesh belongs to its item alone
        bool world = drawn.Any(d => d.Material.WorldUv);
        var tint = new Vector3(item.Tint.X, item.Tint.Y, item.Tint.Z);
        var key = (item.Model, index, item.FloorOverride, item.MaterialOverride, tint);
        if (!world && _meshes.TryGetValue(key, out var known))
            return known;
        var vertices = item.Model.Vertices;
        if (world)
        {
            vertices = (float[])vertices.Clone();
            var place = part.Transform * item.World;
            foreach (var d in drawn.Where(d => d.Material.WorldUv))
                for (int i = d.Surface.FirstIndex; i < d.Surface.FirstIndex + d.Surface.IndexCount; i++)
                {
                    int v = (int)item.Model.Indices[i] * CpuModel.Stride;
                    var p = Vector3.Transform(new Vector3(vertices[v], vertices[v + 1], vertices[v + 2]), place);
                    (vertices[v + 6], vertices[v + 7]) = (p.X / 600f, -p.Z / 600f);
                }
        }
        var mesh = new ExportMesh(part.Name.Trim(), vertices,
            drawn.Select(d => (Material(d.Material, tint), new ArraySegment<uint>(item.Model.Indices, d.Surface.FirstIndex, d.Surface.IndexCount))).ToList());
        if (!world)
            _meshes[key] = mesh;
        return mesh;
    }

    private ExportMaterial Material(CpuMaterial m, Vector3 tint)
    {
        var key = (m, m.Dyed ? tint : Vector3.One);
        if (_materials.TryGetValue(key, out var known))
            return known;
        var color = m.LinearColor;
        bool dark = m.OpacityOnly && color.X + color.Y + color.Z <= 0;
        var rough = m.Specular == null ? null : Image(m.Specular, m.GlossMap ? $"gloss{m.Gloss:0.###}" : $"specular{m.Gloss:0.###}", p => Gloss(p, m.Gloss, m.GlossMap));
        return _materials[key] = new ExportMaterial
        {
            Name = m.Name.Trim(), Color = m.Unlit ? new Vector4(0, 0, 0, 1) : m.Dyed ? new Vector4(1, 1, 1, color.W) : color,
            BaseColor = m.Unlit ? null : m.Dyed ? Image(m.Albedo, FormattableString.Invariant($"dyed{tint.X:0.###},{tint.Y:0.###},{tint.Z:0.###}"), p => Dye(p, tint))
                : m.OpacityOnly ? Image(m.Albedo, dark ? "mask" : "web", p => Mask(p, dark))
                : Image(m.Albedo, "", p => m.AlphaTest || m.Transparent || m.Hair ? p.Rgba : Solid(p)),
            Normal = Image(m.Normal, "normal", Relief), MetalRough = rough, Metal = rough != null && !m.GlossMap ? 1 : 0, Rough = rough != null ? 1 : Math.Clamp(1 - m.Gloss, 0, 1),
            Emissive = Image(m.Emissive, "", Solid), Glow = m.EmissiveColor, Cut = m.AlphaTest, Blend = m.Transparent || m.Unlit || m.Hair,
            TwoSided = m.AlphaTest || m.Hair || m.Transparent,
        };
    }

    private ExportImage? Image(CpuTexture? t, string use, Func<Pixels, byte[]> change)
    {
        if (t == null || _pixels.GetValueOrDefault(t) is not { } p)
            return null;
        if (_images.TryGetValue((t, use), out var known))
            return known;
        var name = Path.GetFileNameWithoutExtension(t.Key.Replace('\\', '/').Split('/')[^1].Split('#')[0].Split('|')[0]);
        var image = new ExportImage(use.Length > 0 && !use.StartsWith("normal") ? $"{name}_{use.TrimEnd("0123456789.,".ToCharArray())}" : name);
        _todo.Add(() => image.Png = TextureExport.EncodePng(RfiTexture.FlipRows(change(p), p.Width, p.Height), p.Width, p.Height));
        return _images[(t, use)] = image;
    }

    private static byte[] Each(Pixels p, Func<byte, byte, byte, byte, (float R, float G, float B, float A)> f)
    {
        var o = new byte[p.Rgba.Length];
        for (int i = 0; i < o.Length; i += 4)
        {
            var (r, g, b, a) = f(p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2], p.Rgba[i + 3]);
            o[i] = (byte)Math.Clamp(r + 0.5f, 0, 255);
            o[i + 1] = (byte)Math.Clamp(g + 0.5f, 0, 255);
            o[i + 2] = (byte)Math.Clamp(b + 0.5f, 0, 255);
            o[i + 3] = (byte)Math.Clamp(a + 0.5f, 0, 255);
        }
        return o;
    }

    private static byte[] Solid(Pixels p) => Each(p, (r, g, b, _) => (r, g, b, 255));
    private static byte[] Dye(Pixels p, Vector3 tint) => Each(p, (r, _, _, a) => (r * 2 * tint.X, r * 2 * tint.Y, r * 2 * tint.Z, 255));
    private static byte[] Mask(Pixels p, bool dark) => Each(p, (_, _, _, a) => (255, 255, 255, dark ? a * a / 255f : a * 0.8f));
    /// <summary>The game keeps two of the three numbers of the relief; the third follows from them.</summary>
    private static byte[] Relief(Pixels p) => Each(p, (r, g, _, _) =>
    {
        float x = r / 127.5f - 1, y = g / 127.5f - 1;
        return (r, g, (MathF.Sqrt(MathF.Max(0, 1 - x * x - y * y)) + 1) * 127.5f, 255);
    });
    /// <summary>The game's gloss (and metal, blue) into roughness (green) and metal (blue).</summary>
    private static byte[] Gloss(Pixels p, float gloss, bool only) => Each(p, (r, g, b, _) => (0, 255 * (1 - gloss * (only ? r : g) / 255f), only ? 0 : b, 255));
}
