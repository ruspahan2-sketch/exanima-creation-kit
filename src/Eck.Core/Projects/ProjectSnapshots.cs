using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Eck.Core.Diagnostics;
using Eck.Core.IO;

namespace Eck.Core.Projects;

/// <summary>A version of a project kept in its snapshots/ folder.</summary>
public sealed record ProjectSnapshot(string File, string Label, DateTime TakenUtc, int Files, long Bytes, string KitVersion)
{
    public string Name => Path.GetFileName(File);

    /// <summary>"22.12.2026 12:05 — «до правки дверей» (14 файлов, 230 КБ)".</summary>
    public string Title => $"{TakenUtc.ToLocalTime():dd.MM.yyyy HH:mm} — «{Label}» ({FilesText(Files)}, {Math.Max(1, Bytes / 1024)} КБ)";

    /// <summary>"1 файл", "3 файла", "14 файлов".</summary>
    public static string FilesText(int n) => $"{n} {Mods.ModBuilder.Plural(n, "файл", "файла", "файлов")}";
}

/// <summary>One file that differs between a snapshot and the project now.</summary>
public sealed record SnapshotChange(string Path, SnapshotChangeKind Kind)
{
    public string Text => Kind switch
    {
        SnapshotChangeKind.Added => $"{Path} — добавлен после снимка",
        SnapshotChangeKind.Removed => $"{Path} — удалён после снимка",
        _ => $"{Path} — изменён после снимка",
    };
}

public enum SnapshotChangeKind
{
    Added,
    Removed,
    Changed,
}

/// <summary>
/// Versions of a project (ТЗ §13.2 «Версионирование проекта»). A snapshot is the project's files as they are saved now,
/// in one zip in <c>snapshots/</c> with a label and the time. The project can be compared with a snapshot (which files
/// were added, removed, changed since) and brought back to it: the state before that is snapshotted first, so going
/// back can itself be undone. Not in a snapshot (as in the archive): snapshots/, backups/, builds/, exports/; nor logs/
/// — the history goes on across versions.
/// </summary>
public static class ProjectSnapshots
{
    public const string Folder = "snapshots";
    public const string ManifestName = "snapshot.json";
    public const int MaxLabel = 60;

    /// <summary>Top folders of the project a snapshot leaves out (and going back leaves as they are).</summary>
    public static readonly string[] Left = [.. EckProject.NotArchived, Folder, "logs"];

    private sealed record Manifest(string Label, DateTime TakenUtc, string KitVersion, string Project, int Files, long Bytes);

    public static string DirectoryOf(EckProject project) => Path.Combine(project.Directory, Folder);

    /// <summary>The project's files a snapshot holds: relative paths with "/".</summary>
    public static List<string> ProjectFiles(EckProject project)
    {
        var list = new List<string>();
        foreach (var path in Directory.EnumerateFiles(project.Directory, "*", SearchOption.AllDirectories))
        {
            var rel = project.RelativePath(path);
            if (!Left.Contains(rel.Split('/')[0], StringComparer.OrdinalIgnoreCase))
                list.Add(rel);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>Snapshots the project as it is saved now under <paramref name="label"/>.</summary>
    public static ProjectSnapshot Take(EckProject project, string label)
    {
        label = CleanLabel(label);
        var dir = DirectoryOf(project);
        SafeFiles.EnsureWritable(dir);
        Directory.CreateDirectory(dir);
        var now = DateTime.UtcNow;
        string stem = $"{now.ToLocalTime():yyyyMMdd-HHmmss} {SafeFiles.SafeFileName(label)}";
        var file = Path.Combine(dir, stem + ".zip");
        for (int n = 2; File.Exists(file); n++)
            file = Path.Combine(dir, $"{stem} ({n}).zip");
        var files = ProjectFiles(project);
        long bytes = 0;
        var tmp = file + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var rel in files)
            {
                var full = Path.Combine(project.Directory, rel);
                bytes += new FileInfo(full).Length;
                zip.CreateEntryFromFile(full, rel, CompressionLevel.Optimal);
            }
            var manifest = new Manifest(label, now, KitInfo.Version, project.Name, files.Count, bytes);
            using var s = zip.CreateEntry(ManifestName).Open();
            JsonSerializer.Serialize(s, manifest, EckJson.Options);
        }
        File.Move(tmp, file);
        project.Note($"Снимок проекта «{label}»: {project.RelativePath(file)} ({ProjectSnapshot.FilesText(files.Count)})");
        Log.Info("project", $"Снимок проекта «{project.Name}» — «{label}»: {file}, файлов {files.Count}");
        return new ProjectSnapshot(file, label, now, files.Count, bytes, KitInfo.Version);
    }

    /// <summary>The project's snapshots, newest first (a zip without a readable manifest is skipped with a warning).</summary>
    public static List<ProjectSnapshot> List(EckProject project)
    {
        var dir = DirectoryOf(project);
        var list = new List<ProjectSnapshot>();
        if (!Directory.Exists(dir))
            return list;
        foreach (var file in Directory.EnumerateFiles(dir, "*.zip"))
        {
            try
            {
                list.Add(Read(file));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                Log.Warn("project", $"Снимок {Path.GetFileName(file)} не читается: {ex.Message}");
            }
        }
        return list.OrderByDescending(s => s.TakenUtc).ThenByDescending(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A snapshot by its file name, or by its number in <see cref="List"/> (1 — the newest).</summary>
    public static ProjectSnapshot Find(EckProject project, string nameOrNumber)
    {
        var all = List(project);
        if (int.TryParse(nameOrNumber, out int n) && n >= 1 && n <= all.Count)
            return all[n - 1];
        return all.FirstOrDefault(s => string.Equals(s.Name, nameOrNumber, StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(Path.GetFileNameWithoutExtension(s.Name), nameOrNumber, StringComparison.OrdinalIgnoreCase))
               ?? throw new FileNotFoundException($"Снимка «{nameOrNumber}» нет (снимков: {all.Count})");
    }

    private static ProjectSnapshot Read(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var entry = zip.GetEntry(ManifestName) ?? throw new InvalidDataException($"в архиве нет {ManifestName}");
        using var s = entry.Open();
        var m = JsonSerializer.Deserialize<Manifest>(s, EckJson.Options) ?? throw new InvalidDataException("пустое описание снимка");
        return new ProjectSnapshot(file, m.Label, m.TakenUtc, m.Files, m.Bytes, m.KitVersion);
    }

    /// <summary>What differs between the snapshot and the project now (by content), sorted by path.</summary>
    public static List<SnapshotChange> Compare(EckProject project, ProjectSnapshot snapshot)
    {
        var now = ProjectFiles(project).ToDictionary(f => f, f => Hash(File.OpenRead(Path.Combine(project.Directory, f))), StringComparer.OrdinalIgnoreCase);
        var then = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var zip = ZipFile.OpenRead(snapshot.File))
        {
            foreach (var e in zip.Entries)
            {
                if (e.FullName == ManifestName || e.FullName.EndsWith('/'))
                    continue;
                then[e.FullName] = Hash(e.Open());
            }
        }
        var changes = new List<SnapshotChange>();
        foreach (var (path, hash) in now)
        {
            if (!then.TryGetValue(path, out var old))
                changes.Add(new SnapshotChange(path, SnapshotChangeKind.Added));
            else if (old != hash)
                changes.Add(new SnapshotChange(path, SnapshotChangeKind.Changed));
        }
        foreach (var path in then.Keys.Where(p => !now.ContainsKey(p)))
            changes.Add(new SnapshotChange(path, SnapshotChangeKind.Removed));
        return changes.OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Hash(Stream stream)
    {
        using (stream)
            return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>
    /// Brings the project's files back to <paramref name="snapshot"/>. The state before is snapshotted first (returned:
    /// going back to it undoes this); then the files are unpacked aside, checked, and only then put in place of the
    /// project's own (the folders of <see cref="Left"/> stay). The caller opens the project again (its object is old).
    /// </summary>
    public static ProjectSnapshot Restore(EckProject project, ProjectSnapshot snapshot)
    {
        SafeFiles.EnsureWritable(project.Directory);
        var root = SafeFiles.Normalize(project.Directory);
        // every entry must land inside the project and outside the folders a snapshot leaves out
        using (var zip = ZipFile.OpenRead(snapshot.File))
        {
            if (zip.GetEntry(ManifestName) == null)
                throw new InvalidDataException($"{snapshot.Name}: не снимок проекта (нет {ManifestName})");
            if (zip.GetEntry(EckProject.FileName) == null)
                throw new InvalidDataException($"{snapshot.Name}: в снимке нет {EckProject.FileName}");
            foreach (var e in zip.Entries)
            {
                if (e.FullName == ManifestName)
                    continue;
                var full = Path.GetFullPath(Path.Combine(root, e.FullName));
                if (!SafeFiles.IsSameOrInside(full, root) || Path.IsPathRooted(e.FullName) ||
                    Left.Contains(e.FullName.Split('/')[0], StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{snapshot.Name}: файл «{e.FullName}» вне проекта или в папке, которую снимок не трогает");
            }
        }
        var before = Take(project, $"перед возвратом к «{Shorten(snapshot.Label, 30)}»");
        var aside = Path.Combine(DirectoryOf(project), ".restoring");
        if (Directory.Exists(aside))
            Directory.Delete(aside, true);
        try
        {
            ZipFile.ExtractToDirectory(snapshot.File, aside);
            File.Delete(Path.Combine(aside, ManifestName));
            foreach (var rel in ProjectFiles(project))
                File.Delete(Path.Combine(root, rel));
            RemoveEmptyFolders(root);
            foreach (var path in Directory.EnumerateFiles(aside, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(aside, path);
                var target = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(path, target);
            }
        }
        finally
        {
            if (Directory.Exists(aside))
                Directory.Delete(aside, true);
        }
        foreach (var folder in EckProject.Folders)
            Directory.CreateDirectory(Path.Combine(root, folder));
        project.Note($"Проект возвращён к снимку «{snapshot.Label}» ({snapshot.Name}); прежнее состояние — снимок «{before.Label}» ({before.Name})");
        Log.Info("project", $"Проект «{project.Name}» возвращён к снимку {snapshot.Name}; прежнее — {before.Name}");
        return before;
    }

    /// <summary>Removes a snapshot's file.</summary>
    public static void Delete(EckProject project, ProjectSnapshot snapshot)
    {
        if (!SafeFiles.IsSameOrInside(snapshot.File, DirectoryOf(project)))
            throw new InvalidDataException($"Снимок не из этого проекта: {snapshot.File}");
        File.Delete(snapshot.File);
        project.Note($"Снимок проекта «{snapshot.Label}» удалён ({snapshot.Name})");
    }

    private static void RemoveEmptyFolders(string root)
    {
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            var top = Path.GetRelativePath(root, dir).Replace('\\', '/').Split('/')[0];
            if (!Left.Contains(top, StringComparer.OrdinalIgnoreCase) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
    }

    private static string CleanLabel(string label)
    {
        label = string.Join(' ', (label ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (label.Length == 0)
            label = "без подписи";
        return Shorten(label, MaxLabel);
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
