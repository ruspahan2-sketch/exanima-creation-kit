using System.Text.Json;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>
/// Mods of the kit's own (the user's points 85, 91): each is a wish of its module and nothing more, a small file that goes beside any other mod or alone. It changes nothing of the game's, so it is switched in the menu
/// «Моды» of the game at once, and players with it and without it play together. Till 0.9.78 the game together and the places for saves were a part of every copy, and nobody found them among the mods.
/// </summary>
public static class KitMods
{
    /// <summary>The views from behind the shoulder and out of the eyes: the name the module knows the wish by (<c>eck_play.c</c>).</summary>
    public const string Views = "views";
    public const string ViewsId = "eck.views";
    /// <summary>«СЕТЕВАЯ ИГРА» in the first menu of the game (<c>eck_net.c</c>, <c>eck_menu.c</c>).</summary>
    public const string Network = "network";
    public const string NetworkId = "eck.network";
    /// <summary>«СОХРАНИТЬ» and «ЗАГРУЗИТЬ» in the menus of the game (<c>eck_slots.c</c>).</summary>
    public const string Saves = "saves";
    public const string SavesId = "eck.saves";

    /// <summary>Those there are.</summary>
    public static IReadOnlyList<string> All { get; } = [Network, Saves, Views];

    /// <summary>Those a copy gets unless its player does not want them: every copy had them till 0.9.78.</summary>
    public static IReadOnlyList<string> Usual { get; } = [Network, Saves];

    public static ModManifest Manifest(string feature) => feature switch
    {
        Views => new ModManifest
        {
            Format = ModManifest.FeatureFormat, Feature = Views, Id = ViewsId, Name = "Виды из-за плеча и из глаз", NameEn = "Over-the-shoulder and first-person views", Author = "Exanima Creation Kit", Version = "1.0",
            Description = "Клавиша G в игре — по кругу: обычный вид, из-за плеча, из глаз. То же — в меню игры (Esc). Средняя кнопка мыши — курсор. Под открытым небом видно на 300 метров.\r\n" +
                          "The key G switches the view: the game's own, over the shoulder, first person. So does the menu of the game (Esc). The middle mouse button brings the pointer. Under the open sky you can see 300 metres.",
            BuiltUtc = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc),
            Game = new ModGameInfo { Version = "V 0.9.5.2g" },
        },
        Network => new ModManifest
        {
            Format = ModManifest.FeatureFormat, Feature = Network, Id = NetworkId, Name = "Сетевая игра", NameEn = "Multiplayer", Author = "Exanima Creation Kit", Version = "1.0",
            Description = "«Сетевая игра» в главном меню: создать игру или войти к другу по адресу, до четырёх игроков, дома или через интернет. Мод нужен каждому, кто играет вместе; остальные моды у всех — одинаковые.\n" +
                          "\"Multiplayer\" in the main menu: host a game or join a friend by address, up to four players, at home or over the internet. Everybody who plays needs this mod; the other mods have to be the same for all.",
            BuiltUtc = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc),
            Game = new ModGameInfo { Version = "V 0.9.5.2g" },
        },
        Saves => new ModManifest
        {
            Format = ModManifest.FeatureFormat, Feature = Saves, Id = SavesId, Name = "Сохранение и загрузка", NameEn = "Saving and loading", Author = "Exanima Creation Kit", Version = "1.0",
            Description = "«Сохранить» и «Загрузить» в меню игры: десять мест с картинкой, уровнем и временем. Перед загрузкой то, что было, откладывается само. Сохранения остаются, и когда мод выключен.\n" +
                          "\"Save\" and \"Load\" in the menu of the game: ten slots with a picture, the level and the time. The game you were in is set aside before loading. The saves stay when the mod is off.",
            BuiltUtc = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc),
            Game = new ModGameInfo { Version = "V 0.9.5.2g" },
        },
        _ => throw new ArgumentException($"Мода комплекта «{feature}» нет"),
    };

    /// <summary>What this one is, a line for people.</summary>
    public static string About(string feature) => feature switch
    {
        Views => "Виды из-за плеча и из глаз: клавиша G и меню игры; включается и выключается в меню «Моды»",
        Network => "Сетевая игра: до четырёх игроков, из главного меню; включается и выключается в меню «Моды»",
        Saves => "Сохранение и загрузка: десять мест в меню игры; включается и выключается в меню «Моды»",
        _ => feature,
    };

    /// <summary>The same in a few words, beside its button in the installer.</summary>
    public static string Short(string feature) => feature switch
    {
        Views => "клавиша G в игре",
        Network => "до четырёх игроков, из главного меню",
        Saves => "десять мест в меню игры",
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
