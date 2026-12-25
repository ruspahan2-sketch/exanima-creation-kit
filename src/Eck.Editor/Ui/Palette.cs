using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System.Numerics;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>A thing of the library: a tile that can be put into the scene.</summary>
public sealed class PaletteTile
{
    /// <summary>One word for the same thing always («item|31»): what is chosen stays chosen when the list is made anew.</summary>
    public required string Key { get; init; }
    public required string Title { get; init; }
    /// <summary>What stands under the picture («Рычаг», on the next line «Lever A01»); null — the title.</summary>
    public string? Caption { get; init; }
    /// <summary>A second line of small print («оружие · G31»).</summary>
    public string Note { get; init; } = "";
    /// <summary>The parts of its section it is in («Оружие», «Свои»).</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];
    /// <summary>More words the search finds it by.</summary>
    public string Words { get; init; } = "";
    /// <summary>A sign before the title: ★ — the project's own, ● — changed in the project.</summary>
    public string Badge { get; init; } = "";
    /// <summary>Asks for the picture; the call gives back what takes the request away again.</summary>
    public Func<Action<Bitmap?>, Action>? Picture { get; init; }
    /// <summary>The thing itself: for the stage on the right and the ghost under the pointer.</summary>
    public Func<ModelLibrary, Task<StageScene?>>? Scene { get; init; }
    /// <summary>How its ghost lies under the pointer; null — standing.</summary>
    public Func<StageScene, Matrix4x4>? Turn { get; init; }
    /// <summary>Puts it into the open level at a point (null — the middle of the view); the answer — why not, null — it is put.</summary>
    public required Func<Vector3?, string?> Put { get; init; }
    /// <summary>The same for a point of a wall and the way the wall looks; null — it goes to the floor before the wall.</summary>
    public Func<Vector3, Vector3, string?>? OnWall { get; init; }
    /// <summary>Where it jumps to from a point of the scene (a door — into the doorway near by); null — nowhere.</summary>
    public Func<Vector3, Matrix4x4?>? Snap { get; init; }
    /// <summary>The tip: what it is and what it does in the game.</summary>
    public string? Tip { get; init; }
    /// <summary>What the tile stands for in the editor (an item's row, a race's number).</summary>
    public object? Tag { get; init; }
}

/// <summary>A section of the library («Предметы», «Расы» …): its tiles are asked for each time it is shown.</summary>
/// <param name="Tiles">The tiles now; null — still being read (<see cref="Palette.Refresh"/> is called when they are there).</param>
/// <param name="Groups">The names for its filter; empty — it has none.</param>
/// <param name="Empty">What to say when there is nothing.</param>
public sealed record PaletteSection(string Title, string Tip, Func<IReadOnlyList<PaletteTile>?> Tiles, IReadOnlyList<string> Groups, string Empty);

/// <summary>
/// The library (0.9.50): everything that can be put into the scene, as pictures by sections. A click shows the thing on the
/// right, a double click puts it into the middle of the view, a drag — where the button is let go over the 3D view (the main
/// window shows the thing under the pointer meanwhile, <see cref="Dragging"/>).
/// </summary>
public sealed class Palette : DockPanel
{
    private const double TileWidth = 80;

    private readonly IReadOnlyList<PaletteSection> _sections;
    private readonly WrapPanel _chips = new() { Margin = new Thickness(6, 6, 6, 2) };
    private readonly TextBox _search = new() { PlaceholderText = "Поиск", Margin = new Thickness(8, 2, 8, 4) };
    private readonly ComboBox _group = new() { Margin = new Thickness(8, 0, 8, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _count = Ui.Text("", 11, Ui.Dim);
    private readonly ItemsControl _rows;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty = Ui.Text("", 12, Ui.Dim);
    private readonly DispatcherTimer _searchDelay;
    private readonly List<ToggleButton> _chipButtons = new();
    private List<PaletteTile> _tiles = new();
    private int _columns = 3;
    private bool _filling;

    public Palette(IReadOnlyList<PaletteSection> sections)
    {
        _sections = sections;
        Background = Ui.PanelBack;
        foreach (var s in sections)
        {
            var chip = Ui.Toggle(s.Title, flat: true, s.Tip);
            chip.Margin = new Thickness(1);
            chip.Click += (_, _) => Open(s.Title);
            _chipButtons.Add(chip);
            _chips.Children.Add(chip);
        }
        _searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _searchDelay.Tick += (_, _) =>
        {
            _searchDelay.Stop();
            Refresh();
        };
        _search.TextChanged += (_, _) =>
        {
            if (_filling)
                return;
            _searchDelay.Stop();
            _searchDelay.Start();
        };
        _group.SelectionChanged += (_, _) =>
        {
            if (!_filling)
                Refresh();
        };
        _rows = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<TileLine>((line, _) => line == null ? new Border() : new LineView(this, line), supportsRecycling: false),
        };
        _scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll.SizeChanged += (_, _) => FitColumns();
        _count.Margin = new Thickness(10, 0, 8, 4);
        _empty.Margin = new Thickness(12);
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.IsVisible = false;
        foreach (var c in new Control[] { _chips, _search, _group, _count })
        {
            SetDock(c, Dock.Top);
            Children.Add(c);
        }
        var body = new Panel();
        body.Children.Add(_scroll);
        body.Children.Add(_empty);
        Children.Add(body);
        Section = sections[0];
        ShowChips();
    }

    /// <summary>A tile was clicked.</summary>
    public event Action<PaletteTile>? Chosen;
    /// <summary>A tile was double clicked: put it into the middle of the view.</summary>
    public event Action<PaletteTile>? Activated;
    /// <summary>A tile is being dragged with the left button held (the pointer is caught by the library).</summary>
    public event Action<PaletteTile, PointerEventArgs>? Dragging;
    /// <summary>The button was let go: put it where the pointer is.</summary>
    public event Action<PaletteTile, PointerEventArgs>? Dropped;
    /// <summary>The drag ended without putting anything (Esc, the pointer lost).</summary>
    public event Action? DragCancelled;

    public PaletteSection Section { get; private set; }
    public IReadOnlyList<PaletteSection> Sections => _sections;
    /// <summary>The tiles shown now, in order.</summary>
    public IReadOnlyList<PaletteTile> Tiles => _tiles;
    public PaletteTile? Current { get; private set; }
    public string SearchText
    {
        get => _search.Text ?? "";
        set
        {
            _filling = true;
            _search.Text = value;
            _filling = false;
            _searchDelay.Stop();
            Refresh();
        }
    }
    /// <summary>The group shown («Все» — index 0).</summary>
    public int GroupIndex
    {
        get => _group.SelectedIndex;
        set => _group.SelectedIndex = value;
    }
    public void FocusSearch() => _search.Focus();

    /// <summary>The tiles on the screen now (the self-test looks whether they are drawn).</summary>
    public IEnumerable<TileView> Views => _rows.GetRealizedContainers().SelectMany(c => c is ContentPresenter { Child: LineView l } ? l.Children.OfType<TileView>() : []);

    /// <summary>Shows a section by its title.</summary>
    public void Open(string title)
    {
        if (_sections.FirstOrDefault(s => s.Title == title) is not { } section)
            return;
        bool other = section != Section;
        Section = section;
        ShowChips();
        if (other)
        {
            _filling = true;
            _group.ItemsSource = section.Groups.Count > 0 ? section.Groups.Prepend("Все").ToList() : null;
            _group.SelectedIndex = section.Groups.Count > 0 ? 0 : -1;
            _filling = false;
            _scroll.Offset = default;
        }
        Refresh();
    }

    private void ShowChips()
    {
        for (int i = 0; i < _sections.Count; i++)
            _chipButtons[i].IsChecked = _sections[i] == Section;
        _group.IsVisible = Section.Groups.Count > 0;
        if (_group.IsVisible && _group.ItemsSource == null)
        {
            _filling = true;
            _group.ItemsSource = Section.Groups.Prepend("Все").ToList();
            _group.SelectedIndex = 0;
            _filling = false;
        }
        _search.PlaceholderText = $"Поиск: {Section.Title.ToLowerInvariant()}";
    }

    /// <summary>The section's tiles anew (the project, the level or the search changed); the place in the list stays.</summary>
    public void Refresh()
    {
        var all = Section.Tiles();
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? group = Section.Groups.Count > 0 && _group.SelectedIndex > 0 ? Section.Groups[_group.SelectedIndex - 1] : null;
        _tiles = (all ?? []).Where(t => (group == null || t.Groups.Contains(group)) && words.All(w =>
            SearchList.Heard(t.Title).Contains(w, StringComparison.CurrentCultureIgnoreCase) || SearchList.Heard(t.Note).Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
            t.Words.Contains(w, StringComparison.CurrentCultureIgnoreCase) || t.Caption != null && SearchList.Heard(t.Caption).Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _count.Text = all == null ? "" : _tiles.Count == all.Count ? $"{_tiles.Count:N0} · щелчок — посмотреть, перетащите в сцену" : $"{_tiles.Count:N0} из {all.Count:N0}";
        _empty.Text = all == null ? "Читаю файлы игры…" : all.Count == 0 ? Section.Empty : "Ничего не нашлось.";
        _empty.IsVisible = _tiles.Count == 0;
        if (Current != null)
            Current = _tiles.FirstOrDefault(t => t.Key == Current.Key) ?? Current;
        FillRows();
    }

    /// <summary>Marks a tile as the chosen one and brings it onto the screen; false — it is not in the list shown.</summary>
    public bool Choose(string key)
    {
        int at = _tiles.FindIndex(t => t.Key == key);
        if (at < 0)
            return false;
        Current = _tiles[at];
        foreach (var v in Views)
            v.Mark();
        _rows.ScrollIntoView(at / _columns);
        return true;
    }

    private void FitColumns()
    {
        int n = Math.Max(2, (int)((_scroll.Bounds.Width - 14) / TileWidth));
        if (n == _columns)
            return;
        _columns = n;
        FillRows();
    }

    private void FillRows()
    {
        var offset = _scroll.Offset;
        _rows.ItemsSource = _tiles.Chunk(_columns).Select(c => new TileLine(c, _columns)).ToList();
        _scroll.Offset = offset;
    }

    /// <summary>One line of tiles across the panel.</summary>
    private sealed record TileLine(PaletteTile[] Tiles, int Columns);

    private sealed class LineView : UniformGrid
    {
        public LineView(Palette owner, TileLine line)
        {
            Columns = line.Columns;
            Rows = 1;
            Margin = new Thickness(4, 0, 10, 0);
            foreach (var t in line.Tiles)
                Children.Add(new TileView(owner, t));
        }
    }

    /// <summary>A tile: the picture and the name. The left button takes it.</summary>
    public sealed class TileView : Border
    {
        private readonly Palette _owner;
        private readonly Image _image = new() { Stretch = Stretch.Uniform, Height = 72, IsHitTestVisible = false };
        private Action? _forget;
        private Point? _pressed;
        private bool _drags;

        public TileView(Palette owner, PaletteTile tile)
        {
            _owner = owner;
            Tile = tile;
            Margin = new Thickness(2);
            Padding = new Thickness(3);
            BorderThickness = new Thickness(1);
            Background = Brushes.Transparent;
            var name = Ui.Text(tile.Badge + string.Join('\n', (tile.Caption ?? tile.Title).Split('\n').Select(Broken)), 11);
            name.Margin = new Thickness(-4, 0);
            name.TextWrapping = TextWrapping.Wrap;
            name.TextAlignment = TextAlignment.Center;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxLines = tile.Caption != null ? 3 : 2;
            name.HorizontalAlignment = HorizontalAlignment.Stretch;
            name.IsHitTestVisible = false;
            var picture = new Panel { Children = { _image } };
            if (tile.Picture == null)
            {
                var none = Ui.Text("нет модели\nв игре", 10, Ui.Dim);
                none.TextAlignment = TextAlignment.Center;
                none.VerticalAlignment = VerticalAlignment.Center;
                none.HorizontalAlignment = HorizontalAlignment.Center;
                picture.Children.Add(none);
            }
            Child = new StackPanel { Spacing = 2, Children = { new Border { Child = picture, Background = Ui.TileBack, Height = 72 }, name } };
            ToolTip.SetTip(this, tile.Title + (tile.Note.Length > 0 ? "\n" + tile.Note : "") + (tile.Tip != null ? "\n" + tile.Tip : "") +
                                 "\n\nПеретащите в 3D-вид; двойной щелчок — в середину вида");
            ToolTip.SetShowDelay(this, 700);
            Mark();
        }

        /// <summary>A long word broken by a hyphen after a vowel: ten letters go across a tile, and a word cut anywhere reads badly.</summary>
        internal static string Broken(string title) => string.Join(' ', Tongue.T(title).Replace('_', ' ').Split(' ').Select(w =>
        {
            const int across = 10;
            if (w.Length <= across || w.Contains('-'))
                return w;
            bool Vowel(char c) => "аеёиоуыэюяaeiouy".Contains(char.ToLowerInvariant(c));
            for (int i = across - 1; i >= 4; i--)
                if (Vowel(w[i - 1]) && char.IsLetter(w[i]) && !Vowel(w[i]) && w.Length - i >= 3)
                    return w[..i] + "- " + w[i..];
            return w;
        }));

        public PaletteTile Tile { get; }
        /// <summary>The picture, when it has come.</summary>
        public Bitmap? Picture => _image.Source as Bitmap;

        public void Mark()
        {
            bool on = _owner.Current?.Key == Tile.Key;
            BorderBrush = on ? Ui.Chosen : IsPointerOver ? Ui.Dim : Brushes.Transparent;
            Background = on ? Ui.ChosenBack : Brushes.Transparent;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (_image.Source == null)
                _forget = Tile.Picture?.Invoke(b => _image.Source = b);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _forget?.Invoke();
            _forget = null;
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);
            Mark();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            Mark();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                _pressed = null;
                _owner.Activated?.Invoke(Tile);
                return;
            }
            _pressed = e.GetPosition(this);
            _drags = false;
            e.Pointer.Capture(this);
            _owner.Current = Tile;
            foreach (var v in _owner.Views)
                v.Mark();
            _owner.Chosen?.Invoke(Tile);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_pressed is not { } from)
                return;
            var d = e.GetPosition(this) - from;
            if (!_drags && Math.Abs(d.X) + Math.Abs(d.Y) < 6)
                return;
            _drags = true;
            ToolTip.SetIsOpen(this, false);
            _owner.Dragging?.Invoke(Tile, e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            bool drags = _drags && _pressed != null;
            _pressed = null;
            _drags = false;
            e.Pointer.Capture(null);
            if (drags)
                _owner.Dropped?.Invoke(Tile, e);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (_drags)
            {
                _drags = false;
                _pressed = null;
                _owner.DragCancelled?.Invoke();
            }
        }
    }

    /// <summary>Esc while something is dragged.</summary>
    public void CancelDrag() => DragCancelled?.Invoke();
}
