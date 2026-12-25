using System.Diagnostics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>What the game is to be built of (<see cref="GameBuild"/>).</summary>
/// <param name="Info">What the mod of the project is called.</param>
/// <param name="Directory">The folder of the game that comes out of it.</param>
public sealed record GameBuildOptions(ModInfo Info, string Directory)
{
    /// <summary>The new game begins in the first level of the project (the island, the start room), not in the game's own.</summary>
    public bool StartLevel { get; init; }
    public bool Opponent { get; init; }
    /// <summary>Files of other mods that go with it, in this order.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];
    /// <summary>Mods of the kit's own (<see cref="KitMods"/>).</summary>
    public IReadOnlyList<string> Kit { get; init; } = [];
    /// <summary>Where the file of the project's mod goes; null — into its folder «builds».</summary>
    public string? ModFile { get; init; }
    /// <summary>The mod installer that lies in the kit: the copy gets it, and its menu «Моды» can have it built anew. Null — <see cref="ModShelf.FindHelper"/>.</summary>
    public string? Helper { get; init; }
    /// <summary>The game speaks Russian, or English when the player chooses it, whatever is built.</summary>
    public bool Words { get; init; }
    public IReadOnlyDictionary<string, string>? Ini { get; init; }
}

/// <param name="Mod">The file of the project's mod; null — the project has nothing that a mod could hold.</param>
/// <param name="Anew">There was a built game in the folder already: it has been built anew, its saves are where they were.</param>
public sealed record GameBuildResult(ModInstallResult Game, ModBuildResult? Mod, bool Anew, TimeSpan Took)
{
    public IEnumerable<string> Notes => (Mod?.Notes ?? []).Concat(Game.Warnings);
}

/// <summary>
/// «Сборка игры» (the user's point 84): all that is in a project becomes a mod, and that mod — with others beside it — a game of its own, made of the user's, in one go. Nothing of the game itself is changed (ТЗ §19.7): what
/// comes out is a copy with saves of its own, whose first menu has «Сетевая игра» and «Моды». A second time the same folder is built anew: beside itself first, so that a build that breaks off leaves the old one as it was.
/// </summary>
public static class GameBuild
{
    /// <summary>What stands in a folder, for the one who chooses it; null — it can be built there.</summary>
    /// <param name="built">The game with mods that is there already; it will be built anew.</param>
    public static string? Problem(GameInstallPlace place, out ModCopyInfo? built)
    {
        built = null;
        string dir;
        try
        {
            if (string.IsNullOrWhiteSpace(place.Directory) || !Path.IsPathFullyQualified(place.Directory.Trim()))
                return "Укажите папку целиком, с буквой диска.";
            dir = SafeFiles.Normalize(place.Directory.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return "Такой папки быть не может: " + ex.Message;
        }
        if (Path.GetPathRoot(dir) is { } root && string.Equals(root.TrimEnd('\\', '/'), dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return "Это корень диска: нужна отдельная папка.";
        if (SafeFiles.IsSameOrInside(dir, place.Game) || SafeFiles.IsSameOrInside(place.Game, dir))
            return "Это папка самой игры. Сборка ставится рядом, в отдельную папку: файлы игры не меняются.";
        if ((built = ModInstaller.ReadCopy(dir)) != null)
            return null;
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            return "В этой папке уже лежат чужие файлы. Укажите новую или пустую.";
        return null;
    }

    /// <summary>The whole way from the project to a game that can be played.</summary>
    public static GameBuildResult Make(GameData game, EckProject? project, GameBuildOptions o, IProgress<string>? progress = null)
    {
        var clock = Stopwatch.StartNew();
        if (Problem(new GameInstallPlace(o.Directory, game.Install.Directory), out var there) is { } why)
            throw new InvalidOperationException(why);
        var dir = SafeFiles.Normalize(o.Directory.Trim());
        ModBuildResult? mod = null;
        var mods = new List<ModPackage>();
        var temporary = Path.Combine(Path.GetTempPath(), "eck-build-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            foreach (var feature in o.Kit)
                mods.Add(ModPackage.Open(KitMods.Write(feature, temporary)));
            foreach (var file in o.Others)
                mods.Add(ModPackage.Open(file));
            if (project != null)
            {
                progress?.Report("Собираю мод из проекта…");
                var content = ModBuilder.Collect(game, project, o.StartLevel, o.Opponent);
                if (!content.IsEmpty)
                {
                    mod = ModBuilder.Build(game, project.Id, o.Info, content, o.ModFile ?? Path.Combine(project.BuildDirectory, ModBuilder.DefaultFileName(o.Info)));
                    // the project's own comes last: of two that change the same number the later one wins
                    mods.Add(ModPackage.Open(mod.File));
                }
            }
            var options = new ModInstallOptions(Ini: o.Ini, Progress: progress) { Plain = true, Words = o.Words, Helper = o.Helper ?? ModShelf.FindHelper() };
            var made = there == null ? ModInstaller.Install(game, mods, dir, options) : ModShelf.Anew(game, mods, dir, options);
            var result = new GameBuildResult(made, mod, there != null, clock.Elapsed);
            Log.Info("mod", $"Сборка игры {(result.Anew ? "обновлена" : "готова")}: {dir}, модов {mods.Count}, {clock.Elapsed.TotalSeconds:0.0} с");
            return result;
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
            catch (IOException)
            {
                // (a folder of the system's temporary ones: it does not matter)
            }
        }
    }
}

/// <summary>A folder somebody has chosen, and the game itself, which must not be in it.</summary>
public readonly record struct GameInstallPlace(string Directory, string Game);
