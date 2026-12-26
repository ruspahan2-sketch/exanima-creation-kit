using System.Diagnostics;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Mods;

namespace Eck.Installer;

/// <summary>
/// What the game of a copy asks this program for out of its menu «Моды» (<c>src/Eck.Runtime/eck_mods.c</c>): to look at the files the player has put into the folder of the mods; to build the copy anew with the mods he
/// wants. The second begins while the game still runs: whether the mods go together is known then, the game is told so (an event of Windows), and only then it closes. When it cannot be done the program ends at once, and the
/// game says why.
/// </summary>
public sealed class CopyJob
{
    private string _what = "", _copy = "", _ready = "";
    private int _wait;
    private bool _run, _quiet;
    private ShelfBuild? _wanted;

    public bool English { get; private set; }
    /// <summary>Building takes a while, and there is no game meanwhile: a small window says what is going on.</summary>
    public bool Shown => _what == "--apply" && !_quiet;

    /// <summary>Null — it is not understood.</summary>
    public static CopyJob? Parse(IReadOnlyList<string> args)
    {
        if (args.Count < 2)
            return null;
        var j = new CopyJob { _what = args[0], _copy = SafeFiles.Normalize(args[1]), English = Eck.Core.Language.Tongue.EnglishAtFirst };
        for (int i = 2; i < args.Count; i++)
        {
            if (args[i] == "--wait" && i + 1 < args.Count && int.TryParse(args[++i], out j._wait))
                continue;
            if (args[i] == "--ready" && i + 1 < args.Count)
                j._ready = args[++i];
            else if (args[i] == "--language" && i + 1 < args.Count)
                j.English = args[++i] == "en";
            else if (args[i] == "--run")
                j._run = true;
            else if (args[i] == "--quiet")
                j._quiet = true;
            else
                return null;
        }
        return j;
    }

    private static bool Expected(Exception ex) => ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception;

    /// <summary>What can be done while the game runs, and the wait for its end. The code of the program when that is all (0 — done), null — the copy is to be built now (<see cref="Build"/>).</summary>
    public int? Begin()
    {
        try
        {
            if (ModInstaller.ReadCopy(_copy) == null)
                throw new InvalidOperationException($"В папке {_copy} нет копии игры с модами");
            if (_what == "--list")
            {
                ModShelf.List(_copy);
                return 0;
            }
            _wanted = ModShelf.Wanted(_copy);
            if (!_wanted.Plan.CanInstall)
                throw new InvalidOperationException(Clash(_wanted.Plan.Problems));
            if (_ready.Length > 0 && OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(_ready, out var ready))
                using (ready)
                    ready.Set();
            if (_wait > 0)
                WaitFor(_wait);
            return null;
        }
        catch (Exception ex) when (Expected(ex))
        {
            Log.Error("mod", $"{_what} {_copy}", ex);
            if (_what == "--apply")
                Say(SafeFiles.Explain(ex));
            return 1;
        }
    }

    /// <summary>What stands against the mods, for the menu of the game: two files of one level that two mods share are one quarrel.</summary>
    private static string Clash(IEnumerable<string> problems) =>
        string.Join(" ", problems.DistinctBy(p => p.IndexOf(" меняют один и тот же", StringComparison.Ordinal) is > 0 and var i ? p[..i] : p));

    /// <summary>The copy is built, its game opens; 0 — with the mods that were wanted, else as it was, and it says why.</summary>
    public int Build(IProgress<string>? progress)
    {
        int code = 0;
        try
        {
            ModShelf.Apply(_wanted!, progress);
        }
        catch (Exception ex) when (Expected(ex))
        {
            Log.Error("mod", "Моды не применились", ex);
            Say($"Моды не применились, игра осталась прежней. {SafeFiles.Explain(ex)}");
            code = 1;
        }
        _wanted?.Dispose();
        if (_run)
            try
            {
                progress?.Report("Открываю игру…");
                using var p = ModInstaller.Launch(_copy);
            }
            catch (Exception ex) when (Expected(ex))
            {
                Log.Error("mod", "Игра не открылась", ex);
                code = 1;
            }
        return code;
    }

    /// <summary>The game says it over its first menu.</summary>
    private void Say(string text)
    {
        try
        {
            ModShelf.Note(_copy, text);
        }
        catch (Exception ex) when (Expected(ex))
        {
            Log.Error("mod", "Слово для игры не записано", ex);
        }
    }

    /// <summary>The game ends by its own way: it writes its save and its settings first.</summary>
    private static void WaitFor(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!p.WaitForExit(120_000))
                throw new IOException("Игра не закрылась за две минуты.");
        }
        catch (ArgumentException)
        {
            // it has gone already
        }
    }
}
