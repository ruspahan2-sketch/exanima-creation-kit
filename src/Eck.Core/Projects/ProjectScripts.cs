using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;

namespace Eck.Core.Projects;

/// <summary>A script of the project's library: its name, text and file.</summary>
public sealed record ProjectScript(string Name, string Text, string Path);

/// <summary>A trigger of a project level whose script is a library script's text.</summary>
public sealed record ProjectScriptUse(string Level, string Trigger, string Text);

/// <summary>
/// The project's script library (ТЗ §13.1 «Scripts/», 0.9.37): named scripts of the game's language, one per file
/// <c>scripts\&lt;name&gt;.txt</c> (plain text, one line — a trigger takes its script on one line). A trigger keeps its
/// own copy of the text — the game reads the script from the trigger; the library keeps a script to put in other
/// triggers, checks it with the project and finds the triggers of the project's levels that have its text.
/// </summary>
public static class ProjectScripts
{
    public const string Folder = "scripts";
    public const string Extension = ".txt";
    public const int MaxName = 40;

    public static string FolderOf(EckProject project) => System.IO.Path.Combine(project.Directory, Folder);

    /// <summary>A name is 1–40 letters, digits, spaces, «_» and «-», not starting or ending with a space.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MaxName && name.Trim() == name &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-');

    /// <summary>The library by name; an unreadable file is left out (with a line in the log).</summary>
    public static List<ProjectScript> List(EckProject project)
    {
        var list = new List<ProjectScript>();
        var dir = FolderOf(project);
        if (!Directory.Exists(dir))
            return list;
        foreach (var file in Directory.EnumerateFiles(dir, "*" + Extension))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!IsValidName(name))
                continue;
            try
            {
                list.Add(new ProjectScript(name, Clean(File.ReadAllText(file)), file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("scripts", $"Скрипт «{name}» не прочитан: {ex.Message}");
            }
        }
        return list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static ProjectScript? Find(EckProject project, string name) =>
        List(project).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Keeps <paramref name="text"/> as <paramref name="name"/> (a script of that name is replaced; its old text goes
    /// to backups first). Throws ArgumentException for a bad name or a text a trigger cannot take.
    /// </summary>
    public static ProjectScript Save(EckProject project, string name, string text)
    {
        if (!IsValidName(name))
            throw new ArgumentException($"Имя скрипта — от 1 до {MaxName} букв, цифр, пробелов, «_» и «-».");
        text = Clean(text);
        if (text.Length == 0)
            throw new ArgumentException("Скрипт пуст.");
        if (!TriggerTemplates.IsValidScript(text))
            throw new ArgumentException("Скрипт триггера — латиница в одну строку: в тексте есть знаки, которых игра в триггерах не читает.");
        var path = System.IO.Path.Combine(FolderOf(project), name + Extension);
        var old = Find(project, name);
        if (old != null && old.Text == text)
            return old;
        if (old != null)
            Backup(project, old);
        Directory.CreateDirectory(FolderOf(project));
        SafeFiles.WriteAllText(old?.Path ?? path, text + Environment.NewLine);
        project.Note($"Скрипт «{name}» {(old == null ? "сохранён" : "изменён")}: {text}");
        Log.Info("scripts", $"Скрипт «{name}» в проекте «{project.Name}»: {text}");
        return new ProjectScript(old?.Name ?? name, text, old?.Path ?? path);
    }

    /// <summary>Takes a script out of the library: its file goes to backups (nothing is lost). False without one.</summary>
    public static bool Remove(EckProject project, string name)
    {
        if (Find(project, name) is not { } s)
            return false;
        Backup(project, s);
        File.Delete(s.Path);
        project.Note($"Скрипт «{s.Name}» убран из библиотеки (копия — в backups)");
        return true;
    }

    /// <summary>
    /// The triggers of the project's own level files whose script is <paramref name="text"/> (spaces at the ends
    /// aside). A level file that does not read is skipped.
    /// </summary>
    public static List<ProjectScriptUse> Uses(EckProject project, string text)
    {
        var want = Clean(text);
        var list = new List<ProjectScriptUse>();
        if (want.Length == 0)
            return list;
        foreach (var (level, places) in Triggers(project))
        {
            foreach (var p in places.Where(p => p.Trigger.Script.Trim() == want))
                list.Add(new ProjectScriptUse(level, p.Name, p.Trigger.Script));
        }
        return list;
    }

    /// <summary>The triggers of each of the project's own level files (name of the level → triggers).</summary>
    public static List<(string Level, List<TriggerPlace> Places)> Triggers(EckProject project)
    {
        var list = new List<(string, List<TriggerPlace>)>();
        foreach (var entry in project.Levels)
        {
            var path = project.LevelPath(entry);
            if (!File.Exists(path))
                continue;
            try
            {
                list.Add((entry.SourceRef is { } src ? System.IO.Path.GetFileNameWithoutExtension(src.Entry) : entry.Source,
                          TriggerTemplates.Places(RfcReader.Parse(File.ReadAllBytes(path)))));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or ArgumentException)
            {
                Log.Warn("scripts", $"Уровень {entry.File} не прочитан: {ex.Message}");
            }
        }
        return list;
    }

    /// <summary>The text as a trigger keeps it: line breaks and spaces at the ends removed.</summary>
    public static string Clean(string? text) =>
        string.Join(" ", (text ?? "").Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0));

    private static void Backup(EckProject project, ProjectScript s)
    {
        var dir = System.IO.Path.Combine(project.BackupDirectory, Folder);
        Directory.CreateDirectory(dir);
        File.Copy(s.Path, System.IO.Path.Combine(dir, $"{s.Name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}{Extension}"), overwrite: true);
    }
}
