using Eck.Core.Assets;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels;

/// <summary>Plain names of the paints of the ground and of the sets they belong to (the game's own are «Mat Pvmnt», «UWB6G»).</summary>
public static class GroundNames
{
    private static readonly Dictionary<string, string> Paints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Earthy"] = "Земля", ["StonesEarth"] = "Земля с камнями", ["Grassy"] = "Луг", ["Grass"] = "Трава", ["Grass Mix1"] = "Трава", ["Sandy"] = "Песок", ["Muddy"] = "Сырая грязь", ["River"] = "Русло реки",
        ["Mat Earth"] = "Голая земля", ["Mat Stones"] = "Камни", ["Mat Rock"] = "Скала", ["Mat Pvmnt"] = "Мостовая", ["Mat Pvmnt B"] = "Плитка", ["Mat PvmnB"] = "Плитка", ["Mat Pvmna"] = "Плиты",
        ["Mat Dirt"] = "Грязь", ["Mat Gravel"] = "Гравий", ["Mat FarmLnd"] = "Пашня", ["Mat Frst A"] = "Лесная земля",
    };

    /// <summary>What a paint is; one the kit does not know keeps the game's name.</summary>
    public static string OfPaint(string name) => Paints.TryGetValue(name, out var plain) ? plain : name;

    /// <summary>What the paint does besides its picture, for the hint; empty — nothing.</summary>
    public static string HintOf(FtbPalette palette, string name)
    {
        var brush = palette.Brushes.Find(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var known = new List<string>();
        if (brush is { Input: 1 })
            known.Add("на крутых склонах сама переходит в камень");
        if (Reaches(palette, name, m => m.Plants.Y >= 0.55f, 0))
            known.Add("сама растёт кустиками");
        return string.Join("; ", known);
    }

    private static bool Reaches(FtbPalette palette, string name, Func<FtbMaterial, bool> what, int depth)
    {
        if (depth > 16)
            return false;
        if (palette.Brushes.Find(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } b)
            return Reaches(palette, b.A, what, depth + 1) || Reaches(palette, b.B, what, depth + 1);
        return palette.MaterialIndex(name) is >= 0 and var m && what(palette.Materials[m]);
    }

    /// <summary>What the bed of a pool is painted with: the river of the set, else mud or stones; that of a sea with sand, when the set has any.</summary>
    public static string? BedOf(FtbPalette palette, bool sea = false) =>
        (sea ? new[] { "Seaside", "Sandy", "Mat Sand", "River", "Mat Gravel", "Mat Dirt" } : ["River", "Mat Dirt", "Mat Stones", "StonesEarth", "Mat Earth"]).FirstOrDefault(palette.Knows);

    /// <summary>The sets a new ground can be laid with: the file, its plain name and where the game has it.</summary>
    public static readonly IReadOnlyList<(string File, string Name, string About)> Sets =
    [
        ("UWB6G", "Луга и скалы", "трава с кустиками, скалы, речное русло, мостовая, пашня — самый богатый набор"),
        ("UWA1", "Подземелье", "земля, камни, скала, каменные полы и гравий первых уровней игры"),
        ("UWSwrA1", "Сточные тоннели", "сырая грязь, камни и плиты уровней под городом"),
        ("Seaside", "Берег", "песок, густая трава, скалы, булыжник"),
        ("Desert", "Пустыня", "песок и камни, сухая трава, тёмные скалы"),
    ];

    /// <summary>The sets of the game's own levels that are not offered: near doubles of those above.</summary>
    private static readonly Dictionary<string, string> Others = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GrassLand B"] = "Степь", ["GrsLndC"] = "Степь", ["Vulcanic"] = "Вулкан", ["UWB6"] = "Луга", ["UWB6A"] = "Луга", ["UWB6B"] = "Луга", ["UWB6GC"] = "Луга и скалы",
    };

    /// <summary>The set's plain name; one the kit does not know — the game's own.</summary>
    public static string OfSet(string file) => Sets.FirstOrDefault(s => s.File.Equals(file, StringComparison.OrdinalIgnoreCase)) is { Name: { } name } ? name : Others.GetValueOrDefault(file, file);

    /// <summary>The sets this game has whole: the palette and the pictures of all its paints.</summary>
    public static List<(string File, string Name, string About)> SetsOf(GameData game) => Sets.Where(s =>
        LevelTerrain.LoadPalette(game, StoryStart.Level, s.File) is { } palette &&
        palette.Materials.Where(m => (m.Flags & 0x1000) != 0 && m.Diffuse.Length > 0).All(m => game.FindTextureFile(m.Diffuse) != null)).ToList();
}
