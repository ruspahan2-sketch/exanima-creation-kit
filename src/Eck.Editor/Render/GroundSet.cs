using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Core.Models;

namespace Eck.Editor.Render;

/// <summary>
/// The materials of a palette of the ground as the GPU takes them (0.9.70): their pictures in two stacks — colour with the mask of the edge, relief with the gloss — and their numbers.
/// The game bakes them into a page for each tile (terrain_col, terrain_nrm, terrain_msk of its textures.flb); the shader of the view lays them one over another the same way.
/// </summary>
public sealed class GroundSet
{
    public const int Most = 32, ColourSide = 1024, ReliefSide = 512;

    public required FtbPalette Palette { get; init; }
    /// <summary>RGBA: the picture, and in alpha the mask.</summary>
    public required IReadOnlyList<byte[]> Colours { get; init; }
    /// <summary>RGBA: relief in red and green, gloss in blue.</summary>
    public required IReadOnlyList<byte[]> Reliefs { get; init; }
    /// <summary>How the pictures lift the ground, and what grows on it (null — nothing).</summary>
    public required GroundRelief Relief { get; init; }
    public GroundPlants? Plants { get; init; }
    public GroundPlants.Shape[]? Shapes { get; init; }
    public CpuMaterial? Leaves { get; init; }
    /// <summary>rgb — what the picture is multiplied by, linear; w — repeats to a centimetre.</summary>
    public Vector4[] Tints { get; } = new Vector4[Most];
    /// <summary>How sharp the edge is by the mask: xy — of the colour, zw — of the relief.</summary>
    public Vector4[] Edges { get; } = new Vector4[Most];
    /// <summary>x — gloss, y — strength of the relief, z — how much it hides, w — the number in the stacks (−1 — no pictures), + 100 — with a mask.</summary>
    public Vector4[] Mores { get; } = new Vector4[Most];

    /// <summary>Reads the pictures of a palette (a second of work: not for the thread of the windows).</summary>
    public static GroundSet Of(GameData game, FtbPalette palette, GpuCaps caps)
    {
        var colours = new List<byte[]>();
        var reliefs = new List<byte[]>();
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var read = new Dictionary<string, RfiTexture?>(StringComparer.OrdinalIgnoreCase);
        RfiTexture? Texture(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            if (!read.TryGetValue(name, out var t))
                try
                {
                    read[name] = t = game.FindTextureFile(name) is { } found ? game.ReadTexture(found.Path) : null;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
                {
                    read[name] = t = null;
                }
            return t;
        }
        var plants = GroundPlants.Of(game, palette);
        var shapes = plants == null ? null : GroundPlants.Shapes(game);
        CpuTexture? Picture(string name) => Texture(name) is { } t ? CpuTexture.From("Textures.rpk/" + name.ToLowerInvariant(), t, caps) : null;
        var tint = palette.PlantTint;
        var leaves = shapes == null ? null : new CpuMaterial
        {
            Name = GroundPlants.Picture, Albedo = Picture(GroundPlants.Picture), Normal = Picture(GroundPlants.Relief), AlphaTest = true, Plant = true, Blend = RfcMaterial.BlendFactorsOf(0x203), F0 = new Vector3(0.04f),
            Color = new Vector4(Srgb.FromLinear(tint.X), Srgb.FromLinear(tint.Y), Srgb.FromLinear(tint.Z), 1), Source = "трава и кусты земли, как их сажает игра", TextureName = GroundPlants.Picture,
        };
        var set = new GroundSet
        {
            Palette = palette, Colours = colours, Reliefs = reliefs, Relief = GroundRelief.Of(game, palette), Plants = leaves?.Albedo == null ? null : plants, Shapes = shapes, Leaves = leaves,
        };
        for (int m = 0; m < Math.Min(palette.Materials.Count, Most); m++)
        {
            var mat = palette.Materials[m];
            var (colour, normal, gloss, mask) = (Texture(mat.Diffuse), Texture(mat.NormalMap), Texture(mat.Gloss), Texture(mat.Mask));
            int layer = -1;
            if (colour != null)
            {
                // (the three grasses are one picture)
                var key = string.Join('|', mat.Diffuse, normal != null ? mat.NormalMap : "", gloss != null ? mat.Gloss : "", mask != null ? mat.Mask : "");
                if (!known.TryGetValue(key, out layer))
                {
                    known[key] = layer = colours.Count;
                    var c = At(colour, ColourSide);
                    var a = mask == null ? null : At(mask, ColourSide);
                    for (int i = 0; i < c.Length; i += 4)
                        c[i + 3] = a?[i] ?? 255;
                    colours.Add(c);
                    var n = normal == null ? null : At(normal, ReliefSide);
                    var g = gloss == null ? null : At(gloss, ReliefSide);
                    var r = new byte[ReliefSide * ReliefSide * 4];
                    for (int i = 0; i < r.Length; i += 4)
                        (r[i], r[i + 1], r[i + 2], r[i + 3]) = (n?[i] ?? 128, n?[i + 1] ?? 128, g?[i] ?? 255, 255);
                    reliefs.Add(r);
                }
            }
            set.Tints[m] = new Vector4(mat.Tint, (mat.Tile > 0 ? mat.Tile : 1) / 1200f);
            set.Edges[m] = new Vector4(mat.Edge, mat.ReliefEdge.X, mat.ReliefEdge.Y);
            set.Mores[m] = new Vector4(mat.Shine * 1.5f * MathF.Min(1, mat.Colour.W), mat.Bump, mat.Colour.W, layer + (layer >= 0 && mask != null ? 100 : 0));
        }
        return set;
    }

    /// <summary>A picture at a side of the stack: the stored level that is so large, or the nearest stretched.</summary>
    private static byte[] At(RfiTexture t, int side)
    {
        int level = 0;
        while (level + 1 < t.MipCount && Math.Max(t.Width >> level, t.Height >> level) > side)
            level++;
        var (_, _, w, h) = t.Level(level);
        var from = t.DecodeRgba(level);
        if (w == side && h == side)
            return from;
        var to = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float fx = (x + 0.5f) * w / side - 0.5f, fy = (y + 0.5f) * h / side - 0.5f;
                int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
                float u = fx - x0, v = fy - y0;
                int A(int px, int py) => ((py + h) % h * w + (px + w) % w) * 4;
                int a = A(x0, y0), b = A(x0 + 1, y0), c = A(x0, y0 + 1), d = A(x0 + 1, y0 + 1), o = (y * side + x) * 4;
                for (int k = 0; k < 4; k++)
                    to[o + k] = (byte)((from[a + k] * (1 - u) + from[b + k] * u) * (1 - v) + (from[c + k] * (1 - u) + from[d + k] * u) * v + 0.5f);
            }
        return to;
    }
}
