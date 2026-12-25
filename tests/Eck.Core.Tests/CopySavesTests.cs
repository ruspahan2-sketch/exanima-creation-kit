using System.Text;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

public sealed class CopySavesTests : IDisposable
{
    private readonly DirectoryInfo _copy = Directory.CreateTempSubdirectory("eck-saves-");
    private string Userdata => Path.Combine(_copy.FullName, CopySaves.Userdata);

    public void Dispose() => _copy.Delete(true);

    /// <summary>A save as the game lays it out: the head, four places in the list of parts, «#playerdata» on its page.</summary>
    private static byte[] Save(string level, int seconds, float x = 8100)
    {
        var d = new byte[0x6000];
        using var w = new BinaryWriter(new MemoryStream(d));
        void Part(int i, uint at, uint size, string name)
        {
            w.BaseStream.Position = 8 + 24 * i;
            w.Write(at);
            w.Write(size);
            w.Write(Encoding.ASCII.GetBytes(name));
        }
        w.Write(0xDA7AEA02u);
        w.Write(4);
        Part(0, 0, 16, "");
        Part(1, 0x2000, 0x40, "#worldchrdb");
        Part(2, 0x4000, 0x525, "#playerdata");
        Part(3, 0x5000, 0x100, level);
        w.BaseStream.Position = 0x4000;
        w.Write(0x6F5AEA14u);
        w.Write(Encoding.ASCII.GetBytes(level));
        w.BaseStream.Position = 0x4014;
        w.Write(x);
        w.Write(0f);
        w.Write(3920f);
        w.BaseStream.Position = 0x402C;
        w.Write(seconds);
        return d;
    }

    private void Put(string name, byte[] data, int minutesAgo = 0, string folder = "")
    {
        var f = Path.Combine(Userdata, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, data);
        File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-minutesAgo));
    }

    [Fact]
    public void A_save_tells_the_level_the_place_and_how_long_it_was_played()
    {
        Put("Exanima007.rsg", Save("exanima02", 754, 1234.5f));
        var s = Assert.Single(CopySaves.List(_copy.FullName));
        Assert.Equal((7, "exanima02", 754, 1234.5f), (s.Number, s.Level, s.Seconds, s.Position.X));
        // the levels he has been in stand in it whole
        Assert.Equal(["exanima02"], s.Been);
        Assert.Null(s.Of);
        // not saves: the settings, another kind of the game's packages, half of a file
        Put("Exanima.ini", [1, 2, 3]);
        Put("Exanima.set", [1, 2, 3]);
        Put("Exanima008.rsg", new byte[64]);
        Put("Exanima009.rsg", Save("exanima02", 1)[..0x4010]);
        Put("Arena001.rsg", Save("arenahub", 5));
        Assert.Single(CopySaves.List(_copy.FullName));
        Assert.Equal([0, 12, 0, 0], new[] { "Exanima12.rsg", "Exanima012.rcp", "ExanimaABC.rsg", "Arena001.rsg" }.Select(CopySaves.NumberOf));
    }

    [Fact]
    public void Of_one_who_died_the_checkpoint_is_left()
    {
        Put("Exanima001.rcp", Save("exanima01", 60), 5);
        Assert.EndsWith(".rcp", Assert.Single(CopySaves.List(_copy.FullName)).File);
        Put("Exanima001.rsg", Save("exanima01", 90), 1);
        Assert.EndsWith(".rsg", Assert.Single(CopySaves.List(_copy.FullName)).File);
    }

    [Fact]
    public void A_new_try_begins_with_none_and_the_whole_game_keeps_its_own()
    {
        var room = new SavesOf(false, "Room");
        Assert.Equal(0, CopySaves.Arrange(_copy.FullName, room));
        Put("Exanima001.rsg", Save("exanima01", 10), 30);
        Put("Exanima001.rcp", Save("exanima01", 5), 31);
        // the whole game: the try goes aside, with what it was
        Assert.Equal(2, CopySaves.Arrange(_copy.FullName, new SavesOf(true)));
        Assert.Empty(Directory.EnumerateFiles(Userdata, "*.r*"));
        var aside = Assert.Single(CopySaves.List(_copy.FullName));
        Assert.Equal(room, aside.Of);
        Put("Exanima001.rsg", Save("exanima03", 5000), 20);
        Put("Exanima002.rsg", Save("exanima02", 4000), 25);
        // another start of it: they are there
        Assert.Equal(0, CopySaves.Arrange(_copy.FullName, new SavesOf(true)));
        Assert.Equal(2, Directory.EnumerateFiles(Userdata, "*.rsg").Count());
        // a try of a scene: they wait in their own folder, and are not lost among the old ones
        Assert.Equal(2, CopySaves.Arrange(_copy.FullName, new SavesOf(false, "Here", "Resource.rpk/exanima05.rfc")));
        Assert.Empty(Directory.EnumerateFiles(Userdata, "*.r*"));
        Assert.Equal(2, Directory.EnumerateFiles(Path.Combine(Userdata, CopySaves.WholeFolder), "*.rsg").Count());
        var all = CopySaves.List(_copy.FullName);
        Assert.Equal(["exanima03", "exanima02", "exanima01"], all.Select(s => s.Level));
        Assert.Equal([true, true, false], all.Select(s => s.Of!.Whole));
        Put("Exanima001.rsg", Save("exanima01", 77), 0);
        // and back to the whole game: its saves are in play again
        Assert.Equal(1, CopySaves.Arrange(_copy.FullName, new SavesOf(true)));
        Assert.Equal(["exanima03", "exanima02"], Directory.EnumerateFiles(Userdata, "*.rsg").Order().Select(f => CopySaves.Read(f)!.Level));
        Assert.Equal(4, CopySaves.List(_copy.FullName).Count);
    }

    [Fact]
    public void Going_on_from_an_old_save_leaves_it_as_it_was()
    {
        CopySaves.Arrange(_copy.FullName, new SavesOf(false, "Room"));
        Put("Exanima001.rsg", Save("exanima01", 10), 30);
        CopySaves.Arrange(_copy.FullName, new SavesOf(false, "Story"));
        Put("Exanima001.rsg", Save("exanima02", 300), 3);
        var old = CopySaves.List(_copy.FullName)[1];
        Assert.Equal(("exanima01", "Room"), (old.Level, old.Of!.Place));
        Assert.Equal(1, CopySaves.Arrange(_copy.FullName, old.Of, old));
        Assert.Equal("exanima01", CopySaves.Read(Path.Combine(Userdata, "Exanima001.rsg"))!.Level);
        Assert.Equal("Room", CopySaves.ReadOf(Userdata)!.Place);
        Assert.True(File.Exists(old.File));
        // the one in play goes on where it is
        var now = CopySaves.List(_copy.FullName).First(s => Path.GetDirectoryName(s.File) == Userdata);
        // (the grounds its levels had go with the saves, 0.9.71; a copy that is older has not written them down)
        Assert.Null(now.Of!.Grounds);
        Assert.Equal(0, CopySaves.Arrange(_copy.FullName, now.Of! with { Grounds = new() { ["exanima01"] = [1, 2, 3] } }, now));
        Assert.Equal([1, 2, 3], CopySaves.ReadOf(Userdata)!.Grounds!["exanima01"]);
        Assert.True(File.Exists(now.File));
        Assert.Equal(3, CopySaves.List(_copy.FullName).Count);
        // one of the whole game, out of its folder: all of them come back into play, that one is opened by its number
        CopySaves.Arrange(_copy.FullName, new SavesOf(true));
        Put("Exanima001.rsg", Save("exanima04", 900), 2);
        Put("Exanima002.rsg", Save("exanima03", 800), 1);
        CopySaves.Arrange(_copy.FullName, new SavesOf(false, "Room"));
        var whole = CopySaves.List(_copy.FullName).First(s => s.Level == "exanima03");
        CopySaves.Arrange(_copy.FullName, whole.Of!, whole);
        Assert.Equal(["exanima04", "exanima03"], Directory.EnumerateFiles(Userdata, "*.rsg").Order().Select(f => CopySaves.Read(f)!.Level));
        Assert.True(CopySaves.ReadOf(Userdata)!.Whole);
    }

    [Fact]
    public void The_whole_screen_or_a_window()
    {
        var full = PlaytestBuilder.IniFor(new PlaytestOptions(Full: true));
        Assert.Equal(("1", "1280", "720"), (full["Fullscreen"], full["WindowWidth"], full["WindowHeight"]));
        Assert.Equal("0", PlaytestBuilder.IniFor(new PlaytestOptions())["Fullscreen"]);
        Assert.False(PlaytestBuilder.IniFor(new PlaytestOptions(Windowed: false)).ContainsKey("Fullscreen"));
    }
}
