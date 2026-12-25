using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>What the brush of the ground does (Ctrl — the other way round).</summary>
public enum GroundTool
{
    /// <summary>Hills (Ctrl — hollows).</summary>
    Raise,
    Smooth,
    /// <summary>To the height of the place the stroke began at.</summary>
    Level,
    Rough,
    /// <summary>Grass, stones, sand… (Ctrl — back to the bare ground of the set).</summary>
    Paint,
    /// <summary>A hollow with water (Ctrl — the water goes).</summary>
    Water,
    /// <summary>Holes one falls through (Ctrl — closed again).</summary>
    Hole,
    /// <summary>A cell with a floor of a set again (Ctrl — ground).</summary>
    Floor,
}

/// <summary>
/// The brush of the ground (T; 0.9.70, the user's point 52): hills, hollows, grass, stones, water — the game's own terrain, painted where one points. The brush works as long as the left button is held; one
/// stroke is one step of the undo. A cell with a stone floor under the brush becomes ground by itself: the game has either the one or the other in a cell.
/// </summary>
public sealed partial class MainWindow
{
    private GroundPaint? _groundPaint;
    private Control? _groundPanel, _groundSetRow, _groundWaterRow;
    private TextBlock? _groundText, _groundSizeText, _groundForceText;
    private WrapPanel? _groundTiles;
    private ComboBox? _groundSetBox;
    private Slider? _groundSize, _groundForce;
    private bool _groundSync;
    private readonly Dictionary<GroundTool, ToggleButton> _groundButtons = [];
    private readonly Dictionary<bool, ToggleButton> _groundWaters = [];
    /// <summary>The water the brush pours: the sea, with waves that go to the shore, or a still one.</summary>
    private bool _groundSea;
    private readonly Dictionary<string, Border> _groundChoices = new(StringComparer.OrdinalIgnoreCase);
    private GroundTool _groundTool = GroundTool.Raise;
    private string? _groundLayer;
    /// <summary>The radius of the brush, cm, and how strong it is, 0…1.</summary>
    private float _groundRadius = 250, _groundStrength = 0.4f;
    private List<(string File, string Name, string About)>? _groundSets;
    private object? _groundSetsGame;
    private GroundSet? _groundShown;

    /// <summary>The set a new ground gets when nothing else was chosen: the richest one.</summary>
    private string _groundSetChoice = "UWB6G";

    /// <summary>The brush of the ground is on.</summary>
    public bool GroundOn => _groundPaint != null && _view.Brush == _groundPaint;
    public GroundTool GroundToolNow => _groundTool;
    public string? GroundLayerNow => _groundLayer;
    internal GroundPaint? GroundBrush => GroundOn ? _groundPaint : null;
    /// <summary>The ground of the level in the view (the self-test).</summary>
    public GroundView? GroundShown => _builder?.Ground;

    private Control GroundOverlay()
    {
        _groundText = Ui.Text("", 12);
        _groundText.TextWrapping = TextWrapping.Wrap;
        _groundText.Margin = new Thickness(0, 0, 0, 8);
        var tools = new WrapPanel();
        foreach (var (tool, text, tip) in new[]
                 {
                     (GroundTool.Raise, "Поднять", "Холмы: держите левую кнопку — земля растёт. Ctrl — опускать"),
                     (GroundTool.Smooth, "Сгладить", "Убирает острые края и ступени"),
                     (GroundTool.Level, "Выровнять", "Всё под кистью — на высоту места, где начат мазок: площадки, дороги, насыпи"),
                     (GroundTool.Rough, "Неровности", "Мелкие бугры, как у утоптанной земли. Ctrl — тот же рисунок наоборот"),
                     (GroundTool.Paint, "Красить", "Трава, камни, скала, мостовая: картинки набора земли. Ctrl — стереть до голой земли"),
                     (GroundTool.Water, "Вода", "Роет ложбину и наливает её водой: стоячей или морской, с волнами. Начните мазок на готовой воде — та же вода. Ctrl — убрать воду"),
                     (GroundTool.Hole, "Дыра", "Дыра в земле: сквозь неё видно и можно провалиться. Ctrl — закрыть"),
                     (GroundTool.Floor, "Снова пол", "Клетка с каменным полом вместо земли. Ctrl — снова земля"),
                 })
        {
            var b = Ui.Toggle(text);
            b.MinWidth = 78;
            b.Margin = new Thickness(0, 0, 4, 4);
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => SetGroundTool(tool);
            _groundButtons[tool] = b;
            tools.Children.Add(b);
        }
        _groundSize = GroundSlider("ground-size", 0, 1, 0.01, "Размер кисти: [ и ] — меньше и больше");
        _groundForce = GroundSlider("ground-force", 0.05, 1, 0.05, "Сила: как быстро растёт холм, как густо ложится краска, как глубока вода");
        (_groundSizeText, _groundForceText) = (Ui.Text("", 12, Ui.Accent), Ui.Text("", 12, Ui.Accent));
        _groundSize.ValueChanged += (_, e) =>
        {
            if (!_groundSync && GroundOn)
                SetGroundRadius(RadiusOf(e.NewValue));
        };
        _groundForce.ValueChanged += (_, e) =>
        {
            if (!_groundSync && GroundOn)
                SetGroundStrength((float)e.NewValue);
        };
        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,64,18,Auto,*,64") };
        void Put(Control c, int column)
        {
            c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, column);
            numbers.Children.Add(c);
        }
        Put(Ui.Text("Размер", 12), 0);
        Put(_groundSize, 1);
        Put(_groundSizeText, 2);
        Put(Ui.Text("Сила", 12), 4);
        Put(_groundForce, 5);
        Put(_groundForceText, 6);
        _groundTiles = new WrapPanel();
        _groundSetBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 460, FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
        ToolTip.SetTip(_groundSetBox, "Из каких картинок земля этого уровня. У уровней игры набор свой — в нём записана их раскраска");
        _groundSetBox.SelectionChanged += (_, _) =>
        {
            if (!_groundSync && _groundSetBox.SelectedIndex is >= 0 and var i && _groundSets is { } sets && i < sets.Count)
                SetGroundSet(sets[i].File);
        };
        var setRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var setLabel = Ui.Text("Набор земли", 12);
        setLabel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_groundSetBox, 1);
        _groundSetRow = setRow;
        setRow.Children.Add(setLabel);
        setRow.Children.Add(_groundSetBox);
        var waters = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (sea, text, tip) in new[]
                 {
                     (false, "Стоячая", "Лужа, пруд, озеро: тихая вода, пена узкой каймой у берега"),
                     (true, "Морская", "Море у берега: волны идут к берегу, разбиваются и накатывают на песок; что плавает, выносит на берег. Берег делайте пологим"),
                 })
        {
            var b = Ui.Toggle(text);
            (b.MinWidth, b.Margin, b.Tag) = (90, new Thickness(0, 0, 4, 0), sea ? "ground-sea" : "ground-still");
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => SetGroundSea(sea);
            _groundWaters[sea] = b;
            waters.Children.Add(b);
        }
        _groundWaterRow = waters;
        var done = Ui.Button("Готово  (T)", () => SetGroundBrush(false), "Выключить кисть: левая кнопка снова выбирает и двигает объекты");
        done.VerticalAlignment = VerticalAlignment.Top;
        var head = new DockPanel();
        DockPanel.SetDock(done, Dock.Right);
        head.Children.Add(done);
        head.Children.Add(tools);
        // where the tool line of G / R goes (the brush ends those): under the camera's title, clear of the axes
        if (GameLook.On)
        {
            var window = new GameWindow
            {
                Title = "Кисть: земля", Margin = new Thickness(4, 50, 116, 4), MaxWidth = 910, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                Child = Ui.Column(6, head, numbers, waters, _groundTiles, setRow, _groundText),
            };
            window.CloseRequested += (_, _) => SetGroundBrush(false);
            return _groundPanel = window;
        }
        return _groundPanel = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x14, 0x22, 0x18)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x8A, 0x52)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6), Margin = new Thickness(8, 54, 120, 8), MaxWidth = 890, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, IsVisible = false, Child = Ui.Column(6, Ui.Text("Кисть: земля", 14, BrushInk, FontWeight.SemiBold), head, numbers, waters, _groundTiles, setRow, _groundText),
        };
    }

    private static Slider GroundSlider(string tag, double min, double max, double step, string tip)
    {
        var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true, Margin = new Thickness(8, 0), Tag = tag };
        ToolTip.SetTip(s, tip);
        return s;
    }

    // the slider goes from 30 cm to 20 m, each step so many times larger
    private static float RadiusOf(double at) => 30 * MathF.Pow(2000f / 30, (float)at);
    private static double SliderOf(float radius) => Math.Log(radius / 30) / Math.Log(2000.0 / 30);

    /// <summary>The brush of the ground on or off (T).</summary>
    public void SetGroundBrush(bool on)
    {
        if (!on)
        {
            _groundPaint?.Stop();
            if (_groundPaint != null && _view.Brush == _groundPaint)
                _view.Brush = null;
            _groundPaint = null;
            _world.ToolLines.Clear();
            if (_groundPanel != null)
                _groundPanel.IsVisible = false;
            _view.Redraw();
            return;
        }
        if (GroundOn)
            return;
        if (_doc is not { Grid: { } grid } doc || _level == null || _game == null || _builder == null)
        {
            _status.Text = "Кисть земли работает в открытом уровне со своей сеткой: в стартовой комнате или в уровне игры.";
            return;
        }
        if (doc.Ground == null)
        {
            // a level without any: a flat one, of which nothing is seen until the brush touches a cell
            if (Ground.New(grid, _groundSetChoice) is not { } laid)
            {
                _status.Text = $"В этом уровне земли быть не может: его сетка {grid.Width} × {grid.Height} не ложится на участки земли игры (по восемь клеток).";
                return;
            }
            doc.TakeGround(laid, null);
            _builder.AddGround(_level.Path, grid, laid, () => doc.Placements.Select(p => (p.Name.Text, p.LocalMatrix)).ToList());
        }
        SetBrush(false);
        SetPhysics(false);
        _view.EndTool(false);
        Select(null);
        foreach (var name in grid.WallSets.Concat(grid.FloorSets).Select(n => n.Text))
            SetPieces(name);
        _groundPaint = new GroundPaint(this);
        _view.Brush = _groundPaint;
        if (_groundPanel != null)
            _groundPanel.IsVisible = true;
        FillGroundSets();
        SetGroundTool(_groundTool);
        SetGroundRadius(_groundRadius);
        SetGroundStrength(_groundStrength);
        FollowGround();
        _status.Text = "Кисть земли: держите левую кнопку и ведите; Ctrl — наоборот; [ и ] — размер; один мазок — одна правка (Ctrl+Z). Средняя и правая кнопки — камера. T или «Готово» — выключить.";
        Log.Info("ground", $"Кисть земли включена: набор {doc.Ground!.File.Palette}, {(doc.Ground.IsNew ? "земля проекта" : "земля игры")}, {doc.Ground.Width} × {doc.Ground.Height} участков");
    }

    public void SetGroundTool(GroundTool tool)
    {
        _groundTool = tool;
        foreach (var (t, b) in _groundButtons)
        {
            b.IsChecked = t == tool;
            b.FontWeight = t == tool ? FontWeight.Bold : FontWeight.Normal;
            b.Foreground = t == tool ? BrushInk : Ui.Fore;
        }
        // the pictures and their set: only where they are asked for, the panel covers less of the scene
        foreach (var c in new[] { _groundTiles, _groundSetRow })
            if (c != null)
                c.IsVisible = tool == GroundTool.Paint;
        if (_groundWaterRow != null)
            _groundWaterRow.IsVisible = tool == GroundTool.Water;
        SetGroundSea(_groundSea);
        _groundPaint?.Refresh();
        _view.Redraw();
    }

    /// <summary>What water the brush pours: the sea or a still one.</summary>
    public void SetGroundSea(bool sea)
    {
        _groundSea = sea;
        foreach (var (kind, b) in _groundWaters)
        {
            b.IsChecked = kind == sea;
            b.FontWeight = kind == sea ? FontWeight.Bold : FontWeight.Normal;
            b.Foreground = kind == sea ? BrushInk : Ui.Fore;
        }
        GroundHelp();
    }

    /// <summary>The radius of the brush, cm.</summary>
    public void SetGroundRadius(float radius)
    {
        _groundRadius = Math.Clamp(radius, 30, 2000);
        _groundSync = true;
        if (_groundSize != null)
            _groundSize.Value = SliderOf(_groundRadius);
        if (_groundSizeText != null)
            _groundSizeText.Text = $"{_groundRadius * 2 / 100:0.0} м";
        _groundSync = false;
        _groundPaint?.Refresh();
    }

    public void SetGroundStrength(float strength)
    {
        _groundStrength = Math.Clamp(strength, 0.05f, 1);
        _groundSync = true;
        if (_groundForce != null)
            _groundForce.Value = _groundStrength;
        if (_groundForceText != null)
            _groundForceText.Text = $"{_groundStrength * 100:0} %";
        _groundSync = false;
        _groundPaint?.Refresh();
    }

    /// <summary>The paint the brush lays (a name of the set of the ground).</summary>
    public void SetGroundLayer(string? layer)
    {
        _groundLayer = layer;
        foreach (var (name, b) in _groundChoices)
        {
            bool here = name.Equals(layer, StringComparison.OrdinalIgnoreCase);
            b.BorderBrush = here ? Ui.Chosen : Brushes.Transparent;
            b.Background = here ? Ui.ChosenBack : Brushes.Transparent;
        }
        GroundHelp();
    }

    /// <summary>Another set of pictures for a ground of the project's own.</summary>
    public void SetGroundSet(string file)
    {
        _groundSetChoice = file;
        if (_doc is { Ground: { IsNew: true } ground } doc && !ground.File.Palette.Equals(file, StringComparison.OrdinalIgnoreCase))
        {
            if (doc.GroundChanges().Length == 0)
            {
                // nothing is painted with the old one: nothing to undo
                ground.File.Palette = file;
                _builder?.RepaintGround(file);
            }
            else
                doc.SetGroundPalette(file, $"Земля: набор «{GroundNames.OfSet(file)}»");
        }
        Dispatcher.UIThread.Post(() => _view.Focus());
    }

    private void FillGroundSets()
    {
        if (_groundSetBox == null || _game == null)
            return;
        if (_groundSets == null || _groundSetsGame != _game)
        {
            _groundSets = GroundNames.SetsOf(_game);
            _groundSetsGame = _game;
        }
        _groundSync = true;
        bool own = _doc?.Ground is { IsNew: true };
        string now = _doc?.Ground?.File.Palette ?? _groundSetChoice;
        _groundSetBox.ItemsSource = own ? _groundSets.Select(s => $"{s.Name}: {s.About}").ToList() : new List<string> { $"{GroundNames.OfSet(now)} — набор этого уровня игры" };
        _groundSetBox.SelectedIndex = own ? _groundSets.FindIndex(s => s.File.Equals(now, StringComparison.OrdinalIgnoreCase)) : 0;
        _groundSetBox.IsEnabled = own;
        _groundSync = false;
    }

    /// <summary>The pictures of the paints follow the set of the ground that is shown.</summary>
    private void FollowGround()
    {
        if (!GroundOn || _groundTiles == null)
            return;
        var set = _builder?.Ground?.Set;
        if (set != null && ReferenceEquals(set, _groundShown) && _groundTiles.Children.Count > 0)
            return;
        _groundTiles.Children.Clear();
        _groundChoices.Clear();
        _groundShown = set;
        if (set == null)
        {
            _groundTiles.Children.Add(Ui.Text(_builder?.Ground == null ? "Картинки земли читаются…" : "Набор земли этого уровня не прочитан: красить нечем.", 12, Ui.Dim));
            return;
        }
        foreach (var paint in set.Palette.Paints)
        {
            var hint = GroundNames.HintOf(set.Palette, paint);
            var picture = new Image { Source = GroundPictures.Of(set, paint), Width = 60, Height = 60 };
            var text = Ui.Text(GroundNames.OfPaint(paint), 11);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.TextAlignment = TextAlignment.Center;
            text.TextWrapping = TextWrapping.Wrap;
            text.Width = 74;
            var tile = new Border
            {
                BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), Padding = new Thickness(3), Margin = new Thickness(0, 0, 3, 3), Child = Ui.Column(2, picture, text),
                Cursor = new Cursor(StandardCursorType.Hand), Tag = "ground-" + paint,
            };
            ToolTip.SetTip(tile, GroundNames.OfPaint(paint) + (hint.Length > 0 ? ": " + hint : "") + $" ({paint})");
            tile.PointerPressed += (_, e) =>
            {
                SetGroundLayer(paint);
                e.Handled = true;
            };
            _groundChoices[paint] = tile;
            _groundTiles.Children.Add(tile);
        }
        SetGroundLayer(_groundLayer != null && _groundChoices.ContainsKey(_groundLayer) ? _groundLayer
            : set.Palette.Paints.FirstOrDefault(p => p.StartsWith("Grass", StringComparison.OrdinalIgnoreCase)) ?? set.Palette.Paints.FirstOrDefault());
        FillGroundSets();
        // the keys go to the view, not to the pictures
        Dispatcher.UIThread.Post(() => _view.Focus());
    }

    private void GroundHelp()
    {
        if (_groundText == null)
            return;
        const string stone = " Клетка с каменным полом под кистью сама становится землёй: в клетке у игры или пол, или земля.";
        _groundText.Text = _groundTool switch
        {
            GroundTool.Raise => "Держите левую кнопку — земля поднимается, Ctrl — опускается. Вещи, стоящие на ней, едут вместе с ней." + stone,
            GroundTool.Smooth => "Сглаживает бугры и ступени под кистью.",
            GroundTool.Level => "Ровняет всё под кистью по высоте места, где вы нажали кнопку.",
            GroundTool.Rough => "Мелкие бугры; сила — их высота. Ctrl — ямки вместо бугров.",
            GroundTool.Paint => (_groundLayer is { } l ? $"«{GroundNames.OfPaint(l)}»" + (_builder?.Ground?.Palette is { } p && GroundNames.HintOf(p, l) is { Length: > 0 } h ? $" — {h}" : "") + ". " : "") +
                                "Ctrl — стереть до голой земли набора." + stone,
            GroundTool.Water => (_groundSea ? "Море: роет дно и заливает; волны сами идут к берегу. Берите кисть побольше, а берег сгладьте: на пологом песке прибой виден лучше. "
                                    : "Роет ложбину и наливает водой чуть ниже края. ") +
                                "Сила — глубина, Ctrl — убрать воду. В игре по воде ходят медленнее, дерево плавает, факелы гаснут, а где вода выше рта — тонут.",
            GroundTool.Hole => "Вырезает землю: под ней пусто, туда можно упасть. Ctrl — закрыть.",
            _ => "Возвращает клетке каменный пол её комнаты. Ctrl — снова земля.",
        };
    }

    /// <summary>The ground changed in the document (a stroke, undo, redo, another set).</summary>
    private void GroundChanged(object record)
    {
        switch (record)
        {
            case GroundChange change:
                _builder?.Ground?.Refresh(change.Before.Concat(change.After).Select(p => (p.X, p.Z)));
                _builder?.Ground?.Pools();
                break;
            case Ground ground:
                _builder?.RepaintGround(ground.File.Palette);
                FillGroundSets();
                break;
        }
        _groundPaint?.Refresh();
    }

    /// <summary>How high the ground lies under a place; a floor of a set, and nothing at all, lie at 0.</summary>
    private float GroundUnder(Vector3 at) => _builder?.Ground?.HeightAt(at.X, at.Z) ?? 0;

    /// <summary>What stood on the ground goes up or down with it: things, creatures, the character. One edit; how many — the answer.</summary>
    private int GoWithGround(LevelDocument doc, GroundChange change, string text)
    {
        if (doc.Ground is not { } ground)
            return 0;
        var before = change.Before.ToDictionary(p => (p.X, p.Z));
        var after = change.After.ToDictionary(p => (p.X, p.Z));
        var go = new List<(object Record, Matrix4x4 To)>();
        IEnumerable<object> records = [.. doc.Placements, .. doc.Instances, .. doc.Creatures, .. doc.Start is { } start ? new object[] { start } : []];
        foreach (var record in records)
        {
            var at = LevelDocument.MatrixOf(record);
            var place = at.Translation;
            if (ground.HeightIn(before, place.X, place.Z) is not { } was || ground.HeightIn(after, place.X, place.Z) is not { } now || MathF.Abs(now - was) < 0.5f || place.Y - was is < -40 or > 130)
                continue;
            at.Translation = place + new Vector3(0, now - was, 0);
            go.Add((record, at));
        }
        if (go.Count > 0)
            doc.Batch(text, () =>
            {
                foreach (var (record, to) in go)
                    doc.Move(record, to, text);
            });
        return go.Count;
    }
}
