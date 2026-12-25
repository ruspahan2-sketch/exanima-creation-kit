using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>What the walls and floor brush paints.</summary>
public enum BrushMode
{
    /// <summary>Cells: floor with walls round it (Ctrl — remove cells).</summary>
    Floor,
    /// <summary>Walls between cells (Ctrl — open the side).</summary>
    Wall,
    /// <summary>Doorways in walls (Ctrl — back to a wall).</summary>
    Doorway,
    /// <summary>Half walls: the piece of wall at the nearer end of a side (Ctrl — take it away).</summary>
    HalfWall,
    /// <summary>Special pieces: corner cut, dead end, corridor, big arch (Ctrl — back to an ordinary cell).</summary>
    Special,
}

/// <summary>A choice of the special piece list: a type (<see cref="GridBrush.CornerCut"/>…) and its number in the set.</summary>
public sealed record SpecialChoice(int Type, int Number, string Text);

/// <summary>
/// The walls and floor brush (B): paints the level grid (chunk 0x3DED) with <see cref="GridBrush"/> — cells of floor
/// with walls round them, walls and doorways between cells. One stroke of the left button is one edit (Ctrl+Z); the
/// walls are built again from the grid the way the game builds them.
/// </summary>
public sealed partial class MainWindow
{
    private GridPaint? _paint;
    private Control? _brushPanel;
    private TextBlock? _brushText;
    private readonly Dictionary<BrushMode, ToggleButton> _brushButtons = new();
    private BrushMode _brushMode = BrushMode.Floor;
    /// <summary>Pieces of the wall and floor sets by name (read once from Resource.rpk).</summary>
    private readonly Dictionary<string, GridSetPieces?> _setPieces = new(StringComparer.OrdinalIgnoreCase);
    private GameData? _setPiecesGame;
    /// <summary>The wall and floor sets of the game and the levels that use them (read when the brush first turns on).</summary>
    private IReadOnlyList<GridSetInfo>? _gridSets;
    private GameData? _gridSetsGame;
    private ComboBox? _wallSetBox, _floorSetBox, _specialBox;
    private Control? _specialRow;
    private List<SpecialChoice> _specialList = new();
    private List<GridSetInfo> _wallSetList = new(), _floorSetList = new();
    /// <summary>The floor set was picked to go with the wall set (not by hand): another wall set picks again.</summary>
    private bool _floorAuto, _fillingSets;
    private const string FromNeighbour = "как у соседней клетки";

    /// <summary>The brush is on (the left button paints the grid).</summary>
    public bool BrushOn => _paint != null && _view.Brush == _paint;
    public BrushMode BrushModeNow => _brushMode;
    /// <summary>The status line under the window (what the last action did, its warnings).</summary>
    public string StatusText => _status.Text ?? "";
    /// <summary>The brush's own controls (the self-test paints through them).</summary>
    internal GridPaint? Paint => BrushOn ? _paint : null;

    /// <summary>The wall set the brush gives cells (null — the set of a built neighbour).</summary>
    public string? WallSetChoice => _wallSetBox is { SelectedIndex: > 0 } b && b.SelectedIndex <= _wallSetList.Count ? _wallSetList[b.SelectedIndex - 1].Name : null;
    /// <summary>The floor set the brush gives cells (null — the set of a built neighbour).</summary>
    public string? FloorSetChoice => _floorSetBox is { SelectedIndex: > 0 } b && b.SelectedIndex <= _floorSetList.Count ? _floorSetList[b.SelectedIndex - 1].Name : null;
    /// <summary>The wall sets in the brush's list (as the list shows them).</summary>
    public IReadOnlyList<GridSetInfo> WallSetList => _wallSetList;
    /// <summary>The special pieces the brush offers (for the grid's wall sets).</summary>
    public IReadOnlyList<SpecialChoice> SpecialList => _specialList;
    /// <summary>The special piece the brush puts.</summary>
    public SpecialChoice? SpecialChoiceNow => _specialBox is { SelectedIndex: >= 0 } b && b.SelectedIndex < _specialList.Count ? _specialList[b.SelectedIndex] : null;

    /// <summary>Picks the special piece of the list (the self-test).</summary>
    public void SetSpecialChoice(int type, int number)
    {
        if (_specialBox != null)
            _specialBox.SelectedIndex = _specialList.FindIndex(c => c.Type == type && c.Number == number);
    }

    private Control BrushOverlay()
    {
        _brushText = Ui.Text("", 12);
        _brushText.TextWrapping = TextWrapping.Wrap;
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (mode, text, tip) in new[]
                 {
                     (BrushMode.Floor, "Пол", "Клетки пола 6 × 6 м: стены вокруг встают сами. Ctrl — убрать клетки"),
                     (BrushMode.Wall, "Стена", "Стена по стороне клетки, к которой ближе указатель. Ctrl — убрать стену между клетками"),
                     (BrushMode.Doorway, "Проём", "Проём (арка) в стене между клетками или по краю. Ctrl — снова стена"),
                     (BrushMode.HalfWall, "Простенок", "Кусок стены у ближнего края стороны между клетками; с обоих краёв — широкий проход. Ctrl — убрать кусок у этого края"),
                     (BrushMode.Special, "Особый", "Особые куски набора стен: срез угла комнаты, тупик, коридор, большая арка над проёмом. Ctrl — снова обычная клетка"),
                 })
        {
            var b = Ui.Toggle(text);
            b.MinWidth = 70;
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => SetBrushMode(mode);
            _brushButtons[mode] = b;
            modes.Children.Add(b);
        }
        var done = Ui.Button("Готово  (B)", () => SetBrush(false), "Выключить кисть: левая кнопка снова выбирает и двигает объекты");
        _wallSetBox = SetBox("Набор стен для новых клеток: стены, проёмы, углы. «Как у соседней клетки» — продолжать набор, к которому пристраиваете");
        _floorSetBox = SetBox("Набор пола для новых клеток. Выбранный набор стен сам подбирает пол, с которым его кладёт игра");
        _wallSetBox.SelectionChanged += (_, _) => WallSetPicked();
        _floorSetBox.SelectionChanged += (_, _) =>
        {
            if (_fillingSets)
                return;
            _floorAuto = false;
            SetsPicked();
        };
        _specialBox = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 460,
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 12,
        };
        ToolTip.SetTip(_specialBox, "Какой кусок ставить. Номер — который из кусков этого вида в наборе стен клетки (если в наборе их меньше, игра берёт последний)");
        _specialBox.SelectionChanged += (_, _) =>
        {
            BrushHelp();
            Dispatcher.UIThread.Post(() => _view.Focus());
        };
        var specialLabel = Ui.Text("Кусок:", 12);
        specialLabel.VerticalAlignment = VerticalAlignment.Center;
        var specialRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), IsVisible = false };
        Grid.SetColumn(_specialBox, 1);
        specialRow.Children.Add(specialLabel);
        specialRow.Children.Add(_specialBox);
        _specialRow = specialRow;
        var sets = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 3 };
        var wallsLabel = Ui.Text("Стены:", 12);
        var floorLabel = Ui.Text("Пол:", 12);
        wallsLabel.VerticalAlignment = floorLabel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_wallSetBox, 1);
        Grid.SetRow(floorLabel, 1);
        Grid.SetColumn(_floorSetBox, 1);
        Grid.SetRow(_floorSetBox, 1);
        sets.Children.Add(wallsLabel);
        sets.Children.Add(_wallSetBox);
        sets.Children.Add(floorLabel);
        sets.Children.Add(_floorSetBox);
        if (GameLook.On)
        {
            // one of the game's windows over the scene: the title in its frame, the cross ends the brush
            var window = new GameWindow
            {
                Title = "Кисть: стены и пол",
                // where the tool line of G / R goes (the brush ends those): under the camera's title, clear of the axes
                Margin = new Thickness(4, 50, 116, 4),
                MaxWidth = 740,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsVisible = false,
                Child = Ui.Column(6, Ui.Row(modes, new Border { Width = 10 }, done), sets, specialRow, _brushText),
            };
            window.CloseRequested += (_, _) => SetBrush(false);
            _brushPanel = window;
            return window;
        }
        _brushPanel = new Border
        {
            // the brush's own green
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x14, 0x22, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x8A, 0x52)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6),
            // where the tool line of G / R goes (the brush ends those): under the camera's title, clear of the axes
            Margin = new Thickness(8, 54, 120, 8),
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
            Child = Ui.Column(6,
                Ui.Row(Ui.Text("Кисть: стены и пол", 14, BrushInk, FontWeight.SemiBold), new Border { Width = 10 }, modes, new Border { Width = 10 }, done),
                sets,
                specialRow,
                _brushText),
        };
        return _brushPanel;
    }

    /// <summary>The colour of the brush's title and its mode in use: gold in the game look, green otherwise.</summary>
    private static IBrush BrushInk => GameLook.On ? Ui.Accent : Ui.Good;

    /// <summary>Turns the brush on or off (B). Off when the scene changes.</summary>
    public void SetBrush(bool on)
    {
        if (!on)
        {
            if (_paint != null && _view.Brush == _paint)
                _view.Brush = null;
            _paint = null;
            _world.ToolLines.Clear();
            if (_brushPanel != null)
                _brushPanel.IsVisible = false;
            _view.Redraw();
            return;
        }
        if (BrushOn)
            return;
        if (_doc?.Grid is not { } grid || _level == null)
        {
            _status.Text = "Кисть стен и пола работает в открытом уровне со своей сеткой (стартовая комната или уровень игры). " +
                           "Тестовый уровень собирается программой целиком — его сетку кисть не правит.";
            return;
        }
        if (_game == null)
            return;
        foreach (var name in grid.WallSets.Concat(grid.FloorSets).Select(n => n.Text))
            SetPieces(name);
        GridSetCatalog();
        SetGroundBrush(false);
        _view.EndTool(false);
        Select(null);
        _paint = new GridPaint(this);
        _view.Brush = _paint;
        if (_brushPanel != null)
            _brushPanel.IsVisible = true;
        SetBrushMode(_brushMode);
        _status.Text = "Кисть стен и пола: левая кнопка рисует, Ctrl + левая стирает; один мазок — одна правка (Ctrl+Z). " +
                       "Средняя и правая кнопки по-прежнему двигают камеру. B или «Готово» — выключить.";
        Log.Info("brush", $"Кисть стен и пола включена: сетка {grid.Width} × {grid.Height}, наборы стен {string.Join(", ", grid.WallSets.Select(n => n.Text))}");
    }

    public void SetBrushMode(BrushMode mode)
    {
        _brushMode = mode;
        if (_wallSetBox != null && _floorSetBox != null)
        {
            // the sets are for cells; walls and doorways take the set of their cell
            _wallSetBox.IsEnabled = _floorSetBox.IsEnabled = mode == BrushMode.Floor;
        }
        if (_specialRow != null)
            _specialRow.IsVisible = mode == BrushMode.Special;
        if (mode == BrushMode.Special)
            FillSpecials();
        foreach (var (m, b) in _brushButtons)
        {
            // the checked look of the dark theme is faint: the mode in use is also bold and coloured (BrushInk)
            b.IsChecked = m == mode;
            b.FontWeight = m == mode ? FontWeight.Bold : FontWeight.Normal;
            b.Foreground = m == mode ? BrushInk : Ui.Fore;
        }
        BrushHelp();
        _paint?.Refresh();
        _view.Redraw();
    }

    private void BrushHelp()
    {
        if (_brushText == null)
            return;
        string? walls = WallSetChoice, floor = FloorSetChoice;
        var sets = "";
        if (walls != null || floor != null)
        {
            sets = $" Новые клетки: стены {walls ?? "как у соседней"}, пол {floor ?? "как у соседней"}; мазок по готовым клеткам перекрашивает их.";
            var unseen = new[] { walls, floor }.Where(n => n != null && _gridSets?.FirstOrDefault(i => i.Name == n) is { Unused: true }).ToList();
            if (unseen.Count > 0)
                sets += $" {string.Join(" и ", unseen)} нет ни в одном уровне игры — как игра {(unseen.Count > 1 ? "их" : "его")} покажет, не проверено.";
        }
        _brushText.Text = _brushMode switch
        {
            BrushMode.Floor => "Пол: левая кнопка — новые клетки (зелёная рамка), стены по краю встают сами, новая клетка соединяется с полом рядом. " +
                               "Ctrl + левая — убрать клетки (красная рамка)." + sets,
            BrushMode.Wall => "Стена: наведите на сторону клетки (жёлтая рамка) — левая кнопка ставит стену между клетками, " +
                              "Ctrl + левая — убирает её (красная). Можно вести вдоль стены. Стена берёт набор своей клетки.",
            BrushMode.Doorway => "Проём: наведите на стену (голубая рамка) — левая кнопка делает в ней проём-арку, Ctrl + левая — снова стена. " +
                                 "Дверь, стоявшая в проёме, уходит вместе с ним (Ctrl+Z вернёт обе).",
            BrushMode.HalfWall => "Простенок: наведите на сторону между двумя клетками ближе к её краю (оранжевая рамка) — левая кнопка ставит " +
                                  "кусок стены у этого края, у обоих краёв — широкий проход между ними. Ctrl + левая — убрать кусок у этого края " +
                                  "(из целой стены остаётся кусок у другого края).",
            _ => SpecialChoiceNow is { } sp
                ? $"Особый кусок «{sp.Text}»: щёлкните по клетке (сиреневая рамка) — кусок встаёт так, как подходит к её сторонам, " +
                  $"{SpecialWhere(sp.Type)} Ctrl + левая — снова обычная клетка."
                : "В наборах стен этой сетки нет особых кусков (срезов угла, тупиков, арок): возьмите для клеток другой набор стен в режиме «Пол».",
        } + " Средняя / правая кнопки — камера, Esc — отменить мазок.";
    }

    private static string SpecialWhere(int type) => type switch
    {
        GridBrush.CornerCut => "в угол комнаты у указателя (две стены у угла, две другие стороны открыты).",
        GridBrush.DeadEnd => "в клетку со стенами с трёх сторон.",
        GridBrush.Corridor => "в клетку со стенами с двух противоположных сторон.",
        _ => "над проёмом клетки (вид арки — по стенам рядом с проёмом).",
    };

    /// <summary>
    /// The special pieces of the grid's wall sets for the list: corner cuts, dead ends, corridors by number, big arches by
    /// number (types 6–9 together: the brush picks the kind by the walls beside the doorway). Names from the set used most.
    /// </summary>
    private void FillSpecials()
    {
        if (_specialBox == null || _doc?.Grid is not { } grid)
            return;
        var keep = SpecialChoiceNow;
        var sets = grid.WallSets.Select(n => n.Text).Concat(WallSetChoice is { } w ? [w] : []).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => (Name: n, Pieces: SetPieces(n))).Where(p => p.Pieces != null).ToList();
        // the set most cells have names the pieces
        var counts = new int[16];
        for (int i = 0; i < grid.CellCount; i++)
        {
            if ((grid.Walls[i] & GridBrush.Built) != 0 && (grid.Sets[i] & 0xF) < 15)
                counts[grid.Sets[i] & 0xF]++;
        }
        string? main = grid.WallSets.Count > 0 ? grid.WallSets[Array.IndexOf(counts, counts.Max())].Text : null;
        sets = sets.OrderBy(p => !p.Name.Equals(main, StringComparison.OrdinalIgnoreCase)).ToList();
        var list = new List<SpecialChoice>();
        foreach (var (type, title) in new[] { (GridBrush.CornerCut, "Срез угла"), (GridBrush.DeadEnd, "Тупик"), (GridBrush.Corridor, "Коридор"), (GridBrush.Arch, "Большая арка") })
        {
            bool Of(GridSpecialPiece p) => type == GridBrush.Arch ? p.Type is >= 6 and <= 9 : p.Type == type;
            int n = sets.Select(s => s.Pieces!.Specials.Where(Of).Select(p => p.Number + 1).DefaultIfEmpty(0).Max()).DefaultIfEmpty(0).Max();
            for (int k = 0; k < n; k++)
            {
                var names = sets.SelectMany(s => s.Pieces!.Specials.Where(p => Of(p) && p.Number == k).Select(p => p.Name.Split('.')[0]))
                    .Distinct().Take(4).ToList();
                list.Add(new SpecialChoice(type, k, $"{title} {k + 1}" + (names.Count > 0 ? $" ({string.Join(", ", names)})" : "")));
            }
        }
        _specialList = list;
        _specialBox.ItemsSource = list.Select(c => c.Text).ToList();
        int index = keep == null ? 0 : list.FindIndex(c => c.Type == keep.Type && c.Number == keep.Number);
        _specialBox.SelectedIndex = list.Count == 0 ? -1 : Math.Max(0, index);
    }

    private static ComboBox SetBox(string tip)
    {
        var box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxDropDownHeight = 460,
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 12,
            ItemsSource = new List<string> { FromNeighbour },
            SelectedIndex = 0,
        };
        ToolTip.SetTip(box, tip);
        return box;
    }

    /// <summary>
    /// The sets of the game for the brush's lists: read once per game (the game's levels are read to tell which use a
    /// set); used sets first, then those no level uses.
    /// </summary>
    private IReadOnlyList<GridSetInfo> GridSetCatalog()
    {
        if (_game == null)
            return Array.Empty<GridSetInfo>();
        if (_gridSets != null && _gridSetsGame == _game)
            return _gridSets;
        var watch = Stopwatch.StartNew();
        try
        {
            _gridSets = GridSets.Scan(_game);
        }
        catch (Exception ex) when (ex is IOException or EckFormatException)
        {
            Log.Warn("brush", $"Наборы стен и пола не прочитаны: {ex.Message}");
            _gridSets = Array.Empty<GridSetInfo>();
        }
        _gridSetsGame = _game;
        Log.Info("brush", $"Наборы стен и пола: {_gridSets.Count(s => s.Walls)} стен, {_gridSets.Count(s => !s.Walls)} пола, " +
                          $"не встречаются в уровнях {_gridSets.Count(s => s.Unused)}; прочитано за {watch.ElapsedMilliseconds} мс");
        static List<GridSetInfo> Order(IEnumerable<GridSetInfo> sets) =>
            sets.OrderBy(s => s.Unused).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
        _wallSetList = Order(_gridSets.Where(s => s.Walls));
        _floorSetList = Order(_gridSets.Where(s => !s.Walls));
        _fillingSets = true;
        Fill(_wallSetBox, _wallSetList);
        Fill(_floorSetBox, _floorSetList);
        _fillingSets = false;
        _floorAuto = false;
        return _gridSets;

        static void Fill(ComboBox? box, List<GridSetInfo> sets)
        {
            if (box == null)
                return;
            box.ItemsSource = new[] { FromNeighbour }.Concat(sets.Select(s => s.Title)).ToList();
            box.SelectedIndex = 0;
        }
    }

    /// <summary>A wall set was picked: the floor set it goes with in the game's levels is picked too, unless one was picked by hand.</summary>
    private void WallSetPicked()
    {
        if (_fillingSets || _floorSetBox == null)
            return;
        if (_floorSetBox.SelectedIndex <= 0 || _floorAuto)
        {
            var usual = WallSetChoice is { } ws ? _wallSetList.FirstOrDefault(s => s.Name == ws)?.UsualFloor : null;
            int index = usual == null ? 0 : _floorSetList.FindIndex(s => s.Name == usual) + 1;
            _fillingSets = true;
            _floorSetBox.SelectedIndex = index;
            _fillingSets = false;
            _floorAuto = index > 0;
        }
        SetsPicked();
    }

    private void SetsPicked()
    {
        if (WallSetChoice is { } w)
            SetPieces(w);
        if (FloorSetChoice is { } f)
            SetPieces(f);
        BrushHelp();
        Log.Info("brush", $"Наборы кисти: стены {WallSetChoice ?? FromNeighbour}, пол {FloorSetChoice ?? FromNeighbour}");
        // keys (B, Esc, Ctrl+Z) go to the view again, not to the list
        Dispatcher.UIThread.Post(() => _view.Focus());
    }

    /// <summary>Picks the brush's sets by name (null — as the neighbour); the floor follows the walls as when picked in the list.</summary>
    public void SetBrushSets(string? walls, string? floor = null)
    {
        GridSetCatalog();
        if (_wallSetBox == null || _floorSetBox == null)
            return;
        _wallSetBox.SelectedIndex = walls == null ? 0 : _wallSetList.FindIndex(s => s.Name.Equals(walls, StringComparison.OrdinalIgnoreCase)) + 1;
        if (floor != null)
            _floorSetBox.SelectedIndex = _floorSetList.FindIndex(s => s.Name.Equals(floor, StringComparison.OrdinalIgnoreCase)) + 1;
    }

    /// <summary>The pieces of a set of the grid (null when the set is not in Resource.rpk).</summary>
    private GridSetPieces? SetPieces(string name)
    {
        if (_setPiecesGame != _game)
        {
            _setPieces.Clear();
            _setPiecesGame = _game;
        }
        if (_setPieces.TryGetValue(name, out var known))
            return known;
        GridSetPieces? pieces = null;
        var path = new AssetPath("Resource.rpk", name.ToLowerInvariant() + ".rfc");
        try
        {
            if (_game?.FindEntry(path) != null)
            {
                var file = _game.ReadModel(path);
                pieces = name.StartsWith("GEWS", StringComparison.OrdinalIgnoreCase)
                    ? LevelGridBuilder.WallPieces(name, file)
                    : LevelGridBuilder.FloorPieces(name, file);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            Log.Warn("brush", $"Набор {name}: {ex.Message}");
        }
        _setPieces[name] = pieces;
        return pieces;
    }

    /// <summary>
    /// A stroke was put into the level: tell what it did; warn when the character's cell lost its floor and when
    /// something hangs on a wall that is gone (a torch holder stays in the air: checked in the game, 2026-12-21).
    /// </summary>
    private void BrushDone(string text, GridState before)
    {
        var warn = "";
        if (_doc?.Grid is not { } grid)
            return;
        if (_characterPoint is { } c && GridBrush.CellAt(grid, c.Feet) is var (col, row) && !GridBrush.IsBuilt(grid, col, row))
            warn += $" Внимание: под точкой, где игра ставит персонажа (клетка {col}, {row}), теперь нет пола — персонаж окажется над пустотой.";
        var hanging = HangingOnRemovedWalls(grid, before);
        if (hanging.Count > 0)
            warn += $" На убранных стенах висело: {string.Join(", ", hanging.Distinct().Take(5))} — теперь висит в воздухе; " +
                    "выберите и удалите (Del) или передвиньте (G).";
        _status.Text = text + ". Ctrl+Z — отменить, Ctrl+S — сохранить в проект." + warn;
        if (warn.Length > 0)
            Log.Warn("brush", warn.Trim());
    }

    /// <summary>
    /// Objects of the level above the floor (higher than 80) within 100 of a side that was a wall and is not any more
    /// (opened, a doorway, its cell removed) — what hung on that wall.
    /// </summary>
    private List<string> HangingOnRemovedWalls(RfcGridChunk grid, GridState before)
    {
        var gone = new List<(Vector2 From, Vector2 To)>();
        int w = grid.Width;
        for (int i = 0; i < grid.CellCount; i++)
        {
            if ((before.Walls[i] & GridBrush.Built) == 0)
                continue;
            for (int s = 0; s < 4; s++)
            {
                uint was = (before.Walls[i] >> (4 * s)) & 0xF, now = (grid.Walls[i] & GridBrush.Built) != 0 ? (grid.Walls[i] >> (4 * s)) & 0xF : 0;
                if (was == 7 && now != 7)
                    gone.Add(GridBrush.SideEnds(grid, i % w, i / w, s));
            }
        }
        var found = new List<string>();
        if (gone.Count == 0 || _doc is not { } doc)
            return found;
        var records = doc.Placements.Cast<object>().Concat(doc.Instances);
        foreach (var record in records)
        {
            var at = LevelDocument.MatrixOf(record).Translation;
            if (at.Y < 80)
                continue;
            var p = new Vector2(at.X, at.Z);
            if (gone.Any(g => DistanceToSegment(p, g.From, g.To) < 100))
                found.Add(NameOfRecord(record) ?? record.ToString() ?? "?");
        }
        return found;
    }

    /// <summary>
    /// Doors of the level standing in a doorway (<see cref="GridBrush.DoorwayOf"/>: at a cell's centre, leaf toward the
    /// side) that the stroke turns into something else — a wall, an open side, a half wall, a removed cell: they go with
    /// the doorway. Doors set into a wall on purpose (latrine cubicles, pit doors of exanima01) are left alone.
    /// </summary>
    internal List<object> DoorsLeftWithoutDoorway(RfcGridChunk grid, GridState before, GridState after)
    {
        var gone = new List<object>();
        if (_doc is not { } doc)
            return gone;
        int w = grid.Width;
        foreach (var inst in doc.Instances)
        {
            if (ObjectRecord(inst) is not { } rec || (rec.Kind & RdbPart.Operative) != 0 || (rec.Kind & RdbPart.Door) == 0)
                continue;
            if (GridBrush.DoorwayOf(grid, inst.LocalMatrix) is not var (c, r, side))
                continue;
            int i = r * w + c;
            uint Kind(GridState st) => (st.Walls[i] & GridBrush.Built) == 0 ? 0 : (st.Walls[i] >> (4 * side)) & 0xF;
            if (Kind(before) == 0xB && Kind(after) != 0xB)
                gone.Add(inst);
        }
        return gone;
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>The level's grid changed (a stroke, undo, redo): its walls and floors are built again.</summary>
    private void GridChanged(RfcGridChunk grid)
    {
        if (_selected?.Layer == "walls")
            Select(null);
        _builder?.ReplaceGrid(grid);
        _builder?.Ground?.GridChanged();
        _paint?.Refresh();
    }

    /// <summary>
    /// The brush in the view: the pointer's place on the ground (y = 0) picks a cell or the nearest side of one; a
    /// stroke works on a copy of the grid (<see cref="GridBrush"/>) and goes into the level as one edit when the button
    /// is let go. The lines over the ground show the cell or side under the pointer and what the stroke has changed.
    /// </summary>
    internal sealed class GridPaint(MainWindow w) : ViewBrush
    {
        private static readonly Vector4 PaintColour = new(0.35f, 1f, 0.45f, 1f), EraseColour = new(1f, 0.32f, 0.28f, 1f),
            WallColour = new(1f, 0.85f, 0.25f, 1f), DoorColour = new(0.35f, 0.85f, 1f, 1f), Faint = new(0.75f, 0.75f, 0.75f, 0.35f),
            HalfColour = new(1f, 0.55f, 0.2f, 1f), SpecialColour = new(0.8f, 0.5f, 1f, 1f);
        /// <summary>A half wall's piece reaches this far along its side from the end (corner 150 + piece 82 of 600).</summary>
        private const float HalfReach = 232f / 600f;
        private const float Lift = 6f, WallHeight = 280f;

        private GridBrush? _stroke;
        private bool _erase;
        private Vector3? _hover, _last;
        private readonly HashSet<(int, int)> _cells = new(), _repainted = new();
        private readonly HashSet<(int, int, int)> _sides = new();
        /// <summary>The stroke hit something it cannot do (the grid's set list is full): it paints no more.</summary>
        private string? _stopped;
        /// <summary>Why the special piece did not go into the first cell of the stroke (for the status line).</summary>
        private string? _why;

        private RfcGridChunk? Grid => w._doc?.Grid;

        // ------------------------------------------------ the view's pointer

        protected internal override void Hover(Point p, KeyModifiers mods)
        {
            _erase = mods.HasFlag(KeyModifiers.Control);
            _hover = Ground(p);
            Draw();
        }

        protected internal override void Press(Point p, KeyModifiers mods)
        {
            Begin(mods.HasFlag(KeyModifiers.Control));
            if (Ground(p) is { } g)
                At(g);
        }

        protected internal override void Stroke(Point p, KeyModifiers mods)
        {
            if (Ground(p) is { } g)
                At(g);
        }

        protected internal override void Release(bool keep) => End(keep);

        protected internal override void Leave()
        {
            _hover = null;
            Draw();
        }

        private Vector3? Ground(Point p) => View.PlaneAt(p, Vector3.Zero, Vector3.UnitY);

        // ------------------------------------------------ a stroke (the self-test calls these with level points)

        /// <summary>A stroke starts: <paramref name="erase"/> — removes (Ctrl).</summary>
        public void Begin(bool erase)
        {
            if (Grid is not { } grid)
                return;
            _erase = erase;
            _stroke = new GridBrush(grid, w.SetPieces, w.SetPieces, seed: w._doc!.Version + 1)
            {
                WallSet = w.WallSetChoice,
                FloorSet = w.FloorSetChoice,
            };
            _cells.Clear();
            _repainted.Clear();
            _sides.Clear();
            _last = null;
            _stopped = null;
            _why = null;
        }

        /// <summary>The stroke reaches a point of the ground; the way from the last point is painted too (fast drags).</summary>
        public void At(Vector3 ground)
        {
            if (_stroke == null)
                return;
            _hover = ground;
            var from = _last ?? ground;
            float length = Vector2.Distance(new Vector2(from.X, from.Z), new Vector2(ground.X, ground.Z));
            int steps = Math.Max(1, (int)MathF.Ceiling(length / 120f));
            for (int k = 1; k <= steps; k++)
                Apply(Vector3.Lerp(from, ground, k / (float)steps));
            _last = ground;
            Draw();
        }

        /// <summary>The stroke ends: <paramref name="keep"/> — into the level as one edit, else dropped.</summary>
        public void End(bool keep)
        {
            var stroke = _stroke;
            _stroke = null;
            _last = null;
            if (keep && stroke is { Changed: true } && w._doc is { } doc)
            {
                var text = Describe();
                var before = GridState.Of(doc.Grid!);
                var after = stroke.State;
                // a door standing in a doorway that is no longer one goes with it, in the same edit
                var doors = w.DoorsLeftWithoutDoorway(doc.Grid!, before, after);
                if (doors.Count > 0)
                    text += $", {doors.Count} {Eck.Core.Mods.ModBuilder.Plural(doors.Count, "дверь из проёма убрана", "двери из проёмов убраны", "дверей из проёмов убрано")}";
                doc.Batch(text, () =>
                {
                    doc.SetGrid(after, text);
                    foreach (var door in doors)
                        doc.Remove(door);
                });
                w.BrushDone(text, before);
                if (stroke.SpecialsUndone > 0)
                    w._status.Text += $" Особых кусков снято: {stroke.SpecialsUndone} — их стороны изменились, кусок там больше не встаёт.";
                if (_stopped != null)
                    w._status.Text = _stopped + " " + w._status.Text;
                Log.Info("brush", $"{text}: клеток {_cells.Count}, перекрашено {_repainted.Count}, сторон {_sides.Count}, " +
                                  $"дверей убрано {doors.Count}, особых снято {stroke.SpecialsUndone}");
            }
            else if (_stopped != null || _why != null)
            {
                w._status.Text = _stopped ?? _why + ".";
                if (_why != null)
                    Log.Info("brush", "Особый кусок не поставлен: " + _why);
            }
            _cells.Clear();
            _repainted.Clear();
            _sides.Clear();
            Draw();
        }

        /// <summary>The lines follow the level (after undo, a rebuild, another mode).</summary>
        public void Refresh() => Draw();

        private string Describe()
        {
            int n = _cells.Count, s = _sides.Count, m = _repainted.Count;
            return w._brushMode switch
            {
                BrushMode.Floor when _erase => $"Кисть: убрать {n} {Eck.Core.Mods.ModBuilder.Plural(n, "клетку", "клетки", "клеток")}",
                BrushMode.Floor => Floor(),
                BrushMode.Wall when _erase => $"Кисть: убрать {s} {Eck.Core.Mods.ModBuilder.Plural(s, "стену", "стены", "стен")}",
                BrushMode.Wall => $"Кисть: {s} {Eck.Core.Mods.ModBuilder.Plural(s, "стена", "стены", "стен")}",
                BrushMode.Doorway when _erase => $"Кисть: {s} {Eck.Core.Mods.ModBuilder.Plural(s, "проём", "проёма", "проёмов")} снова стеной",
                BrushMode.Doorway => $"Кисть: {s} {Eck.Core.Mods.ModBuilder.Plural(s, "проём", "проёма", "проёмов")}",
                BrushMode.HalfWall when _erase => $"Кисть: простенки убраны у {s} {Eck.Core.Mods.ModBuilder.Plural(s, "стороны", "сторон", "сторон")}",
                BrushMode.HalfWall => $"Кисть: простенки у {s} {Eck.Core.Mods.ModBuilder.Plural(s, "стороны", "сторон", "сторон")}",
                _ when _erase => $"Кисть: {n} {Eck.Core.Mods.ModBuilder.Plural(n, "клетка снова обычная", "клетки снова обычные", "клеток снова обычные")}",
                _ => $"Кисть: «{w.SpecialChoiceNow?.Text}» в {n} {Eck.Core.Mods.ModBuilder.Plural(n, "клетке", "клетках", "клетках")}",
            };

            string Floor()
            {
                var parts = new List<string>();
                if (n > 0)
                    parts.Add($"пол, {n} {Eck.Core.Mods.ModBuilder.Plural(n, "клетка", "клетки", "клеток")}");
                if (m > 0)
                    parts.Add($"перекрашено {m} {Eck.Core.Mods.ModBuilder.Plural(m, "клетка", "клетки", "клеток")}");
                var sets = new[] { _stroke?.WallSet ?? w.WallSetChoice, _stroke?.FloorSet ?? w.FloorSetChoice }.Where(x => x != null).ToList();
                return "Кисть: " + string.Join(", ", parts) + (sets.Count > 0 ? $" ({string.Join(" / ", sets)})" : "");
            }
        }

        private void Apply(Vector3 g)
        {
            var grid = Grid!;
            var stroke = _stroke!;
            if (w._brushMode == BrushMode.Floor)
            {
                if (GridBrush.CellAt(grid, g) is not var (c, r) || _stopped != null)
                    return;
                bool built = stroke.IsBuilt(c, r);
                try
                {
                    if (_erase ? stroke.Erase(c, r) : stroke.Paint(c, r))
                        (built && !_erase ? _repainted : _cells).Add((c, r));
                }
                catch (InvalidOperationException ex)
                {
                    // the grid lists 15 sets already: what the stroke has done stays, the rest is not painted
                    _stopped = ex.Message + ".";
                    Log.Warn("brush", ex.Message);
                }
                return;
            }
            if (w._brushMode == BrushMode.Special)
            {
                if (GridBrush.CellAt(grid, g) is not var (sc, sr) || _cells.Contains((sc, sr)) || !stroke.IsBuilt(sc, sr))
                    return;
                if (_erase)
                {
                    if (stroke.ClearSpecial(sc, sr))
                        _cells.Add((sc, sr));
                    return;
                }
                if (w.SpecialChoiceNow is not { } piece)
                    return;
                if (stroke.PutSpecial(sc, sr, piece.Type, piece.Number, new Vector2(g.X, g.Z), out var why))
                    _cells.Add((sc, sr));
                else if (why != null && _why == null)
                    _why = why;
                return;
            }
            if (SideAt(stroke.IsBuilt, grid, g) is not var (col, row, side))
                return;
            if (w._brushMode == BrushMode.HalfWall)
            {
                if (stroke.Stub(col, row, side, GridBrush.EndAt(grid, col, row, side, g), !_erase))
                    _sides.Add(Key(col, row, side));
                return;
            }
            var kind = w._brushMode == BrushMode.Wall
                ? _erase ? GridSide.Open : GridSide.Wall
                : _erase ? GridSide.Wall : GridSide.Doorway;
            // a doorway turned back into a wall: only where there is a doorway
            if (w._brushMode == BrushMode.Doorway && _erase && stroke.SideKind(col, row, side) != (uint)GridSide.Doorway)
                return;
            if (stroke.SetSide(col, row, side, kind))
                _sides.Add(Key(col, row, side));
        }

        /// <summary>The side under a point, taken from a built cell (pointing from outside at a wall works too).</summary>
        private static (int Column, int Row, int Side)? SideAt(Func<int, int, bool> built, RfcGridChunk grid, Vector3 g)
        {
            if (GridBrush.EdgeAt(grid, g) is not var (c, r, s))
                return null;
            if (built(c, r))
                return (c, r, s);
            var (nc, nr) = RoomGrid.Neighbour(c, r, s);
            return built(nc, nr) ? (nc, nr, (s + 2) & 3) : null;
        }

        /// <summary>Built cells as the stroke has them, else as the level has them.</summary>
        private Func<int, int, bool> Built(RfcGridChunk grid) =>
            _stroke != null ? _stroke.IsBuilt : (c, r) => GridBrush.IsBuilt(grid, c, r);

        /// <summary>One key for both cells of a side: the cell with the smaller index and its side.</summary>
        private static (int, int, int) Key(int c, int r, int s)
        {
            var (nc, nr) = RoomGrid.Neighbour(c, r, s);
            return (nr, nc).CompareTo((r, c)) < 0 ? (nc, nr, (s + 2) & 3) : (c, r, s);
        }

        // ------------------------------------------------ the lines

        private void Draw()
        {
            var lines = w._world.ToolLines;
            lines.Clear();
            if (Grid is { } grid && w.BrushOn)
            {
                foreach (var (c, r) in _cells.Concat(_repainted))
                    Cell(lines, grid, c, r, _erase ? EraseColour : PaintColour, inset: true);
                foreach (var (c, r, s) in _sides)
                    Side(lines, grid, c, r, s, Colour(), wall: true);
                if (_hover is { } h && GridBrush.CellAt(grid, h) is var (hc, hr))
                {
                    // a faint grid round the pointer: where the cells are, also over the void
                    for (int dr = -2; dr <= 2; dr++)
                    {
                        for (int dc = -2; dc <= 2; dc++)
                        {
                            if (GridBrush.Buildable(grid, hc + dc, hr + dr))
                                Cell(lines, grid, hc + dc, hr + dr, Faint, inset: false);
                        }
                    }
                    if (w._brushMode == BrushMode.Floor)
                    {
                        if (GridBrush.Buildable(grid, hc, hr))
                            Cell(lines, grid, hc, hr, _erase ? EraseColour : PaintColour, inset: true);
                    }
                    else if (w._brushMode == BrushMode.Special)
                    {
                        if (Built(grid)(hc, hr))
                            Cell(lines, grid, hc, hr, _erase ? EraseColour : SpecialColour, inset: true);
                    }
                    else if (SideAt(Built(grid), grid, h) is var (sc, sr, ss))
                    {
                        if (w._brushMode == BrushMode.HalfWall)
                            Half(lines, grid, sc, sr, ss, GridBrush.EndAt(grid, sc, sr, ss, h), Colour());
                        else
                            Side(lines, grid, sc, sr, ss, Colour(), wall: true);
                    }
                }
            }
            w._world.Touch();
            w._view.Redraw();
        }

        private Vector4 Colour() => w._brushMode switch
        {
            BrushMode.Wall => _erase ? EraseColour : WallColour,
            BrushMode.Doorway => _erase ? WallColour : DoorColour,
            BrushMode.HalfWall => _erase ? EraseColour : HalfColour,
            BrushMode.Special => _erase ? EraseColour : SpecialColour,
            _ => _erase ? EraseColour : PaintColour,
        };

        /// <summary>The piece of a half wall at one end of a side (1 — left of the piece, as <see cref="GridBrush.EndAt"/>).</summary>
        private static void Half(List<(Vector3, Vector3, Vector4)> lines, RfcGridChunk grid, int c, int r, int s, int end, Vector4 colour)
        {
            var (from, to) = GridBrush.SideEnds(grid, c, r, s);
            var centre = grid.CellCentre(c, r);
            // which of the two ends is the piece's left: the one EndAt calls 1
            var a3 = new Vector3(from.X, 0, from.Y);
            bool fromIsLeft = GridBrush.EndAt(grid, c, r, s, a3 + (new Vector3(centre.X, 0, centre.Y) - a3) * 0.1f) == 1;
            var (e, other) = (end == 1) == fromIsLeft ? (from, to) : (to, from);
            var reach = e + (other - e) * HalfReach;
            Side(lines, e, reach, centre, colour);
        }

        private static void Cell(List<(Vector3, Vector3, Vector4)> lines, RfcGridChunk grid, int c, int r, Vector4 colour, bool inset)
        {
            var centre = grid.CellCentre(c, r);
            foreach (float half in inset ? new[] { 296f, 270f } : new[] { 300f })
            {
                var a = new Vector3(centre.X - half, Lift, centre.Y - half);
                var b = new Vector3(centre.X + half, Lift, centre.Y - half);
                var d = new Vector3(centre.X + half, Lift, centre.Y + half);
                var e = new Vector3(centre.X - half, Lift, centre.Y + half);
                lines.Add((a, b, colour));
                lines.Add((b, d, colour));
                lines.Add((d, e, colour));
                lines.Add((e, a, colour));
            }
        }

        /// <summary>A side as a standing frame (where the wall goes) with a doubled line on the ground.</summary>
        private static void Side(List<(Vector3, Vector3, Vector4)> lines, RfcGridChunk grid, int c, int r, int s, Vector4 colour, bool wall)
        {
            var (from, to) = GridBrush.SideEnds(grid, c, r, s);
            Side(lines, from, to, grid.CellCentre(c, r), colour, wall);
        }

        private static void Side(List<(Vector3, Vector3, Vector4)> lines, Vector2 from, Vector2 to, Vector2 centre, Vector4 colour, bool wall = true)
        {
            var a = new Vector3(from.X, Lift, from.Y);
            var b = new Vector3(to.X, Lift, to.Y);
            var mid = (from + to) / 2;
            var inward = Vector3.Normalize(new Vector3(centre.X - mid.X, 0, centre.Y - mid.Y)) * 12f;
            lines.Add((a, b, colour));
            lines.Add((a + inward, b + inward, colour));
            if (!wall)
                return;
            var up = new Vector3(0, WallHeight, 0);
            lines.Add((a + up, b + up, colour));
            lines.Add((a, a + up, colour));
            lines.Add((b, b + up, colour));
            lines.Add((a, b + up, colour * new Vector4(1, 1, 1, 0.5f)));
        }
    }
}
