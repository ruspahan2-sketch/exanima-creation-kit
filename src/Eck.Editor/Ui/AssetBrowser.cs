using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// «Файлы»: every resource of the game's 12 packages in one list — search by name, a package and a type
/// filter, a small picture for models and textures. Choosing a row raises <see cref="Selected"/> (the preview on
/// the right shows it). The list is virtual: only the rows on screen exist, their pictures are asked for as they
/// appear.
/// </summary>
public sealed class AssetBrowser : DockPanel
{
    private readonly Thumbnails _thumbs;
    private readonly TextBox _search;
    private readonly ComboBox _package, _kind;
    private readonly TextBlock _count;
    private readonly ListBox _list;
    private readonly DispatcherTimer _searchDelay;
    private readonly List<string> _packages = new();
    private AssetCatalog? _catalog;
    private bool _filling;
    private int _generation;

    public AssetBrowser(Thumbnails thumbs)
    {
        _thumbs = thumbs;
        Background = Ui.PanelBack;
        _search = new TextBox
        {
            PlaceholderText = "Поиск по имени: torch, sword, chair… (или: stair|ramp)",
            Margin = new Thickness(6, 6, 6, 3),
        };
        _searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _searchDelay.Tick += (_, _) =>
        {
            _searchDelay.Stop();
            Refill();
        };
        _search.TextChanged += (_, _) =>
        {
            _searchDelay.Stop();
            _searchDelay.Start();
        };
        _package = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 3), MaxDropDownHeight = 520 };
        ToolTip.SetTip(_package, "Пакет игры (файл .rpk в папке игры)");
        _package.SelectionChanged += (_, _) =>
        {
            if (_filling)
                return;
            UpdateKindCounts();
            Refill();
        };
        _kind = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 3) };
        ToolTip.SetTip(_kind, "Только ресурсы этого типа");
        _kind.SelectionChanged += (_, _) =>
        {
            if (!_filling)
                Refill();
        };
        _count = Ui.Text("Ресурсы игры загружаются…", 12, Ui.Dim);
        _count.Margin = new Thickness(8, 2, 8, 4);
        _list = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<AssetInfo>((_, _) => new AssetRow(_thumbs), supportsRecycling: true),
        };
        _list.SelectionChanged += (_, _) => Selected?.Invoke(_list.SelectedItem as AssetInfo);

        var top = new StackPanel();
        top.Children.Add(_search);
        top.Children.Add(_package);
        top.Children.Add(_kind);
        top.Children.Add(_count);
        SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(_list);
    }

    /// <summary>
    /// Shows one package and a search at once (all types): «Лестницы и пандусы» puts Objlib.rpk and
    /// <see cref="AssetCatalog.StairsSearch"/> here. False while the catalog is still being read.
    /// </summary>
    public bool ShowPreset(string? package, string search)
    {
        if (_catalog == null)
            return false;
        bool was = _filling;
        _filling = true;
        try
        {
            int index = package == null ? 0 : _packages.FindIndex(p => p.Equals(package, StringComparison.OrdinalIgnoreCase)) + 1;
            _package.SelectedIndex = Math.Max(0, index);
            UpdateKindCounts();
            _kind.SelectedIndex = 0;
            _searchDelay.Stop();
            _search.Text = search;
            _searchDelay.Stop();
        }
        finally
        {
            _filling = was;
        }
        Refill();
        return true;
    }

    /// <summary>A row was chosen (null — the choice was cleared).</summary>
    public event Action<AssetInfo?>? Selected;
    /// <summary>The list of the game's resources is ready (or failed: <see cref="Catalog"/> is null).</summary>
    public event Action? CatalogReady;

    public AssetCatalog? Catalog => _catalog;
    public bool Loading { get; private set; }
    public AssetInfo? Current => _list.SelectedItem as AssetInfo;
    public IReadOnlyList<AssetInfo> Shown => _list.ItemsSource as IReadOnlyList<AssetInfo> ?? [];
    public ListBox List => _list;

    public void SetGame(GameData? game)
    {
        int generation = ++_generation;
        _catalog = null;
        _list.ItemsSource = null;
        if (game == null)
        {
            _count.Text = "Игра не найдена — показывать нечего.";
            Loading = false;
            return;
        }
        Loading = true;
        _count.Text = "Читаю список ресурсов игры…";
        Task.Run(() => AssetCatalog.Build(game)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (generation != _generation)
                return;
            Loading = false;
            if (t.IsFaulted)
            {
                _count.Text = "Список ресурсов не прочитан: " + t.Exception?.GetBaseException().Message;
                Log.Error("assets", "Список ресурсов не прочитан", t.Exception?.GetBaseException());
                CatalogReady?.Invoke();
                return;
            }
            _catalog = t.Result;
            FillFilters();
            Refill();
            Log.Info("assets", $"Ресурсов игры: {_catalog.Items.Count} в {_packages.Count} пакетах");
            CatalogReady?.Invoke();
        }));
    }

    /// <summary>
    /// The project's own models changed (0.9.48): the list has them as they are now, first, in a package of their own.
    /// The filters stay as they were.
    /// </summary>
    public void RefreshOwn(GameData game, Func<string, string?> title)
    {
        if (_catalog == null)
            return;
        var (package, kind) = (PackageFilter, _kind.SelectedIndex);
        _catalog = _catalog.WithOwn(game, title);
        FillFilters();
        _filling = true;
        try
        {
            _package.SelectedIndex = package == null ? 0 : _packages.FindIndex(p => p.Equals(package, StringComparison.OrdinalIgnoreCase)) + 1;
            UpdateKindCounts();
            _kind.SelectedIndex = Math.Max(0, kind);
        }
        finally
        {
            _filling = false;
        }
        Refill();
    }

    private void FillFilters()
    {
        _filling = true;
        try
        {
            _packages.Clear();
            _packages.AddRange(_catalog!.Items.Select(a => a.Path.Package).Distinct(StringComparer.OrdinalIgnoreCase));
            var items = new List<string> { $"Все пакеты — {_catalog.Items.Count:N0}" };
            foreach (var p in _packages)
            {
                int n = _catalog.Items.Count(a => a.Path.Package.Equals(p, StringComparison.OrdinalIgnoreCase));
                // the count first: a narrow panel cuts the end of the line
                items.Add($"{Path.GetFileNameWithoutExtension(p)} ({n:N0}) — {AssetCatalog.PackageTitle(p)}");
            }
            _package.ItemsSource = items;
            _package.SelectedIndex = 0;
            UpdateKindCounts();
        }
        finally
        {
            _filling = false;
        }
    }

    private string? PackageFilter => _package.SelectedIndex > 0 && _package.SelectedIndex <= _packages.Count ? _packages[_package.SelectedIndex - 1] : null;
    private string? KindFilter => _kind.SelectedIndex > 0 && _kind.SelectedIndex <= AssetCatalog.KindGroups.Length ? AssetCatalog.KindGroups[_kind.SelectedIndex - 1] : null;

    /// <summary>The type list counts what the chosen package holds.</summary>
    private void UpdateKindCounts()
    {
        if (_catalog == null)
            return;
        var package = PackageFilter;
        var inPackage = _catalog.Items.Where(a => package == null || a.Path.Package.Equals(package, StringComparison.OrdinalIgnoreCase)).ToList();
        var counts = inPackage.GroupBy(AssetCatalog.KindGroup).ToDictionary(g => g.Key, g => g.Count());
        int selected = Math.Max(0, _kind.SelectedIndex);
        bool was = _filling;
        _filling = true;
        try
        {
            var items = new List<string> { $"Все типы — {inPackage.Count:N0}" };
            items.AddRange(AssetCatalog.KindGroups.Select(g => $"{g} — {counts.GetValueOrDefault(g):N0}"));
            _kind.ItemsSource = items;
            _kind.SelectedIndex = selected;
        }
        finally
        {
            _filling = was;
        }
    }

    private void Refill()
    {
        if (_catalog == null)
            return;
        var package = PackageFilter;
        var kind = KindFilter;
        var search = _search.Text;
        var current = Current;
        var items = _catalog.Items.Where(a =>
                (package == null || a.Path.Package.Equals(package, StringComparison.OrdinalIgnoreCase))
                && (kind == null || AssetCatalog.KindGroup(a) == kind)
                && AssetCatalog.Matches(a, search))
            .ToList();
        _list.ItemsSource = items;
        if (current != null && items.Contains(current))
            _list.SelectedItem = current;
        _count.Text = items.Count == _catalog.Items.Count
            ? $"Всего ресурсов: {items.Count:N0}. Стрелки ↑ ↓ — листать, справа — просмотр."
            : $"Найдено {items.Count:N0} из {_catalog.Items.Count:N0}";
    }

    /// <summary>Shows a given filter (the self-test, "show in resources"): package file name or null, type group or null, search text.</summary>
    public void Filter(string? package, string? kindGroup, string search)
    {
        if (_catalog == null)
            return;
        _filling = true;
        try
        {
            int p = package == null ? 0 : _packages.FindIndex(x => x.Equals(package, StringComparison.OrdinalIgnoreCase)) + 1;
            _package.SelectedIndex = Math.Max(0, p);
            UpdateKindCounts();
            int k = kindGroup == null ? 0 : Array.IndexOf(AssetCatalog.KindGroups, kindGroup) + 1;
            _kind.SelectedIndex = Math.Max(0, k);
            _search.Text = search;
        }
        finally
        {
            _filling = false;
        }
        _searchDelay.Stop();
        Refill();
    }

    /// <summary>Chooses a resource in the list (clearing filters that hide it); false — no such resource.</summary>
    public bool Reveal(AssetPath path)
    {
        var item = _catalog?.Items.FirstOrDefault(a => a.Path == path);
        if (item == null)
            return false;
        if (!Shown.Contains(item))
            Filter(null, null, "");
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
        return true;
    }

    public void FocusSearch() => _search.Focus();

    // ---------------------------------------------------------------- rows

    /// <summary>The colour and sign of a kind, shown while (or instead of) the picture.</summary>
    public static (IBrush Back, string Sign) Badge(AssetInfo a) => AssetCatalog.KindGroup(a) switch
    {
        "Модели" => (new SolidColorBrush(Color.FromRgb(0x3A, 0x4E, 0x6A)), "3D"),
        "Уровни" => (new SolidColorBrush(Color.FromRgb(0x5A, 0x48, 0x2E)), "УР"),
        "Текстуры" => (new SolidColorBrush(Color.FromRgb(0x3E, 0x5A, 0x3C)), "▦"),
        "Звуки" => (new SolidColorBrush(Color.FromRgb(0x5E, 0x3A, 0x5A)), "♪"),
        "Материалы" => (new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4A)), "M"),
        _ => (new SolidColorBrush(Color.FromRgb(0x38, 0x36, 0x34)), "•"),
    };

    public static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:F0} КБ",
        _ => $"{bytes / 1048576.0:F1} МБ",
    };

    /// <summary>One row: picture (or the kind's sign), name, kind · size · package. Reused for other rows as the list scrolls.</summary>
    private sealed class AssetRow : Grid
    {
        private const double PictureSize = 52;
        private readonly Thumbnails _thumbs;
        private readonly Image _image = new() { Width = PictureSize, Height = PictureSize, Stretch = Stretch.Uniform };
        private readonly Border _badge;
        private readonly TextBlock _sign = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Gainsboro,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _name = Ui.Text("", 13, Brushes.White);
        private readonly TextBlock _details = Ui.Text("", 11, Ui.Dim);
        private readonly Action<AssetInfo, Bitmap?> _onPicture;
        private AssetInfo? _asset;

        public AssetRow(Thumbnails thumbs)
        {
            _thumbs = thumbs;
            _onPicture = OnPicture;
            ColumnDefinitions = new ColumnDefinitions($"{PictureSize + 8},*");
            Height = PictureSize + 4;
            _badge = new Border
            {
                Width = PictureSize,
                Height = PictureSize,
                CornerRadius = new CornerRadius(3),
                Child = _sign,
                ClipToBounds = true,
            };
            var picture = new Panel { Width = PictureSize, Height = PictureSize, HorizontalAlignment = HorizontalAlignment.Left };
            picture.Children.Add(_badge);
            picture.Children.Add(_image);
            _name.TextTrimming = TextTrimming.CharacterEllipsis;
            _details.TextTrimming = TextTrimming.CharacterEllipsis;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
            text.Children.Add(_name);
            text.Children.Add(_details);
            SetColumn(text, 1);
            Children.Add(picture);
            Children.Add(text);
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            Bind(DataContext as AssetInfo);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (_asset != null)
                _thumbs.Cancel(_asset, _onPicture);
        }

        private void Bind(AssetInfo? a)
        {
            if (ReferenceEquals(a, _asset))
                return;
            if (_asset != null)
                _thumbs.Cancel(_asset, _onPicture);
            _asset = a;
            _image.Source = null;
            if (a == null)
                return;
            _name.Text = a.Title ?? a.Name;
            _details.Text = $"{(a.IsLevel ? "Уровень" : AssetKinds.Describe(a.Kind))} · {SizeText(a.Size)} · {a.Path.PackageStem}" +
                            (a.Path.Inner != null ? "/" + a.Path.Entry : "");
            ToolTip.SetTip(this, a.Path.ToString());
            var (back, sign) = Badge(a);
            _badge.Background = back;
            _sign.Text = sign;
            if (_thumbs.TryGet(a) is { } ready)
                _image.Source = ready;
            else if (Thumbnails.Supports(a))
                _thumbs.Request(a, _onPicture);
        }

        private void OnPicture(AssetInfo a, Bitmap? picture)
        {
            if (ReferenceEquals(a, _asset) && picture != null)
                _image.Source = picture;
        }
    }
}
