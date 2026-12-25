using System.Text;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Mods;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>«Сборка игры» (the user's point 84, <see cref="GameBuild"/>) and the kit's own mods (point 85, <see cref="KitMods"/>).</summary>
public sealed class GameBuildTests
{
    private static GameInstallPlace At(string dir, GameData game) => new(dir, game.Install.Directory);

    [SkippableFact]
    public void The_views_are_a_small_mod_of_their_own_that_changes_nothing_of_the_game()
    {
        using var t = new TempDir();
        var file = KitMods.Write(KitMods.Views, t.Sub("mods"));
        Assert.EndsWith(".eckmod", file);
        Assert.True(new FileInfo(file).Length < 8192);
        var m = ModPackage.Open(file);
        Assert.Equal((KitMods.Views, KitMods.ViewsId, ModManifest.FeatureFormat, 0), (ModShelf.FeatureOf(m.Manifest), m.Manifest.Id, m.Manifest.Format, m.Manifest.Changes.Count));
        Assert.Equal(KitMods.About(KitMods.Views), Assert.Single(m.Lines));
        // the same file again is left alone, so its sum stays; another file under its name is not
        var written = File.GetLastWriteTimeUtc(file);
        File.SetLastWriteTimeUtc(file, written.AddHours(-1));
        Assert.Equal(file, KitMods.Write(KitMods.Views, t.Sub("mods")));
        Assert.Equal(written.AddHours(-1), File.GetLastWriteTimeUtc(file));
        File.WriteAllText(file, "something else");
        KitMods.Write(KitMods.Views, t.Sub("mods"));
        Assert.Equal(KitMods.ViewsId, ModPackage.Open(file).Manifest.Id);
        // a wish no module of this kit knows is no mod for it
        var other = t.Sub("other.eckmod");
        using (var zip = System.IO.Compression.ZipFile.Open(other, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open()))
            w.Write("{\"name\":\"Небо\",\"id\":\"x\",\"feature\":\"flight\",\"changes\":[]}");
        Assert.Contains("Обновите установщик", Assert.Throws<InvalidDataException>(() => ModPackage.Open(other)).Message);
    }

    /// <summary>The user's point 91: the game together, saving and loading are mods like the views, and a copy has them unless its player does not want them.</summary>
    [SkippableFact]
    public void The_game_together_and_the_saves_are_mods_of_their_own()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        Assert.Equal([KitMods.Network, KitMods.Saves, KitMods.Views], KitMods.All);
        Assert.Equal([KitMods.Network, KitMods.Saves], KitMods.Usual);
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(ModShelfTests.FakeGame(t), out _)!);
        var files = KitMods.All.Select(f => KitMods.Write(f, t.Sub("mods"))).ToList();
        Assert.Equal(["Сетевая игра 1.0.eckmod", "Сохранение и загрузка 1.0.eckmod"], files.Take(2).Select(f => Path.GetFileName(f)!));
        foreach (var (feature, file) in KitMods.All.Zip(files))
        {
            var m = ModPackage.Open(file);
            Assert.Equal((feature, "eck." + feature, 0), (ModShelf.FeatureOf(m.Manifest), m.Manifest.Id, m.Manifest.Changes.Count));
            Assert.Equal(KitMods.About(feature), Assert.Single(m.Lines));
            Assert.NotEmpty(KitMods.Short(feature));
        }
        // they alone are enough for a copy, and change nothing in the number two players compare
        var dir = t.Sub("Игра");
        var made = ModInstaller.Install(game, files.Take(2).Select(ModPackage.Open).ToList(), dir, new ModInstallOptions { Plain = true, Helper = t.Sub("none.exe") });
        Assert.Equal(2, made.Info.Mods.Count);
        var shelf = ModShelf.Read(dir)!;
        Assert.Equal(0u, shelf.Print);
        Assert.All(shelf.Mods, m => Assert.True(m is { On: true, In: true, Way: ShelfWay.Module }));
        // what the module reads beside them says that they go by their mods
        Assert.Contains("mod 1", Encoding.Latin1.GetString(TogetherFile.Offer(byMod: true)).Split('\n'));
        Assert.DoesNotContain("mod 1", Encoding.Latin1.GetString(TogetherFile.Offer()).Split('\n'));
        Assert.Contains("mod 1", Encoding.Latin1.GetString(SlotsFile.Write(new SavesOf(true), quick: false, byMod: true)).Split('\n'));
        Assert.DoesNotContain("mod 1", Encoding.Latin1.GetString(SlotsFile.Write(new SavesOf(true), quick: true)).Split('\n'));
        // whoever installs again without one of them has it switched off; building anew out of the menu of the game leaves them alone
        ModInstaller.Install(game, [ModPackage.Open(files[1])], dir, new ModInstallOptions { Plain = true, Helper = t.Sub("none.exe") });
        Assert.Equal([(KitMods.SavesId, true), (KitMods.NetworkId, false)], ModShelf.Read(dir)!.Mods.Select(m => (m.Id, m.On)));
        ModShelf.Switch(dir, KitMods.NetworkId, true);
        ModShelf.Apply(dir);
        Assert.All(ModShelf.Read(dir)!.Mods, m => Assert.True(m is { On: true, In: true }));
        // one is switched off, and the others stay as they are
        Assert.False(ModShelf.Switch(dir, KitMods.NetworkId, false)!.On);
        Assert.True(ModShelf.Read(dir)!.Mods.Single(m => m.Id == KitMods.SavesId) is { On: true, In: true });
        // a project that was built by 0.9.78 knew the views alone: what has come since goes with it
        var wish = System.Text.Json.JsonSerializer.Deserialize<Projects.GameBuildWish>("{\"kit\":[]}", Projects.EckJson.Options)!;
        Assert.Equal([KitMods.Views], wish.KitKnown);
    }

    [SkippableFact]
    public void A_players_copy_has_the_key_and_the_item_of_the_views_in_its_own_language()
    {
        using var game = GameData.Open(RealGame.Require());
        var o = new PlayOptions(Bodies: false, Bars: false, Talk: false) { ViewByMod = true };
        // (the first call makes the letters of the game known to .NET)
        var bytes = PlayFile.Write(game, o);
        var text = Encoding.GetEncoding(1251);
        var russian = text.GetString(bytes).Split('\n');
        Assert.Contains("views 71 0", russian);
        Assert.Contains("say item1 ВИД ИЗ-ЗА ПЛЕЧА", russian);
        Assert.Contains("en say item1 OVER THE SHOULDER", russian);
        Assert.Contains("say views G: вид из-за плеча, из глаз", russian);
        Assert.DoesNotContain(russian, l => l.StartsWith("view ") || l.StartsWith("say hint") || l.StartsWith("save "));
        // without Russian letters the English words are the only ones
        var english = text.GetString(PlayFile.Write(game, o, russian: false)).Split('\n');
        Assert.Contains("say item1 OVER THE SHOULDER", english);
        Assert.DoesNotContain(english, l => l.StartsWith("en ") || l.Any(c => c > 127));
        // the kit's test copy has them whatever its mods are
        Assert.Contains("view 71 1", text.GetString(PlayFile.Write(game, new PlayOptions(View: true, First: PlayView.Behind))).Split('\n'));
    }

    [SkippableFact]
    public void A_game_is_built_of_mods_in_one_go_and_built_anew_in_the_same_folder()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(ModShelfTests.FakeGame(t), out _)!);
        var other = ModShelfTests.Mod(game, t, "Пещера", "a.rfc");
        var dir = t.Sub("Игра");
        var said = new List<string>();
        var o = new GameBuildOptions(new ModInfo("Мой мод"), dir) { Others = [other.FilePath], Kit = [KitMods.Views], Helper = t.Sub("none.exe") };
        var first = GameBuild.Make(game, null, o, new Now(said));
        Assert.False(first.Anew);
        Assert.Null(first.Mod);
        Assert.Equal("a.rfc by Пещера 1.0", ModShelfTests.Entry(dir, "a.rfc"));
        var shelf = ModShelf.Read(dir)!;
        Assert.Equal([("Виды из-за плеча и из глаз", ShelfWay.Module), ("Пещера", ShelfWay.Rebuild)], shelf.Mods.Select(m => (m.Title, m.Way)));
        Assert.All(shelf.Mods, m => Assert.True(m is { On: true, In: true }));
        Assert.NotEmpty(said);

        // the player has saved and has switched the views off; the next build takes another mod
        var save = Path.Combine(dir, "Userdata", "Exanima001.rsg");
        File.WriteAllText(save, "save");
        ModShelf.Switch(dir, KitMods.ViewsId, false);
        var second = GameBuild.Make(game, null, o with { Others = [ModShelfTests.Mod(game, t, "Башня", "b.rfc").FilePath], Kit = [] });
        Assert.True(second.Anew);
        Assert.Equal(("the game's a.rfc", "b.rfc by Башня 1.0", "save"), (ModShelfTests.Entry(dir, "a.rfc"), ModShelfTests.Entry(dir, "b.rfc"), File.ReadAllText(save)));
        shelf = ModShelf.Read(dir)!;
        Assert.True(shelf.Mods.Single(m => m.Title == "Пещера") is { On: false, In: false });
        Assert.True(shelf.Mods.Single(m => m.Title == "Башня") is { On: true, In: true });
        Assert.False(shelf.Mods.Single(m => m.Id == KitMods.ViewsId).On);
        Assert.Empty(Directory.EnumerateDirectories(dir, ".eck*"));

        // mods that do not go together: the game that is there stays as it is
        var clash = ModShelfTests.Mod(game, t, "Другая башня", "b.rfc");
        Assert.Throws<InvalidOperationException>(() => GameBuild.Make(game, null, o with { Others = [t.Sub("Башня.eckmod"), clash.FilePath] }));
        Assert.Equal("b.rfc by Башня 1.0", ModShelfTests.Entry(dir, "b.rfc"));
        // nothing at all: the game as it is, for a game together without mods
        Assert.Empty(GameBuild.Make(game, null, new GameBuildOptions(new ModInfo("Игра"), t.Sub("Просто"))).Game.Info.Mods);
    }

    [SkippableFact]
    public void Two_files_of_one_project_are_the_same_mod_whenever_and_by_whomever_they_are_built()
    {
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(ModShelfTests.FakeGame(t), out _)!);
        ModPackage Built(string file, string author, string data, string version = "1.0")
        {
            ModBuilder.Build(game, "one", new ModInfo("Мой мод " + author, author, version, "для " + author), new ModContent([new Levels.BuiltLevel("levels/a.rfc", new AssetPath("Resource.rpk", "a.rfc"), Encoding.UTF8.GetBytes(data), 1)], null), t.Sub(file));
            return ModPackage.Open(t.Sub(file));
        }
        ModPackage mine = Built("mine.eckmod", "Я", "пещера"), his = Built("his.eckmod", "Друг", "пещера");
        Assert.NotEqual(mine.Sha256, his.Sha256);
        Assert.Equal(mine.Content, his.Content);
        Assert.NotEqual(mine.Content, Built("other.eckmod", "Я", "башня").Content);
        Assert.NotEqual(mine.Content, Built("newer.eckmod", "Я", "пещера", "1.1").Content);
    }

    [SkippableFact]
    public void The_folder_is_told_to_be_wrong_before_anything_is_written()
    {
        using var t = new TempDir();
        using var game = GameData.Open(GameInstall.TryOpen(ModShelfTests.FakeGame(t), out _)!);
        Assert.Contains("папка самой игры", GameBuild.Problem(At(game.Install.Directory, game), out _));
        Assert.Contains("папка самой игры", GameBuild.Problem(At(Path.Combine(game.Install.Directory, "Мод"), game), out _));
        Assert.Contains("корень диска", GameBuild.Problem(At(Path.GetPathRoot(t.Path)!, game), out _));
        Assert.Contains("целиком", GameBuild.Problem(At("Мод", game), out _));
        Assert.Contains("целиком", GameBuild.Problem(At("  ", game), out _));
        Directory.CreateDirectory(t.Sub("Чужое"));
        Assert.Null(GameBuild.Problem(At(t.Sub("Чужое"), game), out var none));
        Assert.Null(none);
        File.WriteAllText(Path.Combine(t.Sub("Чужое"), "письмо.txt"), "моё");
        Assert.Contains("чужие файлы", GameBuild.Problem(At(t.Sub("Чужое"), game), out _));
        Assert.Throws<InvalidOperationException>(() => GameBuild.Make(game, null, new GameBuildOptions(new ModInfo("М"), t.Sub("Чужое"))));
        Assert.Equal("моё", File.ReadAllText(Path.Combine(t.Sub("Чужое"), "письмо.txt")));
    }

    [SkippableFact]
    public void The_first_level_has_one_place_and_the_projects_own_goes_before_the_edits_of_the_games()
    {
        using var t = new TempDir();
        using var game = GameData.Open(RealGame.Require());
        var project = Projects.EckProject.Create(t.Sub("Проект"), "Мой мод", game.Install);
        Levels.StartLevels.Choose(project, Levels.StartLevels.Room);
        project.ModMoves = false;
        var doc = new Levels.LevelDocument(Levels.StoryStart.Level, game.Read(Levels.StoryStart.Level));
        doc.AddPlacement("barrel wdo1 a01", System.Numerics.Matrix4x4.CreateTranslation(8100, 0, 4200));
        project.SaveLevel(Levels.StoryStart.Level, doc.Write(), 1);
        // without the first level of the project: the edits of the game's
        var story = ModBuilder.Collect(game, project);
        Assert.Equal(1, story.Levels.Count(l => l.Target.Equals(Levels.StoryStart.Level)));
        Assert.DoesNotContain(story.Notes, n => n.Contains("не вошли"));
        // with it: the room stands there, and it is said that the edits are not in
        var room = ModBuilder.Collect(game, project, startRoom: true);
        Assert.Equal(ModBuilder.StartRoomTitle, Assert.Single(room.Levels, l => l.Target.Equals(Levels.StoryStart.Level)).SceneFile);
        Assert.Contains(room.Notes, n => n.Contains("Правки уровня exanima01 не вошли"));
    }

    /// <summary>Said at once, not on another thread.</summary>
    private sealed class Now(List<string> to) : IProgress<string>
    {
        public void Report(string value) => to.Add(value);
    }
}
