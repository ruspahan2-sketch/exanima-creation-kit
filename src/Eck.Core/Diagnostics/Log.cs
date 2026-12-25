using System.Diagnostics;
using System.Text;

namespace Eck.Core.Diagnostics;

public enum LogLevel { Debug, Info, Warning, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Source, string Message, string? Details);

/// <summary>
/// Process-wide log: a file per session, an in-memory ring for the UI and an event.
/// Thread-safe; a failing subscriber never breaks logging.
/// </summary>
public static class Log
{
    private const int RingSize = 3000;
    private static readonly object Gate = new();
    private static readonly Queue<LogEntry> Ring = new();
    private static StreamWriter? _file;

    public static string? FilePath { get; private set; }

    /// <summary>Raised on the writing thread; UI must marshal to its own thread.</summary>
    public static event Action<LogEntry>? Written;

    /// <summary>Starts a new session log file in <paramref name="directory"/>, keeps the newest <paramref name="keep"/> files.</summary>
    public static void OpenFile(string directory, string prefix = "eck", int keep = 20)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{prefix}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
        lock (Gate)
        {
            _file?.Dispose();
            var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _file = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
            FilePath = path;
        }
        Prune(directory, prefix, keep);
        Info("log", $"Журнал сессии: {path}");
    }

    public static void CloseFile()
    {
        lock (Gate)
        {
            _file?.Dispose();
            _file = null;
        }
    }

    public static void Write(LogLevel level, string source, string message, Exception? error = null)
    {
        var entry = new LogEntry(DateTime.Now, level, source, message, error?.ToString());
        lock (Gate)
        {
            Ring.Enqueue(entry);
            while (Ring.Count > RingSize)
                Ring.Dequeue();
            try { _file?.WriteLine(Format(entry)); }
            catch (IOException) { /* disk full etc.: keep the in-memory log working */ }
        }
        var handlers = Written;
        if (handlers == null)
            return;
        foreach (Action<LogEntry> h in handlers.GetInvocationList())
        {
            try { h(entry); }
            catch { /* a broken UI sink must not break the caller */ }
        }
    }

    public static void Debug(string source, string message) => Write(LogLevel.Debug, source, message);
    public static void Info(string source, string message) => Write(LogLevel.Info, source, message);
    public static void Warn(string source, string message, Exception? error = null) => Write(LogLevel.Warning, source, message, error);
    public static void Error(string source, string message, Exception? error = null) => Write(LogLevel.Error, source, message, error);

    /// <summary>Logs how long a block took (Debug level), e.g. <c>using (Log.Time("rpk", "open Objlib"))</c>.</summary>
    public static IDisposable Time(string source, string what) => new Timing(source, what);

    public static IReadOnlyList<LogEntry> Snapshot()
    {
        lock (Gate)
            return Ring.ToArray();
    }

    public static string LevelTag(LogLevel level) => level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Info => "INF",
        LogLevel.Warning => "WRN",
        _ => "ERR",
    };

    public static string Format(LogEntry e)
    {
        var line = $"{e.Time:HH:mm:ss.fff} [{LevelTag(e.Level)}] {e.Source}: {e.Message}";
        return e.Details == null ? line : line + Environment.NewLine + e.Details;
    }

    private static void Prune(string directory, string prefix, int keep)
    {
        try
        {
            var files = new DirectoryInfo(directory).GetFiles(prefix + "_*.log")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(keep);
            foreach (var f in files)
                f.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class Timing : IDisposable
    {
        private readonly string _source, _what;
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        public Timing(string source, string what)
        {
            _source = source;
            _what = what;
        }

        public void Dispose() => Debug(_source, $"{_what}: {_sw.ElapsedMilliseconds} мс");
    }
}
