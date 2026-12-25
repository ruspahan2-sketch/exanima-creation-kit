using System.Numerics;
using System.Text;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Physics;

/// <summary>A physical material of the game: the code a surface material carries and what the kit calls it.</summary>
/// <param name="Code">Lower-case code (<c>stn</c>, <c>mtl</c> …); "" — none.</param>
/// <param name="Russian">Name for the user; a "?" marks a guess from the abbreviation.</param>
/// <param name="Colour">Colour of its marks in the views (sRGB 0…1).</param>
public sealed record PhysicsMaterialInfo(string Code, string Russian, Vector3 Colour)
{
    public string Title => Code.Length == 0 ? Russian : $"{Russian} ({Code})";
}

/// <summary>
/// Physical materials. A surface material's header holds a 4-character code at +0xac (r4 §8.1, VERIFIED); every code
/// the models use matches, ignoring case, a set of impact sounds in Sound.rpk (<c>stncol01…06</c>, <c>mtlcol01…</c>,
/// <c>glsscol…</c> for <c>GlsS</c>) — so the code picks the impact sound (PARTIALLY VERIFIED: the names match one to
/// one; the code path from the code to the sound was not traced). Whether it also changes friction or bounce — UNKNOWN.
/// </summary>
public static class PhysicsMaterials
{
    /// <summary>Where the code sits in a material's record (<see cref="RfcMaterial.Record"/>).</summary>
    public const int CodeOffset = 0xac;
    public const int CodeLength = 4;

    public static readonly IReadOnlyList<PhysicsMaterialInfo> All =
    [
        new("", "нет", new Vector3(0.55f, 0.55f, 0.55f)),
        new("stn", "камень", new Vector3(0.72f, 0.70f, 0.62f)),
        new("wod", "дерево", new Vector3(0.80f, 0.55f, 0.28f)),
        new("wdl", "дерево лёгкое?", new Vector3(0.95f, 0.78f, 0.45f)),
        new("wkr", "плетёнка", new Vector3(0.85f, 0.75f, 0.35f)),
        new("mtl", "металл", new Vector3(0.45f, 0.75f, 1.00f)),
        new("mtlm", "металл массивный?", new Vector3(0.25f, 0.50f, 0.95f)),
        new("mth", "металл полый?", new Vector3(0.55f, 0.90f, 0.95f)),
        new("mtc", "металл, цепь?", new Vector3(0.65f, 0.65f, 1.00f)),
        new("mtv", "металл (mtv)", new Vector3(0.40f, 0.60f, 0.80f)),
        new("clt", "ткань", new Vector3(0.95f, 0.45f, 0.75f)),
        new("cer", "керамика", new Vector3(0.95f, 0.50f, 0.35f)),
        new("gls", "стекло", new Vector3(0.55f, 1.00f, 0.85f)),
        new("glss", "стекло тонкое?", new Vector3(0.70f, 1.00f, 0.95f)),
        new("glst", "стекло толстое?", new Vector3(0.35f, 0.85f, 0.70f)),
        new("wax", "воск", new Vector3(1.00f, 0.95f, 0.60f)),
        new("fls", "плоть", new Vector3(1.00f, 0.35f, 0.35f)),
        new("bdy", "тело", new Vector3(0.90f, 0.25f, 0.45f)),
        new("app", "снаряжение?", new Vector3(0.75f, 0.55f, 0.95f)),
    ];

    /// <summary>The material of a code (any case); unknown codes get a grey entry of their own.</summary>
    public static PhysicsMaterialInfo Of(string? code)
    {
        var c = Normalize(code);
        return All.FirstOrDefault(m => m.Code == c) ?? new PhysicsMaterialInfo(c, "неизвестный", new Vector3(0.6f, 0.6f, 0.6f));
    }

    /// <summary>Lower case, no trailing zeros.</summary>
    public static string Normalize(string? code) => (code ?? "").TrimEnd('\0', ' ').ToLowerInvariant();

    /// <summary>The code a surface material carries, as stored (case kept, zeros cut); "" — none or a short record.</summary>
    public static string CodeOf(RfcMaterial material) =>
        material.Record.Length >= CodeOffset + CodeLength
            ? Encoding.ASCII.GetString(material.Record, CodeOffset, CodeLength).TrimEnd('\0')
            : "";

    /// <summary>The four bytes for a code (ASCII, padded with zeros). Throws for more than four characters or non-letters.</summary>
    public static byte[] Bytes(string code)
    {
        if (code.Length > CodeLength || code.Any(ch => ch is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z')))
            throw new ArgumentException($"Код физического материала «{code}»: до 4 латинских букв");
        var b = new byte[CodeLength];
        Encoding.ASCII.GetBytes(code, 0, code.Length, b, 0);
        return b;
    }

    /// <summary>The sound-file stem of a code (<c>stn</c> → <c>stncol</c>); impact sounds are <c>stem01</c>…</summary>
    public static string SoundStem(string code) => Normalize(code) + "col";
}
