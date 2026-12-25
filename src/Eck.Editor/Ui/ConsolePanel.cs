using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Diagnostics;

namespace Eck.Editor.Ui;

/// <summary>
/// The console at the bottom (ТЗ §4.1, 0.9.24): a line for the kit's commands — the same as the command line
/// <c>eck</c> (it runs <c>cli\eck.exe</c> of the kit as a separate process, with the editor's game); the output as it
/// comes, ↑ / ↓ — the commands before, «Стоп» — ends the running command (its process and what it started).
/// <c>clear</c> empties the output. After a command the editor reads the project's item changes again.
/// </summary>
public sealed class ConsolePanel : DockPanel
{
    private const int MaxChars = 200_000;
    private readonly SelectableTextBlock _text = new()
    {
        FontFamily = GameLook.Font ?? new FontFamily("Consolas, Cascadia Mono, monospace"),
        FontSize = 12,
        Foreground = Ui.Fore,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly ScrollViewer _scroll;
    private readonly TextBox _input = new()
    {
        PlaceholderText = "команда eck и Enter: help — список · items show 12 · {проект} {игра} {копия} — пути · ↑ ↓ — прошлые",
        FontSize = 12,
    };
    private readonly Button _run, _stop;
    private readonly StringBuilder _out = new();
    private readonly List<string> _history = new();
    private readonly Func<IReadOnlyDictionary<string, string?>> _places;
    private readonly Func<string?> _gameDirectory;
    private int _historyAt;
    private bool _dirty;
    private Process? _process;

    /// <summary>A command ended (its line and exit code; −1 — not started).</summary>
    public event Action<string, int>? Finished;

    public ConsolePanel(Func<IReadOnlyDictionary<string, string?>> places, Func<string?> gameDirectory)
    {
        _places = places;
        _gameDirectory = gameDirectory;
        _run = Ui.Button("Выполнить", () => _ = Run(_input.Text ?? ""), "Выполнить команду (Enter)");
        _stop = Ui.Button("Стоп", Stop, "Остановить выполняемую команду (и то, что она запустила)");
        _stop.IsEnabled = false;
        var help = Ui.Button("Справка", () => _ = Run("help"), "Список команд eck");
        var clear = Ui.Button("Очистить", Clear);
        // one line at the bottom — the prompt, the command, the buttons; the rest is the output
        var line = new DockPanel { Margin = new Thickness(6, 2, 6, 4) };
        var prompt = Ui.Text("eck ›", 12, Ui.Accent);
        prompt.VerticalAlignment = VerticalAlignment.Center;
        prompt.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(prompt, Dock.Left);
        line.Children.Add(prompt);
        var buttons = Ui.Row(_run, _stop, help, clear);
        buttons.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(_input);
        ToolTip.SetTip(_input, "Те же команды, что у командной строки eck (help — список). Пути редактора: " +
                               string.Join("; ", ConsoleCommand.Places.Select(p => $"{p.Key} — {p.What}")) +
                               ". Слова с пробелами — в кавычках. ↑ ↓ — прошлые команды; clear — очистить вывод.");
        DockPanel.SetDock(line, Dock.Bottom);
        Children.Add(line);
        _scroll = new ScrollViewer { Content = _text, Padding = new Thickness(6, 0) };
        Children.Add(_scroll);
        Background = Ui.PanelBack;
        // tunnel: the box would take ↑ / ↓ for its caret
        _input.AddHandler(KeyDownEvent, OnInputKey, RoutingStrategies.Tunnel);
        Write("Консоль комплекта: команды командной строки eck прямо в редакторе. help — список команд.");
    }

    public TextBox Input => _input;
    public string Output => _out.ToString();
    public bool Running => _process != null;

    /// <summary>The kit's command line: <c>cli\eck.exe</c> next to the editor, else (a build from the sources) the CLI project's output.</summary>
    public static string? FindCli()
    {
        var baseDir = AppContext.BaseDirectory;
        foreach (var path in new[] { Path.Combine(baseDir, "cli", "eck.exe"), Path.Combine(baseDir, "eck.exe") })
        {
            if (File.Exists(path))
                return path;
        }
        // src/Eck.Editor/bin/<conf>/<tfm>/ → src/Eck.Cli/bin/<conf>/<tfm>/eck.exe
        var dir = new DirectoryInfo(baseDir.TrimEnd(Path.DirectorySeparatorChar));
        if (dir.Parent?.Parent?.Parent?.Parent is { } src)
        {
            var dev = Path.Combine(src.FullName, "Eck.Cli", "bin", dir.Parent.Name, dir.Name, "eck.exe");
            if (File.Exists(dev))
                return dev;
        }
        return null;
    }

    private void OnInputKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                _ = Run(_input.Text ?? "");
                e.Handled = true;
                break;
            case Key.Up when _history.Count > 0:
                _historyAt = Math.Max(0, _historyAt - 1);
                _input.Text = _history[_historyAt];
                _input.CaretIndex = _input.Text.Length;
                e.Handled = true;
                break;
            case Key.Down when _history.Count > 0:
                _historyAt = Math.Min(_history.Count, _historyAt + 1);
                _input.Text = _historyAt < _history.Count ? _history[_historyAt] : "";
                _input.CaretIndex = _input.Text.Length;
                e.Handled = true;
                break;
        }
    }

    /// <summary>Runs a line; the task ends with the command (its exit code; −1 — it did not start).</summary>
    public Task<int> Run(string line)
    {
        line = line.Trim();
        if (line.Length == 0)
            return Task.FromResult(-1);
        if (_process != null)
        {
            Write("Команда ещё выполняется — дождитесь её или нажмите «Стоп».");
            return Task.FromResult(-1);
        }
        if (_history.Count == 0 || _history[^1] != line)
            _history.Add(line);
        _historyAt = _history.Count;
        _input.Text = "";
        if (line is "clear" or "cls" or "очистить")
        {
            Clear();
            return Task.FromResult(0);
        }
        Write("› " + line);
        List<string> args;
        try
        {
            args = ConsoleCommand.Prepare(line, _places());
        }
        catch (ArgumentException ex)
        {
            return NotStarted(line, "Не выполнено: " + ex.Message);
        }
        if (args.Count == 0)
            return NotStarted(line, "Нет команды.");
        if (FindCli() is not { } cli)
            return NotStarted(line, "Командная строка eck не найдена рядом с редактором (ожидалась папка cli).");
        var start = new ProcessStartInfo(cli)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = _places().TryGetValue("{проект}", out var project) && Directory.Exists(project)
                ? project
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        start.Environment["ECK_LANGUAGE"] = Tongue.English ? "en" : "ru";
        foreach (var a in args)
            start.ArgumentList.Add(a);
        if (_gameDirectory() is { } game)
            start.Environment["ECK_GAME_DIR"] = game;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                Dispatcher.UIThread.Post(() => Write(e.Data));
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                Dispatcher.UIThread.Post(() => Write(e.Data));
        };
        var clock = Stopwatch.StartNew();
        var done = new TaskCompletionSource<int>();
        process.Exited += async (_, _) =>
        {
            // the rest of the output: the streams end with the process, unless something it started keeps them open
            var drained = Task.Run(() => process.WaitForExit());
            bool ended = await Task.WhenAny(drained, Task.Delay(3000)) == drained;
            int code = process.ExitCode;
            Dispatcher.UIThread.Post(() =>
            {
                Write($"— {(code == 0 ? "готово" : "ошибка")} (код {code}, {clock.Elapsed.TotalSeconds:0.0} с)");
                Log.Info("console", $"Консоль: «{line}» — код {code}");
                _process = null;
                _run.IsEnabled = true;
                _stop.IsEnabled = false;
                if (ended)
                    process.Dispose();
                Finished?.Invoke(line, code);
                done.TrySetResult(code);
            });
        };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            return NotStarted(line, "Команда не запустилась: " + ex.Message);
        }
        process.StandardInput.Close(); // no command asks for input; one that would, ends at once
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        _run.IsEnabled = false;
        _stop.IsEnabled = true;
        return done.Task;
    }

    private Task<int> NotStarted(string line, string text)
    {
        Write(text);
        Finished?.Invoke(line, -1);
        return Task.FromResult(-1);
    }

    /// <summary>Ends the running command: its process and those it started (the kit's own — a test copy game too).</summary>
    public void Stop()
    {
        if (_process is not { } p)
            return;
        try
        {
            p.Kill(entireProcessTree: true);
            Write("Остановлено.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Write("Не остановлено: " + ex.Message);
        }
    }

    public void Clear()
    {
        _out.Clear();
        _text.Text = "";
    }

    /// <summary>A line of the output.</summary>
    public void Write(string text)
    {
        if (_out.Length > 0)
            _out.Append('\n');
        _out.Append(text);
        if (_out.Length > MaxChars)
            _out.Remove(0, _out.Length - MaxChars);
        if (_dirty)
            return;
        _dirty = true;
        Dispatcher.UIThread.Post(() =>
        {
            _dirty = false;
            _text.Text = _out.ToString();
            _scroll.ScrollToEnd();
        }, DispatcherPriority.Background);
    }
}
