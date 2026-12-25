using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// The hair and beard of a character record (0.9.45) [VERIFIED: code FUN_1000ebae0 (model), FUN_1000eaba0 (material),
/// FUN_100291e00 (colour), FUN_1000ec3e0 (beard); data: the 12 entries of CharExt.rpk and the records of the levels]:
/// <list type="bullet">
/// <item>+0x40 of the game's object (file 60): the style, a 1-based number of an entry of <c>CharExt.rpk</c>, 0 — none;</item>
/// <item>+0x44…0x46 (file 64…66): three bytes — the hue (along three brown shades and back), how light, how grey;</item>
/// <item>+0x54 (file 92): bit 0x10000 — curly (texture HarHPC1 instead of HarHPS1), bits 0xF00000 — the beard, a
/// number of <c>bearda01…06</c>, men only.</item>
/// </list>
/// </summary>
public sealed record HairLook(int Style, bool Curly, byte Hue, byte Light, byte Grey, int Beard)
{
    public const int StyleAt = 60, HueAt = 64, LightAt = 65, GreyAt = 66, FlagsAt = 92;
    public const uint CurlyBit = 0x10000, BeardMask = 0xF00000;
    public const int BeardShift = 20;
    /// <summary>The beard pictures of the game.</summary>
    public const int Beards = 6;
    /// <summary>The body part hair sits on: its models are in the head's own frame.</summary>
    public const int HeadBone = 10;
    public const string Package = "CharExt.rpk";

    public static HairLook None { get; } = new(0, false, 0, 128, 0, 0);

    /// <summary>The hair of a record; null when it is not a character record.</summary>
    public static HairLook? Read(byte[] r)
    {
        if (r.Length < 140 || !CharacterRecord.IsValid(r))
            return null;
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(FlagsAt));
        uint style = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(StyleAt));
        return new HairLook(style > 1000 ? 0 : (int)style, (flags & CurlyBit) != 0, r[HueAt], r[LightAt], r[GreyAt],
            (int)((flags & BeardMask) >> BeardShift));
    }

    /// <summary>A copy of the record with this hair.</summary>
    public byte[] Write(byte[] record)
    {
        if (Read(record) == null)
            throw new InvalidDataException("Запись существа не разбирается: причёску менять нельзя");
        if (Style < 0)
            throw new ArgumentOutOfRangeException(null, "Номер причёски не бывает меньше нуля");
        if (Beard is < 0 or > Beards)
            throw new ArgumentOutOfRangeException(null, $"Борода — от 0 (нет) до {Beards}");
        var r = (byte[])record.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(StyleAt), (uint)Style);
        r[HueAt] = Hue;
        r[LightAt] = Light;
        r[GreyAt] = Grey;
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(FlagsAt)) & ~(CurlyBit | BeardMask);
        flags |= (Curly ? CurlyBit : 0) | ((uint)Beard << BeardShift);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(FlagsAt), flags);
        return r;
    }

    /// <summary>The hair models of the game in their order: the record's style is the number in this list, from 1.</summary>
    public static IReadOnlyList<string> Styles(GameData game)
    {
        try
        {
            return game.Package(Package).Entries.Select(e => e.Name).ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or FileNotFoundException)
        {
            return [];
        }
    }

    /// <summary>The model of this style, null — no hair (0 or a number the game's package does not have).</summary>
    public AssetPath? Model(GameData game) =>
        Styles(game) is var s && Style >= 1 && Style <= s.Count ? new AssetPath(Package, s[Style - 1]) : null;

    /// <summary>A part of a hair model made for wearing a helmet: its name starts with "?".</summary>
    public static bool UnderHelmet(string nodeName) => nodeName.StartsWith('?');

    // ---------------------------------------------------------------- the material the game makes for the hair

    // 0x1002f123c: the shades the hue runs along (sRGB)
    private static readonly Vector3[] Shades =
        new[] { (0xA4, 0x62, 0x30), (0xAA, 0x82, 0x52), (0x98, 0x4B, 0x36), (0xA4, 0x62, 0x30), (0x80, 0x80, 0x80) }
            .Select(c => SkinTone.Linear(new Vector3(c.Item1, c.Item2, c.Item3) / 255f)).ToArray();

    /// <summary>The colours of the hair, sRGB: what it scatters and its second highlight. <paramref name="decay"/> — the body's rot, 0…1.</summary>
    public (Vector3 Diffuse, Vector3 Specular) Colours(float decay = 0)
    {
        float light = (1 - 0.4f * decay) * (1 - (1 - 0.6f * decay) * (1 - Light / 255f));
        float grey = 1 - (1 - 0.6f * decay) * (1 - Grey / 255f);
        var (diffuse, specular) = Colour(Hue / 255f, light, grey);
        return (diffuse, Curly ? specular : specular * 1.3f);
    }

    /// <summary>FUN_100291e00: hue, lightness, greyness 0…1 → the two colours.</summary>
    public static (Vector3 Diffuse, Vector3 Specular) Colour(float hue, float light, float grey)
    {
        float f = Math.Clamp(hue, 0, 1) * 3;
        int i = Math.Min((int)f, 3);
        var c = Vector3.Lerp(Shades[i], Shades[i + 1], f - i);
        float q = light + 0.1f;
        float luma = c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f;
        c = Vector3.Lerp(c, new Vector3(luma), q * q * 0.1f);
        var d = c * (0.75f * (q + 0.1f) * 0.6f);
        d = Vector3.Lerp(d, new Vector3(0.75f * q * 0.3f), grey * 0.8f + 0.2f);
        var diffuse = SkinTone.Encode(d * ((q * 0.4f + 0.3f) * 2));
        var hsv = RgbToHsv(SkinTone.Encode(d));
        hsv.Y *= 1.5f;
        hsv.Z = (q * 0.9f + 0.3f - grey * 0.1f) * 0.8f;
        return (diffuse, SkinTone.Encode(SkinTone.HsvToRgb(hsv.X, hsv.Y, hsv.Z)));
    }

    /// <summary>The colour the beard is painted with: half the hair's, half grey (FUN_1000ec3e0; the rot does not count here).</summary>
    public Vector3 BeardColour => Vector3.Lerp(Colour(Hue / 255f, Light / 255f, Grey / 255f).Diffuse, new Vector3(0.3f), 0.5f);

    /// <summary>The material's gloss: 0.9 for the living, 0.5 on a rotten body.</summary>
    public static float Gloss(float decay) => 0.9f - 0.4f * decay;

    /// <summary>How much of a strand's texture is still seen: alpha = (texture − 1 + this) / this; 1 — all of it, less on a rotten body.</summary>
    public static float Thickness(float decay)
    {
        float d = 1 - 0.65f * decay;
        return d * d;
    }

    /// <summary>The colour, normal and gloss textures of straight or curly hair (Textures.rpk).</summary>
    public static (string Colour, string Normal, string Gloss) Textures(bool curly) =>
        curly ? ("HarHPC1D.rfi", "HarHPC1N.rfi", "HarHPC1G.rfi") : ("HarHPS1D.rfi", "HarHPS1N.rfi", "HarHPS1G.rfi");

    /// <summary>The picture of a beard, 1…6 (Resource.rpk): its alpha is the hair's thickness on the chin.</summary>
    public static AssetPath BeardPicture(int beard) => new("Resource.rpk", $"bearda0{beard}d.rfi");

    // FUN_100269fb0
    private static Vector3 RgbToHsv(Vector3 c)
    {
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z)), min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        if (max <= 0 || max <= min)
            return new Vector3(0, 0, max);
        float k = 1 / (max - min);
        float r = (c.X - min) * k, g = (c.Y - min) * k, b = (c.Z - min) * k;
        float h = max == c.X ? (g - b) / 6 : max == c.Y ? (b - r) / 6 + 1 / 3f : (r - g) / 6 + 2 / 3f;
        return new Vector3(h < 0 ? h + 1 : h, 1 - min / max, max);
    }
}
