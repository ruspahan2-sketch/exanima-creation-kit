using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Diagnostics;
using Microsoft.Win32;

namespace Eck.Core.Game;

/// <summary>Version facts of an Exanima executable.</summary>
public sealed record GameVersionInfo(
    string FileVersion,
    string? DisplayVersion,
    string Sha256,
    long ExeSize,
    KnownBuild? Known)
{
    public bool IsKnown => Known != null;
    public string Label => DisplayVersion ?? FileVersion;
}

/// <summary>A build whose formats and loading were checked by the kit (docs/COMPATIBILITY.md).</summary>
public sealed record KnownBuild(string Version, string SteamBuild, string Notes);

public static class KnownBuilds
{
    private static readonly Dictionary<string, KnownBuild> BySha256 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["af9033c7857565ddf2e842a486b0a158b32375a8f95e18b69f4e171b919b6f70"] =
            new("V 0.9.5.2g", "25803178", "Проверено: форматы RPK/RFI/RFC, загрузка пакетов, тестовая копия игры (Этап 0)"),
    };

    public static KnownBuild? Find(string sha256) => BySha256.GetValueOrDefault(sha256);
    public static IReadOnlyCollection<KnownBuild> All => BySha256.Values;

    /// <summary>The same build with a translation in it (<see cref="GameCode"/>).</summary>
    public static readonly KnownBuild Translated = new("V 0.9.5.2g", "25803178", "Та же сборка с переводом: слова и шрифт другие, код тот же");
}

/// <summary>
/// The code of V 0.9.5.2g: the section .text of its exe. A translation of the game changes words and letters in the exe and leaves the code as it is
/// (the Russian one of the community was compared byte by byte), so what the kit changes in the code of a copy stands at the same places there.
/// </summary>
public static class GameCode
{
    public const string Sha256 = "cd11b5aea15ac2414d462a1d885a8fa944067c8a642c1eceffb77e79c1f81e49";
    private const int From = 0x400, Length = 0x2a8200;

    public static bool Is(ReadOnlySpan<byte> exe) =>
        exe.Length > From + Length && Convert.ToHexString(SHA256.HashData(exe.Slice(From, Length))).Equals(Sha256, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A located Exanima installation (read-only for the kit).</summary>
public sealed class GameInstall
{
    public const string ExeName = "Exanima.exe", RfpName = "Exanima.rfp";
    public const string SteamAppId = "362490";
    public static readonly string[] RequiredFiles = [ExeName, RfpName, "Resource.rpk"];

    private GameInstall(string directory, GameVersionInfo version, string? steamBuildId)
    {
        Directory = directory;
        Version = version;
        SteamBuildId = steamBuildId;
    }

    public string Directory { get; }
    public string ExePath => Path.Combine(Directory, ExeName);
    public string RfpPath => Path.Combine(Directory, RfpName);
    public GameVersionInfo Version { get; }
    public string? SteamBuildId { get; }

    /// <summary>Folder the game uses for saves and Exanima.ini when there is no Userdata folder next to the exe.</summary>
    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Exanima");

    public IEnumerable<string> PackagePaths =>
        System.IO.Directory.EnumerateFiles(Directory, "*.rpk").OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks a folder and reads the version. Returns null with a human-readable problem when it is not a game folder.</summary>
    public static GameInstall? TryOpen(string directory, out string problem)
    {
        problem = "";
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
        {
            problem = $"Папка не найдена: {directory}";
            return null;
        }
        var missing = RequiredFiles.Where(f => !File.Exists(Path.Combine(directory, f))).ToList();
        if (missing.Count > 0)
        {
            problem = $"В папке {directory} нет файлов игры: {string.Join(", ", missing)}";
            return null;
        }
        try
        {
            var full = Path.GetFullPath(directory);
            var version = ReadVersion(Path.Combine(full, ExeName));
            return new GameInstall(full, version, SteamLocator.ReadBuildId(full));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = $"Не удалось прочитать файлы игры: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// The game in a folder a person picked: the folder itself, or — when they picked one level too high — its
    /// "Exanima" folder, or the game in a Steam library ("…\steamapps\common\Exanima"). Null with the problem of the
    /// folder itself when none of them is the game.
    /// </summary>
    public static GameInstall? Find(string picked, out string problem)
    {
        if (TryOpen(picked, out problem) is { } here)
            return here;
        string first = problem;
        if (!string.IsNullOrWhiteSpace(picked) && System.IO.Directory.Exists(picked))
        {
            foreach (var inner in new[] { Path.Combine(picked, "Exanima"), Path.Combine(picked, "common", "Exanima"),
                         Path.Combine(picked, "steamapps", "common", "Exanima") })
            {
                if (System.IO.Directory.Exists(inner) && TryOpen(inner, out _) is { } found)
                {
                    problem = "";
                    return found;
                }
            }
        }
        problem = first;
        return null;
    }

    public static GameVersionInfo ReadVersion(string exePath)
    {
        var bytes = File.ReadAllBytes(exePath);
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string fileVersion = "";
        try
        {
            fileVersion = FileVersionInfo.GetVersionInfo(exePath).FileVersion ?? "";
        }
        catch (FileNotFoundException) { }
        // The title string of the main menu, e.g. "V 0.9.5.2g", is stored as plain text in the exe.
        var text = Encoding.Latin1.GetString(bytes);
        var m = Regex.Match(text, @"V (\d+\.\d+\.\d+(?:\.\d+)?[a-z]?)\0");
        string? display = m.Success ? "V " + m.Groups[1].Value : null;
        var info = new GameVersionInfo(fileVersion, display, sha, bytes.LongLength, KnownBuilds.Find(sha) ?? (GameCode.Is(bytes) ? KnownBuilds.Translated : null));
        Log.Info("game", $"Версия игры: {info.Label} (файл {fileVersion}), SHA-256 {sha[..12]}…, " +
            (info.IsKnown ? "сборка проверена" : "сборка НЕ проверена комплектом"));
        return info;
    }
}

/// <summary>Finds Exanima through Steam (registry → libraryfolders.vdf → appmanifest_362490.acf) and common folders.</summary>
public static class SteamLocator
{
    public static IReadOnlyList<string> FindGameDirectories()
    {
        var result = new List<string>();
        foreach (var lib in SteamLibraries())
        {
            var manifest = Path.Combine(lib, "steamapps", $"appmanifest_{GameInstall.SteamAppId}.acf");
            string folder = "Exanima";
            if (File.Exists(manifest))
            {
                try
                {
                    folder = VdfNode.Parse(File.ReadAllText(manifest)).Child("AppState")?.Value("installdir") ?? folder;
                }
                catch (FormatException ex)
                {
                    Log.Warn("steam", $"Не удалось прочитать {manifest}: {ex.Message}");
                }
            }
            var dir = Path.Combine(lib, "steamapps", "common", folder);
            if (File.Exists(Path.Combine(dir, GameInstall.ExeName)))
                result.Add(Path.GetFullPath(dir));
        }
        foreach (var drive in SafeDrives())
        {
            foreach (var guess in new[] { @"SteamLibrary\steamapps\common\Exanima", @"Steam\steamapps\common\Exanima",
                         @"Program Files (x86)\Steam\steamapps\common\Exanima", @"Games\Exanima", "Exanima" })
            {
                var dir = Path.Combine(drive, guess);
                if (File.Exists(Path.Combine(dir, GameInstall.ExeName)) && !result.Contains(dir, StringComparer.OrdinalIgnoreCase))
                    result.Add(dir);
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<string> SteamLibraries()
    {
        var libs = new List<string>();
        var steam = SteamRoot();
        if (steam == null)
            return libs;
        libs.Add(steam);
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            try
            {
                var root = VdfNode.Parse(File.ReadAllText(vdf)).Child("libraryfolders");
                foreach (var child in root?.Children.Values ?? Enumerable.Empty<VdfNode>())
                {
                    var path = child.Value("path");
                    if (!string.IsNullOrEmpty(path) && System.IO.Directory.Exists(path))
                        libs.Add(path);
                }
            }
            catch (FormatException ex)
            {
                Log.Warn("steam", $"Не удалось прочитать {vdf}: {ex.Message}");
            }
        }
        return libs.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Steam build id from steamapps/appmanifest_362490.acf next to the game folder (null when unknown).</summary>
    public static string? ReadBuildId(string gameDir)
    {
        try
        {
            var steamapps = Path.GetFullPath(Path.Combine(gameDir, "..", ".."));
            var manifest = Path.Combine(steamapps, $"appmanifest_{GameInstall.SteamAppId}.acf");
            if (!File.Exists(manifest))
                return null;
            return VdfNode.Parse(File.ReadAllText(manifest)).Child("AppState")?.Value("buildid");
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? SteamRoot()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            var path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            return path != null && System.IO.Directory.Exists(path) ? Path.GetFullPath(path) : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<string> SafeDrives()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            bool ok;
            try { ok = d.DriveType == DriveType.Fixed && d.IsReady; }
            catch (IOException) { ok = false; }
            if (ok)
                yield return d.RootDirectory.FullName;
        }
    }
}
