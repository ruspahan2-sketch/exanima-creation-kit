using System.ComponentModel;
using System.Runtime.InteropServices;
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
            Patiently(() => File.Move(tmp, full, overwrite: true));
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>Copies a file to a new place (never overwrites through a link: delete + copy).</summary>
    public static void Copy(string source, string destination)
    {
        var full = Path.GetFullPath(destination);
        EnsureWritable(full);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (File.Exists(full))
            Patiently(() => File.Delete(full));
        File.Copy(source, full);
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
