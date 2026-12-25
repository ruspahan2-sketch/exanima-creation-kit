using System.Buffers.Binary;
using Eck.Core.Characters;

namespace Eck.Core.Items;

/// <summary>
/// Changing how a thing looks (spec §7.3, §7.4; 0.9.47): the pieces, materials and dyes of an assembled weapon, the
/// materials and dyes of a garment, the state of both. A change is written into the thing's part of a level template so
/// that the game takes it as it is and draws nothing by chance: the choice is marked as stored, the spread of the state is
/// none, every dye is a named one [VERIFIED: code FUN_10020d470, FUN_1001ee7b0, FUN_1001ee890; not yet seen in the game].
/// </summary>
public static class ThingLook
{
    private const uint Stored = 0x10000000, StoredOld = 0x20000000;
    private const int MaterialsAt = 0x10, NumbersAt = 0x30, NumbersEnd = 0x40, PiecesAt = 0x50, SlotsMax = 16;
    /// <summary>Groups of materials a stored weapon has room for; further ones keep what the recipe gives.</summary>
    public const int GroupsMax = 4;
    private const byte Named = 5;

    // ---------------------------------------------------------------- weapons

    /// <summary>
    /// The part 0x4000 with its look written out: the seeds, pieces, materials and state the weapon is shown with. One
    /// that has them already stays as it is.
    /// </summary>
    public static byte[] Fixed(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint example)
    {
        var p = part.ToArray();
        if (p.Length < Forge.PartSize)
            throw new ArgumentException("У вещи нет части оружия");
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(p);
        if ((flags & (Stored | StoredOld)) != 0 && !Forge.DrawnAnew(p))
            return p;
        var look = Forge.Look(recipe, part, example);
        BinaryPrimitives.WriteUInt32LittleEndian(p, flags & ~StoredOld | Stored);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), look.FirstSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), look.PatternSeed);
        State(p, 12, look.Quality, look.Wear, look.Dirt);
        for (int k = 0; k < Math.Min(recipe.Groups.Count, GroupsMax); k++)
        {
            var m = look.Materials[k];
            int gloss = Math.Clamp((int)MathF.Round(m.Gloss * 16) - 1, 0, 15);
            WriteMaterial(p, k, m.Material, m.Colour, gloss);
        }
        for (int i = 0; i < SlotsMax && PiecesAt + i < p.Length; i++)
            p[PiecesAt + i] = i < look.Choices.Length ? (byte)look.Choices[i] : (byte)0;
        return p;
    }

    /// <summary>Another piece in a slot (from 1; 0 — the slot stays empty).</summary>
    public static byte[] WithPiece(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint example, int slot, int piece)
    {
        if (slot < 0 || slot >= Math.Min(recipe.Parts.Count, SlotsMax) || piece < 0 || piece > recipe.Parts[slot].Variants.Count)
            throw new ArgumentOutOfRangeException(nameof(piece));
        var p = Fixed(recipe, part, example);
        p[PiecesAt + slot] = (byte)piece;
        // a piece may leave no room for others (a full blade — for a fuller), and may go only with a piece of another slot
        var chosen = Enumerable.Range(0, recipe.Parts.Count).Select(i => i < SlotsMax ? p[PiecesAt + i] : 0).ToArray();
        if (piece > 0)
            for (int i = 0; i < chosen.Length; i++)
                if (i != slot && (recipe.Parts[slot].Variants[piece - 1].Excludes >> i & 1) != 0 && i < SlotsMax)
                    p[PiecesAt + i] = 0;
        return p;
    }

    /// <summary>Another material or dye of a group; null — it stays as it is.</summary>
    public static byte[] WithMaterial(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint example, int group, int? material, int? colour)
    {
        if (group < 0 || group >= Math.Min(recipe.Groups.Count, GroupsMax))
            throw new ArgumentOutOfRangeException(nameof(group));
        var p = Fixed(recipe, part, example);
        int at = MaterialsAt + 8 * group;
        WriteMaterial(p, group, material ?? p[at], colour ?? p[at + 4], p[at + 3] & 0xF);
        return p;
    }

    /// <summary>Another weapon of the same recipe, as the game would draw it from a seed; the state stays.</summary>
    public static byte[] Drawn(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint seed)
    {
        var p = part.ToArray();
        if (p.Length < Forge.PartSize)
            throw new ArgumentException("У вещи нет части оружия");
        var state = Forge.Look(recipe, part, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(p, BinaryPrimitives.ReadUInt32LittleEndian(p) & ~(Stored | StoredOld));
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), seed == 0 ? 1 : seed);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), seed == 0 ? 1 : seed);
        State(p, 12, state.Quality, state.Wear, state.Dirt);
        return Fixed(recipe, p, seed);
    }

    /// <summary>The weapon's state, 0…1 each.</summary>
    public static byte[] WithWeaponState(FactoryRecipe? recipe, ReadOnlySpan<byte> part, uint example, float quality, float wear, float dirt)
    {
        var p = recipe != null ? Fixed(recipe, part, example) : part.ToArray();
        State(p, 12, quality, wear, dirt);
        return p;
    }

    /// <summary>
    /// The numbers of the tooltip (+0x30…+0x3f) after a change of the look: the game reckons them again from the source's
    /// when the level loads (FUN_100101d90), the kit writes the same ones so that the file agrees with itself.
    /// </summary>
    public static byte[] WithNumbers(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint example, ReadOnlySpan<byte> source)
    {
        var p = part.ToArray();
        if (source.Length >= NumbersEnd)
            source[NumbersAt..NumbersEnd].CopyTo(p.AsSpan(NumbersAt));
        return Forge.Numbers(recipe, Forge.Look(recipe, p, example), p);
    }

    private static void WriteMaterial(byte[] p, int group, int material, int colour, int gloss)
    {
        int at = MaterialsAt + 8 * group;
        p[at] = (byte)material;
        p[at + 3] = (byte)(gloss << 4 | gloss);
        p[at + 4] = (byte)colour;
        p[at + 7] = Named;
    }

    // ---------------------------------------------------------------- garments

    /// <summary>
    /// A layer of a garment made of another material or dyed anew (its number among the eight of the part; null — as it
    /// is). Layers the game keeps alike (flags 1 and 2: the same cloth in two places) go on their own from then on.
    /// </summary>
    public static byte[] WithLayer(ReadOnlySpan<byte> part, int layer, int? material, int? colour)
    {
        if (part.Length < ItemStats.ApparelPartSize || layer is < 0 or >= Apparel.LayerCount)
            throw new ArgumentOutOfRangeException(nameof(layer));
        var p = part.ToArray();
        var m = p.AsSpan(Apparel.MaterialsAt + Apparel.MaterialSize * layer, Apparel.MaterialSize);
        if (m[1] == 0)
            throw new ArgumentException($"У вещи нет слоя {layer + 1}");
        if (material is { } other)
        {
            m[4] = (byte)other;
            m[0] = 0;
        }
        else if (m[4] == 0)
        {
            m[4] = (byte)ProcMaterials.FirstOfClass(m[2]);
        }
        if (colour is { } dye)
            m[8] = (byte)dye;
        m[11] = Named;
        return p;
    }

    /// <summary>The garment's state, 0…1 each.</summary>
    public static byte[] WithGarmentState(ReadOnlySpan<byte> part, float quality, float wear, float dirt)
    {
        var p = part.ToArray();
        State(p, Apparel.QualityAt, quality, wear, dirt);
        return p;
    }

    // ---------------------------------------------------------------- an own item (0.9.49)

    /// <summary>The look of a weapon's part put into another: the mark that it is stored, seeds, state, materials and pieces; the numbers stay.</summary>
    public static void TakeWeapon(ReadOnlySpan<byte> look, Span<byte> part)
    {
        const uint marks = 0xF0000000;
        BinaryPrimitives.WriteUInt32LittleEndian(part, BinaryPrimitives.ReadUInt32LittleEndian(part) & ~marks | BinaryPrimitives.ReadUInt32LittleEndian(look) & marks);
        look[4..NumbersAt].CopyTo(part[4..]);
        look.Slice(PiecesAt, SlotsMax).CopyTo(part[PiecesAt..]);
    }

    /// <summary>The look of a garment's part put into another: the seed, state and layers; protection, cut and places on the body stay.</summary>
    public static void TakeGarment(ReadOnlySpan<byte> look, Span<byte> part) => look[Apparel.SeedAt..].CopyTo(part[Apparel.SeedAt..]);

    private static void State(byte[] p, int at, float quality, float wear, float dirt)
    {
        static byte Byte(float x) => (byte)MathF.Round(Math.Clamp(x, 0f, 1f) * 255f);
        (p[at], p[at + 1], p[at + 2], p[at + 3]) = (Byte(quality), Byte(wear), Byte(dirt), 0);
    }
}
