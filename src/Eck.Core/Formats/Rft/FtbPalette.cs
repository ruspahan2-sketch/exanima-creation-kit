using System.Buffers.Binary;
using System.Numerics;

namespace Eck.Core.Formats.Rft;

/// <summary>A terrain material of a palette: textures in Textures.rpk and a tint.</summary>
/// <param name="Textures">D (colour), N (normal), G (gloss), M (mask), H (height), B (unknown); "" — none.</param>
/// <param name="Tile">Texture repeats per 1200 units (≤ 0 → 1).</param>
/// <param name="Colour">"Colr": the colour texture is multiplied by rgb (terrain_col.glsl).</param>
public sealed record FtbMaterial(string Name, uint Flags, string[] Textures, float Tile, Vector4 Colour)
{
    public string Diffuse => Textures[0];
    public string NormalMap => Textures[1];
    public string Gloss => Textures[2];
    /// <summary>The picture whose light parts show first where the material only begins.</summary>
    public string Mask => Textures[3];
    /// <summary>The picture that lifts the ground itself (<see cref="Levels.GroundRelief"/>).</summary>
    public string Relief => Textures[4];

    // what the game bakes a page of the ground with (FUN_1001aed20, FUN_1001b06e0; 0.9.70)

    /// <summary>How sharp the edge of the material is by its mask, for the colour and for the relief: (x, y/x + 1) of the shader's Str.</summary>
    public Vector2 Edge { get; init; } = Vector2.One;
    public Vector2 ReliefEdge { get; init; } = Vector2.One;
    /// <summary>How it shines: × its picture of gloss, or alone.</summary>
    public float Shine { get; init; }
    /// <summary>How strong its relief is.</summary>
    public float Bump { get; init; } = 1;
    /// <summary>How the material lifts the ground: x + (its picture − y) × z; 0.5 — not at all.</summary>
    public Vector3 Rise { get; init; } = new(0.5f, 0.5f, 0);
    /// <summary>How thick grass, small plants and large ones grow on it (materials with flag 0x10).</summary>
    public Vector3 Plants { get; init; }
    public bool Grows => (Flags & 0x10) != 0;
    /// <summary>What its picture is multiplied by, linear: the tint × 1.5, less when its alpha is below 1, and the colour of the ground's own material (0.75, 0x2e7c04).</summary>
    public Vector3 Tint => Models.Srgb.ToLinear(new Vector3(Colour.X, Colour.Y, Colour.Z)) * (1.5f * MathF.Min(1, Colour.W) * 0.75f);
}

/// <summary>
/// A brush: a decision on one input value. value ≤ Lo → child A, ≥ Hi → child B, between → both, blended
/// (FUN_1001ada20). Children are other brushes or materials, by name.
/// </summary>
public sealed record FtbBrush(string Name, uint Unknown10, int Input, string A, string B, float Lo, float Hi);

/// <summary>
/// Terrain palette "Resource.rpk/&lt;name&gt;.ftb", version 3 (magic 0x3EEFBD03; FUN_1001a92c0): materials and the
/// brush trees that turn the paint layers of a .rft into material weights (work/research/r5/REPORT.md §6).
/// Versions 1 and 2 are not decoded (no level uses them).
/// </summary>
public sealed class FtbPalette
{
    public const uint MagicV3 = 0x3EEFBD03;
    private const int MaterialSize = 0xE8, BrushSize = 0x40;

    public required string Title { get; init; }
    public required List<FtbMaterial> Materials { get; init; }
    public required List<FtbBrush> Brushes { get; init; }
    /// <summary>What the picture of the grass and the bushes is multiplied by, linear.</summary>
    public Vector3 PlantTint { get; init; } = new(0.72f, 0.68f, 0.76f);

    private Dictionary<string, FtbBrush>? _brushes;
    private Dictionary<string, int>? _materials;

    public static FtbPalette Read(byte[] data)
    {
        var d = data.AsSpan();
        if (d.Length < 0x94 || BinaryPrimitives.ReadUInt32LittleEndian(d) != MagicV3)
            throw new InvalidDataException("Палитра земли не версии 3 (метка 0x3EEFBD03)");
        int p = 0x90;
        int n = BinaryPrimitives.ReadInt32LittleEndian(d[p..]);
        p += 4;
        var materials = new List<FtbMaterial>();
        for (int i = 0; i < n; i++, p += MaterialSize)
        {
            var r = d.Slice(p, MaterialSize);
            var tex = new string[6];
            for (int k = 0; k < 6; k++)
                tex[k] = RftFile.Name(r.Slice(0x14 + 16 * k, 16));
            static Vector2 Edge(float x, float y) => x > 0 ? new Vector2(x, y / x + 1) : Vector2.One;
            materials.Add(new FtbMaterial(RftFile.Name(r[..16]), BinaryPrimitives.ReadUInt32LittleEndian(r[0x10..]), tex,
                F(r, 0x74), new Vector4(F(r, 0x8C), F(r, 0x90), F(r, 0x94), F(r, 0x98)))
            {
                Edge = Edge(F(r, 0x7C), F(r, 0x80)), ReliefEdge = Edge(F(r, 0x84), F(r, 0x88)), Shine = F(r, 0x9C), Bump = F(r, 0xA0), Plants = new Vector3(F(r, 0xA4), F(r, 0xA8), F(r, 0xAC)),
                Rise = new Vector3(F(r, 0xB4), F(r, 0xB8), F(r, 0xBC)),
            });
        }
        n = BinaryPrimitives.ReadInt32LittleEndian(d[p..]);
        p += 4;
        var brushes = new List<FtbBrush>();
        for (int i = 0; i < n; i++, p += BrushSize)
        {
            var r = d.Slice(p, BrushSize);
            brushes.Add(new FtbBrush(RftFile.Name(r[..16]), BinaryPrimitives.ReadUInt32LittleEndian(r[0x10..]),
                BinaryPrimitives.ReadInt32LittleEndian(r[0x14..]), RftFile.Name(r.Slice(0x18, 16)), RftFile.Name(r.Slice(0x28, 16)),
                BinaryPrimitives.ReadSingleLittleEndian(r[0x38..]), BinaryPrimitives.ReadSingleLittleEndian(r[0x3C..])));
        }
        // three records of plants follow; the game takes the colour of the first for all of them (FUN_1001b2af0)
        var plants = p + 4 + 0x24 <= d.Length && BinaryPrimitives.ReadInt32LittleEndian(d[p..]) > 0 ? new Vector3(F(d, p + 4 + 0x14), F(d, p + 4 + 0x18), F(d, p + 4 + 0x1C)) : new Vector3(0.72f, 0.68f, 0.76f);
        return new FtbPalette { Title = RftFile.Name(d.Slice(8, 16)), Materials = materials, Brushes = brushes, PlantTint = plants };
    }

    private static float F(ReadOnlySpan<byte> r, int o) => BinaryPrimitives.ReadSingleLittleEndian(r[o..]);

    /// <summary>What its authors paint with: the brushes and the materials marked so (0x1000); what the levels of the game are painted with is among them.</summary>
    public IReadOnlyList<string> Paints => _paints ??= Brushes.Where(b => (b.Unknown10 & 0x1000) != 0).Select(b => b.Name).Concat(Materials.Where(m => (m.Flags & 0x1000) != 0 && m.Diffuse.Length > 0).Select(m => m.Name)).ToList();
    private List<string>? _paints;

    /// <summary>Is the name a brush or a material of this palette (layer names are lower case, palette names are not).</summary>
    public bool Knows(string name) => Brush(name) != null || MaterialIndex(name) >= 0;

    public int MaterialIndex(string name)
    {
        _materials ??= Materials.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase);
        return _materials.GetValueOrDefault(name, -1);
    }

    private FtbBrush? Brush(string name)
    {
        _brushes ??= Brushes.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return _brushes.GetValueOrDefault(name);
    }

    /// <summary>
    /// Adds <paramref name="weight"/> of the node <paramref name="name"/> to <paramref name="into"/> (one slot per
    /// material) walking its brush tree with the vertex's <paramref name="inputs"/>. Brushes are looked up first,
    /// then materials, as the game does.
    /// </summary>
    public void Spread(string name, ReadOnlySpan<float> inputs, float weight, Span<float> into, int depth = 0)
    {
        if (weight <= 0 || depth > 32)
            return;
        if (Brush(name) is { } b)
        {
            float v = b.Input >= 0 && b.Input < inputs.Length ? inputs[b.Input] : 0.5f;
            if (v <= b.Lo)
                Spread(b.A, inputs, weight, into, depth + 1);
            else if (v >= b.Hi)
                Spread(b.B, inputs, weight, into, depth + 1);
            else
            {
                float t = (v - b.Lo) / (b.Hi - b.Lo);
                Spread(b.A, inputs, weight * (1 - t), into, depth + 1);
                Spread(b.B, inputs, weight * t, into, depth + 1);
            }
            return;
        }
        int m = MaterialIndex(name);
        if (m >= 0 && m < into.Length)
            into[m] += weight;
    }
}
