using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;
using Eck.Core.Diagnostics;

namespace Eck.Core.IO;

/// <summary>
/// Every file the kit writes goes through here (spec 12.2 / 19.7):
/// - never into a protected folder (the game install);
/// - never in place: data goes to a temp file next to the target, then an atomic replace of the directory entry.
///   A target that is a hard link to an original game file is therefore unlinked, not written through.
/// </summary>
public static class SafeFiles
{
    private static readonly object Gate = new();
    private static readonly List<string> Protected = new();
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Marks a folder (normally the game install) as read-only for the whole kit.</summary>
    public static void Protect(string directory)
    {
        var full = Normalize(directory);
        lock (Gate)
        {
            if (!Protected.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                Protected.Add(full);
                Log.Debug("safe", $"Папка защищена от записи: {full}");
            }
        }
    }

    public static IReadOnlyList<string> ProtectedDirectories
    {
        get { lock (Gate) return Protected.ToArray(); }
    }

    public static bool IsProtected(string path)
    {
        var full = Normalize(path);
        lock (Gate)
            return Protected.Any(p => IsSameOrInside(full, p));
    }

    public static void EnsureWritable(string path)
    {
        if (IsProtected(path))
            throw new UnauthorizedAccessException(
                $"Запись в папку игры запрещена — комплект работает только с копиями: {path}");
    }

    public static void WriteAllBytes(string path, byte[] data) => Write(path, s => s.Write(data, 0, data.Length));

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, Utf8.GetBytes(text));

    /// <summary>Writes through a temp file and atomically replaces <paramref name="path"/>.</summary>
    public static void Write(string path, Action<Stream> writer)
    {
        var full = Path.GetFullPath(path);
        EnsureWritable(full);
        var dir = Path.GetDirectoryName(full) ?? throw new IOException($"Неверный путь: {path}");
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                writer(fs);
                fs.Flush(true);
            }
            try
            {
                Patiently(() => File.Move(tmp, full, overwrite: true));
            }
            catch (UnauthorizedAccessException ex)
            {
                // (Windows does not say which file it was)
                throw new UnauthorizedAccessException(Denied(full), ex);
            }
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>What to tell somebody whose Windows does not let a file be written or deleted.</summary>
    public static string Denied(string path)
    {
        bool marked;
        try
        {
            marked = File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            marked = false;
        }
        return marked
            ? $"Файл {path} помечен «Только чтение». Снимите эту пометку в его свойствах и повторите."
            : $"Windows не даёт изменить файл {path}. Закройте игру, если она запущена из этой папки, и посмотрите, не остановил ли это антивирус.";
    }

    /// <summary>
    /// What to tell somebody of an error with a file. The errors of the system come in English whatever the language of the program is, and without a word of what to do (0.9.81: «Access to the path is denied.» was all a player
    /// had seen). What the kit says itself is told as it is.
    /// </summary>
    public static string Explain(Exception ex)
    {
        var path = System.Text.RegularExpressions.Regex.Match(ex.Message, @"'((?:[A-Za-z]:|\\\\)[^']*)'").Groups[1].Value;
        if (Language.Tongue.HasRussian(ex.Message.Replace(path.Length > 0 ? path : "\0", "")))
            return ex.Message;
        var file = path.Length > 0 ? path : "—";
        return (ex, ex.HResult & 0xFFFF) switch
        {
            (UnauthorizedAccessException, _) or (IOException, 5) => path.Length > 0 ? Denied(path) : "Windows не даёт изменить файл. Закройте игру, если она запущена, и посмотрите, не остановил ли это антивирус.",
            (IOException, 32 or 33) => $"Файл {file} занят другой программой. Закройте её и повторите.",
            (IOException, 39 or 112) => "На диске кончилось место.",
            (IOException, 225 or 226) => $"Антивирус счёл файл {file} опасным и не дал его записать. В нём часть комплекта: добавьте папку в исключения антивируса, если доверяете ему, и повторите.",
            _ => ex.Message,
        };
    }

    /// <summary>
    /// Copies a file to a new place (never overwrites through a link: delete + copy). The copy is a plain file whatever the marks of the first one are: «read-only» goes over with a copy, and Windows lets nobody replace such
    /// a file (0.9.81: a player's game was marked so, and no mod could be put into its copy).
    /// </summary>
    public static void Copy(string source, string destination)
    {
        var full = Path.GetFullPath(destination);
        EnsureWritable(full);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        Delete(full);
        File.Copy(source, full);
        const FileAttributes marks = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
        if ((File.GetAttributes(full) & marks) != 0)
            File.SetAttributes(full, FileAttributes.Normal);
    }

    /// <summary>
    /// Deletes a file, marked read-only or not; it may have gone already. The mark belongs to the file, not to this name of it: a package in a copy of the game is another name of the game's own file, which keeps its mark.
    /// </summary>
    public static void Delete(string path)
    {
        var full = Path.GetFullPath(path);
        EnsureWritable(full);
        if (File.Exists(full))
            Patiently(() => Remove(full));
    }

    /// <summary>Takes the mark «read-only» off a file the kit itself has made and writes anew; not off one that is another name of a file of the game, and not off what somebody has made himself.</summary>
    public static void Unmark(string path)
    {
        var full = Path.GetFullPath(path);
        EnsureWritable(full);
        if (File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReadOnly) && GetLinkCount(full) == 1)
            File.SetAttributes(full, FileAttributes.Normal);
    }

    private static void Remove(string full)
    {
        if (!File.Exists(full))
            return;
        if (!File.GetAttributes(full).HasFlag(FileAttributes.ReadOnly))
        {
            File.Delete(full);
            return;
        }
        // (Windows 10 1809 and later delete the name and leave the mark alone)
        if (OperatingSystem.IsWindows() && NativeMethods.DeleteMarked(full))
            return;
        if (GetLinkCount(full) != 1)
            throw new UnauthorizedAccessException($"Файл {full} помечен «Только чтение», как и файл самой игры. Снимите эту пометку с файлов игры (свойства папки игры) и повторите.");
        File.SetAttributes(full, FileAttributes.Normal);
        File.Delete(full);
    }

    /// <summary>A folder with all that is in it, whatever the marks of the files are; what a link to another folder points at stays.</summary>
    public static void DeleteFolder(string directory)
    {
        var full = Path.GetFullPath(directory);
        EnsureWritable(full);
        if (!Directory.Exists(full))
            return;
        var folder = new DirectoryInfo(full);
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            Directory.Delete(full);
            return;
        }
        foreach (var f in folder.EnumerateFiles().ToList())
            Delete(f.FullName);
        foreach (var d in folder.EnumerateDirectories().ToList())
            DeleteFolder(d.FullName);
        Patiently(() =>
        {
            if (!Directory.Exists(full))
                return;
            if (folder.Attributes.HasFlag(FileAttributes.ReadOnly))
                folder.Attributes = FileAttributes.Directory;
            Directory.Delete(full);
        });
    }

    /// <summary>
    /// Does a small thing with a file again when somebody holds the file for a moment: an antivirus looks into an exe that has just been
    /// written, a game just closed lets its files go a little later. About two seconds, then the error goes on.
    /// </summary>
    public static void Patiently(Action action)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (i < 20 && (ex is UnauthorizedAccessException || ex is IOException and not FileNotFoundException and not DirectoryNotFoundException))
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Creates a hard link <paramref name="link"/> → <paramref name="existing"/> (same volume only).</summary>
    public static void CreateHardLink(string link, string existing)
    {
        var full = Path.GetFullPath(link);
        EnsureWritable(full);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Жёсткие ссылки поддерживаются только в Windows");
        if (!NativeMethods.CreateHardLinkW(full, Path.GetFullPath(existing), IntPtr.Zero))
            throw new IOException($"Не удалось создать жёсткую ссылку {full}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
    }

    /// <summary>Number of directory entries (hard links) of a file, or -1 when unknown.</summary>
    public static int GetLinkCount(string path)
    {
        if (!OperatingSystem.IsWindows())
            return -1;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return NativeMethods.GetFileInformationByHandle(handle, out var info) ? (int)info.NumberOfLinks : -1;
    }

    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsSameOrInside(string path, string directory)
    {
        path = Normalize(path);
        directory = Normalize(directory);
        return path.Equals(directory, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Turns an entry name into a safe Windows file name (keeps it readable).</summary>
    public static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(bad.Contains(c) ? '_' : c);
        var s = sb.ToString().TrimEnd('.', ' ');
        if (s.Length == 0)
            s = "_";
        var stem = Path.GetFileNameWithoutExtension(s).ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            s = "_" + s;
        return s;
    }

    private static void TryDelete(string p)
    {
        try { File.Delete(p); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static class NativeMethods
    {
        private const uint Delete = 0x10000, OpenReparsePoint = 0x200000, OpenExisting = 3, ShareAll = 7;
        private const int DispositionEx = 21;
        private const uint DeleteIt = 1, PosixSemantics = 2, IgnoreReadOnly = 0x10;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle hFile, int fileInformationClass, ref uint lpFileInformation, uint dwBufferSize);

        /// <summary>One name of a file that is marked read-only goes; false — this Windows (or this disk) cannot.</summary>
        public static bool DeleteMarked(string path)
        {
            using var file = CreateFileW(path, Delete, ShareAll, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
            uint what = DeleteIt | PosixSemantics | IgnoreReadOnly;
            return !file.IsInvalid && SetFileInformationByHandle(file, DispositionEx, ref what, sizeof(uint));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle hFile, out ByHandleFileInformation info);

        // FILETIME members are two DWORDs: Pack = 4 keeps the native layout with long fields.
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public long CreationTime, LastAccessTime, LastWriteTime;
            public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
        }
    }
}
