using System.Text;

namespace Eck.Core.Playtest;

/// <summary>
/// The game's own log of a test copy (<c>Userdata\Exanima.log</c>, rewritten by the game at each start): its lines and
/// the ones that report a problem (ТЗ §14 «логи и ошибки игры»). The game writes a few lines about the system and,
/// when something goes wrong, lines like «Unknown application error» (RESEARCH.md §4.11). Read only.
/// </summary>
public static class GameLog
{
    public const string FileName = "Exanima.log";

    /// <summary>Words of a line that tells about a problem (case-insensitive).</summary>
    public static readonly string[] ProblemWords = ["error", "exception", "fail", "invalid", "missing", "not found", "unable", "cannot", "access violation"];

    public static string PathOf(string copyDirectory) => Path.Combine(copyDirectory, "Userdata", FileName);

    /// <summary>The log's lines (empty when there is no log yet).</summary>
    public static List<string> Read(string copyDirectory)
    {
        var path = PathOf(copyDirectory);
        try
        {
            if (!File.Exists(path))
                return [];
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(s, Encoding.Latin1);
            return r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>The lines that report a problem.</summary>
    public static List<string> Problems(IEnumerable<string> lines) =>
        lines.Where(l => ProblemWords.Any(w => l.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>One line for the editor: how the game ended and what its log says.</summary>
    public static string Summary(IReadOnlyList<string> lines, int? exitCode)
    {
        var problems = Problems(lines);
        string ended = exitCode is { } c ? (c == 0 ? "Игра закрыта" : $"Игра закрыта с кодом {c}") : "Игра";
        if (lines.Count == 0)
            return $"{ended}; журнала игры нет.";
        return problems.Count == 0
            ? $"{ended}; в журнале игры ({lines.Count} строк) ошибок нет."
            : $"{ended}; в журнале игры ошибок: {problems.Count} — {string.Join(" | ", problems.Take(3))}";
    }
}
