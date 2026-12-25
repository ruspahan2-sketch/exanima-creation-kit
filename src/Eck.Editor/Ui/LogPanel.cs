using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Diagnostics;

namespace Eck.Editor.Ui;

/// <summary>The journal at the bottom: what the editor did and what went wrong, newest last.</summary>
public sealed class LogPanel : DockPanel
{
    private const int MaxLines = 400;
    private readonly SelectableTextBlock _text = new()
    {
        // the game's font is monospaced too
        FontFamily = GameLook.Font ?? new FontFamily("Consolas, Cascadia Mono, monospace"),
        FontSize = 12,
        Foreground = Ui.Fore,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly ScrollViewer _scroll;
    private readonly List<string> _lines = new();
    private bool _verbose;
    private bool _dirty;

    public LogPanel()
    {
        var verbose = new CheckBox { Content = "подробно", FontSize = 12 };
        verbose.IsCheckedChanged += (_, _) =>
        {
            _verbose = verbose.IsChecked == true;
            Reload();
        };
        var clear = Ui.Button("Очистить", () =>
        {
            _lines.Clear();
            _text.Text = "";
        });
        var folder = Ui.Button("Папка журналов", () =>
        {
            if (Log.FilePath is { } f && Path.GetDirectoryName(f) is { } dir)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        });
        var head = new DockPanel { Margin = new Avalonia.Thickness(6, 2) };
        // the title is the bottom window's tab («Журнал | Консоль», 0.9.24)
        var buttons = Ui.Row(verbose, clear, folder);
        buttons.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        head.Children.Add(buttons);
        DockPanel.SetDock(head, Dock.Top);
        Children.Add(head);
        _scroll = new ScrollViewer { Content = _text, Padding = new Avalonia.Thickness(6, 0) };
        Children.Add(_scroll);
        Background = Ui.PanelBack;
        foreach (var e in Log.Snapshot())
            Add(e);
        Log.Written += e => Dispatcher.UIThread.Post(() => Add(e));
    }

    private void Add(LogEntry e)
    {
        if (e.Level == LogLevel.Debug && !_verbose)
            return;
        _lines.Add(Log.Format(e));
        if (_lines.Count > MaxLines)
            _lines.RemoveRange(0, _lines.Count - MaxLines);
        if (_dirty)
            return;
        _dirty = true;
        Dispatcher.UIThread.Post(() =>
        {
            _dirty = false;
            _text.Text = string.Join("\n", _lines);
            _scroll.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    private void Reload()
    {
        _lines.Clear();
        foreach (var e in Log.Snapshot())
            Add(e);
        _text.Text = string.Join("\n", _lines);
    }
}
