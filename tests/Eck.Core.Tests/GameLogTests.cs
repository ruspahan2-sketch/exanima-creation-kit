using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>The game's own log of a test copy (<see cref="GameLog"/>, ТЗ §14).</summary>
public class GameLogTests
{
    [Fact]
    public void The_log_of_a_copy_is_read_and_its_problems_found()
    {
        using var t = new TempDir();
        var copy = t.Sub("copy");
        Assert.Empty(GameLog.Read(copy));
        Assert.Equal("Игра закрыта; журнала игры нет.", GameLog.Summary([], 0));
        Directory.CreateDirectory(Path.Combine(copy, "Userdata"));
        // as the game writes it (CRLF), a clean start
        File.WriteAllText(GameLog.PathOf(copy), "Version: V 0.9.5.2g\r\nSystem: 12 CPU cores detected.\r\nSystem: OpenGL Version 4.6.0 NVIDIA 621.14\r\nAudio Device: OpenAL Soft\r\n");
        var lines = GameLog.Read(copy);
        Assert.Equal(4, lines.Count);
        Assert.Empty(GameLog.Problems(lines));
        Assert.Equal("Игра закрыта; в журнале игры (4 строк) ошибок нет.", GameLog.Summary(lines, 0));
        // the start that broke (RESEARCH.md §4.11)
        File.AppendAllText(GameLog.PathOf(copy), "Unknown application error\r\n");
        lines = GameLog.Read(copy);
        Assert.Equal(["Unknown application error"], GameLog.Problems(lines));
        Assert.StartsWith("Игра закрыта с кодом 1; в журнале игры ошибок: 1 — Unknown application error", GameLog.Summary(lines, 1));
        // the game may still hold the file open
        using (new FileStream(GameLog.PathOf(copy), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal(5, GameLog.Read(copy).Count);
    }
}
