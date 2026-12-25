using System.Security.Cryptography;
using Eck.Core.Coop;

namespace Eck.Core.Tests;

/// <summary>The co-op mod check on a scratch "game folder" with stand-in files (the real mod is not needed).</summary>
public sealed class CoopTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "eck-coop-" + Guid.NewGuid().ToString("N"));

    public CoopTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static CoopFile FileOf(string name, byte[] data) =>
        new(name, data.Length, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant());

    private CoopStatus Inspect(IReadOnlyList<CoopRelease> releases, string? launcher = null, string? version = CoopMod.GameVersion) =>
        CoopMod.Inspect(_dir, version, CoopMod.GameSteamBuild, version ?? "V 0.9.5.0", launcher, steamRunning: true, releases);

    private static readonly byte[] Mod = [1, 2, 3, 4];
    private static readonly byte[] Loader = [9, 8, 7];
    private static readonly CoopRelease Release = new("9.9", [FileOf(CoopMod.ModDll, Mod), FileOf(CoopMod.LoaderDll, Loader)]);

    [Fact]
    public void Empty_game_folder_means_not_installed()
    {
        var s = Inspect([Release]);
        Assert.Equal(CoopInstallState.NotInstalled, s.State);
        Assert.False(s.Ready);
        Assert.Contains(s.Checks, c => c.Title == "Мод в папке игры" && c.Level == CoopLevel.Info);
    }

    [Fact]
    public void Matching_files_name_the_release()
    {
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.ModDll), Mod);
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.LoaderDll), Loader);
        var launcherDir = Directory.CreateDirectory(Path.Combine(_dir, "UEMM")).FullName;
        var launcher = Path.Combine(launcherDir, CoopMod.LauncherName);
        File.WriteAllBytes(launcher, []);
        File.WriteAllText(Path.Combine(launcherDir, "MANIFEST.txt"), "MANIFEST of the Unofficial Exanima Multiplayer Mod 9.9\nmore\n");
        var s = Inspect([Release], launcher);
        Assert.Equal(CoopInstallState.Official, s.State);
        Assert.Equal("9.9", s.InstalledVersion);
        Assert.Equal("9.9", s.LauncherVersion);
        Assert.True(s.Ready);
        Assert.DoesNotContain(s.Checks, c => c.Level is CoopLevel.Problem or CoopLevel.Warning);
    }

    [SkippableFact]
    public void Unreadable_mod_files_are_a_warning_not_a_crash()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.ModDll), Mod);
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.LoaderDll), Loader);
        using (File.Open(Path.Combine(_dir, CoopMod.LoaderDll), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var s = Inspect([Release]);
            Assert.Equal(CoopInstallState.OtherBuild, s.State);
            Assert.False(s.Ready);
            Assert.Contains(s.Checks, c => c.Title == "Сборка мода" && c.Level == CoopLevel.Warning && c.Details.Contains(CoopMod.LoaderDll));
        }
        Assert.Equal(CoopInstallState.Official, Inspect([Release]).State);
    }

    [Fact]
    public void Other_files_are_flagged()
    {
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.ModDll), [5, 5]);
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.LoaderDll), Loader);
        Assert.Equal(CoopInstallState.OtherBuild, Inspect([Release]).State);

        File.Delete(Path.Combine(_dir, CoopMod.ModDll));
        var other = Inspect([Release]);
        Assert.Equal(CoopInstallState.OtherLoader, other.State);
        Assert.Contains(other.Checks, c => c.Level == CoopLevel.Problem);

        File.Delete(Path.Combine(_dir, CoopMod.LoaderDll));
        File.WriteAllBytes(Path.Combine(_dir, CoopMod.ModDll), Mod);
        Assert.Equal(CoopInstallState.Partial, Inspect([Release]).State);
    }

    [Fact]
    public void Another_game_version_is_a_problem()
    {
        var s = Inspect([Release], version: null);
        Assert.False(s.GameSupported);
        Assert.Contains(s.Checks, c => c.Title == "Версия игры" && c.Level == CoopLevel.Problem);
    }

    [Fact]
    public void Known_release_table_holds_the_official_manifest_numbers()
    {
        var r = CoopMod.Releases.Single(x => x.Version == "0.7.1");
        Assert.Equal(12273664, r.Files.Single(f => f.Name == CoopMod.ModDll).Size);
        Assert.Equal(289792, r.Files.Single(f => f.Name == CoopMod.LoaderDll).Size);
        Assert.All(r.Files, f => Assert.Equal(64, f.Sha256.Length));
    }
}
