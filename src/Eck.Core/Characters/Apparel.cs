using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// One material layer of a garment: where it lies (<see cref="Mask"/> — the digit of the picture <c>…m1…m8</c> of
/// Apparel.rpk), what it is (<see cref="Material"/>, one of <see cref="ProcMaterials"/>) and its dye
/// (<see cref="Dyes.Colour"/>). <see cref="Named"/> — the item names the material itself, not only its class.
/// </summary>
public readonly record struct ApparelLayer(int Mask, int Class, int Material, int Colour, bool Named)
{
    /// <summary>MatCol.w of the game's programs: the material's number when the item names it, else 1.</summary>
    public float Weight => Named && ProcMaterials.All.TryGetValue(Material, out var m) ? m.Weight : 1f;
}

/// <summary>
/// What an item says about how it is worn (0.9.46): its part of kind 0x1000, 548 bytes [VERIFIED: code FUN_1000ea180
/// (wearing), FUN_1000e9350 (assembly), FUN_100207740 (materials); data: all 388 garments of objdb.rdb]:
/// <list type="bullet">
/// <item>+0x00 char[16] — the model, an entry of Characters.rpk;</item>
/// <item>+0x10 u64[20] — by body part (1…18): the pieces it has there, a byte of bits for each of 8 layers from the
/// skin outwards;</item>
/// <item>+0xb0 u64[20] — by body part: what it covers, a byte for each layer: things and skin under that layer lose the
/// pieces of these bits; 0x80 — the part itself, 0x40 — its other half;</item>
/// <item>+0x150 u32[20] — how much of the part it protects, %;</item>
/// <item>+0x1a0… — the numbers of <see cref="ItemStats"/>; +0x1ac u32 — the seed of the pattern's place;</item>
/// <item>+0x1b0 — quality, wear, dirt, (?); +0x1b4 — 8 material layers of 12 bytes: {used, mask digit, class, ?;
/// material (0 — the class's first); ?; …; colour; …}.</item>
/// </list>
/// </summary>
public sealed record Apparel(string Model, ulong[] Pieces, ulong[] Covers, byte Quality, byte Wear, byte Dirt, uint Seed,
    IReadOnlyList<ApparelLayer> Layers)
{
    public const int BodyParts = 18, LayerCount = 8;
    public const int ModelAt = 0, PiecesAt = 0x10, CoversAt = 0xB0, SeedAt = 0x1AC, QualityAt = 0x1B0, MaterialsAt = 0x1B4, MaterialSize = 12;
    public const string Package = "Characters.rpk", Pictures = "Apparel.rpk";

    /// <summary>The model file; the game's names are not case-sensitive.</summary>
    public AssetPath ModelPath => new(Package, Model.ToLowerInvariant());

    /// <summary>The outermost layer it has a piece on: things are put on in this order.</summary>
    public int Layer
    {
        get
        {
            int layer = 0;
            foreach (ulong p in Pieces)
                for (int i = LayerCount - 1; i > layer; i--)
                    if ((p >> (8 * i) & 0xFF) != 0)
                    {
                        layer = i;
                        break;
                    }
            return layer;
        }
    }

    /// <summary>How the game's shaders get wear and dirt (FUN_100207740): 0 — new, 1 — worn out.</summary>
    public float Damage => 2f / (2f - Wear / 255f) - 1f;
    public float DirtAmount => (Dirt / 255f * (Dirt / 255f) + Dirt / 255f) * 0.5f;
    public float QualityAmount => Quality / 255f;

    /// <summary>
    /// Where the patterns of the materials start: four draws of the game's generator from <see cref="Seed"/>, in steps
    /// of 1/512 — x, y for the material's own picture and for the wear and dirt pictures.
    /// </summary>
    public (Vector2 Material, Vector2 Damage) Offsets
    {
        get
        {
            uint s = Seed;
            float Draw()
            {
                s = unchecked(s * 0x8088405u + 1);
                return (float)(MathF.Round((float)(s * 2.3283064365386963E-10) * 512f) * 0.001953125 - 0.5);
            }
            var a = new Vector2(Draw(), 0);
            a.Y = Draw();
            var b = new Vector2(Draw(), 0);
            b.Y = Draw();
            return (a, b);
        }
    }

    /// <summary>
    /// How the thing a creature's record names (<see cref="CharacterRecord.Worn"/>) is worn: a template of objdb.rdb or
    /// of the level, as the game has it once the level is loaded (<see cref="LoadedPart"/>): the model and what it covers —
    /// the source's, the dyes and the state — the level's own. Null — not found or not clothing.
    /// </summary>
    public static Apparel? Of(uint reference, RdbDatabase? level, RdbDatabase objects) =>
        Read(LoadedPart.Of(reference, RdbPart.Apparel, level, objects));

    /// <summary>The part 0x1000 of an item's record; null when it is not 548 bytes or names no model.</summary>
    public static Apparel? Read(byte[]? part)
    {
        if (part == null || part.Length < ItemStats.ApparelPartSize)
            return null;
        int z = Array.IndexOf(part, (byte)0, ModelAt, 16);
        var model = Encoding.Latin1.GetString(part, ModelAt, z < 0 ? 16 : z - ModelAt);
        if (model.Length == 0)
            return null;
        var pieces = new ulong[BodyParts + 1];
        var covers = new ulong[BodyParts + 1];
        for (int p = 1; p <= BodyParts; p++)
        {
            pieces[p] = BinaryPrimitives.ReadUInt64LittleEndian(part.AsSpan(PiecesAt + 8 * (p - 1)));
            covers[p] = BinaryPrimitives.ReadUInt64LittleEndian(part.AsSpan(CoversAt + 8 * (p - 1)));
        }
        var layers = new List<ApparelLayer>();
        for (int k = 0; k < LayerCount; k++)
        {
            var m = part.AsSpan(MaterialsAt + MaterialSize * k, MaterialSize);
            if (m[1] == 0)
                continue;
            int material = m[4] != 0 ? m[4] : ProcMaterials.FirstOfClass(m[2]);
            layers.Add(new ApparelLayer(m[1], m[2], material, m[8], m[4] != 0));
        }
        return new Apparel(model, pieces, covers, part[QualityAt], part[QualityAt + 1], part[QualityAt + 2],
            BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(SeedAt)), layers);
    }

    public bool Equals(Apparel? o) => o != null && Model == o.Model && Pieces.AsSpan().SequenceEqual(o.Pieces) && Covers.AsSpan().SequenceEqual(o.Covers) &&
                                      (Quality, Wear, Dirt, Seed) == (o.Quality, o.Wear, o.Dirt, o.Seed) && Layers.SequenceEqual(o.Layers);

    public override int GetHashCode() => HashCode.Combine(Model, Seed, Quality, Wear, Dirt, Layers.Count);
}

/// <summary>
/// The game's dyes: 32 hues by 8 shades (the low three bits, 7 — the darkest and fullest) [VERIFIED: code FUN_1001f1820,
/// table at 0x1002e9b70: hue, saturation, brightness at shade 7 and how much the shades add].
/// </summary>
public static class Dyes
{
    public const int Count = 256;

    private static readonly float[] Table =
    [
        0f, 0f, 0f, 1f, 0.0314f, 0.2745f, 0.2f, 0.8f, 0.9804f, 0.8235f, 0.2f, 0.8f, 0.9961f, 0.6784f, 0.2f, 0.8f,
        0f, 1f, 0.2f, 0.8f, 0.0353f, 0.6784f, 0.2f, 0.8f, 0.0584f, 0.4725f, 0.2f, 0.8f, 0.0706f, 0.6314f, 0.2f, 0.8f,
        0.0824f, 1f, 0.2f, 0.8f, 0.098f, 0.6667f, 0.2f, 0.8f, 0.1059f, 0.8157f, 0.2f, 0.8f, 0.1137f, 0.3882f, 0.2f, 0.8f,
        0.129f, 1f, 0.2f, 0.8f, 0.1373f, 0.5059f, 0.2f, 0.8f, 0.149f, 1f, 0.2f, 0.8f, 0.1725f, 0.7451f, 0.2f, 0.8f,
        0.2275f, 0.4588f, 0.2f, 0.7f, 0.2714f, 0.5676f, 0.2f, 0.6f, 0.3765f, 0.6235f, 0.2f, 0.6f, 0.4118f, 0.8f, 0.2f, 0.5f,
        0.4706f, 0.7f, 0.2f, 0.6f, 0.5237f, 0.7f, 0.2f, 0.6f, 0.5725f, 1f, 0.2f, 0.8f, 0.5804f, 0.7843f, 0.2f, 0.8f,
        0.6f, 0.5098f, 0.2f, 0.8f, 0.6235f, 0.9f, 0.2f, 0.8f, 0.6418f, 0.8667f, 0.2f, 0.8f, 0.6902f, 0.4745f, 0.2f, 0.8f,
        0.7412f, 0.8f, 0.2f, 0.6f, 0.8039f, 0.4863f, 0.2f, 0.6f, 0.8588f, 0.3373f, 0.2f, 0.8f, 0.9373f, 0.7059f, 0.2f, 0.6f,
    ];

    /// <summary>The dye of a number 0…255, sRGB 0…1.</summary>
    public static Vector3 Colour(int number)
    {
        number &= 0xFF;
        int hue = number >> 3, shade = 7 - (number & 7);
        float v = shade * (float)(Table[4 * hue + 3] * 0.13) + Table[4 * hue + 2];
        v = MathF.Min(v, 1f);
        double k = shade * 0.09;
        float s = (float)((1.0 - k * k) * Table[4 * hue + 1]);
        if (v < 0.4)
            s = (float)((v + 0.6) * (v + 0.6) * s);
        return SkinTone.HsvToRgb(Table[4 * hue], s, v);
    }
}
