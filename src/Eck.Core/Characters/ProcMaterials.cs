namespace Eck.Core.Characters;

/// <summary>
/// One of the game's procedural materials (class TProcMaterial): the program of <c>textures.flb</c> for each picture —
/// <c>&lt;name&gt;_d</c> colour, <c>_n</c> normals, <c>_s</c> gloss — and the pictures of Textures.rpk each reads from its
/// units on (colour and gloss — from unit 2, normals — from unit 3).
/// </summary>
public sealed record ProcMaterial(int Id, string Name, string ColourProgram, string GlossProgram, string NormalProgram,
    string[] ColourPictures, string[] GlossPictures, string[] NormalPictures)
{
    /// <summary>The number the program gets as MatCol.w (table 0x1002e8d80).</summary>
    public float Weight { get; init; } = 1f;
}

/// <summary>
/// The 25 materials items are made of and the classes the items name them by [VERIFIED: code — the constructors
/// 0x1001e7850…0x1001eac00 by FUN_1001eaee0, the classes by FUN_1001e6070].
/// </summary>
public static class ProcMaterials
{
    private static readonly string[] ClothWear = ["LeatherDmgA02D", "ClothDmgA01D", "DrtApr01"];
    private static readonly string[] ClothGlossWear = ["LeatherDmgA02D", "DrtApr01"];
    private static readonly string[] SoftNormalWear = ["LeatherDmgA02D", "LeatherDmgA02N"];

    private static ProcMaterial Cloth(int id, string name, string picture, char gloss, string? normal = null, string program = "cloth",
        string? glossProgram = null, string? normalProgram = null) =>
        new(id, name, program + "_d", (glossProgram ?? program) + "_s", (normalProgram ?? program) + "_n",
            [picture + "d", .. ClothWear], [picture + gloss, .. ClothGlossWear], [normal ?? picture + "n", .. SoftNormalWear]);

    private static ProcMaterial Leather(int id, string name, string picture, string program) =>
        new(id, name, program + "_d", program + "_s", program + "_n",
            [picture + "d", "LeatherDmgA02D", "DrtApr01"], [picture + "g", "LeatherDmgA02D", "DrtApr01"], [picture + "n", .. SoftNormalWear]);

    private static ProcMaterial Steel(int id, string name, string program, string basic, string rough, string roughNormal, string rust,
        string rustNormal, string rustGloss, string? dirt = null) =>
        new(id, name, program + "_d", program + "_s", program + "_n",
            dirt == null ? [basic, rough, rust, "MtlScufA01", rustGloss] : [basic, rough, rust, "MtlScufA01", rustGloss, dirt],
            [basic, rough, "MtlScufA01", rustGloss, "ScuffsGnrA01"],
            [roughNormal, rustNormal, "MtlScufA01", rustGloss, "MtlScufA01N"]);

    private static ProcMaterial Copper(int id, string name, string program, string normalProgram, string stain) =>
        new(id, name, program + "_d", program + "_s", normalProgram + "_n",
            ["MtlStlBas01D", "MtlImpure01D", "MtlRustC01D", "MtlScufA01", "MtlRustA01G", stain],
            ["MtlRustC01D", "MtlImpure01D", "MtlScufA01", "ScuffsGnrA01", stain],
            ["MtlImpure02N", "MtlRustA03N", "MtlScufA01", "MtlRustA01G", "MtlScufA01N"]);

    private static ProcMaterial Wood(int id, string name, string program, string picture, string? mask = null) =>
        new(id, name, program + "_d", program + "_s", program + "_n",
            mask == null ? [picture + "D", "MtlScufA01", "MtlDirtA01D"] : [picture + "D", "MtlScufA01", "MtlDirtA01D", mask],
            [picture + "G", "MtlScufA01", "MtlDirtA01D"], [picture + "N", "MtlDirtA01D", "MtlScufA01N"]);

    /// <summary>The materials by their number, 1…25.</summary>
    public static IReadOnlyDictionary<int, ProcMaterial> All { get; } = new[]
    {
        Cloth(1, "ткань грубая", "ClothRghA03", 's'),
        Cloth(2, "ткань тонкая", "ClothFinA01", 'g'),
        Cloth(3, "шёлк", "ClothFinA01", 'g', glossProgram: "silk"),
        Cloth(4, "бархат", "ClothFinA01", 'g', "ClothVlvA01n", "velvet") with { Weight = 0.8f },
        Cloth(5, "стёганая ткань 1", "ClthP01", 's', normalProgram: "clothp"),
        Cloth(6, "стёганая ткань 2", "ClthP02", 's', normalProgram: "clothp"),
        Leather(7, "кожа тёмная", "LeatherA02", "leather"),
        Leather(8, "кожа", "LeatherA01", "leather"),
        Leather(9, "замша", "SuedeA01", "suede"),
        Leather(10, "замша", "SuedeA01", "suede"),
        new(11, "кольчуга", "steelchn_d", "steelchn_s", "steelchn_n",
            ["MailStlA01D", "MtlDirtA01D", "MtlRustA02D", "MtlScufA01", "MtlRustA01G"],
            ["MailStlA01D", "MailStlA01O", "MtlScufA01", "MtlRustA01G", "ScuffsGnrA01"],
            ["MailStlA01N", "MtlIrnRst01N", "MtlScufA01", "MtlRustA01G", "MtlScufA01N"]),
        Steel(12, "сталь", "steel", "MtlStlBas01D", "MtlImpure01D", "MtlImpure02N", "MtlRustA03D", "MtlRustA03N", "MtlRustA01G") with { Weight = 0.75f },
        Steel(13, "сталь доспеха", "steelplt", "MtlStlBas01D", "MtlImpure01D", "MtlImpure02N", "MtlRustA03D", "MtlRustA04N", "MtlRustA04G"),
        Steel(14, "сталь крашеная", "steelpnt", "MtlStlBas01D", "MtlImpure01D", "MtlImpure02N", "MtlRustA03D", "MtlRustA03N", "MtlRustA01G", "MtlDirtA01D"),
        Steel(15, "сталь доспеха", "steelplt", "MtlStlBas01D", "MtlImpure01D", "MtlImpure02N", "MtlRustA03D", "MtlRustA04N", "MtlRustA04G"),
        Steel(16, "сталь клинка", "steelbld", "MtlStlBld01D", "MtlRough01D", "MtlRough01N", "MtlRustA02D", "MtlRustA03N", "MtlRustA01G"),
        Wood(17, "дерево гладкое", "wood", "WoodFineA01"),
        Wood(18, "дерево грубое", "wood", "WodHft01"),
        Steel(19, "железо", "steel", "MtlStlBas01D", "MtlImpure01D", "MtlImpure02N", "MtlRustA03D", "MtlRustA03N", "MtlRustA01G"),
        Copper(20, "медный сплав", "copperalloy", "copperalloy", "Verdigris01D"),
        Copper(21, "медь матовая", "coppersatin", "copperalloy", "Verdigris01D") with { Weight = 0.5f },
        Leather(22, "обмотка рукояти", "GripLtrA02", "leather") with { Weight = 0.5f },
        Copper(23, "камень", "gemstone", "gemstone", "DirtBrownA01") with { Weight = 0.5f },
        Copper(24, "смола", "resin", "resin", "DirtBrownA01") with { Weight = 0.5f },
        Wood(25, "доски крашеные", "plankpaint", "WodPlnkP01", "PaintMskA01") with { Weight = 0.5f },
    }.ToDictionary(m => m.Id);

    private static readonly int[] FirstByClass = [0, 1, 5, 1, 7, 1, 1, 13, 1, 5, 7, 11, 13, 13, 20, 23];

    /// <summary>The material of a class when the item names none; 0 — no such class.</summary>
    public static int FirstOfClass(int cls) => cls >= 0 && cls < FirstByClass.Length ? FirstByClass[cls] : 0;
}
