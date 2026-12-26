using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Projects;

public static class KitInfo
{
    public const string Version = "0.9.81";
    public const string Name = "Exanima Creation Kit";
}

/// <summary>JSON settings shared by project files: readable (indented, Cyrillic kept as is), tolerant on read.</summary>
public static class EckJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Atomic save that first copies the previous version to <paramref name="backupDir"/> (keeps 10).</summary>
    public static void Save<T>(string path, T value, string? backupDir)
    {
        if (backupDir != null)
            Backup(path, backupDir, Path.GetFileName(path));
        SafeFiles.WriteAllText(path, Write(value));
    }

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>Copies a file that is about to change to <paramref name="backupDir"/> as «name.time.bak»; the ten last of a name are kept.</summary>
    public static void Backup(string path, string backupDir, string name)
    {
        if (!File.Exists(path))
            return;
        try
        {
            Directory.CreateDirectory(backupDir);
            SafeFiles.Copy(path, Path.Combine(backupDir, $"{name}.{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.bak"));
            foreach (var f in new DirectoryInfo(backupDir).GetFiles(name + ".*.bak").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(10))
                f.Delete();
        }
        catch (IOException ex)
        {
            Log.Warn("project", $"Не удалось сделать резервную копию {path}: {ex.Message}");
        }
    }

    public static T Load<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"Пустой файл {path}");
}

/// <summary>Game the project was made with.</summary>
public sealed class GameRef
{
    public string Path { get; set; } = "";
    public string? Version { get; set; }
    public string? Sha256 { get; set; }
}

/// <summary>What the window «Сборка игры» was told the last time (<see cref="Mods.GameBuild"/>).</summary>
public sealed class GameBuildWish
{
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    /// <summary>The new game begins in the first level of the project.</summary>
    public bool StartLevel { get; set; } = true;
    /// <summary>The kit's own mods that go with it (<see cref="Mods.KitMods"/>).</summary>
    public List<string> Kit { get; set; } = [];
    /// <summary>Those that could be chosen then: one that has come since goes with it till somebody takes it out. (Till 0.9.78 there were the views alone.)</summary>
    public List<string> KitKnown { get; set; } = ["views"];
    /// <summary>Files of other mods that go with it.</summary>
    public List<string> Mods { get; set; } = [];
}

/// <summary>A game level edited in the editor: the level it replaces and the project's file with its new bytes.</summary>
public sealed class ProjectLevel
{
    /// <summary>The game's level, e.g. "Resource.rpk/exanima01.rfc".</summary>
    public string Source { get; set; } = "";
    /// <summary>Project-relative file, e.g. "levels/exanima01.rfc".</summary>
    public string File { get; set; } = "";
    public DateTime SavedUtc { get; set; }
    /// <summary>Edits made in the editor since the level was first saved here (for the user's information).</summary>
    public int Edits { get; set; }

    [JsonIgnore]
    public AssetPath? SourceRef => AssetPath.TryParse(Source, out var p) ? p : null;
}

/// <summary>
/// An ECK project: a folder with <c>project.eck.json</c>, <c>scenes/</c>, <c>levels/</c> (game levels edited in the
/// editor, whole level files), <c>assets/</c> (own files), <c>exports/</c> (extracted game files), <c>backups/</c>
/// (previous versions of saved files and whole-project archives), <c>builds/</c> (built mods), <c>logs/</c> (the
/// project's history). Game files are never changed: a test copy or a mod gets the project's levels
/// in place of the game's.
/// </summary>
public sealed class EckProject
{
    public const string FileName = "project.eck.json";
    public const int CurrentFormat = 1;
    public static readonly string[] Folders = ["scenes", "levels", "assets", "scripts", "exports", "backups", "builds", "logs"];

    /// <summary>
    /// Folders (and top files) an archive of the project leaves out: older archives and backups, built mods, extracted
    /// game files, the mark of the editor that has the project open (<see cref="ProjectLock"/>).
    /// </summary>
    public static readonly string[] NotArchived = ["backups", "builds", "exports", ProjectLock.FileName];

    /// <summary>What git leaves out of a project (the file <c>.gitignore</c> of a new project, 0.9.41).</summary>
    public const string GitIgnore = "# Exanima Creation Kit: what git does not keep of the project\nbackups/\nbuilds/\nexports/\nlogs/\nsnapshots/\n" +
                                    ProjectLock.FileName + "\n";

    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public string KitVersion { get; set; } = KitInfo.Version;
    public GameRef? Game { get; set; }
    /// <summary>Scene files relative to the project folder, e.g. "scenes/test.scene.json".</summary>
    public List<string> Scenes { get; set; } = new();
    public string? LastScene { get; set; }
    /// <summary>Game levels edited in the editor (one file per level of the game).</summary>
    public List<ProjectLevel> Levels { get; set; } = new();
    /// <summary>Mods the project's mod requires (remembered from the last build of the mod); null = none.</summary>
    public List<Mods.ModRequirement>? ModRequires { get; set; }
    /// <summary>The project's mod shows bars of health over everybody (0.9.55; asked when the mod is built).</summary>
    public bool ModBars { get; set; }
    /// <summary>In the project's mod the game speaks Russian or English, as the player chooses (0.9.59; asked when the mod is built); null — nobody has asked yet.</summary>
    public bool? ModWords { get; set; }
    /// <summary>The project's character (<see cref="Characters.Hero"/>) gives his things, powers and techniques to the player of the mod (0.9.62; asked when the mod is built); null — nobody has asked: he does.</summary>
    public bool? ModHero { get; set; }
    /// <summary>In the project's mod the body of the player's character grows as in the project's game (<see cref="Characters.BodyRules"/>, 0.9.64; asked when the mod is built); null — nobody has asked yet: it does not.</summary>
    public bool? ModBody { get; set; }
    /// <summary>The kit's moves of close combat this project does without (<see cref="Abilities.KitMoves"/>, 0.9.77); null — it has all of them.</summary>
    public List<string>? MovesOff { get; set; }
    /// <summary>Those moves go with the mod too: null — yes when it has levels or abilities.</summary>
    public bool? ModMoves { get; set; }
    /// <summary>«Сборка игры» as it was the last time (<see cref="Mods.GameBuild"/>, 0.9.78); null — the project has not been built yet.</summary>
    public GameBuildWish? GameBuild { get; set; }

    [JsonIgnore] public string Directory { get; private set; } = "";

    // the project file as this editor last read or wrote it, and the levels it removed (another editor's
    // project file may still list them): <see cref="Refresh"/> merges what another editor saved
    private FileStamp? _diskStamp;
    private readonly Dictionary<string, DateTime> _removedLevels = new(StringComparer.OrdinalIgnoreCase);
    // the levels the project file listed when this editor last read or wrote it: one gone from the file since was removed by another
    private HashSet<string> _syncedLevels = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public string FilePath => Path.Combine(Directory, FileName);
    [JsonIgnore] public string BackupDirectory => Path.Combine(Directory, "backups");
    [JsonIgnore] public string ExportDirectory => Path.Combine(Directory, "exports");
    /// <summary>Where built mods go (ТЗ §13.3 «Builds»).</summary>
    [JsonIgnore] public string BuildDirectory => Path.Combine(Directory, "builds");
    /// <summary>The project's history: one line per saved change (ТЗ §13.2).</summary>
    [JsonIgnore] public string HistoryFile => Path.Combine(Directory, "logs", "history.log");

    public static EckProject Create(string directory, string name, GameInstall? game)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Название проекта не может быть пустым");
        var dir = Path.GetFullPath(directory);
        SafeFiles.EnsureWritable(dir);
        if (File.Exists(Path.Combine(dir, FileName)))
            throw new IOException($"В папке уже есть проект: {dir}");
        if (System.IO.Directory.Exists(dir) && System.IO.Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException($"Папка не пуста: {dir}. Выберите пустую или новую папку.");
        System.IO.Directory.CreateDirectory(dir);
        foreach (var f in Folders)
            System.IO.Directory.CreateDirectory(Path.Combine(dir, f));
        var p = new EckProject
        {
            Name = name.Trim(),
            CreatedUtc = DateTime.UtcNow,
            Directory = dir,
        };
        p.SetGame(game);
        p.Save();
        try
        {
            SafeFiles.WriteAllText(Path.Combine(dir, ".gitignore"), GitIgnore);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $".gitignore проекта не записан: {ex.Message}");
        }
        Log.Info("project", $"Создан проект «{p.Name}» в {dir}");
        return p;
    }

    /// <summary>Opens a project from its folder or its project.eck.json.</summary>
    public static EckProject Load(string pathOrDirectory)
    {
        var path = System.IO.Directory.Exists(pathOrDirectory) ? Path.Combine(pathOrDirectory, FileName) : pathOrDirectory;
        if (!File.Exists(path))
            throw new FileNotFoundException($"Файл проекта не найден: {path}", path);
        EckProject p;
        try
        {
            p = EckJson.Load<EckProject>(path);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Файл проекта повреждён ({ex.Message}). Предыдущие версии лежат в папке backups.", ex);
        }
        if (p.Format > CurrentFormat)
            throw new InvalidDataException($"Проект сохранён более новой версией комплекта (формат {p.Format}). Обновите программу.");
        p.Directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        p._diskStamp = FileStamp.Of(p.FilePath);
        p._syncedLevels = p.Levels.Select(l => l.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        p.Scenes = p.Scenes.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in Folders)
            System.IO.Directory.CreateDirectory(Path.Combine(p.Directory, f));
        Log.Info("project", $"Открыт проект «{p.Name}» ({p.Directory}), сцен: {p.Scenes.Count}");
        return p;
    }

    public void SetGame(GameInstall? game)
    {
        Game = game == null ? null : new GameRef
        {
            Path = game.Directory,
            Version = game.Version.Label,
            Sha256 = game.Version.Sha256,
        };
    }

    /// <summary>A line of the project's history (<c>logs/history.log</c>): when and what was saved. Never throws.</summary>
    public void Note(string text)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            File.AppendAllText(HistoryFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}", new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $"История проекта не записана: {ex.Message}");
        }
    }

    /// <summary>The last <paramref name="count"/> lines of the history, newest last; none without the file.</summary>
    public List<string> History(int count = 500)
    {
        if (!File.Exists(HistoryFile))
            return [];
        var lines = File.ReadAllLines(HistoryFile);
        return lines.Skip(Math.Max(0, lines.Length - count)).ToList();
    }

    /// <summary>
    /// The whole project as one archive <c>backups/project-&lt;time&gt;.zip</c> (without <see cref="NotArchived"/>): a copy to
    /// keep or to move the project to another computer (unpack into an empty folder and open it there).
    /// </summary>
    public string Archive()
    {
        System.IO.Directory.CreateDirectory(BackupDirectory);
        var file = Path.Combine(BackupDirectory, $"project-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        var tmp = file + ".tmp";
        int files = 0;
        using (var zip = System.IO.Compression.ZipFile.Open(tmp, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*", SearchOption.AllDirectories))
            {
                var rel = RelativePath(path);
                var top = rel.Split('/')[0];
                if (NotArchived.Contains(top, StringComparer.OrdinalIgnoreCase))
                    continue;
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, path, rel, System.IO.Compression.CompressionLevel.Optimal);
                files++;
            }
        }
        File.Move(tmp, file);
        Note($"Резервная копия проекта: {RelativePath(file)} ({files} файлов)");
        Log.Info("project", $"Резервная копия проекта «{Name}»: {file}, файлов {files}");
        return file;
    }

    public void Save()
    {
        // what another editor saved into the project file meanwhile stays in it
        Refresh();
        ModifiedUtc = DateTime.UtcNow;
        KitVersion = KitInfo.Version;
        EckJson.Save(FilePath, this, BackupDirectory);
        _diskStamp = FileStamp.Of(FilePath);
        _syncedLevels = Levels.Select(l => l.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Log.Debug("project", $"Проект сохранён: {FilePath}");
    }

    /// <summary>
    /// Another editor saved the project file since this one read or wrote it (two people on one project, a shared
    /// folder): the levels and scenes it added are taken in, a level it saved later than this editor takes its entry,
    /// a level it removed goes; levels this editor removed stay removed unless saved again after that. True when the
    /// file was read again.
    /// </summary>
    public bool Refresh()
    {
        var now = FileStamp.Of(FilePath);
        if (now == null || now == _diskStamp || Directory.Length == 0)
            return false;
        EckProject disk;
        try
        {
            disk = EckJson.Load<EckProject>(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Log.Warn("project", $"Файл проекта, изменённый другим редактором, не прочитан: {ex.Message}");
            return false;
        }
        var taken = new List<string>();
        foreach (var l in disk.Levels)
        {
            if (_removedLevels.TryGetValue(l.Source, out var removed) && l.SavedUtc <= removed)
                continue;
            var mine = Levels.FirstOrDefault(x => string.Equals(x.Source, l.Source, StringComparison.OrdinalIgnoreCase));
            if (mine == null)
            {
                Levels.Add(l);
                taken.Add(l.Source);
            }
            else if (l.SavedUtc > mine.SavedUtc)
            {
                mine.File = l.File;
                mine.SavedUtc = l.SavedUtc;
                mine.Edits = Math.Max(mine.Edits, l.Edits);
            }
        }
        // a level the file listed before and lists no more was removed by the other editor («Вернуть уровень как в игре»)
        var onDisk = disk.Levels.Select(l => l.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = Levels.Where(l => !onDisk.Contains(l.Source) && _syncedLevels.Contains(l.Source)).ToList();
        foreach (var l in gone)
            Levels.Remove(l);
        foreach (var scene in disk.Scenes.Where(x => !Scenes.Contains(x, StringComparer.OrdinalIgnoreCase)))
            Scenes.Add(scene);
        ModRequires ??= disk.ModRequires;
        GameBuild ??= disk.GameBuild;
        _diskStamp = now;
        _syncedLevels = onDisk;
        if (gone.Count > 0)
            Log.Info("project", $"Проект «{Name}»: другой редактор убрал уровни {string.Join(", ", gone.Select(l => l.Source))}");
        if (taken.Count > 0)
            Log.Info("project", $"Проект «{Name}»: другой редактор сохранил уровни {string.Join(", ", taken)} — взяты в список");
        return true;
    }

    /// <summary>
    /// The stamp of the project's file of a level now (null — the project has none): an editor remembers it when it
    /// opens the level and compares it before saving (another editor may have saved the same level meanwhile).
    /// </summary>
    public FileStamp? LevelStamp(AssetPath source) => FindLevel(source) is { } entry ? FileStamp.Of(LevelPath(entry)) : null;

    /// <summary>Full path of a scene file; refuses paths that leave the project folder.</summary>
    public string ScenePath(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(Directory, relative));
        if (!SafeFiles.IsSameOrInside(full, Directory))
            throw new InvalidDataException($"Путь сцены выходит за папку проекта: {relative}");
        return full;
    }

    public string RelativePath(string fullPath) => Path.GetRelativePath(Directory, fullPath).Replace('\\', '/');

    // ---------------------------------------------------------------- edited levels

    /// <summary>The project's version of a game level, null when the project has none (or its file is gone).</summary>
    public ProjectLevel? FindLevel(AssetPath source)
    {
        Refresh();
        var key = source.ToString();
        var entry = Levels.FirstOrDefault(l => string.Equals(l.Source, key, StringComparison.OrdinalIgnoreCase));
        return entry != null && File.Exists(ScenePath(entry.File)) ? entry : null;
    }

    /// <summary>Full path of the project's file of a level entry (inside the project folder).</summary>
    public string LevelPath(ProjectLevel level) => ScenePath(level.File);

    /// <summary>
    /// Writes the edited level into <c>levels/</c> (the previous version goes to <c>backups/</c>, the last 10 kept) and
    /// registers it. Returns the entry.
    /// </summary>
    public ProjectLevel SaveLevel(AssetPath source, byte[] data, int edits)
    {
        Refresh();
        var key = source.ToString();
        _removedLevels.Remove(key);
        var entry = Levels.FirstOrDefault(l => string.Equals(l.Source, key, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            var stem = SafeFiles.SafeFileName(Path.GetFileNameWithoutExtension(source.Entry));
            var rel = $"levels/{stem}.rfc";
            for (int i = 2; Levels.Any(l => string.Equals(l.File, rel, StringComparison.OrdinalIgnoreCase)); i++)
                rel = $"levels/{stem} {i}.rfc";
            entry = new ProjectLevel { Source = key, File = rel };
            Levels.Add(entry);
        }
        var path = ScenePath(entry.File);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
            KeepBackup(path, "");
        SafeFiles.WriteAllBytes(path, data);
        entry.SavedUtc = DateTime.UtcNow;
        entry.Edits += edits;
        Save();
        Log.Info("project", $"Уровень {source} сохранён в проект «{Name}»: {entry.File}, {data.Length:N0} байт");
        Note($"Уровень {source}: сохранён ({entry.File}, правок {edits})");
        return entry;
    }

    /// <summary>Writes a file that goes with a level (its ground, 0.9.70), or takes it away when there is nothing in it; the version before goes to <c>backups/</c>.</summary>
    internal void SaveBeside(string path, byte[] data)
    {
        if (File.Exists(path))
        {
            if (File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
                return;
            KeepBackup(path, data.Length == 0 ? ".removed" : "");
        }
        if (data.Length > 0)
            SafeFiles.WriteAllBytes(path, data);
        else if (File.Exists(path))
            File.Delete(path);
    }

    /// <summary>Forgets the project's version of a level (its file goes to <c>backups/</c>); true when there was one.</summary>
    public bool RemoveLevel(AssetPath source)
    {
        Refresh();
        var key = source.ToString();
        var entry = Levels.FirstOrDefault(l => string.Equals(l.Source, key, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
            return false;
        var path = ScenePath(entry.File);
        if (File.Exists(path))
        {
            KeepBackup(path, ".removed");
            File.Delete(path);
        }
        SaveBeside(Path.ChangeExtension(path, Eck.Core.Levels.LevelGrounds.Extension), []);
        Levels.Remove(entry);
        _removedLevels[key] = DateTime.UtcNow;
        Save();
        Log.Info("project", $"Из проекта «{Name}» убрана правка уровня {source} (файл — в backups)");
        return true;
    }

    /// <summary>A copy of a project file in <c>backups/</c> before it is replaced (the last 10 of each kept).</summary>
    private void KeepBackup(string path, string suffix)
    {
        try
        {
            System.IO.Directory.CreateDirectory(BackupDirectory);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
            var name = Path.GetFileName(path);
            SafeFiles.Copy(path, Path.Combine(BackupDirectory, $"{name}.{stamp}{suffix}.bak"));
            foreach (var old in new DirectoryInfo(BackupDirectory).GetFiles(name + ".*.bak")
                         .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(10))
                old.Delete();
        }
        catch (IOException ex)
        {
            Log.Warn("project", $"Не удалось сделать резервную копию {path}: {ex.Message}");
        }
    }

    /// <summary>Creates an empty scene file with a unique name and registers it in the project.</summary>
    public (string Relative, SceneDocument Scene) CreateScene(string name) => AddScene(new SceneDocument { Name = name.Trim() });

    /// <summary>Saves a new scene under a unique file name (from its name) and registers it in the project.</summary>
    public (string Relative, SceneDocument Scene) AddScene(SceneDocument scene)
    {
        var stem = SafeFiles.SafeFileName(string.IsNullOrWhiteSpace(scene.Name) ? "Сцена" : scene.Name.Trim());
        var rel = $"scenes/{stem}.scene.json";
        for (int i = 2; File.Exists(ScenePath(rel)); i++)
            rel = $"scenes/{stem} {i}.scene.json";
        scene.Save(ScenePath(rel), BackupDirectory);
        Scenes.Add(rel);
        LastScene = rel;
        Save();
        Log.Info("project", $"Создана сцена «{scene.Name}»: {rel}");
        return (rel, scene);
    }

    /// <summary>Finds a scene by its file (relative path or file name) or by its displayed name.</summary>
    public string? FindScene(string nameOrPath)
    {
        var norm = nameOrPath.Replace('\\', '/');
        return Scenes.FirstOrDefault(s => string.Equals(s, norm, StringComparison.OrdinalIgnoreCase))
            ?? Scenes.FirstOrDefault(s => string.Equals(Path.GetFileName(s), norm, StringComparison.OrdinalIgnoreCase))
            ?? Scenes.FirstOrDefault(s => string.Equals(Path.GetFileName(s), norm + ".scene.json", StringComparison.OrdinalIgnoreCase))
            ?? Scenes.FirstOrDefault(s => File.Exists(ScenePath(s)) && string.Equals(SceneDocument.Load(ScenePath(s)).Name, nameOrPath, StringComparison.OrdinalIgnoreCase));
    }
}
