using System.Globalization;
using System.Numerics;
using System.Text;

namespace Eck.Core.Playtest;

/// <summary>
/// What the runtime module (<see cref="RuntimeModule"/>) told in <c>Userdata\eck_runtime.log</c> of a test copy: its
/// version, whether it turned on (the game's code checked at four places) or off (and where the code differs), and the
/// player's positions (level units, cm: the editor's coordinates). Fed line by line (<see cref="Apply"/>), also while
/// the game runs (<see cref="RuntimeLogTail"/>).
/// </summary>
public sealed class RuntimeLogState
{
    /// <summary>The module's version from «eck-runtime N», 0 before that line.</summary>
    public int Version { get; private set; }
    /// <summary>true — «on», false — «off other-build», null — not yet told.</summary>
    public bool? On { get; private set; }
    /// <summary>Checked places where the code differs («off site=…»).</summary>
    public List<string> OffSites { get; } = [];
    public int SitesChecked { get; private set; }
    /// <summary>The player's last position (null before the first «pos» line).</summary>
    public Vector3? Position { get; private set; }
    /// <summary>The module's clock (s) of the last position.</summary>
    public double PositionTime { get; private set; }
    /// <summary>Whether there is a character now (false after «player none»: menus, loading).</summary>
    public bool HasPlayer { get; private set; }
    public int Positions { get; private set; }
    public bool Stopped { get; private set; }
    public int Lines { get; private set; }

    /// <summary>Takes one line of the log; true when the position or the player's presence changed.</summary>
    public bool Apply(string line)
    {
        line = line.TrimEnd('\r');
        int space = line.IndexOf(' ');
        if (space <= 0 || !double.TryParse(line[..space], NumberStyles.Float, CultureInfo.InvariantCulture, out double t))
            return false;
        Lines++;
        var rest = line[(space + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (rest.Length == 0)
            return false;
        switch (rest[0])
        {
            case "eck-runtime" when rest.Length > 1 && int.TryParse(rest[1], out int v):
                Version = v;
                return false;
            case "on":
                On = true;
                if (rest.Length > 1 && rest[1].StartsWith("sites=", StringComparison.Ordinal) && int.TryParse(rest[1][6..], out int n))
                    SitesChecked = n;
                return false;
            case "off":
                if (rest.Length > 1 && rest[1].StartsWith("site=", StringComparison.Ordinal))
                    OffSites.Add(rest[1][5..]);
                else
                    On = false;
                return false;
            case "player" when rest.Length > 1 && rest[1] == "none":
                bool was = HasPlayer;
                HasPlayer = false;
                return was;
            case "pos" when rest.Length >= 4:
                if (!float.TryParse(rest[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    || !float.TryParse(rest[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                    || !float.TryParse(rest[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    return false;
                var p = new Vector3(x, y, z);
                bool changed = !HasPlayer || Position != p;
                Position = p;
                PositionTime = t;
                HasPlayer = true;
                Positions++;
                return changed;
            case "stop":
                Stopped = true;
                return false;
        }
        return false;
    }

    /// <summary>One line for the editor and the console.</summary>
    public string Summary()
    {
        if (Lines == 0)
            return "Модуль игры не отозвался (журнала eck_runtime.log нет).";
        if (On == false || OffSites.Count > 0)
            return "Модуль игры выключился сам: код игры не совпал с версией 0.9.5.2g" +
                   (OffSites.Count > 0 ? $" (места: {string.Join(", ", OffSites)})" : "") + " — в игре он ничего не делал.";
        if (On != true)
            return "Модуль игры запустился, но не успел сверить код игры.";
        if (Position is not { } p)
            return $"Модуль игры включился (код игры сверен в {SitesChecked} местах), персонажа в игре он не застал.";
        return $"Модуль игры: код сверен в {SitesChecked} местах, позиция персонажа прочитана {Positions} " +
               $"{Eck.Core.Mods.ModBuilder.Plural(Positions, "раз", "раза", "раз")}, " +
               $"последняя — ({p.X:0}, {p.Y:0}, {p.Z:0}) см.";
    }
}

public static class RuntimeLog
{
    public const string FileName = "eck_runtime.log";

    public static string PathOf(string copyDirectory) => Path.Combine(copyDirectory, "Userdata", FileName);

    /// <summary>The whole log read into a state (an empty state when there is no log).</summary>
    public static RuntimeLogState Read(string copyDirectory)
    {
        var tail = new RuntimeLogTail(PathOf(copyDirectory));
        tail.ReadNew();
        return tail.State;
    }

    /// <summary>Removes the copy's old log (a new run starts a new one). A log held by a running game stays.</summary>
    public static void Clear(string copyDirectory)
    {
        try
        {
            var f = PathOf(copyDirectory);
            if (File.Exists(f))
                File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Reads what the module added to its log since the last call (the file is shared with the running game).</summary>
public sealed class RuntimeLogTail(string path)
{
    private long _offset;
    private string _partial = "";

    public string Path { get; } = path;
    public RuntimeLogState State { get; private set; } = new();

    /// <summary>The new whole lines; true in <paramref name="changed"/> when the position or the player's presence changed.</summary>
    public List<string> ReadNew() => ReadNew(out _);

    public List<string> ReadNew(out bool changed)
    {
        changed = false;
        var lines = new List<string>();
        try
        {
            if (!File.Exists(Path))
                return lines;
            using var s = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (s.Length < _offset)
            {
                // a new log (the game was started again): from its start
                _offset = 0;
                _partial = "";
                State = new RuntimeLogState();
            }
            if (s.Length == _offset)
                return lines;
            s.Position = _offset;
            var buffer = new byte[s.Length - _offset];
            int read = s.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            _offset += read;
            var text = _partial + Encoding.Latin1.GetString(buffer, 0, read);
            int end = text.LastIndexOf('\n');
            _partial = end < 0 ? text : text[(end + 1)..];
            if (end < 0)
                return lines;
            foreach (var l in text[..end].Split('\n'))
            {
                var line = l.TrimEnd('\r');
                if (line.Length == 0)
                    continue;
                lines.Add(line);
                changed |= State.Apply(line);
            }
        }
        catch (IOException)
        {
        }
        return lines;
    }
}
