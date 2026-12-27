using System.IO.Compression;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfp;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>The mods a copy of the game knows, switched on and off (<see cref="ModShelf"/>), and the copy built anew by them.</summary>
public sealed class ModShelfTests
{
    internal static string FakeGame(TempDir t)
    {
        var g = t.Sub("FakeGame");
        Directory.CreateDirectory(g);
        File.WriteAllBytes(Path.Combine(g, GameInstall.ExeName), "MZ fake exe"u8.ToArray());
        File.WriteAllBytes(Path.Combine(g, "Exanima.rfp"), new RfpFile().ToBytes());
        RpkWriter.Write(Path.Combine(g, "Resource.rpk"), new[] { "a.rfc", "b.rfc", "c.rfc" }.Select(n => new RpkItem(n, RpkSource.FromBytes(Encoding.ASCII.GetBytes("the game's " + n)))).ToArray());
        RpkWriter.Write(Path.Combine(g, "Textures.rpk"), [new RpkItem("t", RpkSource.FromBytes("tex"u8.ToArray()))]);
        return g;
    }

    /// <summary>A mod whose only change is one entry of Resource.rpk.</summary>
    internal static ModPackage Mod(GameData game, TempDir t, string name, string entry, string version = "1.0", string? file = null)
    {
        file ??= t.Sub(name + ModManifest.Extension);
        ModBuilder.Build(game, "test-" + name, new ModInfo(name, "Автор", version, ""), new ModContent([new BuiltLevel("levels/" + entry, new AssetPath("Resource.rpk", entry), Encoding.UTF8.GetBytes($"{entry} by {name} {version}"), 1)], null), file);
        return ModPackage.Open(file);
    }

    internal static string Entry(string copy, string entry)
    {
        using var a = RpkArchive.Open(Path.Combine(copy, "Resource.rpk"));
        return Encoding.UTF8.GetString(a.Read(a.Find(entry)!));
    }

    private static ShelfMod Line(string copy, string name) => ModShelf.Read(copy)!.Mods.Single(m => m.Title == name);

    [Fact]
    public void The_list_is_written_and_read_as_the_module_reads_it()
    {
        var shelf = new ModShelf { Helper = ModShelf.HelperName, Seconds = 34, Print = 0x1a2b3c4d };
        shelf.Mods.Add(new ShelfMod { On = true, Id = "id1", Version = "1.2", Sha256 = new string('a', 64), Title = "Пещера\tи\nсвет", Author = "Я", File = "Пещера 1.2.eckmod" });
        shelf.Mods.Add(new ShelfMod { On = true, In = true, Id = "eck.views", Title = "Виды", TitleEn = "Views", Way = ShelfWay.Module, Feature = "views" });
        var text = shelf.Text();
        Assert.Equal(["eck-mods 1", "helper\tExanimaModInstaller.exe", "seconds\t34", "print\t1a2b3c4d",
            "mod\ton\tout\tid1\t1.2\t" + new string('a', 64) + "\tПещера и свет\tПещера и свет\tЯ\tПещера 1.2.eckmod\trebuild\t-",
            "mod\ton\tin\teck.views\t\t-\tВиды\tViews\t\t-\tmodule\tviews", ""], text.Split('\n'));
        // a line of a newer kit stays where it is, whatever the program that writes the list
        var back = ModShelf.Parse(text.Replace("print", "future\tthing\nprint").Replace("\n", "\r\n"))!;
        Assert.Equal((34, 0x1a2b3c4du, ModShelf.HelperName), (back.Seconds, back.Print, back.Helper));
        Assert.Equal((true, false, "Пещера и свет", ShelfWay.Rebuild, null), (back.Mods[0].On, back.Mods[0].In, back.Mods[0].Title, back.Mods[0].Way, back.Mods[0].Feature));
        Assert.Equal((ShelfWay.Module, "views"), (back.Mods[1].Way, back.Mods[1].Feature));
        Assert.Contains("\nfuture\tthing\n", back.Text());
        Assert.Null(ModShelf.Parse("eck-mods 2\nmod\ton"));
        Assert.Null(ModShelf.Parse(""));
        // the project of the kit's test copy cannot be switched
        var own = ModShelf.Parse(Encoding.UTF8.GetString(ModShelf.OfProject("p1", "Мой мод", 0xAB)))!.Mods.Single();
        Assert.Equal((true, true, ShelfWay.Own, "000000ab"), (own.On, own.In, own.Way, own.Sha256));
    }

    [Fact]
    public void The_print_tells_mods_versions_and_files_apart_and_the_order_only_where_it_matters()
    {
        (string, string, string) a = ("a", "1.0", "11"), b = ("b", "1.0", "22");
        Assert.Equal(0u, ModShelf.PrintOf([], false));
        uint both = ModShelf.PrintOf([a, b], false);
        Assert.NotEqual(0u, both);
        Assert.Equal(both, ModShelf.PrintOf([b, a], false));
        Assert.NotEqual(ModShelf.PrintOf([a, b], true), ModShelf.PrintOf([b, a], true));
        foreach (var other in new[] { [a], [b], [a, ("b", "1.1", "22")], new[] { a, ("b", "1.0", "23") } })
            Assert.NotEqual(both, ModShelf.PrintOf(other, false));
        Assert.Equal(ModShelf.PrintOf([("A", "1.0", "AB")], false), ModShelf.PrintOf([("a", "1.0", "ab")], false));
    }

    [SkippableFact]
    public void Mods_are_switched_and_the_copy_is_built_anew_with_its_saves_left_alone()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        ModPackage a = Mod(game, t, "A", "a.rfc"), b = Mod(game, t, "B", "b.rfc");
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [a, b], copy, new ModInstallOptions { Helper = Path.Combine(t.Path, "none.exe") });
        var shelf = ModShelf.Read(copy)!;
        Assert.Equal(["A", "B"], shelf.Mods.Select(m => m.Title));
        Assert.All(shelf.Mods, m => Assert.True(m is { On: true, In: true } && File.Exists(Path.Combine(copy, "Mods", m.File))));
        Assert.Null(shelf.Helper);
        Assert.True(shelf.Seconds >= 6);
        Assert.Equal(ModShelf.PrintOf([(a.Manifest.Id, "1.0", a.Content), (b.Manifest.Id, "1.0", b.Content)], false), shelf.Print);
        uint both = shelf.Print;

        // what the player has done in this copy
        var (save, ini) = (Path.Combine(copy, "Userdata", "Exanima001.rsg"), Path.Combine(copy, "Userdata", "Exanima.ini"));
        File.WriteAllText(save, "save");
        File.WriteAllText(ini, "Volume = 3\r\n");
        Assert.True(ModShelf.Switch(copy, "a", false) is { On: false, In: true });
        Assert.Equal("a.rfc by A 1.0", Entry(copy, "a.rfc"));

        ModShelf.Apply(copy);
        Assert.Equal(("the game's a.rfc", "b.rfc by B 1.0"), (Entry(copy, "a.rfc"), Entry(copy, "b.rfc")));
        Assert.Equal(("save", "Volume = 3\r\n"), (File.ReadAllText(save), File.ReadAllText(ini)));
        Assert.Equal(["B"], ModInstaller.ReadCopy(copy)!.Mods.Select(m => m.Name));
        Assert.True(Line(copy, "A") is { On: false, In: false } && Line(copy, "B") is { On: true, In: true });
        Assert.True(File.Exists(Path.Combine(copy, "Mods", "A.eckmod")));
        Assert.NotEqual(both, ModShelf.Read(copy)!.Print);
        Assert.Empty(Directory.EnumerateDirectories(copy, ".eck*"));

        // all of them off: the game as it is
        ModShelf.Switch(copy, "B", false);
        ModShelf.Apply(copy);
        Assert.Equal("the game's b.rfc", Entry(copy, "b.rfc"));
        Assert.Equal(0u, ModShelf.Read(copy)!.Print);
        Assert.Empty(ModInstaller.ReadCopy(copy)!.Mods);

        // and on again, in the other order: the same game
        ModShelf.Switch(copy, "B", true);
        ModShelf.Switch(copy, "A", true);
        Assert.Equal(["B", "A"], ModShelf.Read(copy)!.Mods.Select(m => m.Title));
        ModShelf.Apply(copy);
        Assert.Equal(both, ModShelf.Read(copy)!.Print);
        Assert.Equal(["B", "A"], ModInstaller.ReadCopy(copy)!.Mods.Select(m => m.Name));
        Assert.Null(ModShelf.Switch(copy, "nobody", true));
    }

    [SkippableFact]
    public void A_copy_stays_as_it_was_when_the_mods_do_not_go_together_or_a_file_is_held()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        ModPackage a = Mod(game, t, "A", "a.rfc"), rival = Mod(game, t, "Rival", "a.rfc"), b = Mod(game, t, "B", "b.rfc");
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [a], copy);
        File.Copy(rival.FilePath, Path.Combine(copy, "Mods", "Rival.eckmod"));
        File.Copy(b.FilePath, Path.Combine(copy, "Mods", "B.eckmod"));
        string[] Files() => Directory.EnumerateFiles(copy).Select(f => Path.GetFileName(f) + " " + Hashes.Sha256File(f)).Order().ToArray();
        var before = Files();

        ModShelf.Switch(copy, "Rival", true);
        Assert.Contains("один и тот же файл", Assert.Throws<InvalidOperationException>(() => ModShelf.Apply(copy)).Message);
        Assert.Equal(before, Files());
        Assert.True(Line(copy, "Rival") is { On: true, In: false });
        ModShelf.Switch(copy, "Rival", false);

        // the game of the copy still runs: its package cannot go
        ModShelf.Switch(copy, "B", true);
        using (File.Open(Path.Combine(copy, "Textures.rpk"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("Файл Textures.rpk занят", Assert.Throws<IOException>(() => ModShelf.Apply(copy)).Message);
        Assert.Equal(before, Files());
        Assert.Empty(Directory.EnumerateDirectories(copy, ".eck*"));

        // the file of a mod that is wanted has gone
        File.Delete(Path.Combine(copy, "Mods", "B.eckmod"));
        ModShelf.List(copy);
        Assert.DoesNotContain(ModShelf.Read(copy)!.Mods, m => m.Title == "B");
        File.Delete(Path.Combine(copy, "Mods", "A.eckmod"));
        Assert.Contains("Файла мода «A» 1.0 нет", Assert.Throws<FileNotFoundException>(() => ModShelf.Apply(copy)).Message);
        Assert.Equal(before, Files());
    }

    [Fact]
    public void Where_the_order_matters_a_mod_switched_off_and_on_is_built_in_anew()
    {
        using var t = new TempDir();
        ModShelf Shelf(bool ordered)
        {
            var s = new ModShelf { Ordered = ordered };
            foreach (var n in new[] { "A", "B" })
                s.Mods.Add(new ShelfMod { On = true, In = true, Id = n, Title = n });
            s.Write(t.Path);
            return s;
        }
        string State() => string.Join(' ', ModShelf.Read(t.Path)!.Mods.Select(m => m.Title + (m.On ? "+" : "-") + (m.In ? "in" : "out")));
        // two mods that do not meet: he has thought better of it, and nothing is to be done
        Shelf(false);
        ModShelf.Switch(t.Path, "A", false);
        ModShelf.Switch(t.Path, "A", true);
        Assert.Equal("B+in A+in", State());
        Assert.DoesNotContain("ordered", Shelf(false).Text());
        // two that change the same: now the first of them comes last
        Assert.Contains("\nordered\t1\n", Shelf(true).Text());
        ModShelf.Switch(t.Path, "A", false);
        ModShelf.Switch(t.Path, "A", true);
        Assert.Equal("B+in A+out", State());
        Shelf(true);
        ModShelf.Switch(t.Path, "B", false);
        ModShelf.Switch(t.Path, "B", true);
        Assert.Equal("A+in B+in", State());
    }

    [SkippableTheory]
    [InlineData("out")]
    [InlineData("in")]
    public void A_copy_whose_files_were_being_changed_when_the_computer_went_off_comes_back(string stage)
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [Mod(game, t, "A", "a.rfc")], copy);
        var before = Directory.EnumerateFiles(copy).Select(f => Path.GetFileName(f)!).Order().ToArray();
        var (old, fresh) = (Path.Combine(copy, ".eck-old"), Path.Combine(copy, ".eck-new"));
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(fresh);
        File.WriteAllText(Path.Combine(old, ".eck-moving"), stage);
        // half of the old files are aside; in the second case all of them, and some new ones stand in their place
        foreach (var name in stage == "in" ? before : before.Take(2))
            File.Move(Path.Combine(copy, name), Path.Combine(old, name));
        if (stage == "in")
            File.WriteAllText(Path.Combine(copy, "Resource.rpk"), "new");
        File.WriteAllText(Path.Combine(fresh, "Textures.rpk"), "new");

        ModShelf.Recover(copy);
        Assert.Equal(before, Directory.EnumerateFiles(copy).Select(f => Path.GetFileName(f)!).Order());
        Assert.Equal("a.rfc by A 1.0", Entry(copy, "a.rfc"));
        Assert.Empty(Directory.EnumerateDirectories(copy, ".eck*"));
    }

    [SkippableFact]
    public void Files_put_into_the_folder_of_the_mods_come_into_the_list()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        var copy = t.Sub("Copy");
        // a copy without mods is a copy too: a game together, the menu «Моды»
        Assert.Throws<ArgumentException>(() => ModInstaller.Install(game, [], copy));
        ModInstaller.Install(game, [], copy, new ModInstallOptions { Plain = true });
        Assert.Empty(ModShelf.Read(copy)!.Mods);
        var mods = Path.Combine(copy, "Mods");
        Mod(game, t, "A", "a.rfc", file: Path.Combine(mods, "a10.eckmod"));
        File.WriteAllText(Path.Combine(mods, "readme.eckmod"), "no mod");
        var refused = new List<string>();
        var a = Assert.Single(ModShelf.List(copy, refused).Mods);
        Assert.Equal((false, false, "a10.eckmod"), (a.On, a.In, a.File));
        Assert.Contains("readme.eckmod", Assert.Single(refused));

        ModShelf.Switch(copy, "A", true);
        ModShelf.Apply(copy);
        // a newer version takes the place of the one that is there, and waits to be built in
        var newer = Mod(game, t, "A", "a.rfc", "1.1", Path.Combine(mods, "a11.eckmod"));
        a = Assert.Single(ModShelf.List(copy).Mods);
        Assert.Equal((true, false, "1.1", newer.Content), (a.On, a.In, a.Version, a.Sha256));
        Assert.True(File.Exists(Path.Combine(mods, "a10.eckmod.old")) && !File.Exists(Path.Combine(mods, "a10.eckmod")));
        ModShelf.Apply(copy);
        Assert.Equal("a.rfc by A 1.1", Entry(copy, "a.rfc"));
    }

    [SkippableFact]
    public void A_mod_that_is_a_wish_of_the_module_is_switched_at_once_and_does_not_count()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        var file = t.Sub("views.eckmod");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open()))
            w.Write("{\"name\":\"Виды\",\"nameEn\":\"Views\",\"id\":\"eck.views\",\"feature\":\"views\",\"changes\":[]}");
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [ModPackage.Open(file)], copy);
        var m = Assert.Single(ModShelf.Read(copy)!.Mods);
        Assert.Equal((true, true, ShelfWay.Module, "views", "Views"), (m.On, m.In, m.Way, m.Feature, m.TitleEn));
        Assert.Equal(0u, ModShelf.Read(copy)!.Print);
        Assert.True(ModShelf.Switch(copy, "eck.views", false) is { On: false, In: false });
        ModShelf.Apply(copy);
        Assert.True(ModShelf.Read(copy)!.Mods.Single() is { On: false, In: false });
    }

    [SkippableFact]
    public void The_word_for_the_player_is_in_both_languages_one_line_each()
    {
        using var t = new TempDir();
        ModShelf.Note(t.Path, "Игра не найдена.\nВторая строка");
        var lines = File.ReadAllText(Path.Combine(t.Path, "Mods", ModShelf.NoteFile)).Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("Игра не найдена. Вторая строка", lines[0]);
    }

    [Fact]
    public void The_file_of_the_network_only_offers_a_game_together()
    {
        // (the first call makes the letters of the game known to .NET)
        byte[] one = TogetherFile.Offer(0x12, only: TogetherFile.ThisComputer), plain = TogetherFile.Offer();
        var lines = Encoding.GetEncoding(1251).GetString(one).Split('\n');
        Assert.Equal(["eck-net 1", "content 00000012", "menu 27960 4", "shots 2 50", "only 127.0.0.1"], lines.Take(5));
        Assert.DoesNotContain(lines, l => l.StartsWith("host") || l.StartsWith("join"));
        Assert.Contains("say came % теперь с вами", lines);
        Assert.Contains("en say lost The host is gone. Play on: the game keeps looking for them", lines);
        Assert.DoesNotContain(Encoding.GetEncoding(1251).GetString(plain).Split('\n'), l => l.StartsWith("only"));
        // the editor's start of the whole game has both items of the menu too; one that goes straight into a level has neither, one together its own file only
        Assert.Null(TogetherFile.With(null, null, 5));
        Assert.Equal([TogetherFile.FileName, ModShelf.TestFile], TogetherFile.With(null, null, 5, menu: true, project: ("p", "Мой мод"))!.Keys);
        Assert.Empty(ModShelf.Parse(Encoding.UTF8.GetString(TogetherFile.With(null, null, 5, menu: true)![ModShelf.TestFile]))!.Mods);
        Assert.Equal([TogetherFile.FileName], TogetherFile.With(null, new TogetherOptions(true, ""), 5)!.Keys);
    }
}
