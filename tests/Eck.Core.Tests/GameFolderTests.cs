using Eck.Core.Game;

namespace Eck.Core.Tests;

/// <summary>The game folder a person picks in the editor (<see cref="GameInstall.Find"/>, ТЗ §14).</summary>
public class GameFolderTests
{
    private static string FakeGame(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in GameInstall.RequiredFiles)
            File.WriteAllBytes(Path.Combine(dir, f), [0x4D, 0x5A, 0, 0]);
        return dir;
    }

    [Fact]
    public void The_game_is_found_in_the_folder_or_one_level_down()
    {
        using var t = new TempDir();
        // the folder of the game itself
        var game = FakeGame(Path.Combine(t.Sub("lib"), "steamapps", "common", "Exanima"));
        Assert.Equal(Path.GetFullPath(game), GameInstall.Find(game, out var problem)?.Directory);
        Assert.Equal("", problem);
        // one level too high: …\common, …\steamapps, the Steam library
        foreach (var up in new[] { Path.GetDirectoryName(game)!, Path.GetDirectoryName(Path.GetDirectoryName(game))!, t.Sub("lib") })
            Assert.Equal(Path.GetFullPath(game), GameInstall.Find(up, out _)?.Directory);
        // not the game: the problem of the folder itself, with what is missing
        var empty = Directory.CreateDirectory(t.Sub("empty")).FullName;
        Assert.Null(GameInstall.Find(empty, out problem));
        Assert.Contains("Exanima.exe", problem);
        Assert.Contains(empty, problem);
        Assert.Null(GameInstall.Find(Path.Combine(empty, "none"), out problem));
        Assert.StartsWith("Папка не найдена", problem);
        Assert.Null(GameInstall.Find("", out problem));
        // a folder with only part of the files is not the game
        var part = Directory.CreateDirectory(t.Sub("part")).FullName;
        File.WriteAllBytes(Path.Combine(part, GameInstall.ExeName), [0x4D, 0x5A]);
        Assert.Null(GameInstall.Find(part, out problem));
        Assert.Contains("Resource.rpk", problem);
        Assert.DoesNotContain("Exanima.exe", problem);
    }
}
