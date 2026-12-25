using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Eck.Editor.Ui;

/// <summary>Labels on the left, fields on the right: the usual form of a panel. A field and its label have one tip.</summary>
public sealed class Form : Grid
{
    public Form()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
    }

    public T Row<T>(string label, T field, string? tip = null) where T : Control
    {
        int row = RowDefinitions.Count;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var text = Ui.Text(label, 12);
        text.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        text.VerticalAlignment = field is TextBox { AcceptsReturn: true } or StackPanel { Orientation: Orientation.Vertical } ? VerticalAlignment.Top : VerticalAlignment.Center;
        text.Margin = new Thickness(0, text.VerticalAlignment == VerticalAlignment.Top ? 6 : 0, 10, 0);
        field.Margin = new Thickness(0, 1);
        if (tip != null)
        {
            ToolTip.SetTip(field, tip);
            ToolTip.SetTip(text, tip);
        }
        SetRow(text, row);
        SetRow(field, row);
        SetColumn(field, 1);
        Children.Add(text);
        Children.Add(field);
        return field;
    }

    /// <summary>A line under the fields, over the whole width.</summary>
    public void Note(string text)
    {
        int row = RowDefinitions.Count;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var note = Ui.Text(text, 12, Ui.Dim);
        note.Margin = new Thickness(0, 1, 0, 5);
        SetRow(note, row);
        SetColumnSpan(note, 2);
        Children.Add(note);
    }
}

/// <summary>Fields of panels that are built anew after every change: what is typed counts when it is finished, not at every key.</summary>
public static class Fields
{
    /// <summary>A list to choose from; <paramref name="pick"/> gets the place of what was chosen.</summary>
    public static ComboBox Choice(IReadOnlyList<string> labels, int chosen, Action<int> pick)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420, ItemsSource = labels, SelectedIndex = chosen };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex != chosen)
            {
                int k = box.SelectedIndex;
                // after the event: the panel this list stands in is built anew
                Dispatcher.UIThread.Post(() => pick(k));
            }
        };
        return box;
    }

    /// <summary>A text field whose words count when the keyboard leaves it or Enter is pressed.</summary>
    public static void Committed(TextBox box, Func<string> get, Action<string> set)
    {
        box.Text = get();
        void Commit()
        {
            var text = box.Text ?? "";
            if (text != get())
                set(text);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || box.AcceptsReturn)
                return;
            Commit();
            e.Handled = true;
        };
    }

    /// <summary>A number that counts at its arrows, at Enter and when the keyboard leaves it.</summary>
    public static NumericUpDown Number(float value, float min, float max, float step, Action<float> set)
    {
        var box = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = "0.##", Width = 150, Value = (decimal)Math.Clamp(value, min, max), HorizontalAlignment = HorizontalAlignment.Left };
        Committed(box, v => set((float)v));
        return box;
    }

    public static void Committed(NumericUpDown box, Action<decimal> set)
    {
        decimal shown = box.Value ?? 0;
        void Commit()
        {
            if (box.Value is { } v && v != shown)
            {
                shown = v;
                Dispatcher.UIThread.Post(() => set(v));
            }
        }
        box.LostFocus += (_, _) => Commit();
        box.Spinned += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Commit();
        };
    }
}
