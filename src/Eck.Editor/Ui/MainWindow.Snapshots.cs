using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// «Проект → Версии проекта (снимки)…» (ТЗ §13.2 «Версионирование проекта»): snapshots of the saved project with a
/// label, what changed since one, the project brought back to one (the state before is snapshotted first, so it can be
/// undone the same way) — the editor then reads the project anew and opens the scene again.
/// </summary>
public sealed partial class MainWindow
{
    private SnapshotsWindow? _snapshotsWindow;

    /// <summary>Snapshots the project (the open level's unsaved edits are saved into it first); null — no project or it failed.</summary>
    public ProjectSnapshot? TakeSnapshot(string label, out string message)
    {
        if (_doc is { Dirty: true } && !SaveLevel())
        {
            message = "Снимок не сделан: открытый уровень не сохранился — " + _status.Text;
            return null;
        }
        if (_project is not { } p)
        {
            message = "Проекта ещё нет: он появится при первом сохранении (Ctrl + S).";
            return null;
        }
        try
        {
            var s = ProjectSnapshots.Take(p, label);
            message = $"Снимок сделан: {s.Title}.";
            _status.Text = message;
            return s;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            message = "Снимок не сделан: " + ex.Message;
            Log.Warn("project", message);
            return null;
        }
    }

    /// <summary>
    /// Brings the project back to a snapshot (after the question about the open level's unsaved edits): the windows that
    /// hold the project's data close, the project is read anew, the scene opens again. Returns the snapshot of the state
    /// before (null — not done; <paramref name="done"/> gets the message).
    /// </summary>
    public void RestoreSnapshot(ProjectSnapshot snapshot, Action<ProjectSnapshot?, string> done)
    {
        if (_project is not { } p)
        {
            done(null, "Проекта нет.");
            return;
        }
        LeaveLevel($"вернуть проект к снимку «{snapshot.Label}»", () =>
        {
            ProjectSnapshot? before;
            try
            {
                before = ProjectSnapshots.Restore(p, snapshot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Warn("project", "Проект не возвращён к снимку: " + ex.Message);
                done(null, "Проект не возвращён: " + ex.Message);
                return;
            }
            // the windows that keep the project's data would write the old state back: they close
            foreach (var w in new Window?[] { _powers, _physicsWindow, _aiWindow, _racesWindow, _talkWindow, _abilityWindow, _ruleWindow, _netWindow, _eventsWindow, _checkWindow })
                w?.Close();
            UseProject(EckProject.Load(p.Directory));
            ConsoleFinished();
            var reopen = _level;
            if (reopen is { IsStartRoom: true } or null)
            {
                // the one of the two that was open stays open, whatever the project of that time would begin with (a snapshot of before the room was changed says nothing of the room)
                bool room = reopen != null && StartLevels.IsRoom(reopen.Path);
                DropAutosave(reopen?.Path ?? StartSource);
                if (room)
                    NewStartRoom();
                else if (reopen != null)
                    OpenIsland();
                else
                    OpenStartLevel();
            }
            else if (reopen.Facility == null)
            {
                DropAutosave(reopen.Path);
                OpenLevelNow(reopen.Path);
            }
            string message = $"Проект возвращён к снимку {snapshot.Title}. Прежнее состояние — снимок «{before.Label}»: " +
                             "вернуть его можно так же. Открытые окна редакторов (силы, физика, ИИ, сеть, события) закрыты — откройте их снова.";
            _status.Text = message;
            done(before, message);
        });
    }

    /// <summary>«Проект → Версии проекта (снимки)…» (the window is returned for the self-test).</summary>
    public SnapshotsWindow ShowSnapshots()
    {
        if (_snapshotsWindow is { IsVisible: true } open)
        {
            open.Refresh();
            open.Activate();
            return open;
        }
        var w = _snapshotsWindow = new SnapshotsWindow(this, () => _project, () => _doc is { Dirty: true });
        w.Closed += (_, _) => _snapshotsWindow = null;
        Ui.Quiet(w).Show(this);
        return w;
    }
}

/// <summary>The list of the project's snapshots and what to do with them.</summary>
public sealed class SnapshotsWindow : Window
{
    private readonly MainWindow _main;
    private readonly Func<EckProject?> _project;
    private readonly Func<bool> _dirty;
    private readonly ListBox _list = new() { Height = 220 };
    private readonly TextBlock _changes = Ui.Text("", 12);
    private readonly TextBlock _dirtyNote = Ui.Text("", 12, Ui.Accent);
    private readonly Button _compare, _restore, _delete;
    private List<ProjectSnapshot> _snapshots = new();
    private ProjectSnapshot? _confirmDelete;

    public SnapshotsWindow(MainWindow main, Func<EckProject?> project, Func<bool> dirty)
    {
        _main = main;
        _project = project;
        _dirty = dirty;
        Title = "Версии проекта";
        Width = 820;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.PanelBack;

        Label = new TextBox { Width = 420, PlaceholderText = "подпись: что в этой версии (например, «до правки дверей»)", MaxLength = ProjectSnapshots.MaxLabel };
        State = Ui.Text("", 12, Ui.Dim);
        State.TextWrapping = TextWrapping.Wrap;
        _changes.TextWrapping = TextWrapping.Wrap;
        var take = Ui.Button("Сделать снимок", () => Take(),
            "Снимок сохранённого проекта: уровни, предметы, силы, физика, ИИ, сеть, свои картинки. Несохранённые правки открытого уровня сначала сохраняются (как Ctrl + S)");
        take.FontWeight = FontWeight.Bold;
        _compare = Ui.Button("Что изменилось", () => Compare(), "Что изменилось с выбранного снимка: какие файлы проекта добавлены, удалены или изменены");
        _restore = Ui.Button("Вернуть к нему…", () => Restore(),
            "Файлы проекта станут такими, как в снимке; нынешнее состояние сначала сохраняется снимком — вернуть его можно так же");
        _delete = Ui.Button("Удалить", () => Delete(), "Удалить файл снимка (второе нажатие подтверждает)");
        var folder = Ui.Button("Папка снимков", () =>
        {
            if (_project() is { } p)
            {
                Directory.CreateDirectory(ProjectSnapshots.DirectoryOf(p));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ProjectSnapshots.DirectoryOf(p)) { UseShellExecute = true });
            }
        });
        _list.SelectionChanged += (_, _) =>
        {
            _confirmDelete = null;
            _changes.Text = "";
            UpdateButtons();
        };
        Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(10,
                Ui.Text("Версии проекта", 16, Ui.Accent, FontWeight.SemiBold),
                Ui.Text("Снимок — копия сохранённого проекта в его папке snapshots (без папок backups, builds, exports, snapshots и " +
                        "истории logs). Любой снимок можно сравнить с проектом и вернуть; перед возвратом редактор сам снимает " +
                        "нынешнее состояние, так что возврат тоже можно отменить.", 12, Ui.Dim),
                Ui.Row(Label, take),
                _dirtyNote,
                _list,
                Ui.Row(_compare, _restore, _delete, folder, Ui.Button("Закрыть", Close)),
                State,
                new ScrollViewer { Content = _changes, MaxHeight = 200 }),
        };
        Refresh();
    }

    public TextBox Label { get; }
    public TextBlock State { get; }
    public IReadOnlyList<ProjectSnapshot> Snapshots => _snapshots;
    public string ChangesText => _changes.Text ?? "";

    /// <summary>Reads the list again (the selection is kept by file name).</summary>
    public void Refresh()
    {
        var selected = (_list.SelectedItem as ListBoxItem)?.Tag as ProjectSnapshot;
        _snapshots = _project() is { } p ? ProjectSnapshots.List(p) : new List<ProjectSnapshot>();
        _list.Items.Clear();
        foreach (var s in _snapshots)
            _list.Items.Add(new ListBoxItem { Content = s.Title, Tag = s });
        if (_snapshots.Count == 0)
            _list.Items.Add(new ListBoxItem { Content = _project() == null ? "Проекта ещё нет: он появится при первом сохранении (Ctrl + S)." : "Снимков ещё нет.", IsEnabled = false });
        var keep = _snapshots.FindIndex(s => s.Name == selected?.Name);
        _list.SelectedIndex = keep >= 0 ? keep : _snapshots.Count > 0 ? 0 : -1;
        _dirtyNote.Text = _dirty() ? "В открытом уровне есть несохранённые правки: «Сделать снимок» сначала сохранит их в проект." : "";
        _dirtyNote.IsVisible = _dirtyNote.Text.Length > 0;
        UpdateButtons();
    }

    /// <summary>The chosen snapshot (null — none).</summary>
    public ProjectSnapshot? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as ProjectSnapshot;

    public void Select(ProjectSnapshot s) => _list.SelectedIndex = _snapshots.FindIndex(x => x.Name == s.Name);

    private void UpdateButtons()
    {
        bool any = Selected != null;
        _compare.IsEnabled = _restore.IsEnabled = _delete.IsEnabled = any;
        _delete.Content = _confirmDelete != null ? "Точно удалить?" : "Удалить";
    }

    private void Say(string text, IBrush colour)
    {
        State.Text = text;
        State.Foreground = colour;
    }

    /// <summary>«Сделать снимок».</summary>
    public ProjectSnapshot? Take()
    {
        var s = _main.TakeSnapshot(Label.Text ?? "", out var message);
        Say(message, s != null ? Ui.Good : Ui.Bad);
        if (s != null)
        {
            Label.Text = "";
            Refresh();
            Select(s);
        }
        return s;
    }

    /// <summary>«Что изменилось с него»: the lines shown (empty — nothing changed).</summary>
    public List<SnapshotChange> Compare()
    {
        if (Selected is not { } s || _project() is not { } p)
            return new();
        try
        {
            var changes = ProjectSnapshots.Compare(p, s);
            _changes.Text = changes.Count == 0 ? "Проект такой же, как в снимке." : string.Join("\n", changes.Select(c => "• " + c.Text));
            Say($"Со снимка {s.Title} изменено файлов: {changes.Count}" + (_dirty() ? " (несохранённые правки открытого уровня не в счёт)" : "") + ".", Ui.Dim);
            return changes;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Say("Не сравнить: " + ex.Message, Ui.Bad);
            return new();
        }
    }

    /// <summary>«Вернуть проект к нему…»: asks first (the self-test does not), then the main window does it.</summary>
    public async void Restore()
    {
        if (Selected is not { } s)
            return;
        if (Program.SelfTestDir == null && !await Confirm(s))
            return;
        _main.RestoreSnapshot(s, (before, message) =>
        {
            Say(message, before != null ? Ui.Good : Ui.Bad);
            _changes.Text = "";
            Refresh();
        });
    }

    private async Task<bool> Confirm(ProjectSnapshot s)
    {
        bool yes = false;
        var w = new Window
        {
            Title = "Вернуть проект к снимку",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        var go = Ui.Button("Вернуть", () =>
        {
            yes = true;
            w.Close();
        });
        go.FontWeight = FontWeight.Bold;
        var row = Ui.Row(go, Ui.Button("Отмена", w.Close));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12,
                Ui.Text($"Вернуть проект к снимку {s.Title}?", 13),
                Ui.Text("Файлы проекта станут такими, как в снимке. Нынешнее состояние сначала сохранится снимком «перед возвратом…» — " +
                        "вернуть его можно здесь же. Открытые окна редакторов (силы, физика, ИИ, сеть, события) закроются.", 12, Ui.Dim),
                row),
        };
        await Ui.Quiet(w).ShowDialog(this);
        return yes;
    }

    /// <summary>«Удалить снимок»: the first press asks, the second deletes.</summary>
    public void Delete()
    {
        if (Selected is not { } s || _project() is not { } p)
            return;
        if (_confirmDelete?.Name != s.Name)
        {
            _confirmDelete = s;
            UpdateButtons();
            Say($"Удалить снимок {s.Title}? Нажмите «Точно удалить?» ещё раз.", Ui.Accent);
            return;
        }
        try
        {
            ProjectSnapshots.Delete(p, s);
            Say($"Снимок удалён: {s.Title}.", Ui.Dim);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say("Снимок не удалён: " + ex.Message, Ui.Bad);
        }
        _confirmDelete = null;
        Refresh();
    }
}
