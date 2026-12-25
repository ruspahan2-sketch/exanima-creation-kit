using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Eck.Editor.Ui;

/// <summary>A line of a long list as its search shows it.</summary>
/// <param name="Note">Small print under the words.</param>
/// <param name="Words">More words it is found by, not shown.</param>
/// <param name="Groups">The groups it is in (<see cref="PickView.Groups"/>).</param>
/// <param name="Picture">Asks for its picture; the call gives back what takes the request away again.</param>
/// <param name="Faint">It does not suit here (a man's helmet for an ogre): shown dim.</param>
public sealed record PickRow(string Title, string Note = "", string Words = "", IReadOnlyList<string>? Groups = null, Func<Action<Bitmap?>, Action>? Picture = null, bool Faint = false);

/// <summary>What a list has beyond its words: a line for each of its items, in the same order, asked for when the list is opened; the groups to choose from; the one chosen at first.</summary>
public sealed record PickView(Func<IReadOnlyList<PickRow>> Rows, IReadOnlyList<string> Groups, string? First = null);

/// <summary>
/// Long lists with a search (0.9.54): every drop-down list of the editor with a dozen lines or more opens as a window with the field «Поиск» over it. Any
/// words in any order, in capitals or not; the arrows and Enter choose, Esc closes. A list that says more of its items (<see cref="SetView"/>: garments,
/// weapons) has pictures, small print and buttons of groups over it. The list itself stays what it was: what is chosen here becomes its chosen item.
/// </summary>
public static class SearchList
{
    /// <summary>As many lines as are seen at once without looking for them.</summary>
    public const int From = 12;

    private static readonly AttachedProperty<PickView?> ViewProperty = AvaloniaProperty.RegisterAttached<ComboBox, PickView?>("PickView", typeof(SearchList));

    private static bool _installed;

    public static void SetView(ComboBox box, PickView view) => box.SetValue(ViewProperty, view);

    /// <summary>The window open now (the self-test looks into it).</summary>
    public static PickPanel? Current { get; private set; }

    /// <summary>Once, before the first window.</summary>
    public static void Install()
    {
        if (_installed)
            return;
        _installed = true;
        // the press is taken before the list opens its own; the keys that open it (F4, Alt + ↓, Enter) come here through the property
        InputElement.PointerPressedEvent.AddClassHandler<ComboBox>((box, e) =>
        {
            if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed || !box.IsEffectivelyEnabled || !Long(box))
                return;
            e.Handled = true;
            box.Focus();
            Open(box);
        }, RoutingStrategies.Tunnel);
        ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<ComboBox>((box, e) =>
        {
            if (e.NewValue is not true || !Long(box))
                return;
            box.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            Open(box);
        });
    }

    private static bool Long(ComboBox box) => box.ItemCount >= From;

    /// <summary>Opens the search of a list under it.</summary>
    public static PickPanel Open(ComboBox box)
    {
        Current?.Close();
        var view = box.GetValue(ViewProperty);
        var labels = box.Items.Select(i => i is ComboBoxItem { Content: var c } ? c?.ToString() ?? "" : i?.ToString() ?? "").ToList();
        var rows = view?.Rows() is { } known && known.Count == labels.Count ? known : labels.Select(l => new PickRow(l)).ToList();
        PickPanel? panel = null;
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, FlyoutPresenterClasses = { "pick" } };
        panel = new PickPanel(rows, view?.Groups ?? [], view?.First, box.SelectedIndex, Math.Max(box.Bounds.Width - 6, view != null ? 440 : 320), index =>
        {
            flyout.Hide();
            if (index >= 0)
                box.SelectedIndex = index;
        });
        flyout.Content = panel;
        flyout.Opened += (_, _) => panel.Begin();
        flyout.Closed += (_, _) =>
        {
            if (Current == panel)
                Current = null;
        };
        Current = panel;
        flyout.ShowAt(box);
        return panel;
    }

    /// <summary>What a line is found by: what it is called, and what is shown for it when the editor speaks English.</summary>
    public static string Heard(string text) => Tongue.English && Tongue.T(text) is var shown && shown != text ? text + " " + shown : text;

    /// <summary>Words in any order, each somewhere in the text; «ё» is «е».</summary>
    public static bool Found(string text, string[] words) => words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    public static string Plain(string text) => text.Replace('ё', 'е').Replace('Ё', 'Е');
}

/// <summary>What opens under a long list: the search, the groups, the lines.</summary>
public sealed class PickPanel : DockPanel
{
    private const double PictureSide = 46;

    private sealed record Line(int Index, PickRow Row, string Text);

    private readonly List<Line> _all;
    private readonly IReadOnlyList<string> _groups;
    private readonly Action<int> _done;
    private readonly int _chosen;
    private readonly TextBox _search = new() { PlaceholderText = "Поиск: любые слова", Margin = new Thickness(0, 0, 0, 4) };
    private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock _count = Ui.Text("", 11, Ui.Dim);
    private readonly ListBox _list;
    private readonly TextBlock _nothing = Ui.Text("Ничего не нашлось.", 12, Ui.Dim);
    private List<Line> _shown = [];
    private string? _group;

    internal PickPanel(IReadOnlyList<PickRow> rows, IReadOnlyList<string> groups, string? first, int chosen, double width, Action<int> done)
    {
        (_groups, _done, _chosen) = (groups, done, chosen);
        _all = rows.Select((r, i) => new Line(i, r, SearchList.Plain(SearchList.Heard($"{r.Title} {r.Note}") + " " + r.Words))).ToList();
        _group = first != null && groups.Contains(first) && _all.Any(l => l.Row.Groups?.Contains(first) == true) ? first : null;
        Width = width;
        MaxHeight = 520;
        bool pictures = rows.Any(r => r.Picture != null);
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Single,
            MaxHeight = 420,
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<Line>((l, _) => l == null ? new Border() : new LineView(l, pictures, l.Index == _chosen), supportsRecycling: false),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _search.TextChanged += (_, _) => Fill();
        _search.KeyDown += Keys;
        _list.KeyDown += Keys;
        _list.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is Line l)
                Choose(l.Index);
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        _nothing.Margin = new Thickness(6, 8);
        _count.Margin = new Thickness(2, 0, 0, 3);
        foreach (var c in new Control[] { _search, _chips, _count })
        {
            SetDock(c, Dock.Top);
            Children.Add(c);
        }
        Children.Add(new Panel { Children = { _list, _nothing } });
        ShowChips();
        Fill();
    }

    public string SearchText
    {
        get => _search.Text ?? "";
        set
        {
            _search.Text = value;
            Fill();
        }
    }

    /// <summary>The group shown; null — all.</summary>
    public string? Group
    {
        get => _group;
        set
        {
            _group = value;
            ShowChips();
            Fill();
        }
    }

    public IReadOnlyList<string> Groups => _groups;
    /// <summary>The lines shown now: their places in the list and their words.</summary>
    public IReadOnlyList<(int Index, PickRow Row)> Shown => _shown.Select(l => (l.Index, l.Row)).ToList();
    /// <summary>Pictures of the lines on the screen: how many lines, how many of them have theirs.</summary>
    public (int Lines, int Pictures) Seen
    {
        get
        {
            var views = _list.GetVisualDescendants().OfType<LineView>().ToList();
            return (views.Count, views.Count(v => v.HasPicture));
        }
    }

    public void Close() => _done(-1);

    public void Choose(int index) => _done(index);

    /// <summary>The window is on the screen: the keyboard goes into the search, the chosen line is brought into sight.</summary>
    internal void Begin()
    {
        _search.Focus();
        if (_shown.FindIndex(l => l.Index == _chosen) is >= 0 and var at)
        {
            _list.SelectedIndex = at;
            _list.ScrollIntoView(at);
        }
    }

    private void ShowChips()
    {
        _chips.Children.Clear();
        _chips.IsVisible = _groups.Count > 0;
        if (_groups.Count == 0)
            return;
        void Chip(string title, string? group)
        {
            int n = _all.Count(l => group == null || l.Row.Groups?.Contains(group) == true);
            if (n == 0)
                return;
            var chip = Ui.Toggle(title, flat: true, $"{n:N0}");
            chip.IsChecked = _group == group;
            chip.Margin = new Thickness(1);
            chip.Focusable = false;
            chip.Click += (_, _) => Group = group;
            _chips.Children.Add(chip);
        }
        Chip("Все", null);
        foreach (var g in _groups)
            Chip(g, g);
    }

    private void Fill()
    {
        var words = SearchList.Plain(SearchText).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _shown = _all.Where(l => (_group == null || l.Row.Groups?.Contains(_group) == true) && SearchList.Found(l.Text, words)).ToList();
        _list.ItemsSource = _shown;
        _list.SelectedIndex = words.Length > 0 && _shown.Count > 0 ? 0 : _shown.FindIndex(l => l.Index == _chosen);
        _nothing.IsVisible = _shown.Count == 0;
        // what the group hides is said: «огр» in «Голова» may find nothing there and eleven things in all
        int all = _group == null || words.Length == 0 ? 0 : _all.Count(l => SearchList.Found(l.Text, words));
        _count.Text = _shown.Count == _all.Count ? $"{_all.Count:N0}" : $"{_shown.Count:N0} из {_all.Count:N0}" + (all > _shown.Count ? $"; во «Все» — {all:N0}" : "");
    }

    private void Keys(object? sender, KeyEventArgs e)
    {
        int page = Math.Max(1, _list.GetVisualDescendants().OfType<LineView>().Count() - 1);
        int step = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => page, Key.PageUp => -page, _ => 0 };
        if (step != 0 && _shown.Count > 0)
        {
            int to = Math.Clamp(_list.SelectedIndex + step, 0, _shown.Count - 1);
            _list.SelectedIndex = to;
            _list.ScrollIntoView(to);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return)
        {
            if (_list.SelectedItem is Line l)
                Choose(l.Index);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    /// <summary>A line: the picture, the words, the small print.</summary>
    private sealed class LineView : DockPanel
    {
        private readonly Line _line;
        private readonly Image? _image;
        private Action? _forget;

        public LineView(Line line, bool pictures, bool chosen)
        {
            _line = line;
            Background = Brushes.Transparent;
            if (pictures)
            {
                _image = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
                var frame = new Border { Width = PictureSide, Height = PictureSide, Background = Ui.TileBack, Child = _image, Margin = new Thickness(0, 1, 8, 1), Opacity = line.Row.Faint ? 0.5 : 1 };
                SetDock(frame, Dock.Left);
                Children.Add(frame);
            }
            var title = Ui.Text(line.Row.Title, 13, line.Row.Faint ? Ui.Dim : chosen ? Ui.Accent : null);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var words = Ui.Column(0, title);
            words.VerticalAlignment = VerticalAlignment.Center;
            if (line.Row.Note.Length > 0)
            {
                var note = Ui.Text(line.Row.Note, 11, Ui.Dim);
                note.TextWrapping = TextWrapping.NoWrap;
                note.TextTrimming = TextTrimming.CharacterEllipsis;
                words.Children.Add(note);
            }
            Children.Add(words);
        }

        public bool HasPicture => _image?.Source != null;

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (_image != null && _image.Source == null)
                _forget = _line.Row.Picture?.Invoke(b => _image.Source = b);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _forget?.Invoke();
            _forget = null;
        }
    }
}
