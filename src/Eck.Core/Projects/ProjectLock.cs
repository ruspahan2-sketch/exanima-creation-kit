using System.Diagnostics;
using System.Text.Json;
using Eck.Core.Diagnostics;
using Eck.Core.IO;

namespace Eck.Core.Projects;

/// <summary>When a file was last written and how long it is: «changed since» without reading it.</summary>
public sealed record FileStamp(DateTime WriteUtc, long Length)
{
    /// <summary>The file's stamp now; null when there is no such file.</summary>
    public static FileStamp? Of(string path)
    {
        try
        {
            var f = new FileInfo(path);
            return f.Exists ? new FileStamp(f.LastWriteTimeUtc, f.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Who has the project open in an editor (the file <see cref="ProjectLock.FileName"/> in the project folder).</summary>
public sealed record ProjectLockInfo(string Computer, int Process, string Kit, DateTime OpenedUtc);

/// <summary>
/// Working on one project from two editors (ТЗ §13.2 «совместная работа», 0.9.41): an editor that opens a project
/// leaves <see cref="FileName"/> in its folder and takes it away on closing; another editor opening the project sees
/// who has it (the computer and since when) and warns. A lock of this computer whose process no longer runs is a
/// leftover of a crash and is taken over silently; one of another computer cannot be checked from here and is always
/// reported. The lock warns, it does not forbid: the project file merges what both save
/// (<see cref="EckProject.Refresh"/>) and a level changed on disk since it was opened is not overwritten without a
/// second Ctrl+S.
/// </summary>
public static class ProjectLock
{
    public const string FileName = "editor.lock.json";

    public static string PathOf(string projectDirectory) => Path.Combine(projectDirectory, FileName);

    /// <summary>The lock this process leaves.</summary>
    public static ProjectLockInfo Mine() => new(Environment.MachineName, Environment.ProcessId, KitInfo.Version, DateTime.UtcNow);

    public static bool IsMine(ProjectLockInfo l) =>
        string.Equals(l.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase) && l.Process == Environment.ProcessId;

    /// <summary>The lock in the folder; null when there is none or it cannot be read.</summary>
    public static ProjectLockInfo? Read(string projectDirectory)
    {
        var path = PathOf(projectDirectory);
        try
        {
            return File.Exists(path) ? EckJson.Load<ProjectLockInfo>(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Log.Warn("project", $"Отметка открытого проекта не читается ({path}): {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Another editor holding the project: a lock of another process — of this computer only while that process
    /// runs (<paramref name="alive"/>, by default: a process with that number started before the lock was written).
    /// </summary>
    public static ProjectLockInfo? Other(string projectDirectory, Func<ProjectLockInfo, bool>? alive = null)
    {
        if (Read(projectDirectory) is not { } l || IsMine(l))
            return null;
        if (!string.Equals(l.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return l;
        return (alive ?? Running)(l) ? l : null;
    }

    /// <summary>
    /// Takes the project for this editor: writes the lock (over a leftover one) and returns the other editor that held
    /// it (null — nobody). A folder that cannot be written is reported in the log, not thrown.
    /// </summary>
    public static ProjectLockInfo? Take(string projectDirectory, Func<ProjectLockInfo, bool>? alive = null)
    {
        var other = Other(projectDirectory, alive);
        try
        {
            EckJson.Save(PathOf(projectDirectory), Mine(), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $"Отметка открытого проекта не записана: {ex.Message}");
        }
        if (other != null)
            Log.Warn("project", $"Проект {projectDirectory} открыт и в другом редакторе: {Describe(other)}");
        return other;
    }

    /// <summary>Leaves the project: the lock goes when it is this process's (another editor's stays). True when removed.</summary>
    public static bool Release(string projectDirectory)
    {
        if (Read(projectDirectory) is not { } l || !IsMine(l))
            return false;
        try
        {
            File.Delete(PathOf(projectDirectory));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("project", $"Отметка открытого проекта не убрана: {ex.Message}");
            return false;
        }
    }

    /// <summary>"компьютер PC-2 с 22.12 14:05 (комплект 0.9.41)".</summary>
    public static string Describe(ProjectLockInfo l) =>
        $"{(string.Equals(l.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? "этот компьютер, другое окно комплекта" : $"компьютер {l.Computer}")}" +
        $" с {l.OpenedUtc.ToLocalTime():dd.MM HH:mm} (комплект {l.Kit})";

    private static bool Running(ProjectLockInfo l)
    {
        try
        {
            using var p = Process.GetProcessById(l.Process);
            if (p.HasExited)
                return false;
            // a number taken again by a process started after the lock was written is not that editor
            try
            {
                return p.StartTime.ToUniversalTime() <= l.OpenedUtc.AddMinutes(1);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                return true;
            }
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
