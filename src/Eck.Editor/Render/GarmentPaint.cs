using System.Numerics;

namespace Eck.Editor.Render;

/// <summary>One of the game's programs of a material with what it reads: pictures by texture unit.</summary>
public sealed record PaintPass(string Program, string Source, IReadOnlyList<(int Unit, CpuTexture Picture)> Pictures);

/// <summary>A material layer of a garment, ready to be painted: where (the mask), the dye, the three programs.</summary>
public sealed record PaintLayer(CpuTexture Mask, Vector4 Dye, Vector2 TileSize, PaintPass Colour, PaintPass Normals, PaintPass Gloss);

/// <summary>How the shades of a weapon's pieces go into its one shade map (uniform BMsk of the game's "shademapa").</summary>
public enum ShadeUse { Darkens, Replaces, Covers }

/// <summary>
/// One piece of a thing in its pictures: its own shade map, relief and layers of materials, and the place it takes. A
/// garment is one piece all over its pictures; a weapon — many side by side, cuts over the pieces they are cut into.
/// </summary>
public sealed record PaintSheet(CpuTexture Shade, CpuTexture? Relief, IReadOnlyList<PaintLayer> Layers)
{
    public Vector2 Offset { get; init; } = Vector2.Zero;
    public Vector2 Scale { get; init; } = Vector2.One;
    /// <summary>The share of the piece's own pictures that is drawn, from the left.</summary>
    public float Width { get; init; } = 1f;
    /// <summary>How much longer the blade came out than its pictures (UVScale of the game's programs).</summary>
    public float Stretch { get; init; } = 1f;
    public ShadeUse Use { get; init; }
}

/// <summary>
/// The pictures of a garment or a weapon as the game makes them (0.9.46; its class TProcMaterial with the programs of
/// textures.flb): layer after layer of materials — cloth, leather, steel … — through the thing's masks, with its dyes,
/// wear and dirt. The renderer paints the three pictures on the graphics card when it first needs them
/// (<see cref="Renderer"/>); the CPU keeps only this recipe.
/// </summary>
public sealed class GarmentPaint
{
    /// <summary>
    /// Side of a garment's painted pictures: small ones do from the character's camera, near the eye they are painted
    /// anew as large as the game's best quality. The programs reckon their patterns by the full size either way, as the
    /// game's do.
    /// </summary>
    public const int Large = 1024;

    public required string Key { get; init; }
    public required IReadOnlyList<PaintSheet> Sheets { get; init; }
    /// <summary>The full size of the pictures; far from the eye half of it is painted.</summary>
    public int Width { get; init; } = Large;
    public int Height { get; init; } = Large;
    /// <summary>A weapon: the shades of its pieces go into one map first, by this program ("shademapa"); null — a garment has its own.</summary>
    public string? ShadeProgram { get; init; }
    public required float Damage { get; init; }
    public required float Dirt { get; init; }
    public required float Quality { get; init; }
    public required Vector2 MaterialOffset { get; init; }
    public required Vector2 DamageOffset { get; init; }

    public CpuTexture Colour { get; private set; } = null!;
    public CpuTexture Normals { get; private set; } = null!;
    public CpuTexture Gloss { get; private set; } = null!;
    /// <summary>Why the graphics card could not paint it (a program that does not build); null — it did or was not asked yet.</summary>
    public string? Error { get; set; }

    /// <summary>The three pictures the materials name; the renderer fills them.</summary>
    public GarmentPaint WithPictures()
    {
        CpuTexture Picture(string what) => new()
        {
            Key = Key + "|" + what, Width = Width, Height = Height, CompressedFormat = 0, Levels = [], HasAlpha = false, GenerateMipmaps = true, Paint = this,
        };
        Colour = Picture("цвет");
        Normals = Picture("нормали");
        Gloss = Picture("блеск");
        return this;
    }

    /// <summary>
    /// The material that shows the pictures: the game's «_procmat1» — white, specular level 1 × 3 for a picture with
    /// metal in it.
    /// </summary>
    public CpuMaterial Material(string name, string source, string texture) => new()
    {
        Name = name, Albedo = Colour, Normal = Normals, Specular = Gloss, Color = Vector4.One, F0 = new Vector3(3f), Gloss = 1f,
        Source = source, TextureName = texture,
    };
}
