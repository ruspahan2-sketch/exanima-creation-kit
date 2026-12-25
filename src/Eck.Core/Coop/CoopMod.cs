using System.Diagnostics;
using System.Security.Cryptography;
using Eck.Core.Game;

namespace Eck.Core.Coop;

/// <summary>How a check of the co-op setup came out.</summary>
public enum CoopLevel
{
    Ok,
    Info,
    Warning,
    Problem,
}

/// <summary>One line of the co-op check: what was checked and what to do about it.</summary>
public sealed record CoopCheck(CoopLevel Level, string Title, string Details);

/// <summary>What of the co-op mod is in the game folder.</summary>
public enum CoopInstallState
{
    /// <summary>Neither of the mod's files.</summary>
    NotInstalled,
    /// <summary>Both files, matching a release the kit knows.</summary>
    Official,
    /// <summary>Both files, but not a release the kit knows (newer or changed).</summary>
    OtherBuild,
    /// <summary>The mod's library without its loader: the game will not load it.</summary>
    Partial,
    /// <summary>A winmm.dll without the mod's library: the loader of another mod (Hearth Loader, EMTK, ExanimaLAN…).</summary>
    OtherLoader,
}

public sealed record CoopFile(string Name, long Size, string Sha256);

/// <summary>Files a release's Install puts into the game folder (from the release's MANIFEST.txt).</summary>
public sealed record CoopRelease(string Version, IReadOnlyList<CoopFile> Files);

public sealed record CoopStatus(
    CoopInstallState State,
    string? InstalledVersion,
    string? LauncherPath,
    string? LauncherVersion,
    bool GameSupported,
    bool SteamRunning,
    IReadOnlyList<CoopCheck> Checks)
{
    /// <summary>Everything a co-op session needs is in place (Steam itself can be started later).</summary>
    public bool Ready => GameSupported && State == CoopInstallState.Official && LauncherPath != null;
}

/// <summary>
/// The Unofficial Exanima Multiplayer Mod (UEMM, by Veliathon): co-op for the whole campaign, up to four players
/// over Steam. Its licence forbids passing its files on, so the kit does not carry the mod: it finds the user's own
/// copy, checks that it fits the game and starts its launcher (tools that work alongside the mod are allowed by its
/// licence, section 4). Facts from the mod's README, LICENSE and MANIFEST of release 0.7.1 (read 2026-12-20).
/// The kit never writes into the game folder: installing and removing the mod is done by the mod's own launcher.
/// </summary>
public static class CoopMod
{
    public const string Title = "Unofficial Exanima Multiplayer Mod (UEMM)";
    public const string Author = "Veliathon";
    public const string ProjectUrl = "https://github.com/Veliathon/UnofficialExanimaMPMod";
    /// <summary>The official download page named in the mod's licence.</summary>
    public const string ReleasesUrl = "https://github.com/Veliathon/UnofficialExanimaMPMod/releases";
    public const string LauncherName = "Exanima Co-op.exe";
    public const string ModDll = "exanima_coop.dll";
    public const string LoaderDll = "winmm.dll";
    /// <summary>The game build the mod is made for (README of 0.7.1).</summary>
    public const string GameVersion = "V 0.9.5.2g";
    public const string GameSteamBuild = "25803178";

    public static readonly IReadOnlyList<CoopRelease> Releases =
    [
        new("0.7.1",
        [
            new(ModDll, 12273664, "bc8de6c160600855101647dd42720a05a5c827c63769bfaf8381763ce77b2540"),
            new(LoaderDll, 289792, "8d56c9f56369dcfa71bfaa48f1eb089e2e3ef2f6b7a38d2b583c527331d6e5ed"),
        ]),
    ];

    /// <summary>The mod's co-op saves, settings, logs and crash files.</summary>
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ExanimaCoop");

    /// <summary>Checks the game folder, the launcher and Steam. Only reads files.</summary>
    public static CoopStatus Inspect(GameInstall game, string? launcherPath, bool? steamRunning = null) =>
        Inspect(game.Directory, game.Version.Known?.Version, game.SteamBuildId ?? game.Version.Known?.SteamBuild,
            game.Version.Label, launcherPath, steamRunning ?? IsSteamRunning(), Releases);

    /// <summary>The check itself, with the game's facts passed in (tests use it on a scratch folder).</summary>
    public static CoopStatus Inspect(string gameDirectory, string? knownVersion, string? steamBuild, string versionLabel,
        string? launcherPath, bool steamRunning, IReadOnlyList<CoopRelease> releases)
    {
        var checks = new List<CoopCheck>();

        // 1. the game's version
        bool gameOk = knownVersion == GameVersion && (steamBuild == null || steamBuild == GameSteamBuild);
        checks.Add(gameOk
            ? new CoopCheck(CoopLevel.Ok, "Версия игры", $"{versionLabel} (сборка Steam {steamBuild ?? "?"}) — та, для которой сделан мод.")
            : new CoopCheck(CoopLevel.Problem, "Версия игры",
                $"У вас {versionLabel} (сборка Steam {steamBuild ?? "?"}), мод сделан для {GameVersion} (сборка {GameSteamBuild}). " +
                "С другой версией игры мод может вылетать: обновите игру в Steam или дождитесь версии мода для неё."));

        // 2. the mod's files in the game folder
        var modPath = Path.Combine(gameDirectory, ModDll);
        var loaderPath = Path.Combine(gameDirectory, LoaderDll);
        bool hasMod = File.Exists(modPath), hasLoader = File.Exists(loaderPath);
        var state = CoopInstallState.NotInstalled;
        string? installed = null;
        if (!hasMod && !hasLoader)
        {
            checks.Add(new CoopCheck(CoopLevel.Info, "Мод в папке игры",
                "Не установлен. Скачайте UEMM со страницы автора, распакуйте в отдельную папку (например, в Документы), " +
                $"запустите «{LauncherName}», выберите «I agree», затем «Install»."));
        }
        else if (!hasMod)
        {
            state = CoopInstallState.OtherLoader;
            checks.Add(new CoopCheck(CoopLevel.Problem, "Чужой winmm.dll",
                $"В папке игры есть {LoaderDll}, но нет {ModDll}: это загрузчик другого мода (Hearth Loader, EMTK, ExanimaLAN…). " +
                "Такой файл в папке игры может быть только один. Удалите тот мод его же средствами, затем установите UEMM."));
        }
        else if (!hasLoader)
        {
            state = CoopInstallState.Partial;
            checks.Add(new CoopCheck(CoopLevel.Problem, "Установка неполная",
                $"Есть {ModDll}, но нет {LoaderDll}: игра не загрузит мод. Нажмите «Install» в лаунчере мода ещё раз."));
        }
        else if (!TryDescribe(modPath, out var mod, out var unreadable) || !TryDescribe(loaderPath, out var loader, out unreadable))
        {
            // both files are there, but one cannot be read (held by another program, no access): the build is unknown
            state = CoopInstallState.OtherBuild;
            checks.Add(new CoopCheck(CoopLevel.Warning, "Сборка мода",
                $"Файлы мода есть, но их не прочитать ({unreadable}), поэтому сборку не проверить. " +
                "Закройте игру и лаунчер мода и нажмите «Проверить снова»."));
        }
        else
        {
            var match = releases.FirstOrDefault(r => r.Files.All(f =>
                f.Name.Equals(ModDll, StringComparison.OrdinalIgnoreCase) ? Same(f, mod) :
                f.Name.Equals(LoaderDll, StringComparison.OrdinalIgnoreCase) ? Same(f, loader) : true));
            if (match != null)
            {
                state = CoopInstallState.Official;
                installed = match.Version;
                checks.Add(new CoopCheck(CoopLevel.Ok, "Мод в папке игры",
                    $"UEMM {match.Version}: файлы {ModDll} и {LoaderDll} совпадают с официальной сборкой (SHA-256)."));
            }
            else
            {
                state = CoopInstallState.OtherBuild;
                bool loaderKnown = releases.Any(r => r.Files.Any(f => Same(f, loader)));
                checks.Add(new CoopCheck(CoopLevel.Warning, "Сборка мода",
                    $"Файлы мода не совпадают ни с одной известной набору сборкой ({string.Join(", ", releases.Select(r => r.Version))})" +
                    (loaderKnown ? $"; {LoaderDll} — от UEMM" : $"; {LoaderDll} не от известной сборки UEMM") +
                    ". Возможно, это новая версия мода. У всех игроков должна стоять одна и та же сборка."));
            }
        }

        // 3. the launcher (where the user unpacked the mod)
        string? launcherVersion = null;
        if (launcherPath != null && !File.Exists(launcherPath))
        {
            checks.Add(new CoopCheck(CoopLevel.Warning, "Лаунчер мода", $"Файл больше не найден: {launcherPath}"));
            launcherPath = null;
        }
        if (launcherPath != null)
        {
            launcherVersion = LauncherVersion(launcherPath);
            bool differs = installed != null && launcherVersion != null && launcherVersion != installed;
            checks.Add(new CoopCheck(differs ? CoopLevel.Warning : CoopLevel.Ok, "Лаунчер мода",
                $"{launcherPath} (версия {launcherVersion ?? "не указана"})" +
                (differs ? $" — в папке игры стоит {installed}: нажмите «Install» в лаунчере, чтобы версии совпали." : "")));
        }
        else
        {
            checks.Add(new CoopCheck(CoopLevel.Info, "Лаунчер мода",
                $"Не найден. Укажите файл «{LauncherName}» из папки, куда вы распаковали мод."));
        }

        // 4. Steam: the mod connects players only through it
        checks.Add(steamRunning
            ? new CoopCheck(CoopLevel.Ok, "Steam", "Запущен.")
            : new CoopCheck(CoopLevel.Warning, "Steam", "Не запущен. Совместная игра идёт только через Steam (лобби, приглашения друзей)."));

        // 5. where the mod keeps its saves
        if (Directory.Exists(DataDirectory))
            checks.Add(new CoopCheck(CoopLevel.Info, "Сохранения и настройки мода", DataDirectory));

        return new CoopStatus(state, installed, launcherPath, launcherVersion, gameOk, steamRunning, checks);
    }

    /// <summary>Looks for the launcher where people usually unpack downloads (Documents, Downloads, Desktop; 3 levels).</summary>
    public static string? FindLauncher()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(home, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };
        foreach (var root in roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Find(root, 0) is { } found)
                return found;
        }
        return null;

        static string? Find(string dir, int depth)
        {
            try
            {
                var exe = Path.Combine(dir, LauncherName);
                if (File.Exists(exe))
                    return exe;
                if (depth >= 3)
                    return null;
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (name.StartsWith('.') || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (Find(sub, depth + 1) is { } found)
                        return found;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return null;
        }
    }

    /// <summary>Version from the MANIFEST.txt next to the launcher ("MANIFEST of the Unofficial Exanima Multiplayer Mod 0.7.1").</summary>
    public static string? LauncherVersion(string launcherPath)
    {
        try
        {
            var manifest = Path.Combine(Path.GetDirectoryName(launcherPath) ?? ".", "MANIFEST.txt");
            if (!File.Exists(manifest))
                return null;
            var first = File.ReadLines(manifest).FirstOrDefault() ?? "";
            var last = first.Trim().Split(' ').LastOrDefault();
            return last != null && last.Length > 0 && char.IsAsciiDigit(last[0]) ? last : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Starts the mod's launcher from its own folder. The kit does not touch the mod's files.</summary>
    public static Process StartLauncher(string launcherPath)
    {
        if (!File.Exists(launcherPath))
            throw new FileNotFoundException("Лаунчер мода не найден", launcherPath);
        return Process.Start(new ProcessStartInfo(launcherPath)
        {
            WorkingDirectory = Path.GetDirectoryName(launcherPath) ?? ".",
            UseShellExecute = true,
        }) ?? throw new InvalidOperationException("Не удалось запустить лаунчер мода");
    }

    public static bool IsSteamRunning()
    {
        try
        {
            var list = Process.GetProcessesByName("steam");
            bool any = list.Length > 0;
            foreach (var p in list)
                p.Dispose();
            return any;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool TryDescribe(string path, out (long Size, string Sha256) file, out string? error)
    {
        try
        {
            using var s = File.OpenRead(path);
            file = (s.Length, Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant());
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            file = default;
            error = $"{Path.GetFileName(path)}: {ex.Message}";
            return false;
        }
    }

    private static bool Same(CoopFile f, (long Size, string Sha256) actual) =>
        f.Size == actual.Size && f.Sha256.Equals(actual.Sha256, StringComparison.OrdinalIgnoreCase);
}
