using System.Diagnostics;
using System.Text;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Playtest;

/// <param name="CopyMods">Also copy mod loaders found in the game folder (winmm.dll of UEMM / Hearth Loader …).
/// Off by default: the copy is for testing the kit's changes on the plain game.</param>
/// <param name="QuickStart">Straight into the game (<see cref="Playtest.QuickStart"/>): the copy's exe skips the logos,
/// the main menu and the character screen; the copy's old saves are set aside.</param>
/// <param name="FixedCamera">The game's camera does not turn after the character (ini key CamFollow = 0, one of the keys
/// the game registers, research r1): for scripted checks, where screen directions must stay world directions.</param>
/// <param name="Mute">Volume = 0 and Music = 0 (scripted checks). Without it the copy plays sound at the player's volume
/// (100 when the player's Exanima.ini has 0 or no volume).</param>
/// <param name="Music">With sound: true = Music 1, false = Music 0, null = the player's own setting.</param>
/// <param name="ExePatches">More changes of the copy's own exe (the project's power costs), build V 0.9.5.2g only;
/// each one's original bytes are checked, none is made when one does not match.</param>
/// <param name="Windowed">In a window of <paramref name="Width"/> × <paramref name="Height"/>; false — as the player's own settings have it.</param>
/// <param name="Full">The whole screen (0.9.68), whatever <paramref name="Windowed"/> says; Alt + Enter in the game makes it the window and back.</param>
/// <param name="Saves">What is going to be played (0.9.68): the saves of the copy go by it (<see cref="CopySaves"/>).</param>
/// <param name="GoOn">With <paramref name="QuickStart"/>: straight into this save instead of a new game (0.9.68).</param>
public sealed record PlaytestOptions(bool Windowed = true, int Width = 1280, int Height = 720, bool Mute = true, bool CopyMods = false,
    bool QuickStart = false, bool FixedCamera = false, bool? Music = null, IReadOnlyList<ExePatch>? ExePatches = null, bool Fixes = false,
    IReadOnlyDictionary<string, byte[]>? Files = null, bool Full = false, SavesOf? Saves = null, SavedGame? GoOn = null);

/// <summary>A package of the playtest copy that is rebuilt from the original with changes.</summary>
public sealed record PackageOverride(string PackageFileName, Func<RpkArchive, IEnumerable<RpkItem>> BuildItems)
{
    /// <summary>
    /// A package the game does not have (<see cref="Assets.GameData.OwnModels"/>, <see cref="Assets.GameData.OwnTextures"/>):
    /// written from nothing and listed in the copy's Exanima.rfp, where the game looks for its libraries.
    /// </summary>
    public bool IsNew { get; init; }

    public static PackageOverride New(string package, IReadOnlyDictionary<string, byte[]> entries) =>
        new(package, _ => entries.Select(e => new RpkItem(RpkNames.Normalize(e.Key), RpkSource.FromBytes(e.Value)))) { IsNew = true };
}

public sealed record PlaytestResult(string Directory, IReadOnlyList<string> Linked, IReadOnlyList<string> Copied, IReadOnlyList<string> Rebuilt)
{
    /// <summary>Mod loader files of the game folder left out of the copy.</summary>
    public IReadOnlyList<string> SkippedMods { get; init; } = [];
    /// <summary>With <see cref="PlaytestOptions.QuickStart"/>: the exe was patched.</summary>
    public bool QuickStart { get; init; }
    /// <summary>Why the quick start was not made (the copy then starts as usual), null when it was or was not asked.</summary>
    public string? QuickStartProblem { get; init; }
    /// <summary>Saves of the copy set aside for the quick start (Userdata\old_saves).</summary>
    public int SavesSetAside { get; init; }
    /// <summary>The save the copy goes on from (<see cref="PlaytestOptions.GoOn"/>), null — a new game or the menu.</summary>
    public SavedGame? GoesOn { get; init; }
    /// <summary>How many of <see cref="PlaytestOptions.ExePatches"/> were made.</summary>
    public int ExePatched { get; init; }
    /// <summary>Why <see cref="PlaytestOptions.ExePatches"/> were not made, null when they were or none were asked.</summary>
    public string? ExePatchProblem { get; init; }
    /// <summary>The errors of the game's own code mended in the copy (<see cref="GameFixes"/>); empty — not asked, or another build.</summary>
    public IReadOnlyList<GameFix> Fixed { get; init; } = [];
}

/// <summary>
/// Isolated test copy of the game (<see cref="GameCopy"/>, same drive only) with the kit's test settings: a window,
/// sound on or off, no first-run tips, optionally the quick start.
/// </summary>
public static class PlaytestBuilder
{
    public const string MarkerFile = ".eck-playtest";

    /// <summary>DLLs of mod loaders (<see cref="GameCopy.ModLoaderFiles"/>).</summary>
    public static IReadOnlySet<string> ModLoaderFiles => GameCopy.ModLoaderFiles;

    public static PlaytestResult Prepare(GameInstall game, string directory, PlaytestOptions options, IEnumerable<PackageOverride>? overrides = null)
    {
        string? quickProblem = null, patchProblem = null;
        int aside = 0, patched = 0;
        IReadOnlyList<GameFix> mended = [];
        var copy = GameCopy.Build(game, directory, new GameCopyOptions(
            MarkerFile,
            $"Тестовая копия Exanima, создана {KitName} {DateTime.Now:yyyy-MM-dd HH:mm}\n",
            CopyMods: options.CopyMods,
            Ini: IniFor(options),
            Finish: target =>
            {
                // files of the kit's own beside the exe (what the module of the game reads: the project's abilities)
                foreach (var (name, data) in options.Files ?? new Dictionary<string, byte[]>())
                    IO.SafeFiles.WriteAllBytes(Path.Combine(target, Path.GetFileName(name)), data);
                if (options.QuickStart)
                {
                    quickProblem = Playtest.QuickStart.Apply(Path.Combine(target, GameInstall.ExeName), options.GoOn?.Number);
                    if (quickProblem != null)
                        Log.Warn("playtest", "Быстрый старт не сделан: " + quickProblem);
                    // (without it the save is offered by CONTINUE of the game's menu)
                    if (quickProblem == null || options.GoOn != null)
                        aside = CopySaves.Arrange(target, options.Saves ?? options.GoOn?.Of ?? new SavesOf(false), options.GoOn);
                }
                else if (options.Saves is { } of)
                    aside = CopySaves.Arrange(target, of);
                // all at once: a build is known by its bytes, and changes made before would make it a stranger
                var extra = options.ExePatches ?? [];
                List<ExePatch> all = [.. options.Fixes ? GameFixes.Patches() : [], .. extra];
                if (all.Count > 0)
                {
                    var why = ExePatching.Apply(Path.Combine(target, GameInstall.ExeName), all);
                    if (why == null)
                    {
                        patched = extra.Count;
                        mended = options.Fixes ? GameFixes.All : [];
                    }
                    else
                    {
                        patchProblem = extra.Count > 0 ? why : null;
                        Log.Warn("playtest", "Правки exe копии (и исправления ошибок игры) не сделаны: " + why);
                    }
                }
            }), overrides);
        Log.Info("playtest", $"Тестовая копия готова: {copy.Directory} (ссылок {copy.Linked.Count}, копий {copy.Copied.Count}, пересобрано {copy.Rebuilt.Count})");
        return new PlaytestResult(copy.Directory, copy.Linked, copy.Copied, copy.Rebuilt)
        {
            SkippedMods = copy.Skipped, QuickStart = options.QuickStart && quickProblem == null, QuickStartProblem = quickProblem, SavesSetAside = aside,
            GoesOn = options.QuickStart && quickProblem == null ? options.GoOn : null,
            ExePatched = patched, ExePatchProblem = patchProblem, Fixed = mended,
        };
    }

    /// <summary>Starts the copy's exe. The caller owns the process (stop only this process).</summary>
    public static Process Launch(string directory)
    {
        var exe = Path.Combine(directory, GameInstall.ExeName);
        if (!File.Exists(Path.Combine(directory, MarkerFile)))
            throw new InvalidOperationException("Запуск разрешён только для тестовой копии, созданной комплектом");
        var p = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = false })
            ?? throw new InvalidOperationException("Не удалось запустить игру");
        Log.Info("playtest", $"Запущена тестовая копия, PID {p.Id}");
        return p;
    }

    /// <summary>
    /// Starts the copy's exe; with <paramref name="runtime"/> the kit's runtime module goes beside it and the started
    /// game loads it (<see cref="RuntimeModule"/>): <paramref name="runtimeProblem"/> tells why it did not (the game runs
    /// on without it). A copy with abilities of the project's own gets it always. Without it the copy's earlier module file and log go.
    /// </summary>
    public static Process Launch(string directory, bool runtime, out string? runtimeProblem, string? runtimeFile = null)
    {
        runtimeProblem = null;
        string? dll = null;
        // abilities of the project's own live in the module: without it they would only be pictures in the tree
        runtime |= File.Exists(Path.Combine(directory, Abilities.AbilityEdits.ModuleFile)) || File.Exists(Path.Combine(directory, PlayFile.FileName)) ||
                   File.Exists(Path.Combine(directory, Language.GameWords.FileName)) || File.Exists(Path.Combine(directory, Characters.Hero.ModuleFile)) ||
                   File.Exists(Path.Combine(directory, Characters.BodyRules.ModuleFile)) || File.Exists(Path.Combine(directory, TogetherFile.FileName)) ||
                   File.Exists(Path.Combine(directory, Levels.LevelSkies.ModuleFile)) || File.Exists(Path.Combine(directory, Levels.WaterMap.ModuleFile)) || File.Exists(Path.Combine(directory, Levels.OpenLevels.ModuleFile)) ||
                   File.Exists(Path.Combine(directory, Trade.TradeEdits.ModuleFile)) || File.Exists(Path.Combine(directory, SlotsFile.FileName));
        if (runtime)
        {
            try
            {
                dll = RuntimeModule.PutInto(directory, runtimeFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                runtimeProblem = ex.Message;
            }
        }
        else
            RuntimeModule.RemoveFrom(directory);
        var p = Launch(directory);
        if (dll != null)
            runtimeProblem = RuntimeModule.Load(p, dll);
        if (runtimeProblem != null)
            Log.Warn("runtime", "Модуль игры не загружен: " + runtimeProblem);
        return p;
    }

    private const string KitName = "Exanima Creation Kit";

    /// <summary>The player's Exanima.ini (%APPDATA%\Exanima), empty when there is none. Read only.</summary>
    public static Dictionary<string, string> PlayerIni()
    {
        var path = Path.Combine(GameInstall.AppDataDirectory, "Exanima.ini");
        try
        {
            return File.Exists(path) ? IniLines.Parse(File.ReadAllText(path, Encoding.Latin1).Split('\n').Select(l => l.TrimEnd('\r')))
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static Dictionary<string, string> IniFor(PlaytestOptions options)
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["FirstRun"] = "0",
            ["ShowGameTips"] = "0",
        };
        if (options.Full || options.Windowed)
        {
            overrides["Fullscreen"] = options.Full ? "1" : "0";
            // (the window Alt + Enter leaves the whole screen for)
            overrides["WindowWidth"] = options.Width.ToString();
            overrides["WindowHeight"] = options.Height.ToString();
        }
        if (options.Mute)
        {
            overrides["Volume"] = "0";
            overrides["Music"] = "0";
        }
        else
        {
            if (!int.TryParse(PlayerIni().GetValueOrDefault("Volume"), out var volume) || volume <= 0)
                overrides["Volume"] = "100";
            if (options.Music is { } music)
                overrides["Music"] = music ? "1" : "0";
        }
        if (options.FixedCamera)
            overrides["CamFollow"] = "0";
        return overrides;
    }
}

/// <summary>Exanima.ini is "Key = Value" lines; keeps unknown lines and order.</summary>
public static class IniLines
{
    public static List<string> Apply(IEnumerable<string> lines, IReadOnlyDictionary<string, string> values)
    {
        var result = new List<string>();
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int eq = line.IndexOf('=');
            var key = eq > 0 ? line[..eq].Trim() : "";
            if (key.Length > 0 && values.TryGetValue(key, out var v))
            {
                if (done.Add(key))
                    result.Add($"{key} = {v}");
                continue;
            }
            if (line.Trim().Length > 0)
                result.Add(line);
        }
        foreach (var (k, v) in values)
        {
            if (!done.Contains(k))
                result.Add($"{k} = {v}");
        }
        return result;
    }

    public static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int eq = line.IndexOf('=');
            if (eq > 0)
                d[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return d;
    }
}
