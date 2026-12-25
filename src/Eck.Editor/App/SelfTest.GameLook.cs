using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

public sealed partial class SelfTest
{
    /// <summary>
    /// The game's look (0.9.7): the font made from the game's atlas is registered and the window's text is set in it, the
    /// game's pictures are read, text is drawn with grey smoothing and no hinting (so the font's pixels land on screen pixels).
    /// Without the Russian translation the game has no Russian letters: then the usual font must stay and the menu says why.
    /// </summary>
    private void GameLookChecks()
    {
        // (0.9.68: one button more left no room for the version of the game: it stood letter under letter and took a third of the window)
        double top = _window.View.TranslatePoint(default, _window)?.Y ?? -1;
        Check("над видом — меню и ряд кнопок: не больше трёх строк", top is >= 0 and < 130, $"вид начинается на {top:0} px, окно {_window.Bounds.Width:0} px шириной");
        if (!GameLook.On)
        {
            Check("оформление как в игре", true, "выключено в настройках — проверять нечего");
            return;
        }
        Check("оформление: завитки рамок и заголовок игры прочитаны из Resource.rpk", GameLook.Curl != null && GameLook.Logo != null,
            $"завиток {(GameLook.Curl == null ? "нет" : $"{GameLook.Curl.PixelSize.Width}×{GameLook.Curl.PixelSize.Height}")}, " +
            $"заголовок {(GameLook.Logo == null ? "нет" : $"{GameLook.Logo.PixelSize.Width}×{GameLook.Logo.PixelSize.Height}")}");
        if (GameLook.Font == null)
        {
            Check("оформление: без шрифта с русскими буквами остался обычный шрифт", !string.IsNullOrWhiteSpace(GameLook.FontNote),
                GameLook.FontNote);
            return;
        }

        bool found = FontManager.Current.TryGetGlyphTypeface(new Typeface(GameLook.Font), out var face);
        bool russian = found && face!.CharacterToGlyphMap.ContainsGlyph('Ж') && face.CharacterToGlyphMap.ContainsGlyph('ё');
        Check("оформление: шрифт игры зарегистрирован, в нём русские буквы", found && face!.FamilyName == GameLook.Font.Name && russian,
            found ? $"«{face!.FamilyName}», знаков {face.GlyphCount}; {GameLook.FontNote}" : "не найден");

        var texts = _window.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();
        var other = texts.Where(t => t.FontFamily.Name != GameLook.Font.Name).Select(t => $"{t.Text} ({t.FontFamily.Name})").ToList();
        Check("оформление: видимый текст окна набран шрифтом игры", texts.Count > 20 && other.Count == 0,
            $"строк {texts.Count}, другим шрифтом {other.Count}" + (other.Count > 0 ? ": " + string.Join("; ", other.Take(5)) : ""));

        if (!GameLook.Pixel)
            return;
        var mode = TextOptions.GetTextRenderingMode(_window);
        var hinting = TextOptions.GetTextHintingMode(_window);
        Check("оформление: текст сглаживается оттенками серого, без подгонки к сетке", mode == TextRenderingMode.Antialias &&
                                                                                    hinting == TextHintingMode.None,
            $"сглаживание {mode}, подгонка {hinting}");
    }

    /// <summary>A short run for the look alone (ECK_SELFTEST_ONLY=look): its checks and shots once the room is up.</summary>
    public static bool LookOnly => Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "look";

    /// <summary>
    /// The game's windows (0.9.9): the skin's pieces read at the game's size, the panels float over the 3D view in
    /// see-through game windows (the back darkens to a third, as the game's), the cross closes one (a real click, Windows
    /// messages) and the view takes its place, «Вид → Окна» brings it back at its size, a dialog is dressed as a game window.
    /// </summary>
    private async Task GameWindowChecks()
    {
        if (!GameLook.On)
            return;
        var (skin, small) = (GameLook.Skin, GameLook.SmallSkin);
        static string Sizes(GameSkin? s) => s == null ? "нет" : string.Join(", ", s.All.Select(p => $"{p.Name} {p.Width}×{p.Height}"));
        static bool Whole(GameSkin s) => s.All.All(p => p.Alpha.Any(a => a > 128)) && s.Corner.Alpha.Count(a => a > 20) > s.CornerNoShield.Alpha.Count(a => a > 20);
        bool largeOk = skin is { Shrink: 2 } && Whole(skin) && skin.Corner.Width == 36 && skin.Corner.Height == 37 && skin.Close.Width == 21 && skin.Edge.Width == 129 &&
                       skin.ButtonCorner.Width == 20 && skin.Diamond.Height == 19 && skin.Star.Width == 12 && skin.Hexagon.Width == 48;
        bool smallOk = small is { Shrink: 3 } && Whole(small) && small.Corner.Width == 24 && small.Corner.Height == 25 && small.Close.Width == 14 && small.Edge.Width == 86 &&
                       small.ButtonCorner.Width == 12 && small.Diamond.Height == 13 && small.Star.Width == 8 && small.Hexagon.Width == 32;
        Check("окна игры: куски рамок из guiskin.rfi — как в игре при 1080 строках (половина) и 720 (треть)", largeOk && smallOk, $"{Sizes(skin)}; {Sizes(small)}");

        var windows = _window.GameWindows;
        var view = _window.View;
        var layer = _window.WindowLayer;
        if (windows.Count != 3 || layer == null)
        {
            Check("окна игры: панели — окна игры поверх 3D-вида", false, $"окон {windows.Count}");
            return;
        }
        Rect In(Visual v) => v.TranslatePoint(new Point(0, 0), _window) is { } p ? new Rect(p, v.Bounds.Size) : default;
        var viewRect = In(view);
        var rects = windows.ToDictionary(k => k.Key, k => In(k.Value));
        bool over = rects.Values.All(r => r.Width > 100 && viewRect.Intersects(r) && viewRect.Contains(r.Center));
        bool seeThrough = windows.Values.All(w => w.Background is ISolidColorBrush { Color.A: 0xAA });
        Check("окна игры: сцена, свойства и журнал — окна игры поверх 3D-вида, фон затемняет сцену до трети",
            over && seeThrough && viewRect.Width >= layer.Bounds.Width - 1,
            $"вид {viewRect.Width:F0}×{viewRect.Height:F0}; " + string.Join("; ", rects.Select(r => $"{windows[r.Key].Title} {r.Value.X:F0},{r.Value.Y:F0} {r.Value.Width:F0}×{r.Value.Height:F0}")) +
            $"; фон {string.Join(", ", windows.Values.Select(w => (w.Background as ISolidColorBrush)?.Color.ToString() ?? "—"))}");

        var left = windows[MainWindow.LeftWindow];
        double width = left.Bounds.Width;
        if (_hwnd == 0)
            _hwnd = OperatingSystem.IsWindows() ? _window.TryGetPlatformHandle()?.Handle ?? 0 : 0;

        // a panel is pulled by the line of its frame, not beside it (user's point 26): real messages
        async Task Pull(GameWindow window, Point at, Vector by)
        {
            // the panel moves under the pointer: every place is told in the window's own coordinates
            var from = window.TranslatePoint(at, _window) ?? default;
            await Mouse(WmMouseMove, _window, from);
            await Mouse(WmLeftDown, _window, from, MkLeft);
            for (int k = 1; k <= 4; k++)
                await Mouse(WmMouseMove, _window, from + by * k / 4, MkLeft);
            await Mouse(WmLeftUp, _window, from + by);
            await Frames(2);
        }
        var log = windows[MainWindow.LogWindow];
        double high = log.Bounds.Height;
        await Pull(left, new Point(width - GameWindow.Side, left.Bounds.Height / 2), new Vector(64, 0));
        double wider = left.Bounds.Width;
        var kept = _window.Settings.PanelSizes?.GetValueOrDefault(MainWindow.LeftWindow) ?? 0;
        await Pull(log, new Point(60, GameWindow.Top + 2), new Vector(0, -40));
        double higher = log.Bounds.Height;
        await Pull(left, new Point(wider - GameWindow.Side + 5, left.Bounds.Height / 2), new Vector(-64, 0));
        await Pull(log, new Point(60, GameWindow.Top + 2), new Vector(0, 40));
        Check("окна игры: панель тянется за саму рамку, размер остаётся в настройках",
            Math.Abs(wider - width - 64) < 2 && Math.Abs(kept - wider) < 2 && Math.Abs(higher - high - 40) < 2 && Math.Abs(left.Bounds.Width - width) < 2 && Math.Abs(log.Bounds.Height - high) < 2,
            $"левая {width:F0} → {wider:F0} (в настройках {kept:F0}) → {left.Bounds.Width:F0}, журнал {high:F0} → {higher:F0} → {log.Bounds.Height:F0}");
        var frame = new GameWindow { Sizes = FrameSides.All, Width = 400, Height = 300 };
        frame.Measure(new Size(400, 300));
        frame.Arrange(new Rect(0, 0, 400, 300));
        (Point At, FrameSides Sides)[] places =
        [
            (new(GameWindow.Side, 150), FrameSides.Left), (new(400 - GameWindow.Side + 5, 150), FrameSides.Right), (new(200, 300 - GameWindow.Side - 3), FrameSides.Bottom), (new(200, 2), FrameSides.Top),
            (new(200, GameWindow.Top), FrameSides.None), (new(396, 296), FrameSides.Right | FrameSides.Bottom), (new(4, 290), FrameSides.Left | FrameSides.Bottom), (new(3, 4), FrameSides.Left | FrameSides.Top),
            (new(200, 150), FrameSides.None), (new(400 - GameWindow.Side - 4, 7), FrameSides.None),
        ];
        var wrong = places.Where(p => frame.SidesAt(p.At) != p.Sides).Select(p => $"{p.At}: {frame.SidesAt(p.At)} вместо {p.Sides}").ToList();
        Check("окна игры: окно тянется за любую сторону и угол рамки", wrong.Count == 0, wrong.Count == 0 ? $"проверено мест: {places.Length}" : string.Join("; ", wrong));

        // the cross of the left window: a real click
        var cross = new Point(left.Bounds.Width - GameWindow.Side - 4, 7);
        await Mouse(WmMouseMove, left, cross);
        await Mouse(WmLeftDown, left, cross, MkLeft);
        await Mouse(WmLeftUp, left, cross);
        await Frames(2);
        bool closed = !left.IsVisible && layer.ColumnDefinitions[0].ActualWidth < 1 && _window.WindowItemChecked(MainWindow.LeftWindow) == false;
        double free = layer.ColumnDefinitions[2].ActualWidth;
        Check("окна игры: крестик закрывает окно, вид занимает его место (сообщения Windows)", closed,
            $"окно {(left.IsVisible ? "видно" : "закрыто")}, столбец {layer.ColumnDefinitions[0].ActualWidth:F0}, середина {free:F0}, пункт меню {_window.WindowItemChecked(MainWindow.LeftWindow)}");
        await WindowShot("window_left_closed.png");
        _window.ShowGameWindow(MainWindow.LeftWindow, true);
        await Frames(2);
        Check("окна игры: «Вид → Окна» возвращает окно в прежнем размере", left.IsVisible && Math.Abs(left.Bounds.Width - width) < 2 &&
                                                                           _window.WindowItemChecked(MainWindow.LeftWindow) == true,
            $"ширина {left.Bounds.Width:F0} (была {width:F0}), пункт меню {_window.WindowItemChecked(MainWindow.LeftWindow)}");

        // the menu «Вид» as it opens: a dark panel of the game, the marks are the game's diamonds
        await MenuShot("Вид", "menu_view.png");
        _window.ShowLibrary(MainWindow.ItemsSection);
        await Until(() => _window.Palette.Views.Any() && _window.Palette.Views.All(v => v.Picture != null || v.Tile.Picture == null), 40);
        _window.ShowItems(12);
        await Until(() => _window.Stage?.Scene != null, 20);
        await Frames(3);
        await WindowShot("window_library.png");
        _window.ShowAssets(false);
        if (_window.RunTestCopy() is { } launch)
        {
            await Task.Delay(300);
            PlainShot(launch, "dialog_launch.png");
            launch.Close();
        }

        // a dialog: one of the game's windows, see-through, the title in its frame
        _window.Info("О программе", "Проверка окна сообщения в оформлении игры.");
        await Task.Delay(400);
        var dialog = _window.OwnedWindows.LastOrDefault();
        bool dressed = dialog is { Content: GameWindow gw } && gw.Title == "О программе" && dialog.WindowDecorations == WindowDecorations.None;
        Check("окна игры: окно сообщения — окно игры (без рамки Windows, заголовок в рамке, крестик)", dressed,
            dialog == null ? "окно не открылось" : $"содержимое {dialog.Content?.GetType().Name}, рамка Windows {dialog.WindowDecorations}, заголовок «{(dialog.Content as GameWindow)?.Title}»");
        if (dialog != null)
        {
            PlainShot(dialog, "dialog_game.png");
            dialog.Close();
        }
    }

    /// <summary>A picture of a menu of the top bar, opened.</summary>
    private async Task MenuShot(string header, string name)
    {
        if (_window.GetVisualDescendants().OfType<MenuItem>().FirstOrDefault(m => m.Header as string == header) is not { } item)
            return;
        item.Open();
        await Task.Delay(300);
        var popup = item.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().FirstOrDefault();
        if (popup?.Child is { } child)
            PlainShot(child, name);
        item.Close();
        await Frames(1);
    }

    /// <summary>The see-through back of the game's windows in a window snapshot (the UI is drawn over a black view).</summary>
    private List<Rect> SeeThrough()
    {
        var list = new List<Rect>();
        foreach (var w in _window.GetVisualDescendants().OfType<GameWindow>().Where(w => w.IsEffectivelyVisible))
        {
            if (w.TranslatePoint(new Point(GameWindow.Side, GameWindow.Top), _window) is { } p)
                list.Add(new Rect(p, new Size(w.Bounds.Width - 2 * GameWindow.Side, w.Bounds.Height - GameWindow.Top - GameWindow.Side)));
        }
        return list;
    }
}
