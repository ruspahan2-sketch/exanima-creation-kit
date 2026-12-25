using System.Numerics;
using System.Text.Json;
using Eck.Core.Diagnostics;
using Eck.Core.IO;

namespace Eck.Core.Playtest;

/// <summary>What the saves of a copy were played in: the whole game with its own menu, or a try of one scene.</summary>
/// <param name="Whole">The whole game, from its main menu: these saves are kept apart and nobody sets them aside.</param>
/// <param name="Place">The place of the try as the editor names it («Room», «Here»…): what stood where the game's first level stands.</param>
/// <param name="Level">The level of the game that stood there («Resource.rpk/exanima05.rfc»), null — none of the game's.</param>
public sealed record SavesOf(bool Whole, string Place = "", string? Level = null)
{
    /// <summary>
    /// The grounds of the levels these saves were played in: «exanima01» — what of it was not the game's own (<see cref="Levels.Ground.Changes"/>). A save keeps the whole file of every level he
    /// has been in and nothing of its ground, which lies in a file beside it. A level that is not here had the game's; null — a copy older than 0.9.71 did not say.
    /// </summary>
    public Dictionary<string, byte[]>? Grounds { get; init; }

    /// <summary>The project they were played with (<see cref="Projects.EckProject.Id"/>): each has places for the saves of its own (<see cref="SlotsFile"/>). Null — none, or a copy older than that.</summary>
    public string? Project { get; init; }
}

/// <summary>A save of the game in a copy: <c>Exanima001.rsg</c>, or its checkpoint <c>.rcp</c> when the character has died since.</summary>
/// <param name="Number">1…999, out of the name of the file.</param>
/// <param name="Level">The level he is in, as the game names it («exanima01»).</param>
/// <param name="Seconds">How long this game has been played.</param>
/// <param name="Of">What it was played in; null — a copy older than 0.9.68 did not say.</param>
public sealed record SavedGame(string File, int Number, DateTime Time, string Level, Vector3 Position, int Seconds, SavesOf? Of)
{
    /// <summary>The levels he has been in, as the game names them: the save holds the whole file of each, as he left it.</summary>
    public IReadOnlyList<string> Been { get; init; } = [];

    /// <summary>The place in the menu of the game it lies in: 1…10, 0 — what was being played before something was loaded; null — a save of the game itself.</summary>
    public int? Slot { get; init; }
}

/// <summary>
/// The saves of the test copy (0.9.68). The game keeps them in <c>Userdata</c> and knows one heap of them; the kit keeps two apart: of the whole game,
/// which wait in <c>Userdata\saves_game</c> while a scene is being tried, and of the tries, each of which leaves its own in <c>Userdata\old_saves</c>
/// when the next one begins. Nothing is ever deleted.
/// <para>The places of the menu «СОХРАНИТЬ» (<see cref="SlotsFile"/>) lie beside them, a folder for each project and scene: they stay where they are.</para>
/// </summary>
public static class CopySaves
{
    public const string Userdata = "Userdata", AsideFolder = "old_saves", WholeFolder = "saves_game", OfFile = "eck_saves.json";

    private const uint Package = 0xDA7AEA02, PlayerMagic = 0x6F5AEA14;

    /// <summary>All the saves of a copy, the newest first: the ones in play, the whole game's, those set aside.</summary>
    public static List<SavedGame> List(string copyDirectory, int most = 40)
    {
        var userdata = Path.Combine(copyDirectory, Userdata);
        var all = new List<SavedGame>();
        if (!Directory.Exists(userdata))
            return all;
        var folders = new List<string> { userdata, Path.Combine(userdata, WholeFolder) };
        var aside = Path.Combine(userdata, AsideFolder);
        if (Directory.Exists(aside))
            // their names are their times
            folders.AddRange(Directory.EnumerateDirectories(aside).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase).Take(most));
        foreach (var folder in folders)
            all.AddRange(In(folder));
        all.AddRange(Slots(userdata));
        return all.OrderByDescending(s => s.Time).Take(most).ToList();
    }

    /// <summary>
    /// The places of the menu of the tries, whosesoever they are: gone on from as the first save of a new try. (Those of the whole game open from its own menu: there they have the number of their story.)
    /// </summary>
    private static IEnumerable<SavedGame> Slots(string userdata)
    {
        var root = Path.Combine(userdata, SlotsFile.Folder);
        if (!Directory.Exists(root))
            yield break;
        foreach (var folder in Directory.EnumerateDirectories(root).Where(d => !Path.GetFileName(d).Equals(SlotsFile.WholeFolder, StringComparison.OrdinalIgnoreCase)))
            foreach (var file in Directory.EnumerateFiles(folder, "*.rsg"))
            {
                var name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                int slot = name == "before" ? 0 : name.Length == 6 && name.StartsWith("slot", StringComparison.Ordinal) && int.TryParse(name.AsSpan(4), System.Globalization.NumberStyles.None, null, out int n) ? n : -1;
                // (what is being written has another name)
                if (slot >= 0 && file.EndsWith(".rsg", StringComparison.OrdinalIgnoreCase) && Read(file, OfSlot(Path.ChangeExtension(file, ".json"))) is { } save)
                    yield return save with { Number = 1, Slot = slot };
            }
    }

    private static SavesOf? OfSlot(string json) => ReadJson(json);

    private static List<SavedGame> In(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        var of = ReadOf(folder);
        return Files(folder).GroupBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)
            // the checkpoint is what is left of a game whose character has died
            .Select(g => g.OrderByDescending(f => f.EndsWith(".rsg", StringComparison.OrdinalIgnoreCase)).Select(f => Read(f, of)).FirstOrDefault(s => s != null))
            .OfType<SavedGame>().ToList();
    }

    private static IEnumerable<string> Files(string folder) =>
        !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "Exanima*.r*").Where(f => NumberOf(f) > 0);

    /// <summary>The number in the name of a save of the story («Exanima007.rsg» — 7), 0 — not one.</summary>
    public static int NumberOf(string file)
    {
        var name = Path.GetFileName(file);
        return name.Length == 14 && name.StartsWith("Exanima", StringComparison.OrdinalIgnoreCase) &&
               (name.EndsWith(".rsg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rcp", StringComparison.OrdinalIgnoreCase)) &&
               int.TryParse(name.AsSpan(7, 3), System.Globalization.NumberStyles.None, null, out int n) ? n : 0;
    }

    /// <summary>
    /// A save as the game wrote it: a package 0xDA7AEA02 of parts by names; its part «#playerdata» begins with the level, the place, how long it
    /// has been played (FUN_100182850). Null — not a save, or one of an older game that this one does not open either.
    /// </summary>
    public static SavedGame? Read(string file, SavesOf? of = null)
    {
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new BinaryReader(s);
            if (s.Length < 32 || r.ReadUInt32() != Package)
                return null;
            uint count = r.ReadUInt32();
            if (count is 0 or > 256)
                return null;
            long at = 0;
            uint size = 0;
            var been = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                uint from = r.ReadUInt32(), length = r.ReadUInt32();
                var name = Name(r);
                // (one that is cut off has parts beyond its end)
                if ((long)from + length > s.Length)
                    return null;
                if (name == "#playerdata")
                    (at, size) = (from, length);
                else if (name.Length > 0 && name[0] != '#')
                    been.Add(name);
            }
            if (size < 0x34)
                return null;
            s.Position = at;
            if (r.ReadUInt32() < PlayerMagic)
                return null;
            var level = Name(r);
            var place = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            s.Position = at + 0x2C;
            return new SavedGame(file, NumberOf(file), File.GetLastWriteTime(file), level, place, r.ReadInt32(), of) { Been = been };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("playtest", $"Сохранение {file} не прочитано: {ex.Message}");
            return null;
        }
    }

    private static string Name(BinaryReader r) => System.Text.Encoding.Latin1.GetString(r.ReadBytes(16)).Split('\0')[0];

    /// <summary>What the saves of a folder were played in; null — not told.</summary>
    public static SavesOf? ReadOf(string folder) => ReadJson(Path.Combine(folder, OfFile));

    private static SavesOf? ReadJson(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<SavesOf>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Before the copy starts: <c>Userdata</c> gets the saves this start is about, whatever it has goes where it belongs. A new try begins with none; the whole
    /// game gets all of its own back; <paramref name="goOn"/> — the one that is gone on from (a copy of it, when it was set aside: it stays there as it was).
    /// Returns how many files went aside.
    /// </summary>
    public static int Arrange(string copyDirectory, SavesOf of, SavedGame? goOn = null)
    {
        var userdata = Path.Combine(copyDirectory, Userdata);
        Directory.CreateDirectory(userdata);
        var from = goOn == null ? null : Path.GetDirectoryName(Path.GetFullPath(goOn.File))!;
        bool inPlay = ReadOf(userdata) is { Whole: true };
        int aside = 0;
        // the whole game's saves stay where they are while it is the whole game that starts, one that goes on in play — as well
        if (!(of.Whole && inPlay) && !(from != null && Same(from, userdata)))
        {
            // (a place of the menu is a save by another name: the first of the new try, its checkpoint too)
            var chosen = goOn == null || of.Whole ? []
                : goOn.Slot != null ? new[] { ".rsg", ".rcp" }.Select(x => (Name: $"Exanima{goOn.Number:000}{x}", Data: File.ReadAllBytes(goOn.File), Time: File.GetLastWriteTime(goOn.File))).ToList()
                : Files(from!).Where(f => NumberOf(f) == goOn.Number).Select(f => (Name: Path.GetFileName(f), Data: File.ReadAllBytes(f), Time: File.GetLastWriteTime(f))).ToList();
            aside = PutAway(userdata, inPlay);
            if (of.Whole)
                Move(Path.Combine(userdata, WholeFolder), userdata);
            foreach (var (name, data, time) in chosen)
            {
                var file = Path.Combine(userdata, name);
                SafeFiles.WriteAllBytes(file, data);
                File.SetLastWriteTime(file, time);
            }
        }
        SafeFiles.WriteAllText(Path.Combine(userdata, OfFile), JsonSerializer.Serialize(of));
        return aside;
    }

    private static bool Same(string a, string b) => string.Equals(SafeFiles.Normalize(a), SafeFiles.Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>The saves in play: the whole game's go to their folder, those of a try — to a folder of their own among the old ones.</summary>
    private static int PutAway(string userdata, bool whole)
    {
        var files = Files(userdata).ToList();
        if (files.Count == 0)
            return 0;
        var to = Path.Combine(userdata, whole ? WholeFolder : AsideFolder);
        if (!whole)
        {
            var name = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            to = Path.Combine(to, name);
            for (int i = 2; Directory.Exists(to); i++)
                to = Path.Combine(userdata, AsideFolder, $"{name}-{i}");
        }
        // none of the whole game's is written over: what waits there already came from a copy that broke off half way
        else if (files.Any(f => File.Exists(Path.Combine(to, Path.GetFileName(f)))))
            Move(to, Path.Combine(userdata, AsideFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-game"));
        Move(userdata, to);
        return files.Count;
    }

    private static void Move(string from, string to)
    {
        var files = Files(from).ToList();
        if (files.Count == 0)
            return;
        Directory.CreateDirectory(to);
        var of = Path.Combine(from, OfFile);
        if (File.Exists(of))
            File.Move(of, Path.Combine(to, OfFile), overwrite: true);
        foreach (var f in files)
            File.Move(f, Path.Combine(to, Path.GetFileName(f)));
    }
}
