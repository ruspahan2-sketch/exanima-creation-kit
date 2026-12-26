using System.Text;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Playtest;

/// <summary>How a copy of the game is made.</summary>
/// <param name="MarkerFile">File that marks the folder as this kind of copy; a folder with it can be rebuilt.</param>
/// <param name="MarkerText">Text of the marker file (rewritten on each build).</param>
/// <param name="CopyMods">Also copy mod loaders found in the game folder (<see cref="GameCopy.ModLoaderFiles"/>).</param>
/// <param name="AllowOtherDrive">On another drive the packages are copied (gigabytes) instead of hard-linked.</param>
/// <param name="Ini">Keys set in the copy's own Exanima.ini (the rest comes from the player's Exanima.ini).</param>
/// <param name="Finish">Runs on the built copy before the final check that the game's files did not change.</param>
/// <param name="Progress">Short Russian lines about the step being done (for a progress label).</param>
public sealed record GameCopyOptions(
    string MarkerFile,
    string MarkerText,
    bool CopyMods = false,
    bool AllowOtherDrive = false,
    IReadOnlyDictionary<string, string>? Ini = null,
    Action<string>? Finish = null,
    IProgress<string>? Progress = null);

/// <summary>What a copy was built from: package names hard-linked, files copied, packages rebuilt, mod loaders left out.</summary>
public sealed record GameCopyResult(string Directory, IReadOnlyList<string> Linked, IReadOnlyList<string> Copied,
    IReadOnlyList<string> Rebuilt, IReadOnlyList<string> Skipped, bool HardLinks);

/// <summary>
/// A separate copy of the game (proven in Stage 0, used by the playtest copy and by mod copies): small files are copied,
/// packages become hard links to the originals (same drive) or full copies (another drive, when allowed), changed
/// packages are written as new files (temp + replace, so the link is replaced, never written through), and
/// <c>Userdata\Exanima.ini</c> makes the game keep saves and settings inside the copy instead of %APPDATA%\Exanima.
/// The game folder is only read; that it did not change is checked at the end.
/// </summary>
public static class GameCopy
{
    /// <summary>
    /// DLLs that mods put next to the game so that it loads them (proxies of system libraries and the mods' own
    /// libraries). The game itself ships none of them.
    /// </summary>
    public static readonly IReadOnlySet<string> ModLoaderFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "winmm.dll", "exanima_coop.dll", "version.dll", "dinput8.dll", "dxgi.dll", "d3d9.dll", "d3d11.dll", "opengl32.dll",
    };

    /// <summary>Marker files of the kit's copies; a folder with another kind's marker is not reused.</summary>
    private static readonly Dictionary<string, string> KnownMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        [".eck-playtest"] = "тестовая копия комплекта",
        [".eck-mod-copy"] = "копия игры с модами",
    };

    public static GameCopyResult Build(GameInstall game, string directory, GameCopyOptions options, IEnumerable<PackageOverride>? overrides = null)
    {
        var target = SafeFiles.Normalize(directory);
        var gameDir = SafeFiles.Normalize(game.Directory);
        SafeFiles.Protect(gameDir);
        if (SafeFiles.IsSameOrInside(target, gameDir) || SafeFiles.IsSameOrInside(gameDir, target))
            throw new InvalidOperationException("Копия игры должна лежать вне папки игры");
        if (Running(target) != null)
            throw new IOException("Игра из этой копии сейчас запущена. Закройте её и повторите.");
        bool links = SafeFiles.SameVolume(target, gameDir);
        if (!links && !options.AllowOtherDrive)
            throw new IOException($"Копия должна быть на том же диске, что и игра ({Path.GetPathRoot(gameDir)}): " +
                                  "пакеты игры подключаются жёсткими ссылками, без копирования гигабайт.");
        var overrideList = (overrides ?? []).ToList();
        var rebuiltNames = new HashSet<string>(overrideList.Select(o => o.PackageFileName), StringComparer.OrdinalIgnoreCase);
        var originals = Snapshot(gameDir);
        CheckSpace(target, gameDir, links, rebuiltNames, options.CopyMods);
        PrepareFolder(target, options);
        Directory.CreateDirectory(target);
        SafeFiles.WriteAllText(Path.Combine(target, options.MarkerFile), options.MarkerText);
        var linked = new List<string>();
        var copied = new List<string>();
        var skipped = new List<string>();
        foreach (var src in Directory.EnumerateFiles(gameDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(src);
            var dst = Path.Combine(target, name);
            if (!options.CopyMods && ModLoaderFiles.Contains(name))
            {
                skipped.Add(name);
                continue;
            }
            bool package = name.EndsWith(".rpk", StringComparison.OrdinalIgnoreCase);
            if (package && rebuiltNames.Contains(name))
                continue; // written below as the copy's own file
            if (package && links && Linked(dst, src))
                linked.Add(name);
            else
            {
                if (package)
                    options.Progress?.Report($"Копирую {name} ({Gb(new FileInfo(src).Length)})…");
                SafeFiles.Copy(src, dst);
                copied.Add(name);
            }
        }
        var rebuilt = new List<string>();
        foreach (var o in overrideList)
        {
            options.Progress?.Report($"Собираю {o.PackageFileName}…");
            if (o.IsNew)
            {
                using var nothing = RpkArchive.FromMemory(RpkWriter.Build([]), o.PackageFileName);
                RpkWriter.Write(Path.Combine(target, o.PackageFileName), o.BuildItems(nothing));
                rebuilt.Add(o.PackageFileName);
                continue;
            }
            var source = Path.Combine(gameDir, o.PackageFileName);
            using var archive = RpkArchive.Open(source);
            RpkWriter.Write(Path.Combine(target, o.PackageFileName), o.BuildItems(archive));
            rebuilt.Add(o.PackageFileName);
        }
        ListLibraries(target, overrideList.Where(o => o.IsNew).Select(o => o.PackageFileName).ToList());
        WriteIni(target, options.Ini ?? new Dictionary<string, string>());
        options.Finish?.Invoke(target);
        Verify(gameDir, originals);
        if (skipped.Count > 0)
            Log.Info("copy", $"Моды из папки игры в копию не перенесены (копия — чистая игра): {string.Join(", ", skipped)}");
        return new GameCopyResult(target, linked, copied, rebuilt, skipped, links);
    }

    /// <summary>
    /// Another name for a package of the game. A disk may know no such links (exFAT), or the game may lie where this user changes nothing: then the package is copied, if there is room for it.
    /// </summary>
    private static bool Linked(string link, string package)
    {
        try
        {
            SafeFiles.CreateHardLink(link, package);
            return true;
        }
        catch (IOException ex)
        {
            long need = new FileInfo(package).Length, free = long.MaxValue;
            try
            {
                free = new DriveInfo(Path.GetPathRoot(link)!).AvailableFreeSpace;
            }
            catch (ArgumentException)
            {
                // a network path: the write itself will tell
            }
            if (free < need + (64L << 20))
                throw new IOException($"{ex.Message.TrimEnd('.', ' ')}. Скопировать {Path.GetFileName(package)} тоже нельзя: нужно {Gb(need)}, свободно {Gb(free)}.", ex);
            Log.Warn("copy", $"{ex.Message}: {Path.GetFileName(package)} копируется");
            return false;
        }
    }

    /// <summary>The number of a process of the game that runs from a folder; null — there is none.</summary>
    public static int? Running(string directory)
    {
        int? found = null;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameInstall.ExeName)))
            using (p)
                try
                {
                    if (p.MainModule?.FileName is { } file && SafeFiles.IsSameOrInside(Path.GetDirectoryName(file)!, directory))
                        found ??= p.Id;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // it has gone, or belongs to somebody else
                }
        return found;
    }

    /// <summary>
    /// Adds the kit's own packages to the libraries the copy's Exanima.rfp lists (0.9.48): the game opens every library of
    /// objects and of textures named there (FUN_10009dac0) and searches them in turn. The game's own file is not touched —
    /// the copy has its own.
    /// </summary>
    internal static void ListLibraries(string target, IReadOnlyList<string> packages)
    {
        if (packages.Count == 0)
            return;
        var path = Path.Combine(target, GameInstall.RfpName);
        var rfp = Formats.Rfp.RfpFile.Parse(File.ReadAllBytes(path));
        foreach (var package in packages)
        {
            var name = Path.GetFileNameWithoutExtension(package);
            var list = package.Equals(Assets.GameData.OwnTextures, StringComparison.OrdinalIgnoreCase) ? rfp.TextureLibraries : rfp.ObjectLibraries;
            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase))
                list.Add(name);
        }
        SafeFiles.WriteAllBytes(path, rfp.ToBytes());
        Log.Info("copy", $"Свои пакеты записаны в {GameInstall.RfpName} копии: {string.Join(", ", packages)}");
    }

    /// <summary>
    /// An empty folder, or the kit's earlier copy of the same kind: its top-level files are removed (folders such as
    /// <c>Userdata</c> with the saves stay). Deleting a hard link removes only this name; the original stays. The
    /// marker stays to the end: when a file cannot go (a game started from this copy still runs), the folder is still
    /// known as the kit's and can be rebuilt once the game is closed. From the first file that has gone it is the marker of
    /// the copy being built: what stops halfway is not taken for the copy that was there (0.9.81).
    /// </summary>
    private static void PrepareFolder(string target, GameCopyOptions options)
    {
        var marker = options.MarkerFile;
        if (!Directory.Exists(target))
            return;
        bool ours = File.Exists(Path.Combine(target, marker));
        if (!ours)
        {
            foreach (var (other, what) in KnownMarkers)
            {
                if (File.Exists(Path.Combine(target, other)))
                    throw new IOException($"В папке {target} — {what}. Выберите другую папку.");
            }
            if (Directory.EnumerateFileSystemEntries(target).Any())
                throw new IOException($"Папка {target} не пуста и создана не комплектом — выберите другую.");
            return;
        }
        // (somebody may have marked the whole folder «read-only»)
        SafeFiles.Unmark(Path.Combine(target, marker));
        SafeFiles.Unmark(Path.Combine(target, "Userdata", "Exanima.ini"));
        bool begun = false;
        foreach (var f in Directory.EnumerateFiles(target).ToList())
        {
            if (string.Equals(Path.GetFileName(f), marker, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                SafeFiles.Delete(f);
                if (!begun)
                    SafeFiles.WriteAllText(Path.Combine(target, marker), options.MarkerText);
                begun = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Не удалось убрать {Path.GetFileName(f)} из прошлой копии — его держит другая программа. " +
                                      "Закройте её (это может быть игра из этой копии или антивирус) и повторите.", ex);
            }
        }
    }

    /// <summary>Refuses early when the drive cannot hold what the copy writes (copied files + rebuilt packages).</summary>
    private static void CheckSpace(string target, string gameDir, bool links, IReadOnlySet<string> rebuilt, bool copyMods)
    {
        long need = 64L << 20;
        foreach (var f in new DirectoryInfo(gameDir).EnumerateFiles())
        {
            if (!copyMods && ModLoaderFiles.Contains(f.Name))
                continue;
            bool package = f.Name.EndsWith(".rpk", StringComparison.OrdinalIgnoreCase);
            if (!package || !links || rebuilt.Contains(f.Name))
                need += f.Length;
        }
        try
        {
            var root = Path.GetPathRoot(target);
            if (string.IsNullOrEmpty(root))
                return;
            long free = new DriveInfo(root).AvailableFreeSpace;
            if (free < need)
                throw new IOException($"На диске {root} мало места: копии нужно около {Gb(need)}, свободно {Gb(free)}.");
        }
        catch (ArgumentException)
        {
            // a network path or an unknown drive: the write itself will tell
        }
    }

    public static string Gb(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} ГБ" : $"{Math.Max(1, bytes >> 20)} МБ";

    /// <summary>The copy's own Exanima.ini: the player's settings with <paramref name="overrides"/> set.</summary>
    public static void WriteIni(string target, IReadOnlyDictionary<string, string> overrides)
    {
        var userIni = Path.Combine(GameInstall.AppDataDirectory, "Exanima.ini");
        var lines = File.Exists(userIni) ? File.ReadAllText(userIni, Encoding.Latin1).Split('\n').Select(l => l.TrimEnd('\r')).ToList() : new List<string>();
        lines = IniLines.Apply(lines, overrides);
        var userdata = Path.Combine(target, "Userdata");
        Directory.CreateDirectory(userdata);
        SafeFiles.WriteAllBytes(Path.Combine(userdata, "Exanima.ini"), Encoding.Latin1.GetBytes(string.Join("\r\n", lines) + "\r\n"));
    }

    private static Dictionary<string, (long Size, DateTime Time)> Snapshot(string dir) =>
        Directory.EnumerateFiles(dir).ToDictionary(f => f, f => (new FileInfo(f).Length, File.GetLastWriteTimeUtc(f)), StringComparer.OrdinalIgnoreCase);

    private static void Verify(string gameDir, Dictionary<string, (long Size, DateTime Time)> before)
    {
        foreach (var (path, (size, time)) in before)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length != size || fi.LastWriteTimeUtc != time)
                throw new InvalidOperationException($"Файл игры изменился во время подготовки копии: {path}. Проверьте целостность файлов в Steam.");
        }
    }
}
