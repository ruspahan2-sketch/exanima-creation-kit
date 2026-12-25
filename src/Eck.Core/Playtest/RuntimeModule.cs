using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Eck.Core.Diagnostics;

namespace Eck.Core.Playtest;

/// <summary>
/// The kit's runtime module (ТЗ §14): <c>eck_runtime.dll</c> (source <c>src/Eck.Runtime</c>), loaded by the kit into
/// the game it starts from its own test copy. Nothing is put in place of a game or system library: the copy gets the
/// file beside its exe, and the kit makes the started game load it (<c>LoadLibraryW</c> in a thread of the game).
/// The module only reads: it checks four places of the game's code (V 0.9.5.2g) and turns itself off on any other
/// build; then it writes the player's position into <c>Userdata\eck_runtime.log</c> (<see cref="RuntimeLog"/>).
/// </summary>
public static class RuntimeModule
{
    public const string FileName = "eck_runtime.dll";
    /// <summary>The kit's folder (beside its exe) with the module.</summary>
    public const string Folder = "runtime";
    /// <summary>The module's version (its export <c>EckRuntimeVersion</c>; the log's first line «eck-runtime 3»).</summary>
    public const int Version = 3;
    public const string VersionExport = "EckRuntimeVersion";

    /// <summary>The kit's own module (<c>runtime\eck_runtime.dll</c> beside the kit's exe), null when it is not there.</summary>
    public static string? KitFile(string? baseDirectory = null)
    {
        var f = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, Folder, FileName);
        return File.Exists(f) ? f : null;
    }

    /// <summary>The module out of the kit's own library (for the installer of mods, which is one file); null — built without it.</summary>
    public static byte[]? Data()
    {
        using var s = typeof(RuntimeModule).Assembly.GetManifestResourceStream(FileName);
        if (s == null)
            return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The changes of a copy's exe that make the game load the module by itself (0.9.52): for a player's copy with a mod, which is started
    /// without the kit. The call of the main loop (0x100001E6C) goes through a stub at the end of the code — LoadLibraryA of the module by its
    /// name, from the folder of the exe, then the main loop. (In a test copy the quick start has that place; there the kit loads the module.)
    /// </summary>
    public static IReadOnlyList<ExePatch> LoadItself { get; } =
    [
        new("M1", 0x126D, "the main loop is called through the stub that loads the module", [0x4F, 0x45, 0x02, 0x00], [0x6F, 0x72, 0x2A, 0x00]),
        new("M2", 0x2A84E0, "the stub: LoadLibraryA(\"eck_runtime.dll\"), then the main loop (FUN_1000263C0)", new byte[42],
        [
            0x48, 0x83, 0xEC, 0x28, 0x48, 0x8D, 0x0D, 0x0F, 0, 0, 0, 0xFF, 0x15, 0x6B, 0x67, 0x31, 0x00, 0x48, 0x83, 0xC4, 0x28, 0xE9, 0xC6, 0xD2, 0xD7, 0xFF,
            .. "eck_runtime.dll\0"u8,
        ]),
    ];

    /// <summary>Why the file is not the kit's module (null when it is): a 64-bit DLL with the export <see cref="VersionExport"/>.</summary>
    public static string? Check(string file)
    {
        try
        {
            var d = File.ReadAllBytes(file);
            if (d.Length < 0x200 || d[0] != 'M' || d[1] != 'Z')
                return "не библиотека Windows";
            int pe = BitConverter.ToInt32(d, 0x3c);
            if (pe <= 0 || pe > d.Length - 0x108 || BitConverter.ToUInt32(d, pe) != 0x4550)
                return "не библиотека Windows";
            if (BitConverter.ToUInt16(d, pe + 4) != 0x8664)
                return "не 64-битная библиотека (игра 64-битная)";
            if ((BitConverter.ToUInt16(d, pe + 22) & 0x2000) == 0)
                return "не DLL";
            return ExportNames(d, pe).Contains(VersionExport) ? null : "это не модуль комплекта (нет " + VersionExport + ")";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "файл не прочитан: " + ex.Message;
        }
    }

    private static HashSet<string> ExportNames(byte[] d, int pe)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        int optSize = BitConverter.ToUInt16(d, pe + 20), opt = pe + 24;
        if (BitConverter.ToUInt16(d, opt) != 0x20b)
            return names;
        uint expRva = BitConverter.ToUInt32(d, opt + 112);
        int sections = BitConverter.ToUInt16(d, pe + 6), table = opt + optSize;
        int Off(uint rva)
        {
            for (int i = 0; i < sections; i++)
            {
                int s = table + i * 40;
                uint vsize = BitConverter.ToUInt32(d, s + 8), va = BitConverter.ToUInt32(d, s + 12);
                uint rsize = BitConverter.ToUInt32(d, s + 16), raw = BitConverter.ToUInt32(d, s + 20);
                if (rva >= va && rva < va + Math.Max(vsize, rsize))
                    return (int)(rva - va + raw);
            }
            return -1;
        }
        int e = expRva == 0 ? -1 : Off(expRva);
        if (e < 0)
            return names;
        int count = BitConverter.ToInt32(d, e + 24);
        int list = Off(BitConverter.ToUInt32(d, e + 32));
        for (int i = 0; i < count && list >= 0 && i < 4096; i++)
        {
            int n = Off(BitConverter.ToUInt32(d, list + 4 * i));
            if (n < 0)
                continue;
            int end = Array.IndexOf(d, (byte)0, n);
            if (end > n)
                names.Add(Encoding.ASCII.GetString(d, n, end - n));
        }
        return names;
    }

    /// <summary>
    /// Puts the kit's module beside the copy's exe and clears the copy's old module log. Throws when the kit has no
    /// module, the file is not the module, or the copy's file is busy (a game from this copy still runs).
    /// </summary>
    public static string PutInto(string copyDirectory, string? kitFile = null)
    {
        kitFile ??= KitFile() ?? throw new FileNotFoundException($"В комплекте нет модуля игры ({Folder}\\{FileName})");
        if (Check(kitFile) is { } bad)
            throw new InvalidDataException($"{kitFile}: {bad}");
        var target = Path.Combine(copyDirectory, FileName);
        File.Copy(kitFile, target, overwrite: true);
        RuntimeLog.Clear(copyDirectory);
        return target;
    }

    /// <summary>The copy without the module: its file and its old log go (when a game from the copy holds them, they stay).</summary>
    public static void RemoveFrom(string copyDirectory)
    {
        foreach (var f in new[] { Path.Combine(copyDirectory, FileName), RuntimeLog.PathOf(copyDirectory) })
        {
            try
            {
                if (File.Exists(f))
                    File.Delete(f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("runtime", $"{f} не убран: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Makes the started game load the module (<paramref name="dll"/> in the copy): a thread of the game calls
    /// <c>LoadLibraryW</c>. Returns why it did not (null when it did). The game runs on either way.
    /// </summary>
    public static string? Load(Process game, string dll, int waitMs = 15000)
    {
        if (!OperatingSystem.IsWindows())
            return "только в Windows";
        if (!Environment.Is64BitProcess)
            return "комплект запущен как 32-битная программа";
        var sw = Stopwatch.StartNew();
        // the game's loader must be up first (its modules can be listed): a moment after the start
        while (true)
        {
            if (game.HasExited)
                return "игра закрылась раньше";
            try
            {
                game.Refresh();
                if (game.Modules.Count >= 4)
                    break;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // still starting
            }
            if (sw.ElapsedMilliseconds > waitMs)
                return "игра не готова (её модули не видны)";
            Thread.Sleep(50);
        }
        IntPtr h = game.Handle;
        if (IsWow64Process(h, out bool wow) && wow)
            return "игра запущена как 32-битная";
        var path = Encoding.Unicode.GetBytes(Path.GetFullPath(dll) + "\0");
        IntPtr mem = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)path.Length, MemCommit | MemReserve, PageReadWrite);
        if (mem == IntPtr.Zero)
            return "память в игре не выделена (код " + Marshal.GetLastWin32Error() + ")";
        IntPtr thread = IntPtr.Zero;
        try
        {
            if (!WriteProcessMemory(h, mem, path, (UIntPtr)path.Length, out _))
                return "путь к модулю не записан в игру (код " + Marshal.GetLastWin32Error() + ")";
            IntPtr load = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");
            if (load == IntPtr.Zero)
                return "LoadLibraryW не найдена";
            thread = CreateRemoteThread(h, IntPtr.Zero, UIntPtr.Zero, load, mem, 0, out _);
            if (thread == IntPtr.Zero)
                return "поток загрузки в игре не создан (код " + Marshal.GetLastWin32Error() + ")";
            if (WaitForSingleObject(thread, (uint)Math.Max(1000, waitMs - (int)sw.ElapsedMilliseconds)) != 0)
                return "загрузка модуля не закончилась вовремя";
            GetExitCodeThread(thread, out uint code);
            // the exit code is the low half of the module's address: 0 can still be a loaded module, so look at the list
            if (code != 0 || Loaded(game))
            {
                Log.Info("runtime", $"Модуль игры загружен в игру (PID {game.Id}): {dll}");
                return null;
            }
            return "игра не загрузила модуль";
        }
        finally
        {
            if (thread != IntPtr.Zero)
                CloseHandle(thread);
            VirtualFreeEx(h, mem, UIntPtr.Zero, MemRelease);
        }
    }

    /// <summary>Whether the module is among the game's modules.</summary>
    public static bool Loaded(Process game)
    {
        try
        {
            game.Refresh();
            foreach (ProcessModule m in game.Modules)
            {
                if (string.Equals(m.ModuleName, FileName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
        }
        return false;
    }

    private const uint MemCommit = 0x1000, MemReserve = 0x2000, MemRelease = 0x8000, PageReadWrite = 0x04;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint type, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr attributes, UIntPtr stack, IntPtr start, IntPtr parameter, uint flags, out uint id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeThread(IntPtr thread, out uint code);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process(IntPtr process, out bool wow64);
}
