using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfp;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Mods for players: <see cref="ModBuilder"/>, <see cref="ModPackage"/>, <see cref="ModInstaller"/>.</summary>
public sealed class ModTests(ITestOutputHelper output)
{
    private static readonly byte[] Level = Fill(200_000, 7);
    private static readonly byte[] Terrain = Fill(50_000, 11);

    private static byte[] Fill(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    /// <summary>A small game: Resource.rpk with a "level" and its "terrain", Textures.rpk.</summary>
    private static string FakeGame(TempDir t, string name = "FakeGame", byte[]? level = null)
    {
        var g = t.Sub(name);
        Directory.CreateDirectory(g);
        File.WriteAllBytes(Path.Combine(g, GameInstall.ExeName), "MZ fake exe"u8.ToArray());
        File.WriteAllBytes(Path.Combine(g, "Exanima.rfp"), new RfpFile().ToBytes());
        RpkWriter.Write(Path.Combine(g, "Resource.rpk"),
        [
            new RpkItem("title.rfi", RpkSource.FromBytes("original"u8.ToArray())),
            new RpkItem("level.rfc", RpkSource.FromBytes(level ?? Level)),
            new RpkItem("level.rft", RpkSource.FromBytes(Terrain)),
        ]);
        RpkWriter.Write(Path.Combine(g, "Textures.rpk"), [new RpkItem("t", RpkSource.FromBytes("tex"u8.ToArray()))]);
        return g;
    }

    private static readonly AssetPath LevelPath = new("Resource.rpk", "level.rfc");

    /// <summary>The level with a few changed bytes and 300 new ones in the middle (as an edit of a level does).</summary>
    private static byte[] Edited(byte mark = 0x5A)
    {
        var e = new List<byte>(Level);
        for (int i = 1000; i < 1040; i++)
            e[i] ^= mark;
        e.InsertRange(100_000, Enumerable.Repeat(mark, 300));
        return e.ToArray();
    }

    private static string BuildMod(GameData game, TempDir t, string name, byte[] data, bool removeTerrain = true)
    {
        var level = new BuiltLevel("levels/level.rfc", LevelPath, data, 3) { RemoveEntries = removeTerrain ? ["level.rft"] : [] };
        var file = t.Sub(name + ModManifest.Extension);
        ModBuilder.Build(game, "test-" + name, new ModInfo(name, "Автор", "1.0", "Описание"), new ModContent([level], null), file);
        return file;
    }

    private static byte[] Entry(string rpk, string entry)
    {
        using var a = RpkArchive.Open(rpk);
        return a.Read(a.Find(entry) ?? throw new FileNotFoundException(entry));
    }

    [SkippableFact]
    public void Mod_holds_only_the_difference_and_installs_into_a_separate_copy()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var gameDir = FakeGame(t);
        var install = GameInstall.TryOpen(gameDir, out var problem);
        Assert.True(install != null, problem);
        using var game = GameData.Open(install!);
        var before = File.ReadAllBytes(Path.Combine(gameDir, "Resource.rpk"));
        var edited = Edited();

        var file = BuildMod(game, t, "Мой мод", edited);
        var mod = ModPackage.Open(file);
        Assert.Equal("Мой мод", mod.Manifest.Name);
        Assert.Equal([ModChangeKind.Patch, ModChangeKind.Remove], mod.Manifest.Changes.Select(c => c.Kind));
        Assert.True(mod.Size < 20_000, $"мод {mod.Size} байт — должна быть только разница, не уровень (200 000)");
        Assert.NotNull(mod.File(ModManifest.ReadmeName));
        output.WriteLine($"mod {mod.Size:N0} bytes for a 200 000-byte level");

        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        var copy = t.Sub("Copy");
        var res = ModInstaller.Install(game, [mod], copy);
        Assert.Equal(edited, Entry(Path.Combine(copy, "Resource.rpk"), "level.rfc"));
        Assert.Equal("original", Encoding.ASCII.GetString(Entry(Path.Combine(copy, "Resource.rpk"), "title.rfi")));
        using (var a = RpkArchive.Open(Path.Combine(copy, "Resource.rpk")))
            Assert.Null(a.Find("level.rft"));
        Assert.Equal(["Resource.rpk"], res.Copy.Rebuilt);
        Assert.Equal(["Textures.rpk"], res.Copy.Linked);
        Assert.True(File.Exists(Path.Combine(copy, "Userdata", "Exanima.ini")));
        // the game's files are as they were
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(gameDir, "Resource.rpk")));
        Assert.Equal(1, SafeFiles.GetLinkCount(Path.Combine(gameDir, "Resource.rpk")));

        var info = ModInstaller.ReadCopy(copy)!;
        Assert.Equal("Мой мод", Assert.Single(info.Mods).Name);
        Assert.Null(ModInstaller.Stale(info, install!));

        // a playtest copy is not a mod copy and the other way round
        Assert.Throws<IOException>(() => Playtest.PlaytestBuilder.Prepare(install!, copy, new Playtest.PlaytestOptions()));

        // removing without saves takes the whole folder; the game's files stay
        ModInstaller.Remove(copy, keepSaves: true);
        Assert.False(Directory.Exists(copy));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(gameDir, "Resource.rpk")));
        Assert.True(File.Exists(Path.Combine(gameDir, "Textures.rpk")));
    }

    [SkippableFact]
    public void Removing_a_copy_can_keep_its_saves_and_a_new_install_goes_into_it()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var install = GameInstall.TryOpen(FakeGame(t), out _)!;
        using var game = GameData.Open(install);
        var mod = ModPackage.Open(BuildMod(game, t, "A", Edited()));
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [mod], copy);
        var save = Path.Combine(copy, "Userdata", "Saves", "slot1.sav");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "save");

        var said = ModInstaller.Remove(copy, keepSaves: true);
        Assert.Contains("Сохранения", said);
        Assert.True(File.Exists(save));
        Assert.False(File.Exists(Path.Combine(copy, "Resource.rpk")));
        Assert.Empty(ModInstaller.ReadCopy(copy)!.Mods);

        ModInstaller.Install(game, [mod], copy);
        Assert.True(File.Exists(save));
        Assert.Equal(Edited(), Entry(Path.Combine(copy, "Resource.rpk"), "level.rfc"));
        ModInstaller.Remove(copy, keepSaves: false);
        Assert.False(Directory.Exists(copy));
    }

    [SkippableFact]
    public void A_game_marked_read_only_gets_its_mods_again_and_again_and_keeps_its_marks()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var gameDir = FakeGame(t);
        var files = Directory.GetFiles(gameDir);
        foreach (var f in files)
            File.SetAttributes(f, FileAttributes.ReadOnly);
        try
        {
            using var game = GameData.Open(GameInstall.TryOpen(gameDir, out _)!);
            var mod = ModPackage.Open(BuildMod(game, t, "A", Edited()));
            var copy = t.Sub("Copy");
            for (int again = 0; again < 2; again++)
            {
                ModInstaller.Install(game, [mod], copy);
                Assert.Equal(Edited(), Entry(Path.Combine(copy, "Resource.rpk"), "level.rfc"));
                Assert.False(File.GetAttributes(Path.Combine(copy, GameInstall.ExeName)).HasFlag(FileAttributes.ReadOnly));
                Assert.Equal(2, SafeFiles.GetLinkCount(Path.Combine(copy, "Textures.rpk")));
            }
            // the whole folder of the copy marked as well
            foreach (var f in Directory.GetFiles(copy, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.ReadOnly);
            ModInstaller.Install(game, [mod], copy);
            Assert.False(ModInstaller.ReadCopy(copy)!.Unfinished);
            Assert.Contains("целиком", ModInstaller.Remove(copy, keepSaves: false));
            Assert.False(Directory.Exists(copy));
            Assert.All(files, f => Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly), f));
        }
        finally
        {
            foreach (var f in files)
                File.SetAttributes(f, FileAttributes.Normal);
        }
    }

    [SkippableFact]
    public void A_copy_whose_installation_has_stopped_halfway_is_told_from_a_ready_one()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(FakeGame(t), out _)!);
        var mod = ModPackage.Open(BuildMod(game, t, "A", Edited()));
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [mod], copy);
        Assert.False(ModInstaller.ReadCopy(copy)!.Unfinished);
        // (a file held from the beginning, the first that would go: nothing is lost yet, the copy is what it was)
        using (File.Open(Directory.GetFiles(copy).Where(f => Path.GetFileName(f) != ModInstaller.MarkerFile).Order(StringComparer.OrdinalIgnoreCase).First(), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("держит другая программа", Assert.Throws<IOException>(() => ModInstaller.Install(game, [mod], copy)).Message);
        Assert.False(ModInstaller.ReadCopy(copy)!.Unfinished);
        // (the list of the mods: it is written last)
        using (File.Open(Path.Combine(copy, ModShelf.Folder, ModShelf.FileName), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => ModInstaller.Install(game, [mod], copy));
        Assert.True(ModInstaller.ReadCopy(copy)!.Unfinished);
        Assert.Contains("не доделана", Assert.Throws<InvalidOperationException>(() => ModInstaller.Launch(copy)).Message);
        ModInstaller.Install(game, [mod], copy);
        Assert.False(ModInstaller.ReadCopy(copy)!.Unfinished);
        // the kits that wrote no such word: a copy of theirs without the list of its mods has stopped halfway too
        var marker = Path.Combine(copy, ModInstaller.MarkerFile);
        File.WriteAllText(marker, File.ReadAllText(marker).Replace($"\"{KitInfo.Version}\"", "\"0.9.80\""));
        Assert.Equal((KitVersion: "0.9.80", Unfinished: false), (ModInstaller.ReadCopy(copy)!.KitVersion, ModInstaller.ReadCopy(copy)!.Unfinished));
        File.Delete(Path.Combine(copy, ModShelf.Folder, ModShelf.FileName));
        Assert.True(ModInstaller.ReadCopy(copy)!.Unfinished);
    }

    [SkippableFact]
    public void Mod_for_another_game_version_two_mods_on_one_file_and_a_damaged_file_are_refused()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var install = GameInstall.TryOpen(FakeGame(t), out _)!;
        using var game = GameData.Open(install);
        var a = ModPackage.Open(BuildMod(game, t, "A", Edited(0x5A)));
        var b = ModPackage.Open(BuildMod(game, t, "B", Edited(0x33), removeTerrain: false));

        // another game: its level differs from the one the mod was made against
        var other = GameInstall.TryOpen(FakeGame(t, "OtherGame", Fill(200_000, 99)), out _)!;
        using (var otherGame = GameData.Open(other))
        {
            var plan = ModInstaller.Plan(otherGame, [a]);
            Assert.False(plan.CanInstall);
            Assert.Contains("другой версии игры", Assert.Single(plan.Problems));
        }

        // two mods on the same level
        var both = ModInstaller.Plan(game, [a, b]);
        Assert.Contains(both.Problems, p => p.Contains("один и тот же файл"));
        Assert.Throws<InvalidOperationException>(() => ModInstaller.Install(game, [a, b], t.Sub("Copy")));
        Assert.False(Directory.Exists(t.Sub("Copy")));

        // a damaged patch inside the file
        var damaged = Rewrite(a.FilePath, t.Sub("damaged.eckmod"), (name, data) =>
        {
            if (name.EndsWith(".bsdiff"))
                data[^10] ^= 0xFF;
            return data;
        });
        var plan2 = ModInstaller.Plan(game, [ModPackage.Open(damaged)]);
        Assert.Contains("повреждён", Assert.Single(plan2.Problems));
    }

    [Fact]
    public void A_mod_file_with_unsafe_names_or_unknown_changes_does_not_open()
    {
        using var t = new TempDir();
        var unsafeFile = t.Sub("unsafe.eckmod");
        using (var zip = ZipFile.Open(unsafeFile, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open()))
                w.Write("{\"name\":\"x\",\"changes\":[]}");
            using (var w = new StreamWriter(zip.CreateEntry("../evil.txt").Open()))
                w.Write("x");
        }
        Assert.Contains("недопустимое имя", Assert.Throws<InvalidDataException>(() => ModPackage.Open(unsafeFile)).Message);

        var unknown = t.Sub("unknown.eckmod");
        using (var zip = ZipFile.Open(unknown, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open()))
            w.Write("{\"name\":\"x\",\"changes\":[{\"kind\":\"script\",\"package\":\"Resource.rpk\",\"entry\":\"a.rfc\"}]}");
        Assert.Contains("неизвестный вид", Assert.Throws<InvalidDataException>(() => ModPackage.Open(unknown)).Message);

        File.WriteAllText(t.Sub("text.eckmod"), "not a zip");
        Assert.Throws<InvalidDataException>(() => ModPackage.Open(t.Sub("text.eckmod")));
    }

    /// <summary>A mod with id "test-<paramref name="name"/>" whose only change is <paramref name="entry"/> of Resource.rpk.</summary>
    private static ModPackage ModOn(GameData game, TempDir t, string name, string version, string entry, byte[] data, params ModRequirement[] requires)
    {
        var target = new AssetPath("Resource.rpk", entry);
        var file = t.Sub($"{name} {version}{ModManifest.Extension}");
        ModBuilder.Build(game, "test-" + name, new ModInfo(name, "Автор", version, "", requires),
            new ModContent([new BuiltLevel("levels/" + entry, target, data, 1)], null), file);
        return ModPackage.Open(file);
    }

    private static ModRequirement Needs(string name, string? version) => new() { Id = "test-" + name, Name = name, MinVersion = version };

    [SkippableFact]
    public void Mods_requiring_others_are_checked_and_installed_after_them()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var install = GameInstall.TryOpen(FakeGame(t), out _)!;
        using var game = GameData.Open(install);
        var a = ModOn(game, t, "A", "1.2", "level.rfc", Edited());
        var b = ModOn(game, t, "B", "1.0", "title.rfi", "changed by B"u8.ToArray(), ModRequirement.Of(a.Manifest));
        // a mod without requirements stays format 1 (older installers read it); with them it is format 2
        Assert.Equal(ModManifest.BaseFormat, a.Manifest.Format);
        Assert.Null(a.Manifest.Requires);
        Assert.DoesNotContain("requires", Encoding.UTF8.GetString(a.File(ModManifest.FileName)!));
        Assert.Equal(ModManifest.RequiresFormat, b.Manifest.Format);
        var r = Assert.Single(b.Manifest.Requires!);
        Assert.Equal(("test-A", "A", "1.2"), (r.Id, r.Name, r.MinVersion));
        Assert.Contains("«A» 1.2 или новее", Encoding.UTF8.GetString(b.File(ModManifest.ReadmeName)!));

        // the required mod is missing
        var alone = ModInstaller.Plan(game, [b]);
        Assert.Contains("требует мод «A» 1.2 или новее — добавьте его", Assert.Single(alone.Problems));
        Assert.Throws<InvalidOperationException>(() => ModInstaller.Install(game, [b], t.Sub("Copy")));
        Assert.False(Directory.Exists(t.Sub("Copy")));

        // the player's order is turned round: A goes first
        var plan = ModInstaller.Plan(game, [b, a]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(["A", "B"], plan.Mods.Select(m => m.Manifest.Name));
        Assert.Contains(plan.Warnings, w => w.StartsWith("Порядок установки: «A» 1.2, «B» 1.0"));
        Assert.DoesNotContain(ModInstaller.Plan(game, [a, b]).Warnings, w => w.StartsWith("Порядок"));
        var copy = t.Sub("Copy");
        ModInstaller.Install(game, [b, a], copy);
        Assert.Equal(["A", "B"], ModInstaller.ReadCopy(copy)!.Mods.Select(m => m.Name));
        Assert.Equal("changed by B", Encoding.ASCII.GetString(Entry(Path.Combine(copy, "Resource.rpk"), "title.rfi")));
        Assert.Equal(Edited(), Entry(Path.Combine(copy, "Resource.rpk"), "level.rfc"));

        // an older version than asked
        var newer = ModOn(game, t, "C", "1.0", "level.rft", "c"u8.ToArray(), Needs("A", "1.10"));
        Assert.Contains("нужна версия новее", Assert.Single(ModInstaller.Plan(game, [a, newer]).Problems));
        // the same mod twice
        var a2 = ModOn(game, t, "A", "1.3", "level.rfc", Edited(0x33));
        Assert.Contains("один и тот же мод", Assert.Single(ModInstaller.Plan(game, [a, a2]).Problems));
        // a ring: D needs E, E needs D
        var d = ModOn(game, t, "D", "1.0", "level.rft", "d"u8.ToArray(), Needs("E", null));
        var e = ModOn(game, t, "E", "1.0", "title.rfi", "e"u8.ToArray(), Needs("D", null));
        Assert.Contains("по кругу", Assert.Single(ModInstaller.Plan(game, [d, e]).Problems));
        // a mod cannot require itself
        Assert.Throws<ArgumentException>(() => ModOn(game, t, "F", "1.0", "title.rfi", "f"u8.ToArray(), Needs("F", null)));
    }

    [Theory]
    [InlineData("1.10", "1.9", 1)]
    [InlineData("1.0", "1.0.0", 0)]
    [InlineData("v2", "1.9.9", 1)]
    [InlineData("1.0-beta", "1.0", -1)]
    [InlineData("1.0b", "1.0a", 1)]
    [InlineData("", "0", 0)]
    public void Mod_versions_compare_part_by_part(string a, string b, int sign)
    {
        Assert.Equal(sign, ModOrder.CompareVersions(a, b));
        Assert.Equal(-sign, ModOrder.CompareVersions(b, a));
    }

    /// <summary>A copy of a mod file with its inner files changed by <paramref name="change"/>.</summary>
    private static string Rewrite(string from, string to, Func<string, byte[], byte[]> change)
    {
        using var src = ZipFile.OpenRead(from);
        using var dst = ZipFile.Open(to, ZipArchiveMode.Create);
        foreach (var e in src.Entries)
        {
            using var ms = new MemoryStream();
            using (var s = e.Open())
                s.CopyTo(ms);
            var data = change(e.FullName, ms.ToArray());
            using var o = dst.CreateEntry(e.FullName).Open();
            o.Write(data);
        }
        return to;
    }

    [SkippableFact]
    public void Real_project_mod_rebuilds_the_edited_level_and_items_from_the_game()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Проверка мода", install);
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var moved = doc.Placements.First(p => p.SubChunks.Count == 0);
        doc.Move(moved, moved.LocalMatrix * Matrix4x4.CreateTranslation(120, 0, -80));
        doc.AddInstance(109, Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(-120, 10, 0)), "Bottle 03");
        var level = doc.Write();
        project.SaveLevel(StoryStart.Level, level, doc.Edits);
        var items = new ItemEdits();
        items.Set(12, "Falchion", "value", 777);
        items.Save(project);

        var content = ModBuilder.Collect(game, project);
        var built = ModBuilder.Build(game, project.Id, new ModInfo("Проверка"), content, t.Sub("check.eckmod"));
        var mod = ModPackage.Open(built.File);
        Assert.Equal([ModChangeKind.Patch, ModChangeKind.Items], mod.Manifest.Changes.Select(c => c.Kind));
        Assert.True(mod.Size < 64_000, $"мод {mod.Size:N0} байт");
        output.WriteLine($"exanima01 {level.Length:N0} bytes, mod {mod.Size:N0} bytes; {string.Join(" | ", mod.Lines)}");

        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        var resource = Assert.Single(plan.Overrides);
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Resource.rpk"));
        var made = resource.BuildItems(archive).ToDictionary(i => i.Name, i =>
        {
            using var ms = new MemoryStream();
            i.Data.CopyTo(ms);
            return ms.ToArray();
        });
        Assert.Equal(level, made["exanima01.rfc"]);
        Assert.Equal(items.Apply(game.Read(ItemEdits.Target)), made["objdb.rdb"]);
        Assert.Equal(archive.Entries.Count, made.Count);

        // the start room in place of the first level: its own level, the old terrain left out
        var project2 = EckProject.Create(t.Sub("Project2"), "Комната", install);
        StartLevels.Choose(project2, StartLevels.Room);
        var room = ModBuilder.Build(game, project2.Id, new ModInfo("Комната"), ModBuilder.Collect(game, project2, startRoom: true), t.Sub("room.eckmod"));
        var roomMod = ModPackage.Open(room.File);
        Assert.Equal([ModChangeKind.Patch, ModChangeKind.Remove], roomMod.Manifest.Changes.Select(c => c.Kind));
        Assert.Equal(StoryStart.Terrain.Entry, roomMod.Manifest.Changes[1].Entry);
        Assert.True(ModInstaller.Plan(game, [roomMod]).CanInstall);
        output.WriteLine($"start room mod {roomMod.Size:N0} bytes; {string.Join(" | ", roomMod.Lines)}");
        // the room's torches are of the model of the torch the game lays at the start: the copy's game lays none, nor its Derrin (0.9.50)
        Assert.Equal((ModManifest.StartFormat, true, (Vector3?)null), (roomMod.Manifest.Format, roomMod.Manifest.Start!.OwnLevel, roomMod.Manifest.Start.Feet));
        Assert.Equal(["S4", "S5"], ModInstaller.StartPatches(game, ModInstaller.Plan(game, [roomMod])).Select(p => p.Id).Order());
        // the character put elsewhere: the player's game begins there
        LevelStarts.Keep(project2, StartRoomLevel.ProjectSource, new StandPlace(new Vector3(8300, 0, 4350), MathF.PI));
        var placed = ModPackage.Open(ModBuilder.Build(game, project2.Id, new ModInfo("Комната"), ModBuilder.Collect(game, project2, startRoom: true), t.Sub("moved.eckmod")).File);
        Assert.True(Vector3.Distance(new Vector3(8300, 0, 4350), placed.Manifest.Start!.Feet!.Value) < 0.01f);
        var patches = ModInstaller.StartPatches(game, ModInstaller.Plan(game, [placed]));
        Assert.Equal(["S1", "S2", "S3", "S4", "S5", "S8", "S9", "SA"], patches.Select(p => p.Id).Order());
        Assert.Equal(8400f, BitConverter.ToSingle(patches.Single(p => p.Id == "S1").Patched));
        // the game's own torch at its own first level: nothing to change, the author's place alone is written, Derrin stays
        var story = ModInstaller.Plan(game, [mod]);
        Assert.Empty(ModInstaller.StartPatches(game, story));
        LevelStarts.Keep(project, StoryStart.Level, new StandPlace(new Vector3(6000, 0, 3900), 0));
        var elsewhere = ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo("Меч"), ModBuilder.Collect(game, project), t.Sub("elsewhere.eckmod")).File);
        Assert.Equal(["S1", "S2", "S3", "S5", "S6", "S7", "S8", "S9", "SA"], ModInstaller.StartPatches(game, ModInstaller.Plan(game, [elsewhere])).Select(p => p.Id).Order());
        // the first level has one place: the room stands there, the edits of the game's own are left out and that is said
        StartLevels.Choose(project, StartLevels.Room);
        var whole = ModBuilder.Collect(game, project, startRoom: true);
        Assert.Equal(StoryStart.Level, Assert.Single(whole.Levels).Target);
        Assert.Contains(whole.Notes, n => n.Contains("exanima01 не вошли"));
    }
}
