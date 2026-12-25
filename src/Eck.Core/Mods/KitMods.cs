using System.Text.Json;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>
/// Mods of the kit's own (the user's point 85): each is a wish of its module and nothing more, a small file that goes beside any other mod or alone. It changes nothing of the game's, so it is switched in the menu «Моды»
/// of the game at once, and players with it and without it play together.
/// </summary>
public static class KitMods
{
    /// <summary>The views from behind the shoulder and out of the eyes: the name the module knows the wish by (<c>eck_play.c</c>).</summary>
    public const string Views = "views";
    public const string ViewsId = "eck.views";

    /// <summary>Those there are.</summary>
    public static IReadOnlyList<string> All { get; } = [Views];

    public static ModManifest Manifest(string feature) => feature switch
    {
        Views => new ModManifest
        {
            Format = ModManifest.FeatureFormat, Feature = Views, Id = ViewsId, Name = "Виды из-за плеча и из глаз", NameEn = "Views: over the shoulder, out of the eyes", Author = "Exanima Creation Kit", Version = "1.0",
            Description = "Клавиша G в игре — по кругу: обычный вид, из-за плеча, из глаз. То же — в меню игры (Esc). Средняя кнопка мыши — курсор. Под открытым небом видно на 300 метров.\r\n" +
                          "The key G goes round the views: the game's own, over the shoulder, out of the eyes. The same in the menu of the game (Esc). The middle mouse button — the pointer.",
            BuiltUtc = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc),
            Game = new ModGameInfo { Version = "V 0.9.5.2g" },
        },
        _ => throw new ArgumentException($"Мода комплекта «{feature}» нет"),
    };

    /// <summary>What this one is, a line for people.</summary>
    public static string About(string feature) => feature switch
    {
        Views => "Виды из-за плеча и из глаз: клавиша G и меню игры; включается и выключается в меню «Моды»",
        _ => feature,
    };

    public static string FileName(string feature) => ModBuilder.DefaultFileName(new ModInfo(Manifest(feature).Name, Version: Manifest(feature).Version));

    /// <summary>The file of the mod in this folder; one that is there already and is the same stays. Its path.</summary>
    public static string Write(string feature, string folder)
    {
        var path = Path.Combine(folder, FileName(feature));
        var manifest = Manifest(feature);
        if (File.Exists(path))
            try
            {
                if (JsonSerializer.Serialize(ModPackage.Open(path).Manifest, EckJson.Options) == JsonSerializer.Serialize(manifest, EckJson.Options))
                    return path;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // (whatever lies there under this name is not it)
            }
        Directory.CreateDirectory(folder);
        ModBuilder.Pack(path, manifest, []);
        return path;
    }
}
