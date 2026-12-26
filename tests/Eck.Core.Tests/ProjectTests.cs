using System.Text;
using Eck.Core.Formats.Rfp;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Tests;

public class ProjectTests
{
    [Fact]
    public void Project_with_scene_survives_save_and_reopen()
    {
        using var t = new TempDir();
        var dir = t.Sub("Мой проект");
        var p = EckProject.Create(dir, "Тестовый проект", null);
        var (rel, scene) = p.CreateScene("Первая сцена");
        scene.Objects.Add(new SceneObject { Name = "Полка", Asset = "Objects.rpk/apothshelf01", Position = [100.5f, 0, -20], Rotation = [0, 90, 0] });
        scene.Objects.Add(new SceneObject { Name = "Шлем", Asset = "Characters.rpk/armet___b", Scale = [2, 2, 2] });
        scene.Save(p.ScenePath(rel), p.BackupDirectory);
        p.Save();

        var p2 = EckProject.Load(dir);
        Assert.Equal("Тестовый проект", p2.Name);
        Assert.Equal(p.Id, p2.Id);
        Assert.Equal([rel], p2.Scenes);
        var s2 = SceneDocument.Load(p2.ScenePath(p2.Scenes[0]));
        Assert.Equal("Первая сцена", s2.Name);
        Assert.Equal(2, s2.Objects.Count);
        Assert.Equal(scene.Objects[0].Id, s2.Objects[0].Id);
        Assert.Equal([100.5f, 0, -20], s2.Objects[0].Position);
        Assert.Equal([0, 90, 0], s2.Objects[0].Rotation);
        Assert.Equal([2, 2, 2], s2.Objects[1].Scale);
        Assert.Equal("Objects.rpk/apothshelf01", s2.Objects[0].AssetRef!.Value.ToString());
        // the file stays readable for people: Cyrillic is not escaped
        Assert.Contains("Полка", File.ReadAllText(p2.ScenePath(rel)));
    }

    [Fact]
    public void History_and_archive_of_a_project()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        foreach (var f in new[] { "builds", "logs" })
            Assert.True(Directory.Exists(Path.Combine(p.Directory, f)), f);
        Assert.Empty(p.History());
        p.SaveLevel(new Eck.Core.Assets.AssetPath("Resource.rpk", "exanima01.rfc"), [1, 2, 3], 4);
        p.Note("Проверка");
        var history = p.History();
        Assert.Equal(2, history.Count);
        Assert.Contains("Уровень Resource.rpk/exanima01.rfc: сохранён (levels/exanima01.rfc, правок 4)", history[0]);
        Assert.EndsWith("Проверка", history[1]);

        File.WriteAllText(Path.Combine(p.ExportDirectory, "big.bin"), "extracted");
        File.WriteAllText(Path.Combine(p.BuildDirectory, "mod.eckmod"), "built");
        var zip = p.Archive();
        Assert.StartsWith(p.BackupDirectory, zip);
        using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            var names = archive.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("project.eck.json", names);
            Assert.Contains("levels/exanima01.rfc", names);
            Assert.Contains("logs/history.log", names);
            Assert.DoesNotContain(names, n => n.StartsWith("exports/") || n.StartsWith("builds/") || n.StartsWith("backups/"));
        }
        // unpacked elsewhere it opens with its level
        var moved = t.Sub("moved");
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, moved);
        var again = EckProject.Load(moved);
        Assert.Equal(p.Id, again.Id);
        Assert.NotNull(again.FindLevel(new Eck.Core.Assets.AssetPath("Resource.rpk", "exanima01.rfc")));
        Assert.Contains(p.History(), l => l.Contains("Резервная копия проекта"));
    }

    [Fact]
    public void Saving_twice_keeps_a_backup()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        p.Save();
        Assert.NotEmpty(Directory.GetFiles(p.BackupDirectory, "project.eck.json.*.bak"));
    }

    [Fact]
    public void Create_refuses_non_empty_folder_and_existing_project()
    {
        using var t = new TempDir();
        File.WriteAllText(t.Sub("x.txt"), "user file");
        Assert.Throws<IOException>(() => EckProject.Create(t.Path, "P", null));
        Assert.True(File.Exists(t.Sub("x.txt")));
    }

    [Fact]
    public void Broken_values_in_a_hand_edited_scene_are_repaired()
    {
        using var t = new TempDir();
        var path = t.Sub("s.scene.json");
        File.WriteAllText(path, """
            { "format": 1, "name": "S", "objects": [
              { "id": "a", "name": "ok", "asset": "Objlib.rpk/x", "position": [1,2,3] },
              { "id": "a", "name": "dup", "asset": "Objlib.rpk/y", "position": [1,2], "scale": [0,1,1] },
            ] }
            """);
        var s = SceneDocument.Load(path);
        Assert.Equal(2, s.Objects.Count);
        Assert.NotEqual(s.Objects[0].Id, s.Objects[1].Id);
        Assert.Equal([1, 2, 0], s.Objects[1].Position);
        Assert.Equal([1, 1, 1], s.Objects[1].Scale);
    }

    [Fact]
    public void Corrupt_project_file_gives_a_clear_error()
    {
        using var t = new TempDir();
        File.WriteAllText(t.Sub(EckProject.FileName), "{ not json");
        var ex = Assert.Throws<InvalidDataException>(() => EckProject.Load(t.Path));
        Assert.Contains("backups", ex.Message);
    }

    [Fact]
    public void Newer_format_is_refused()
    {
        using var t = new TempDir();
        File.WriteAllText(t.Sub(EckProject.FileName), "{ \"format\": 99, \"name\": \"x\" }");
        Assert.Throws<InvalidDataException>(() => EckProject.Load(t.Path));
    }

    [Fact]
    public void Scene_paths_cannot_leave_the_project()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        Assert.Throws<InvalidDataException>(() => p.ScenePath("../outside.scene.json"));
    }
}

public class SafetyTests
{
    [Fact]
    public void Protected_folders_refuse_every_write()
    {
        using var t = new TempDir();
        var game = t.Sub("game");
        Directory.CreateDirectory(game);
        SafeFiles.Protect(game);
        Assert.Throws<UnauthorizedAccessException>(() => SafeFiles.WriteAllText(Path.Combine(game, "x.txt"), "x"));
        Assert.Throws<UnauthorizedAccessException>(() => RpkWriter.Write(Path.Combine(game, "sub", "a.rpk"), []));
        Assert.Throws<UnauthorizedAccessException>(() => EckProject.Create(Path.Combine(game, "proj"), "P", null));
        Assert.False(File.Exists(Path.Combine(game, "x.txt")));
        SafeFiles.WriteAllText(t.Sub("game2") + "/ok.txt", "ok"); // a sibling with a common prefix is not protected
    }

    /// <summary>A file somebody holds for a moment (an antivirus in an exe just written, a game just closed) is written a little later (0.9.51).</summary>
    [SkippableFact]
    public void A_file_held_for_a_moment_is_written_when_it_is_let_go()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var file = t.Sub("exe");
        File.WriteAllText(file, "old");
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        // a thread of its own: a task waits for its turn behind the heavy tests beside it, now and then longer than the two seconds
        var release = new Thread(() =>
        {
            Thread.Sleep(400);
            held.Dispose();
        });
        release.Start();
        SafeFiles.WriteAllText(file, "new");
        release.Join();
        Assert.Equal("new", File.ReadAllText(file));
        // held for good: the error comes, and nothing of the try is left behind
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => SafeFiles.WriteAllText(file, "newer"));
        Assert.Equal("new", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!, "*exe*"));
    }

    [Theory]
    [InlineData("con", "_con")]
    [InlineData("a:b?c", "a_b_c")]
    [InlineData("axedn head 01", "axedn head 01")]
    public void Entry_names_become_safe_file_names(string name, string expected)
    {
        Assert.Equal(expected, SafeFiles.SafeFileName(name));
    }

    [Fact]
    public void Vdf_library_list_is_read()
    {
        var root = VdfNode.Parse("""
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam"  "apps" { "228980" "1" } }
                "1" { "path" "D:\\SteamLibrary" // comment
                      "apps" { "362490" "8000000000" } }
            }
            """);
        var libs = root.Child("libraryfolders")!.Children.Values.Select(c => c.Value("path")).ToList();
        Assert.Equal(["C:\\Program Files (x86)\\Steam", "D:\\SteamLibrary"], libs);
        Assert.Equal("8000000000", root.Child("libraryfolders")!.Child("1")!.Child("apps")!.Value("362490"));
    }

    [SkippableFact]
    public void Installed_game_version_is_detected()
    {
        var game = RealGame.Require();
        Assert.False(string.IsNullOrEmpty(game.Version.FileVersion));
        Assert.Equal(64, game.Version.Sha256.Length);
        if (game.Version.IsKnown)
            Assert.Equal(game.Version.Known!.Version, game.Version.DisplayVersion);
    }
}

public class PlaytestTests
{
    private static string FakeGame(TempDir t)
    {
        var g = t.Sub("FakeGame");
        Directory.CreateDirectory(g);
        File.WriteAllBytes(Path.Combine(g, GameInstall.ExeName), "MZ fake exe"u8.ToArray());
        File.WriteAllBytes(Path.Combine(g, "Exanima.rfp"), new RfpFile().ToBytes());
        RpkWriter.Write(Path.Combine(g, "Resource.rpk"), [new RpkItem("title.rfi", RpkSource.FromBytes("original"u8.ToArray()))]);
        RpkWriter.Write(Path.Combine(g, "Textures.rpk"), [new RpkItem("t", RpkSource.FromBytes("tex"u8.ToArray()))]);
        return g;
    }

    [SkippableFact]
    public void Playtest_copy_links_packages_and_never_touches_the_original()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var gameDir = FakeGame(t);
        var install = GameInstall.TryOpen(gameDir, out var problem);
        Assert.True(install != null, problem);
        var originalBytes = File.ReadAllBytes(Path.Combine(gameDir, "Resource.rpk"));
        var copy = t.Sub("Playtest");

        var res = PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions());
        Assert.Equal(["Resource.rpk", "Textures.rpk"], res.Linked.Order());
        Assert.Equal(2, SafeFiles.GetLinkCount(Path.Combine(gameDir, "Resource.rpk")));
        var ini = IniLines.Parse(File.ReadAllLines(Path.Combine(copy, "Userdata", "Exanima.ini")));
        Assert.Equal("0", ini["Fullscreen"]);
        Assert.Equal("1280", ini["WindowWidth"]);

        // rebuild one package in the copy
        var over = new PackageOverride("Resource.rpk", a => RpkWriter.Rebuild(a, new Dictionary<string, byte[]> { ["title.rfi"] = "modded"u8.ToArray() }));
        var res2 = PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions(), [over]);
        Assert.Equal(["Textures.rpk"], res2.Linked);
        Assert.Equal(["Resource.rpk"], res2.Rebuilt);
        Assert.Equal(originalBytes, File.ReadAllBytes(Path.Combine(gameDir, "Resource.rpk")));
        Assert.Equal(1, SafeFiles.GetLinkCount(Path.Combine(gameDir, "Resource.rpk")));
        Assert.Equal(2, SafeFiles.GetLinkCount(Path.Combine(gameDir, "Textures.rpk")));
        using var a = RpkArchive.Open(Path.Combine(copy, "Resource.rpk"));
        Assert.Equal("modded", Encoding.ASCII.GetString(a.Read(a.Entries[0])));
    }

    [SkippableFact]
    public void Playtest_copy_leaves_mod_loaders_out_unless_asked()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var gameDir = FakeGame(t);
        File.WriteAllBytes(Path.Combine(gameDir, "winmm.dll"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(gameDir, "exanima_coop.dll"), [4, 5]);
        File.WriteAllBytes(Path.Combine(gameDir, "steam_api64.dll"), [6]);
        var install = GameInstall.TryOpen(gameDir, out var problem);
        Assert.True(install != null, problem);
        var copy = t.Sub("Playtest");

        var res = PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions());
        Assert.Equal(["exanima_coop.dll", "winmm.dll"], res.SkippedMods.Order());
        Assert.False(File.Exists(Path.Combine(copy, "winmm.dll")));
        Assert.True(File.Exists(Path.Combine(copy, "steam_api64.dll")));
        Assert.True(File.Exists(Path.Combine(gameDir, "winmm.dll")));

        var withMods = PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions(CopyMods: true));
        Assert.Empty(withMods.SkippedMods);
        Assert.True(File.Exists(Path.Combine(copy, "winmm.dll")));
    }

    [SkippableFact]
    public void Playtest_copy_stays_usable_when_an_old_file_is_held()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var install = GameInstall.TryOpen(FakeGame(t), out var problem);
        Assert.True(install != null, problem);
        var copy = t.Sub("Playtest");
        PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions());
        // the game started from the copy holds its files: the rebuild stops with a clear message…
        using (File.Open(Path.Combine(copy, GameInstall.ExeName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var ex = Assert.Throws<IOException>(() => PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions()));
            Assert.Contains("держит другая программа", ex.Message);
        }
        // …and the folder is still the kit's copy: once the game is closed, the next rebuild works
        Assert.True(File.Exists(Path.Combine(copy, PlaytestBuilder.MarkerFile)));
        PlaytestBuilder.Prepare(install!, copy, new PlaytestOptions());
        Assert.True(File.Exists(Path.Combine(copy, GameInstall.ExeName)));
    }

    [Fact]
    public void Playtest_refuses_folders_inside_the_game_or_foreign_folders()
    {
        using var t = new TempDir();
        var install = GameInstall.TryOpen(FakeGame(t), out _)!;
        Assert.Throws<InvalidOperationException>(() => PlaytestBuilder.Prepare(install, Path.Combine(install.Directory, "pt"), new PlaytestOptions()));
        var foreign = t.Sub("UserFolder");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "keep.txt"), "x");
        Assert.Throws<IOException>(() => PlaytestBuilder.Prepare(install, foreign, new PlaytestOptions()));
        Assert.True(File.Exists(Path.Combine(foreign, "keep.txt")));
    }

    [Fact]
    public void Ini_overrides_keep_unknown_lines_and_order()
    {
        var lines = IniLines.Apply(["FirstRun = 1", "PerfIndex = 35.77", "Fullscreen = 1"], new Dictionary<string, string> { ["Fullscreen"] = "0", ["WindowWidth"] = "1280" });
        Assert.Equal(["FirstRun = 1", "PerfIndex = 35.77", "Fullscreen = 0", "WindowWidth = 1280"], lines);
    }
}
