using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Ошибки» of the bottom window (ТЗ §4.1, 0.9.25): the last project check — its errors and warnings —, the last check
/// of the game's resources for damage (ТЗ §12.1, 0.9.26) and the warnings and errors of the editor's journal since it
/// started. The project check runs from here, from «Проект → Проверить проект» and before a mod is built; the
/// resource check — from here and from «Игра → Проверить ресурсы игры».
/// </summary>
public sealed class ProblemsPanel : DockPanel
{
    private const int MaxLogRows = 200;
    private readonly TextBlock _checkSummary = Ui.Text("Проект ещё не проверялся в этом сеансе.", 12, Ui.Dim);
    private readonly StackPanel _checkRows = new() { Spacing = 1 };
    private readonly StackPanel _logRows = new() { Spacing = 1 };
    private readonly TextBlock _logEmpty = Ui.Text("Предупреждений и ошибок нет.", 12, Ui.Dim);
    private readonly TextBlock _resourceSummary = Ui.Text("Ресурсы игры в этом сеансе не проверялись.", 12, Ui.Dim);
    private readonly StackPanel _resourceRows = new() { Spacing = 1 };
    private readonly List<string> _resourceLines = new();
    private readonly Button _resourceButton;
    private readonly List<string> _checkLines = new();
    private readonly List<string> _logLines = new();
    private int _checkProblems;

    /// <summary>The number of problems changed (errors and warnings of the check plus those of the journal).</summary>
    public event Action<int>? CountChanged;

    public ProblemsPanel(Func<Task> check, Action openWindow, Func<Task> checkResources)
    {
        var run = Ui.Button("Проверить проект", () => _ = check(), "Проверить сохранённый проект: уровни, предметы, силы, физика, ИИ, сеть");
        _resourceButton = Ui.Button("Проверить ресурсы игры", () => _ = checkResources(),
            "Прочитать все пакеты игры: каждая запись на месте, модели, текстуры, звуки и земля читаются целиком (около 10 с, игра не меняется)");
        var window = Ui.Button("Окно проверки…", openWindow, "«Проект → Проверить проект»: все строки проверки, и то, что в порядке");
        var clear = Ui.Button("Очистить журнальные", () =>
        {
            _logLines.Clear();
            _logRows.Children.Clear();
            _logRows.Children.Add(_logEmpty);
            CountChanged?.Invoke(Count);
        }, "Убрать из списка предупреждения и ошибки журнала (в файле журнала они остаются)");
        var buttons = Ui.Row(run, _resourceButton, window, clear);
        buttons.Margin = new Thickness(6, 2);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(buttons, Dock.Top);
        Children.Add(buttons);
        _checkSummary.TextWrapping = TextWrapping.Wrap;
        _resourceSummary.TextWrapping = TextWrapping.Wrap;
        _logRows.Children.Add(_logEmpty);
        var body = Ui.Column(4,
            Ui.Text("Проверка проекта", 13, Ui.Accent, FontWeight.SemiBold), _checkSummary, _checkRows,
            Ui.Text("Ресурсы игры: повреждённые файлы", 13, Ui.Accent, FontWeight.SemiBold), _resourceSummary, _resourceRows,
            Ui.Text("Журнал редактора: предупреждения и ошибки", 13, Ui.Accent, FontWeight.SemiBold), _logRows);
        Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(6, 0, 6, 6), Child = body } });
        Background = Ui.PanelBack;
        foreach (var e in Log.Snapshot())
            AddLog(e);
        Log.Written += e =>
        {
            if (e.Level >= LogLevel.Warning)
                Dispatcher.UIThread.Post(() => AddLog(e));
        };
    }

    /// <summary>Errors and warnings shown now.</summary>
    public int Count => _checkProblems + _resourceLines.Count + _logLines.Count;

    /// <summary>The resource check's summary and its damaged files ("Ошибка | пакет/файл | что").</summary>
    public string ResourceSummary => _resourceSummary.Text ?? "";
    public IReadOnlyList<string> ResourceLines => _resourceLines;

    /// <summary>The resource check is running: what it reads now (null — it ended).</summary>
    public void ShowResourceProgress(string? now)
    {
        _resourceButton.IsEnabled = now == null;
        if (now != null)
        {
            _resourceSummary.Text = $"Проверка ресурсов игры… читается {now}";
            _resourceSummary.Foreground = Ui.Dim;
        }
    }

    /// <summary>Shows a finished check of the game's resources (null report — it could not run: <paramref name="why"/>).</summary>
    public void ShowResources(GameValidator.Report? r, double seconds, string why)
    {
        _resourceRows.Children.Clear();
        _resourceLines.Clear();
        _resourceButton.IsEnabled = true;
        string time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (r == null)
        {
            _resourceSummary.Text = $"{time} · {why}";
            _resourceSummary.Foreground = Ui.Bad;
            CountChanged?.Invoke(Count);
            return;
        }
        _resourceSummary.Text = $"{time} · за {seconds:0.0} с: {r.Summary}." +
                                (r.Problems.Count < r.Failures ? $" Показаны первые {r.Problems.Count}." : "");
        _resourceSummary.Foreground = r.Failures > 0 ? Ui.Bad : Ui.Good;
        foreach (var p in r.Problems)
        {
            int colon = p.IndexOf(": ", StringComparison.Ordinal);
            string where = colon > 0 ? p[..colon] : "";
            string what = colon > 0 ? p[(colon + 2)..] : p;
            _resourceRows.Children.Add(Row("Ошибка", Ui.Bad, where, what));
            _resourceLines.Add($"Ошибка | {where} | {what}");
        }
        CountChanged?.Invoke(Count);
    }

    /// <summary>The check's lines ("Ошибка | где | что") and the journal's lines, as shown.</summary>
    public IReadOnlyList<string> CheckLines => _checkLines;
    public IReadOnlyList<string> LogLines => _logLines;
    public string CheckSummary => _checkSummary.Text ?? "";

    /// <summary>Shows a project check (null — no project).</summary>
    public void ShowCheck(ProjectCheckResult? r, string why)
    {
        _checkRows.Children.Clear();
        _checkLines.Clear();
        _checkProblems = 0;
        string time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (r == null)
        {
            _checkSummary.Text = $"{time} · {why}: проекта ещё нет — он появится при первом сохранении (Ctrl + S).";
            _checkSummary.Foreground = Ui.Dim;
            CountChanged?.Invoke(Count);
            return;
        }
        int fine = r.Issues.Count(i => i.Severity == CheckSeverity.Info);
        _checkSummary.Text = $"{time} · {why}: {r.Summary}" + (fine > 0 ? $" Проверено без замечаний: {fine}." : "");
        _checkSummary.Foreground = r.Errors > 0 ? Ui.Bad : r.Warnings > 0 ? Ui.Accent : Ui.Good;
        foreach (var i in r.Ordered.Where(i => i.Severity != CheckSeverity.Info))
        {
            _checkRows.Children.Add(Row(i.Mark, i.Severity == CheckSeverity.Error ? Ui.Bad : Ui.Accent, i.Where, i.Text));
            _checkLines.Add($"{i.Mark} | {i.Where} | {i.Text}");
            _checkProblems++;
        }
        CountChanged?.Invoke(Count);
    }

    private void AddLog(LogEntry e)
    {
        if (e.Level < LogLevel.Warning)
            return;
        if (_logLines.Count == 0)
            _logRows.Children.Remove(_logEmpty);
        string mark = e.Level == LogLevel.Error ? "Ошибка" : "Внимание";
        string where = $"{e.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} · {e.Source}";
        _logRows.Children.Add(Row(mark, e.Level == LogLevel.Error ? Ui.Bad : Ui.Accent, where, e.Message + (e.Details is { Length: > 0 } d ? " — " + FirstLine(d) : "")));
        _logLines.Add($"{mark} | {where} | {e.Message}");
        if (_logLines.Count > MaxLogRows)
        {
            _logLines.RemoveAt(0);
            _logRows.Children.RemoveAt(0);
        }
        CountChanged?.Invoke(Count);
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();

    private static Grid Row(string mark, IBrush color, string where, string what)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("80,170,*") };
        var m = Ui.Text(mark, 12, color, FontWeight.SemiBold);
        var w = Ui.Text(where, 12, Ui.Fore);
        w.TextWrapping = TextWrapping.Wrap;
        w.Margin = new Thickness(4, 0);
        Grid.SetColumn(w, 1);
        var t = Ui.Text(what, 12, Ui.Fore);
        t.TextWrapping = TextWrapping.Wrap;
        t.Margin = new Thickness(4, 0);
        Grid.SetColumn(t, 2);
        grid.Children.Add(m);
        grid.Children.Add(w);
        grid.Children.Add(t);
        return grid;
    }
}

/// <summary>
/// «Сборка» of the bottom window (ТЗ §4.1 «Состояние сборки», 0.9.25): what is being built now and the builds of this
/// session — the test copy (F5) and mods: when, how long, the result, what was rebuilt, the warnings written meanwhile.
/// </summary>
public sealed class BuildPanel : DockPanel
{
    /// <summary>One build: started by <see cref="Start"/>, ended by <see cref="Finish"/>.</summary>
    public sealed class Run
    {
        internal Run(string what) => What = what;
        public string What { get; }
        public DateTime Started { get; } = DateTime.Now;
        internal readonly List<string> Warnings = new();
        internal Action<LogEntry>? Listener;
        public bool? Ok { get; internal set; }
    }

    private readonly TextBlock _state = Ui.Text("Сейчас ничего не собирается.", 13, Ui.Dim, FontWeight.SemiBold);
    private readonly StackPanel _runs = new() { Spacing = 6 };
    private readonly TextBlock _empty = Ui.Text("В этом сеансе ещё ничего не собиралось: F5 — тестовая копия, «Проект → Собрать мод для игроков…» — мод.", 12, Ui.Dim);
    private readonly List<Run> _active = new();
    private readonly List<string> _lines = new();
    private string? _lastFolder;
    private readonly Button _folder;

    /// <summary>A build started or ended (true — running).</summary>
    public event Action<bool>? Changed;

    public BuildPanel()
    {
        _folder = Ui.Button("Папка последней сборки", () =>
        {
            if (_lastFolder is { } f && Directory.Exists(f))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true });
        });
        _folder.IsEnabled = false;
        var head = new DockPanel { Margin = new Thickness(6, 2) };
        DockPanel.SetDock(_folder, Dock.Right);
        head.Children.Add(_folder);
        _state.VerticalAlignment = VerticalAlignment.Center;
        _state.TextWrapping = TextWrapping.Wrap;
        head.Children.Add(_state);
        DockPanel.SetDock(head, Dock.Top);
        Children.Add(head);
        _runs.Children.Add(_empty);
        Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(6, 0, 6, 6), Child = _runs } });
        Background = Ui.PanelBack;
    }

    public bool Running => _active.Count > 0;
    public string State => _state.Text ?? "";

    /// <summary>The builds as shown, newest first: "HH:mm:ss | что | готово/ошибка | итог".</summary>
    public IReadOnlyList<string> Lines => _lines;

    /// <summary>A build begins: the state line says so; warnings of the journal are gathered until it ends.</summary>
    public Run Start(string what)
    {
        var run = new Run(what);
        run.Listener = e =>
        {
            if (e.Level >= LogLevel.Warning)
                lock (run.Warnings)
                    run.Warnings.Add(e.Message);
        };
        Log.Written += run.Listener;
        _active.Add(run);
        ShowState();
        Changed?.Invoke(true);
        return run;
    }

    /// <summary>A build ended: a block in the list (newest on top) with the result and its lines.</summary>
    public void Finish(Run run, bool ok, string summary, IEnumerable<string>? lines = null, string? folder = null)
    {
        if (run.Ok != null)
            return;
        run.Ok = ok;
        if (run.Listener != null)
            Log.Written -= run.Listener;
        _active.Remove(run);
        var seconds = (DateTime.Now - run.Started).TotalSeconds;
        string time = run.Started.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string head = $"{time} · {run.What} — {(ok ? "готово" : "не собрано")} за {seconds.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} с: {summary}";
        var block = new StackPanel { Spacing = 1 };
        var title = Ui.Text(head, 12, ok ? Ui.Good : Ui.Bad, FontWeight.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        block.Children.Add(title);
        var all = (lines ?? []).ToList();
        List<string> warnings;
        lock (run.Warnings)
            warnings = run.Warnings.Distinct().ToList();
        foreach (var w in warnings)
            all.Add("внимание: " + w);
        foreach (var l in all)
        {
            var t = Ui.Text("• " + l, 12, l.StartsWith("внимание:") ? Ui.Accent : Ui.Fore);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(12, 0, 0, 0);
            block.Children.Add(t);
        }
        _runs.Children.Remove(_empty);
        _runs.Children.Insert(0, block);
        _lines.Insert(0, $"{time} | {run.What} | {(ok ? "готово" : "ошибка")} | {summary}" + (all.Count > 0 ? " | " + string.Join(" | ", all) : ""));
        if (folder != null && Directory.Exists(folder))
        {
            _lastFolder = folder;
            _folder.IsEnabled = true;
        }
        ShowState(ok ? null : $"Последняя сборка не удалась: {run.What} — {summary}");
        Changed?.Invoke(Running);
    }

    private void ShowState(string? failed = null)
    {
        if (_active.Count > 0)
        {
            _state.Text = "Собирается: " + string.Join(", ", _active.Select(r => r.What)) + "…";
            _state.Foreground = Ui.Accent;
        }
        else if (failed != null)
        {
            _state.Text = failed;
            _state.Foreground = Ui.Bad;
        }
        else
        {
            _state.Text = _lines.Count > 0 ? "Сейчас ничего не собирается; последняя сборка — готово." : "Сейчас ничего не собирается.";
            _state.Foreground = _lines.Count > 0 ? Ui.Good : Ui.Dim;
        }
    }
}
