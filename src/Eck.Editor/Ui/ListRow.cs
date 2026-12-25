using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Eck.Editor.Ui;

/// <summary>
/// A row of the scene's list as data; the list makes controls only for the rows on the screen (<see cref="Build"/>).
/// Up to 0.9.49 the rows were list items themselves, and after another group was chosen the list came back empty: Avalonia
/// hides the items it scrolls away and does not show the same ones again when the list is given anew.
/// </summary>
public sealed class ListRow
{
    public string Text { get; set; } = "";
    /// <summary>What the row stands for: an object of the level, a group's title, null — only words.</summary>
    public object? Tag { get; init; }
    /// <summary>Colour of the square before the text (a light, a trigger's purpose).</summary>
    public IBrush? Mark { get; set; }
    /// <summary>Colour of the text; null — as the list has it (brighter when chosen).</summary>
    public IBrush? Ink { get; init; }
    /// <summary>How far the row is set in (own groups inside one another).</summary>
    public double Inset { get; init; }
    /// <summary>The menu of the right button, made when it is asked for.</summary>
    public Func<ContextMenu>? Menu { get; init; }

    public override string ToString() => Text;

    public Control Build()
    {
        var text = new TextBlock { Text = Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (Ink != null)
            text.Foreground = Ink;
        var line = new DockPanel();
        if (Mark != null)
        {
            var mark = new Border { Width = 10, Height = 10, Background = Mark, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(mark, Dock.Left);
            line.Children.Add(mark);
        }
        line.Children.Add(text);
        // the whole width answers to the mouse, not only the letters
        var cell = new Border { Background = Brushes.Transparent, Padding = GameLook.On ? new Thickness(Inset, 0, 0, 0) : new Thickness(8 + Inset, 4, 6, 4), Child = line };
        if (Menu is { } menu)
        {
            cell.ContextRequested += (_, e) =>
            {
                menu().Open(cell);
                e.Handled = true;
            };
        }
        return cell;
    }
}
