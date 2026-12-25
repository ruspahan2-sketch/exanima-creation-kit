using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Проект → Проверить проект» (ТЗ §13.2): the lines of <see cref="ProjectCheck"/> — errors, then warnings, then what was
/// checked — with «Проверить снова». The check reads the project as it is saved; it changes nothing.
/// </summary>
public sealed class ProjectCheckWindow : Window
{
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly TextBlock _summary;
    private readonly Func<Task<ProjectCheckResult?>> _run;
    private readonly Button _again;
    private readonly List<string> _shown = new();

    public ProjectCheckWindow(string project, Func<Task<ProjectCheckResult?>> run)
    {
        _run = run;
        Title = $"Проверка проекта «{project}»";
        Width = 900;
        Height = 620;
        MinWidth = 560;
        MinHeight = 320;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _summary = Ui.Text("Проверяю…", 15, Ui.Fore, FontWeight.SemiBold);
        _summary.Margin = new Thickness(12, 10, 12, 4);
        _summary.TextWrapping = TextWrapping.Wrap;
        _again = Ui.Button("Проверить снова", () => _ = Refresh(), "Проверить проект ещё раз (после сохранения правок)");
        var note = Ui.Text("Проверяется то, что сохранено в проект (Ctrl + S): уровни, сцены, предметы, силы, физика, ИИ, сеть. " +
                           "Уровень сравнивается с таким же уровнем игры — показано только то, что принесли правки. Ничего не меняется.", 12, Ui.Dim);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(12, 0, 12, 6);
        var top = new StackPanel { Children = { _summary, note } };
        var bottom = new DockPanel { Margin = new Thickness(12, 6, 12, 10), LastChildFill = false };
        DockPanel.SetDock(_again, Dock.Right);
        bottom.Children.Add(_again);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(12, 0), Child = _rows } });
        Content = root;
    }

    /// <summary>The last check (null while it runs or when there was nothing to check).</summary>
    public ProjectCheckResult? Result { get; private set; }

    /// <summary>The lines shown now ("Ошибка | где | что").</summary>
    public IReadOnlyList<string> Shown => _shown;

    public string SummaryText => _summary.Text ?? "";

    public async Task Refresh()
    {
        _again.IsEnabled = false;
        _summary.Text = "Проверяю…";
        _summary.Foreground = Ui.Fore;
        _rows.Children.Clear();
        _shown.Clear();
        try
        {
            Result = await _run();
        }
        catch (Exception ex)
        {
            Result = null;
            _summary.Text = "Проверка не прошла: " + ex.Message;
            _summary.Foreground = Ui.Bad;
            return;
        }
        finally
        {
            _again.IsEnabled = true;
        }
        if (Result is not { } r)
        {
            _summary.Text = "Проекта ещё нет: он появится при первом сохранении (Ctrl + S).";
            return;
        }
        _summary.Text = r.Summary;
        _summary.Foreground = r.Errors > 0 ? Ui.Bad : r.Warnings > 0 ? Ui.Accent : Ui.Good;
        foreach (var i in r.Ordered)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,190,*") };
            var mark = Ui.Text(i.Mark, 12, i.Severity switch
            {
                CheckSeverity.Error => Ui.Bad,
                CheckSeverity.Warning => Ui.Accent,
                _ => Ui.Good,
            }, FontWeight.SemiBold);
            mark.Margin = new Thickness(0, 2);
            var where = Ui.Text(i.Where, 12, Ui.Fore);
            where.TextWrapping = TextWrapping.Wrap;
            where.Margin = new Thickness(4, 2);
            Grid.SetColumn(where, 1);
            var what = Ui.Text(i.Text, 12, i.Severity == CheckSeverity.Info ? Ui.Dim : Ui.Fore);
            what.TextWrapping = TextWrapping.Wrap;
            what.Margin = new Thickness(4, 2);
            what.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(what, 2);
            grid.Children.Add(mark);
            grid.Children.Add(where);
            grid.Children.Add(what);
            _rows.Children.Add(grid);
            _shown.Add($"{i.Mark} | {i.Where} | {i.Text}");
        }
    }
}
