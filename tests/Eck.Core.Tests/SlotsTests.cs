using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eck.Core.Levels;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>The places for the saves in the menus of the game (<see cref="SlotsFile"/>, src/Eck.Runtime/eck_slots.c).</summary>
public sealed class SlotsTests : IDisposable
{
    private readonly DirectoryInfo _copy = Directory.CreateTempSubdirectory("eck-slots-");
    private string Userdata => Path.Combine(_copy.FullName, CopySaves.Userdata);

    public void Dispose() => _copy.Delete(true);

    static SlotsTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static List<string> Lines(SavesOf of, bool quick = true) => Encoding.GetEncoding(1251).GetString(SlotsFile.Write(of, quick)).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    [Fact]
    public void Every_project_and_every_scene_has_places_of_its_own()
    {
        var room = new SavesOf(false, "Room") { Project = "a" };
        Assert.Equal("game", SlotsFile.FolderOf(new SavesOf(true)));
        Assert.Equal("game", SlotsFile.FolderOf(new SavesOf(true) { Project = "a" }));
        Assert.Equal("game", SlotsFile.FolderOf(null));
        SavesOf[] others = [room, room with { Project = "b" }, room with { Project = null }, room with { Place = "Story" }, room with { Place = "Here", Level = "Resource.rpk/exanima05.rfc" },
            room with { Place = "Here", Level = "Resource.rpk/exanima06.rfc" }, room with { Place = "Стартовая комната" }];
        Assert.Equal(others.Length, others.Select(SlotsFile.FolderOf).Distinct().Count());
        // letters, digits, a dash: the module takes nothing else for a folder
        Assert.All(others, o => Assert.Matches("^[a-z0-9]+-[0-9a-f]{8}$", SlotsFile.FolderOf(o)));
        // the same scene wherever he begins in it, and whatever its ground is by now; the same folder tomorrow
        Assert.Equal(SlotsFile.FolderOf(others[4]), SlotsFile.FolderOf(others[4] with { Place = "View", Level = "resource.rpk/EXANIMA05.rfc" }));
        Assert.Equal(SlotsFile.FolderOf(room), SlotsFile.FolderOf(room with { Grounds = new() { ["exanima01"] = [1] } }));
        Assert.Equal("room-f4327f40", SlotsFile.FolderOf(room));
    }

    [Fact]
    public void The_module_and_the_kit_know_the_same_words_in_both_languages()
    {
        var lines = Lines(new SavesOf(false, "Room"));
        Assert.Equal("eck-slots 1", lines[0]);
        string[] Words(string start) => lines.Where(l => l.StartsWith(start, StringComparison.Ordinal)).Select(l => l[start.Length..].Split(' ')[0]).ToArray();
        Assert.Equal(Words("say "), Words("en say "));
        Assert.Equal(Words("level "), Words("en level "));
        // the names in the source of the module
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_slots.c")))
            root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", "eck_slots.c"));
        var list = Regex.Match(source, @"SayNames\[SAYS\] = \{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;
        Assert.Equal(Regex.Matches(list, "\"([a-z]+)\"").Select(m => m.Groups[1].Value).Order(), Words("say ").Order());
        Assert.Equal(SlotsFile.Count, int.Parse(Regex.Match(source, @"#define SLOTS (\d+)").Groups[1].Value));
        // what is put into a text is a number, once, and only where the module puts one
        Assert.Equal(new[] { "drop", "dropped", "over", "saved" }, lines.Where(l => l.StartsWith("say ", StringComparison.Ordinal) && l.Contains('%')).Select(l => l.Split(' ')[1]).Order());
        Assert.All(lines.Where(l => l.Contains('%')), l => Assert.Equal(1, Regex.Matches(l, "%d").Count + Regex.Matches(l, "%[^d]").Count));
        // the menu's own letters are capitals
        Assert.Contains("say save СОХРАНИТЬ", lines);
        Assert.Contains("en say load LOAD", lines);
    }

    [Fact]
    public void A_level_is_called_by_what_stands_there()
    {
        Assert.Contains("level exanima01 Стартовая комната", Lines(new SavesOf(false, "Room")));
        Assert.Contains("en level exanima01 Start room", Lines(new SavesOf(false, "Room")));
        Assert.Contains("level exanima01 Уровень 5, стоки", Lines(new SavesOf(false, "Here", "Resource.rpk/exanima05_sw.rfc")));
        Assert.Contains("level exanima01 arena7", Lines(new SavesOf(false, "View", "Resource.rpk/arena7.rfc")));
        Assert.All(new[] { new SavesOf(true), new SavesOf(false, "Story") }, o => Assert.Contains("level exanima01 Уровень 1", Lines(o)));
        // every level the game can put him into has a name
        Assert.All(TriggerTemplates.LevelLocales, l => Assert.Contains(SlotsFile.Levels, n => n.File == l.Level));
        Assert.Contains("quick 0", Lines(new SavesOf(true), quick: false));
    }

    [Fact]
    public void The_ground_of_a_level_goes_along_as_a_number()
    {
        SavesOf With(params byte[] ground) => new(false, "Room") { Grounds = new() { ["exanima02"] = [7], ["exanima01"] = ground } };
        string Of(SavesOf of) => Lines(of).Single(l => l.StartsWith("ground exanima01 ", StringComparison.Ordinal));
        Assert.Equal(Of(With(1, 2, 3)), Of(With(1, 2, 3)));
        Assert.NotEqual(Of(With(1, 2, 3)), Of(With(1, 2, 4)));
        Assert.Matches("^ground exanima01 [0-9A-F]{8}$", Of(With(1, 2, 3)));
        Assert.DoesNotContain(Lines(new SavesOf(false, "Room")), l => l.StartsWith("ground", StringComparison.Ordinal));
        Assert.NotEqual(0u, SlotsFile.GroundHash([]));
    }

    /// <summary>A save as the game lays it out (<see cref="CopySavesTests"/>).</summary>
    private static byte[] Save(string level, int seconds)
    {
        var d = new byte[0x6000];
        using var w = new BinaryWriter(new MemoryStream(d));
        w.Write(0xDA7AEA02u);
        w.Write(3);
        foreach (var (at, size, name) in new[] { (0u, 16u, ""), (0x4000u, 0x525u, "#playerdata"), (0x5000u, 0x100u, level) })
        {
            w.Write(at);
            w.Write(size);
            w.Write(Encoding.ASCII.GetBytes(name.PadRight(16, '\0')));
        }
        w.BaseStream.Position = 0x4000;
        w.Write(0x6F5AEA14u);
        w.Write(Encoding.ASCII.GetBytes(level));
        w.BaseStream.Position = 0x402C;
        w.Write(seconds);
        return d;
    }

    private void Put(string name, byte[] data, int minutesAgo)
    {
        var f = Path.Combine(Userdata, name);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, data);
        File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-minutesAgo));
    }

    [Fact]
    public void The_kit_goes_on_from_a_place_and_leaves_all_of_them_where_they_are()
    {
        var room = new SavesOf(false, "Room") { Project = "a", Grounds = new() { ["exanima01"] = [1, 2] } };
        CopySaves.Arrange(_copy.FullName, room);
        Put("Exanima001.rsg", Save("exanima01", 10), 9);
        string places = Path.Combine(SlotsFile.Folder, SlotsFile.FolderOf(room)), other = Path.Combine(SlotsFile.Folder, SlotsFile.FolderOf(room with { Project = "b" }));
        Put(Path.Combine(places, "slot03.rsg"), Save("exanima02", 300), 5);
        // (as the module does: whose the copy was, beside the place)
        File.Copy(Path.Combine(Userdata, CopySaves.OfFile), Path.Combine(Userdata, places, "slot03.json"));
        Put(Path.Combine(places, "before.rsg"), Save("exanima01", 20), 7);
        Put(Path.Combine(other, "slot10.rsg"), Save("exanima03", 30), 8);
        // not places: what was being written when the game ended, another file, half of a save, those of the whole game — it has a menu of its own for them
        Put(Path.Combine(places, "slot04.rsg.new"), Save("exanima01", 1), 0);
        Put(Path.Combine(places, "opening.rsg"), Save("exanima01", 1), 0);
        Put(Path.Combine(places, "slot05.rsg"), Save("exanima01", 1)[..0x4010], 0);
        // (the character is there, his level is cut off)
        Put(Path.Combine(places, "slot06.rsg"), Save("exanima01", 1)[..0x5010], 0);
        Put(Path.Combine(SlotsFile.Folder, SlotsFile.WholeFolder, "slot01.rsg"), Save("exanima01", 1), 0);
        var all = CopySaves.List(_copy.FullName);
        Assert.Equal([(int?)3, 0, 10, null], all.Select(s => s.Slot));
        Assert.Equal("Room", all[0].Of!.Place);
        Assert.Equal([1, 2], all[0].Of!.Grounds!["exanima01"]);
        Assert.Null(all[1].Of);
        Assert.All(all, s => Assert.Equal(1, s.Number));

        // another try: the save goes aside, the places stay
        Assert.Equal(1, CopySaves.Arrange(_copy.FullName, new SavesOf(false, "Story") { Project = "a" }));
        Assert.Equal(4, CopySaves.List(_copy.FullName).Count);
        // from the place: the first story of the new try and its checkpoint
        Assert.Equal(0, CopySaves.Arrange(_copy.FullName, all[0].Of!, all[0]));
        Assert.Equal([("exanima02", 300), ("exanima02", 300)], new[] { "Exanima001.rsg", "Exanima001.rcp" }.Select(f => CopySaves.Read(Path.Combine(Userdata, f))!).Select(s => (s.Level, s.Seconds)));
        Assert.Equal(("Room", "a"), (CopySaves.ReadOf(Userdata)!.Place, CopySaves.ReadOf(Userdata)!.Project));
        Assert.True(File.Exists(all[0].File));
        // the whole game, and back: nobody touches them
        CopySaves.Arrange(_copy.FullName, new SavesOf(true));
        CopySaves.Arrange(_copy.FullName, room);
        Assert.Equal(3, CopySaves.List(_copy.FullName).Count(s => s.Slot != null));
        Assert.Equal(room.Project, JsonSerializer.Deserialize<SavesOf>(File.ReadAllText(Path.Combine(Userdata, CopySaves.OfFile)))!.Project);
    }
}
