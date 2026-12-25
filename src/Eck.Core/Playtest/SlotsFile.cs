using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Eck.Core.Formats.Rdb;
using Eck.Core.Language;
using Eck.Core.Levels;

namespace Eck.Core.Playtest;

/// <summary>
/// The places for the saves in the menus of a copy's game (the user's point 61): «СОХРАНИТЬ» and «ЗАГРУЗИТЬ». The module (<c>src/Eck.Runtime/eck_slots.c</c>) reads this file beside the exe and keeps the
/// places in <c>Userdata\eck_slots\&lt;whose&gt;</c>: <c>slot03.rsg</c> — a copy of the game's save, <c>.bmp</c> — a picture of where it was, <c>.txt</c> — a few words, <c>.json</c> — whose it is
/// (<see cref="SavesOf"/>, as <see cref="CopySaves"/> has written it for the copy). Whoever plays another project or another scene has other places: none of them is moved or deleted by the kit.
/// </summary>
public static class SlotsFile
{
    /// <summary>What the module reads beside the exe of the copy (Windows-1251: the letters of the game's font).</summary>
    public const string FileName = "eck_slots.txt";
    /// <summary>In the copy's <c>Userdata</c>.</summary>
    public const string Folder = "eck_slots";
    /// <summary>Whose places they are in the whole game with its own menu and in a player's copy with mods.</summary>
    public const string WholeFolder = "game";
    public const int Count = 10;

    /// <summary>
    /// Whose the places of a start are, a name of a folder: the whole game has its own, every try — those of its project and of what stands in the place of the first level. (Where in the open level he
    /// begins does not matter: it is one scene.)
    /// </summary>
    public static string FolderOf(SavesOf? of)
    {
        if (of is not { Whole: false })
            return WholeFolder;
        var place = of.Place is "View" ? "Here" : of.Place;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{of.Project}|{place}|{of.Level?.ToLowerInvariant()}"));
        var name = new string(place.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return $"{(name.Length is > 0 and < 24 ? name : "try")}-{Convert.ToHexString(hash, 0, 4).ToLowerInvariant()}";
    }

    /// <summary>What the levels of the game are called in the places (Russian, English): the game itself never names them.</summary>
    public static IReadOnlyList<(string File, string Russian, string English)> Levels { get; } =
    [
        ("exanima01", "Уровень 1", "Level 1"), ("exanima02", "Уровень 2", "Level 2"), ("exanima03", "Уровень 3", "Level 3"), ("exanimac1", "Уровень C1", "Level C1"),
        ("exanima04", "Уровень 4", "Level 4"), ("exanima05", "Уровень 5", "Level 5"), ("exanima05_sw", "Уровень 5, стоки", "Level 5, the drains"), ("exanima06", "Уровень 6", "Level 6"),
        ("exanima07", "Уровень 7", "Level 7"), ("exanima07_sw", "Уровень 7, стоки", "Level 7, the drains"), ("exanima08", "Уровень 8", "Level 8"), ("exanima67", "Уровень 6-7", "Level 6-7"),
        ("exanima67_c1", "Уровень 6-7, C1", "Level 6-7, C1"), ("exanima11", "Уровень 11", "Level 11"), ("exanima12", "Уровень 12", "Level 12"),
    ];

    /// <summary>What stands in the place of the first level in a try, as the places call it; null — the level itself.</summary>
    private static (string Russian, string English)? First(SavesOf of)
    {
        if (of.Whole)
            return null;
        if (of.Level is { } level)
        {
            var name = Path.GetFileNameWithoutExtension(level);
            return Levels.FirstOrDefault(l => l.File.Equals(name, StringComparison.OrdinalIgnoreCase)) is { File: not null } known ? (known.Russian, known.English) : (name, name);
        }
        return of.Place switch
        {
            "Room" => ("Стартовая комната", "Start room"),
            "Facility" => ("Тестовый уровень", "Test level"),
            "Arena" => ("Арена", "Arena"),
            _ => null,
        };
    }

    /// <summary>Tells one ground of a level from another; the module only compares.</summary>
    public static uint GroundHash(byte[] ground) => GameWords.Crc(ground) is not 0 and var crc ? crc : 1;

    /// <param name="of">What is going to be played (<see cref="CopySaves.Arrange"/>); its grounds go along, so that a place tells when the ground of a level has changed since.</param>
    /// <param name="quick">The keys F5 and F9 of the kit's test copy are there: their save has a place of its own in the window.</param>
    /// <param name="byMod">A player's copy: the items are in its menus while the mod <see cref="Mods.KitMods.Saves"/> is switched on.</param>
    public static byte[] Write(SavesOf of, bool quick, bool byMod = false)
    {
        var t = new StringBuilder("eck-slots 1\n");
        t.Append(CultureInfo.InvariantCulture, $"folder {FolderOf(of)}\nquick {(quick ? 1 : 0)}\n{(byMod ? "mod 1\n" : "")}");
        foreach (var (level, ground) in (of.Grounds ?? []).OrderBy(g => g.Key, StringComparer.Ordinal))
            t.Append(CultureInfo.InvariantCulture, $"ground {level} {GroundHash(ground):X8}\n");
        void Say(string what, string russian, string english) => t.Append($"say {what} {russian}\nen say {what} {english}\n");
        // (the menu's letters are capitals only)
        Say("save", "СОХРАНИТЬ", "SAVE");
        Say("load", "ЗАГРУЗИТЬ", "LOAD");
        Say("titlesave", "Сохранить игру", "Save the game");
        Say("titleload", "Загрузить игру", "Load a game");
        Say("back", "Назад", "Back");
        Say("empty", "пусто", "empty");
        Say("quick", "Быстрое сохранение", "Quick save");
        Say("checkpoint", "Контрольная точка", "Checkpoint");
        Say("before", "Перед загрузкой", "Before loading");
        Say("played", "Сыграно", "Played");
        Say("hours", "ч", "h");
        Say("minutes", "мин", "min");
        Say("seconds", "с", "s");
        Say("overtitle", "Слот занят", "The slot is taken");
        Say("over", "Записать поверх сохранения %d?", "Write over the save %d?");
        Say("droptitle", "Удалить сохранение", "Delete the save");
        Say("drop", "Удалить сохранение %d? Вернуть его будет нельзя.", "Delete the save %d? It cannot be brought back.");
        Say("dropbefore", "Удалить то, что было перед загрузкой?", "Delete what was before loading?");
        Say("saved", "Сохранено в слот %d", "Saved to slot %d");
        Say("dropped", "Слот %d свободен", "Slot %d is free");
        Say("failed", "Не получилось: сейчас игру не сохранить и не загрузить", "It did not work: the game can be neither saved nor loaded now");
        Say("together", "Пока вы играете вместе, сохранять и загружать нельзя: мир у всех один.", "While you play together there is no saving and loading: the world is one for all.");
        Say("ground", "Земля уже другая", "The ground changed");
        foreach (var (file, russian, english) in Levels)
        {
            var (ru, en) = file == Path.GetFileNameWithoutExtension(StoryStart.Level.Entry) ? First(of) ?? (russian, english) : (russian, english);
            t.Append($"level {file} {ru}\nen level {file} {en}\n");
        }
        return GameText.Encode(t.ToString()) ?? throw new InvalidOperationException("eck_slots.txt: знаков нет в шрифте игры");
    }

    /// <summary>The files of the kit's own for a copy, with this one among them; <paramref name="of"/> null — a copy without the module.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, SavesOf? of, bool quick) =>
        of == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [FileName] = Write(of, quick) };
}
