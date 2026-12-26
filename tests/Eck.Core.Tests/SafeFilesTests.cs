using System.Diagnostics;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>
/// Files as somebody else may have them (0.9.81): a player's game was marked «read-only», the mark went over into the copy with the mods, Windows let nobody replace its exe, and all the installer said was «Access to the path is
/// denied.».
/// </summary>
public sealed class SafeFilesTests
{
    private static string Marked(string path, string text = "x")
    {
        File.WriteAllText(path, text);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        return path;
    }

    [SkippableFact]
    public void A_file_marked_read_only_can_be_deleted_and_its_other_name_keeps_the_mark()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var game = Marked(t.Sub("Apparel.rpk"), "of the game");
        var link = t.Sub("link.rpk");
        SafeFiles.CreateHardLink(link, game);
        Assert.Throws<UnauthorizedAccessException>(() => File.Delete(link));
        SafeFiles.Delete(link);
        Assert.False(File.Exists(link));
        Assert.Equal("of the game", File.ReadAllText(game));
        Assert.True(File.GetAttributes(game).HasFlag(FileAttributes.ReadOnly));
        // one with a single name; one that is not there
        SafeFiles.Delete(game);
        Assert.False(File.Exists(game));
        SafeFiles.Delete(game);
    }

    [SkippableFact]
    public void A_copy_is_a_plain_file_and_can_be_written_whatever_the_marks_of_the_first_are()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var game = Marked(t.Sub("Exanima.exe"), "exe");
        File.SetAttributes(game, FileAttributes.ReadOnly | FileAttributes.Hidden);
        var copy = t.Sub("copy.exe");
        SafeFiles.Copy(game, copy);
        Assert.Equal((FileAttributes)0, File.GetAttributes(copy) & (FileAttributes.ReadOnly | FileAttributes.Hidden));
        SafeFiles.WriteAllText(copy, "patched");
        Assert.Equal("patched", File.ReadAllText(copy));
        // over a copy an older installer has left
        Marked(t.Sub("left.exe"));
        SafeFiles.Copy(game, t.Sub("left.exe"));
        Assert.Equal("exe", File.ReadAllText(t.Sub("left.exe")));
        Assert.True(File.GetAttributes(game).HasFlag(FileAttributes.ReadOnly));
        File.SetAttributes(game, FileAttributes.Normal);
    }

    [SkippableFact]
    public void A_folder_goes_with_marked_files_and_what_a_link_to_a_folder_points_at_stays()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var dir = t.Sub("copy");
        Directory.CreateDirectory(Path.Combine(dir, "Mods"));
        Marked(Path.Combine(dir, "Exanima.exe"));
        Marked(Path.Combine(dir, "Mods", "a.eckmod"));
        var other = t.Sub("other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "save.rsg"), "mine");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(dir, "link")}\" \"{other}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
            p.WaitForExit();
        SafeFiles.DeleteFolder(dir);
        Assert.False(Directory.Exists(dir));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(other, "save.rsg")));
        SafeFiles.DeleteFolder(dir);
    }

    [SkippableFact]
    public void A_file_that_cannot_be_written_is_named_and_a_marked_one_is_left_alone()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        // (what somebody has marked himself, a file of his project, is not written over: he is told)
        var own = Marked(t.Sub("project.json"), "mine");
        var ex = Assert.Throws<UnauthorizedAccessException>(() => SafeFiles.WriteAllText(own, "ours"));
        Assert.Contains(own, ex.Message);
        Assert.Contains("Только чтение", ex.Message);
        Assert.Equal("mine", File.ReadAllText(own));
        Assert.Single(Directory.GetFiles(t.Path));
        File.SetAttributes(own, FileAttributes.Normal);
        using (File.Open(own, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var held = Assert.ThrowsAny<Exception>(() => SafeFiles.WriteAllText(own, "ours"));
            Assert.Contains(held is UnauthorizedAccessException ? own : "занят", SafeFiles.Explain(held));
        }
    }

    [Fact]
    public void Errors_of_the_system_are_told_in_words_with_what_to_do()
    {
        Assert.Equal("Нет такого мода", SafeFiles.Explain(new IOException("Нет такого мода")));
        // (a Russian word in the path does not make the message Russian)
        var denied = SafeFiles.Explain(new UnauthorizedAccessException(@"Access to the path 'D:\Exanima Mods\Полоски здоровья\eck_runtime.dll' is denied."));
        Assert.StartsWith(@"Windows не даёт изменить файл D:\Exanima Mods\Полоски здоровья\eck_runtime.dll.", denied);
        Assert.Contains("антивирус", denied);
        Assert.StartsWith("Windows не даёт изменить файл.", SafeFiles.Explain(new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Equal(@"Файл C:\a.rpk занят другой программой. Закройте её и повторите.",
            SafeFiles.Explain(new IOException(@"The process cannot access the file 'C:\a.rpk' because it is being used by another process.", unchecked((int)0x80070020))));
        Assert.Contains("место", SafeFiles.Explain(new IOException("There is not enough space on the disk.", unchecked((int)0x80070070))));
        Assert.Contains("Антивирус", SafeFiles.Explain(new IOException(@"Operation did not complete successfully because the file contains a virus. : 'C:\a.dll'", unchecked((int)0x800700E1))));
        Assert.Equal("something else", SafeFiles.Explain(new InvalidOperationException("something else")));
    }

    [SkippableFact]
    public void The_game_that_runs_from_a_folder_is_found()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var t = new TempDir();
        var dir = t.Sub("Копия");
        Directory.CreateDirectory(dir);
        Assert.Null(GameCopy.Running(dir));
        // (a small program of Windows under the name of the game)
        var exe = Path.Combine(dir, GameInstall.ExeName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        using var p = Process.Start(new ProcessStartInfo(exe, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.Equal(p.Id, GameCopy.Running(dir));
            Assert.Null(GameCopy.Running(t.Sub("Другая")));
        }
        finally
        {
            p.Kill();
            p.WaitForExit();
        }
        Assert.Null(GameCopy.Running(dir));
    }
}
