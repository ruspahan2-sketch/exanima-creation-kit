namespace Eck.Editor.App;

/// <summary>
/// Where the editor keeps its own files (settings, logs).
/// Published build: "userdata" next to the exe when writable (portable), else %APPDATA%\ExanimaCreationKit — and
/// always there when the kit was unpacked into the game's folder: the kit writes nothing into the game.
/// Run from sources (bin\ of src\Eck.Editor): work\editor_userdata of the repository.
/// </summary>
public static class AppPaths
{
    public static string DataDir { get; private set; } = "";
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static bool FromSources { get; private set; }
    public static string ExeDir => AppContext.BaseDirectory;

    public static void Init(string? overrideDataDir = null)
    {
        var repo = RepositoryRoot();
        FromSources = repo != null;
        if (overrideDataDir != null)
            DataDir = overrideDataDir;
        else if (repo != null)
            DataDir = Path.Combine(repo, "work", "editor_userdata");
        else
            DataDir = !InsideGameFolder(ExeDir) && CanWrite(ExeDir) ? Path.Combine(ExeDir, "userdata")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ExanimaCreationKit");
        Directory.CreateDirectory(DataDir);
    }

    /// <summary>The repository when the editor runs from its build folder (src\Eck.Editor\bin\…), else null.</summary>
    public static string? RepositoryRoot()
    {
        // only a build folder counts: a published copy (dist\ECK) keeps its own userdata even inside the repository
        var parts = ExeDir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!parts.Contains("bin", StringComparer.OrdinalIgnoreCase))
            return null;
        var dir = new DirectoryInfo(ExeDir);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Eck.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src", "Eck.Editor")))
                return dir.FullName;
        }
        return null;
    }

    /// <summary>The folder is the game's or inside it (Exanima.exe and Resource.rpk in it or above).</summary>
    public static bool InsideGameFolder(string dir)
    {
        try
        {
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "Exanima.exe")) && File.Exists(Path.Combine(d.FullName, "Resource.rpk")))
                    return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // cannot tell: treat it as the game's, so nothing is written there
            return true;
        }
        return false;
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, $".eck-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
