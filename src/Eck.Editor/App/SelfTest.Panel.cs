using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>The left panel as the user sees it (0.9.50): what is asked for is on the screen, not only in the list's data.</summary>
public sealed partial class SelfTest
{
    /// <summary>The rows of a list that are drawn now: made, visible and with a size.</summary>
    private static List<Control> DrawnRows(ItemsControl list) =>
        list.GetRealizedContainers().Where(c => c.IsVisible && c.Bounds.Height > 1 && c.IsEffectivelyVisible).ToList();

    private async Task PanelChecks()
    {
        var list = _window.ObjectList;
        var groups = (_window.SceneGroupFilter.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
        var told = new List<string>();
        int bad = 0;
        foreach (var g in groups.Concat(groups.AsEnumerable().Reverse()))
        {
            _window.SceneGroupFilter.SelectedItem = g;
            await Frames(3);
            int want = Math.Min(_window.ShownRows.Count, 12), drawn = DrawnRows(list).Count;
            // the first row's words are really there (a row can be made and stay empty)
            var first = DrawnRows(list).FirstOrDefault()?.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text;
            if (first != _window.ShownRows[0].Text)
                bad++;
            told.Add($"{g}: {_window.ShownRows.Count} → {drawn}");
            if (drawn < want)
                bad++;
        }
        await WindowShot("window_groups.png");
        Check("«Сцена»: выбранная группа видна на экране — любая, туда и обратно", groups.Count > 2 && bad == 0, string.Join("; ", told));
        await LibraryChecks();
    }

    /// <summary>
    /// The library (0.9.50): every section has its tiles, those on the screen have pictures; a garment is not white; the
    /// stage turns what is chosen; a torch, a race, a light and a shape dragged into the view stand where they are let go.
    /// </summary>
    private async Task LibraryChecks()
    {
        var palette = _window.Palette;
        _window.ShowLibrary(MainWindow.ItemsSection);
        await Until(() => _window.ItemEntries != null, 30);
        await Frames(3);
        var told = new List<string>();
        int bad = 0, n = 0;
        foreach (var section in palette.Sections)
        {
            _window.ShowLibrary(section.Title);
            await Until(() => section.Tiles() != null, 30);
            await Frames(3);
            // the pictures of what is on the screen
            await Until(() => palette.Views.Any() && palette.Views.All(v => v.Picture != null || v.Tile.Picture == null), 40);
            int drawn = palette.Views.Count(), pictured = palette.Views.Count(v => v.Picture != null);
            told.Add($"{section.Title}: {palette.Tiles.Count} (на экране {drawn}, с картинкой {pictured})");
            bool may = section.Title is MainWindow.OwnSection;
            if (!may && (palette.Tiles.Count == 0 || drawn == 0 || pictured < drawn))
                bad++;
            await WindowShot($"library_{n++:00}.png");
        }
        Check("«Библиотека»: в каждом разделе — плитки с картинками", bad == 0, string.Join("; ", told));

        // garments and shapes in their own colours: not a white sheet (their files alone are grey shade maps)
        var white = new List<string>();
        int looked = 0;
        foreach (var (section, words) in new[] { (MainWindow.ItemsSection, "plate"), (MainWindow.ItemsSection, "shirt"), (MainWindow.ItemsSection, "boots"), (MainWindow.ShapesSection, "") })
        {
            _window.ShowLibrary(section);
            palette.SearchText = words;
            await Frames(3);
            await Until(() => palette.Views.Any() && palette.Views.All(v => v.Picture != null || v.Tile.Picture == null), 40);
            foreach (var v in palette.Views.Where(v => v.Picture != null))
            {
                looked++;
                if (WhiteShare(v.Picture!) is var share && share > 0.25)
                    white.Add($"{v.Tile.Title} ({v.Tile.Note}) {share:P0}");
            }
            if (words == "plate")
                await WindowShot("library_plate.png");
            palette.SearchText = "";
        }
        Check("картинки одежды, брони и форм — в своих материалах, не белые", looked >= 12 && white.Count == 0, $"картинок {looked}; белых {white.Count}: {string.Join(", ", white)}");

        // the stage on the right: the thing in the game's materials, turning; the mouse on it stops it
        _window.ShowItems(1);
        await Until(() => _window.Stage?.Scene != null, 20);
        await Frames(3);
        var table = _window.Stage?.Turntable;
        float from = table?.Degrees ?? 0;
        Turntable.Still = false;
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(100);
            await Frames(1);
        }
        Turntable.Still = true;
        float turned = (table?.Degrees ?? 0) - from;
        await WindowShot("window_stage.png");
        Check("окошко справа: выбранная вещь крутится в материалах игры", _window.Stage?.Scene != null && turned > 12, $"повернулась на {turned:0.#}° за 1,2 с");

        await DropChecks(palette);
    }

    /// <summary>How much of a picture is white (0…1).</summary>
    private static double WhiteShare(Bitmap b)
    {
        int w = b.PixelSize.Width, h = b.PixelSize.Height, n = 0;
        var pixels = new byte[w * h * 4];
        unsafe
        {
            fixed (byte* p = pixels)
                b.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, pixels.Length, w * 4);
        }
        for (int i = 0; i < pixels.Length; i += 4)
            if (Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])) > 200)
                n++;
        return n / (double)(w * h);
    }

    /// <summary>Things dragged from the library stand where the button is let go; Ctrl+Z takes each away again.</summary>
    private async Task DropChecks(Palette palette)
    {
        if (_window.Document is not { } doc)
        {
            Check("перетаскивание из библиотеки", false, "уровень не открыт для правки");
            return;
        }
        var view = _window.View;
        view.ToCharacterCamera(animate: false);
        await Frames(3);
        var told = new List<string>();
        int bad = 0;
        // (section, what to look for): what has no thing to show under the pointer is measured by its own point
        foreach (var (section, words) in new[]
                 {
                     (MainWindow.ItemsSection, "falchion"), (MainWindow.RacesSection, "огр"), (MainWindow.CreaturesSection, ""), (MainWindow.LightSection, "огня"), (MainWindow.LightSection, "torch"),
                     (MainWindow.ShapesSection, "короб"), (MainWindow.FurnitureSection, "table"), (MainWindow.ChestsSection, ""), (MainWindow.MechanismsSection, ""), (MainWindow.TriggersSection, ""),
                 })
        {
            _window.ShowLibrary(section);
            palette.SearchText = words;
            await Frames(2);
            // (the character's own tile only moves it: it is looked at below)
            var tile = palette.Tiles.FirstOrDefault(t => t.Picture != null && t.Key != "start");
            if (tile == null)
            {
                bad++;
                told.Add($"{section}: нет плитки «{words}»");
                continue;
            }
            var at = new Point(view.Bounds.Width * 0.62, view.Bounds.Height * 0.55);
            await _window.DragTo(tile, at, drop: false);
            await Frames(2);
            int ghosts = _window.DragGhosts;
            var aim = Centre(i => i.Layer == "ghost") ?? _window.DragPoint;
            if (words is "огр" or "falchion")
                await WindowShot($"window_drag_{(words == "огр" ? "race" : "item")}.png");
            _window.DropNothing();
            int edits = doc.Edits, count = Count();
            string? why = await _window.DragTo(tile, at);
            await Until(() => Count() > count && _window.Builder?.Pending == 0, 20);
            await Frames(2);
            var stands = ghosts > 0 ? Centre(i => ReferenceEquals(i.Tag, _window.SelectedEntry)) : _window.SelectedRecord is { } record ? LevelDocument.MatrixOf(record).Translation : null;
            float off = stands is { } s && aim is { } a ? Vector2.Distance(new(s.X, s.Z), new(a.X, a.Z)) : 1e9f;
            bool ok = why == null && Count() == count + 1 && doc.Edits == edits + 1 && off <= 12 && (ghosts > 0 || section is MainWindow.TriggersSection or MainWindow.LightSection);
            if (words == "огр")
                await WindowShot("window_drop_race.png");
            _window.UndoEdit();
            await Frames(2);
            bool back = Count() == count && doc.Edits == edits;
            if (!ok || !back)
                bad++;
            told.Add($"{section} «{tile.Title}»: {(why ?? "встал")}, от места под указателем {off:0} см, под указателем {ghosts} дет.{(back ? "" : ", не отменилось")}{(ok ? "" : " ✗")}");
        }
        palette.SearchText = "";
        Check("перетаскивание из библиотеки в сцену: вещь под указателем, встаёт где отпущена, одна правка, Ctrl+Z убирает", bad == 0, string.Join("; ", told));

        // «Вы»: the character goes where its tile is let go, Ctrl+Z takes it back
        _window.ShowLibrary(MainWindow.CreaturesSection);
        await Frames(2);
        if (palette.Tiles.FirstOrDefault(t => t.Key == "start") is { } me && _window.CharacterStart is { } start)
        {
            var stood = start.Now;
            int people = Count();
            await _window.DragTo(me, new Point(view.Bounds.Width * 0.62, view.Bounds.Height * 0.55));
            await Frames(2);
            float went = Vector3.Distance(start.Feet, stood.Feet);
            _window.UndoEdit();
            await Frames(2);
            Check("плитка «Вы» переставляет персонажа — место начала игры; Ctrl+Z возвращает", went > 60 && Count() == people && start.Now == stood, $"переставлен на {went:0} см; {start.Feet}");
        }
        else
            Check("плитка «Вы» переставляет персонажа — место начала игры; Ctrl+Z возвращает", false, "плитки или персонажа нет");

        // the same with the mouse itself (Windows messages): a tile pressed, taken over the scene, let go there. All at once: Windows
        // soon tells the window that the pointer (the real one is elsewhere) has left it, which ends a drag
        _window.ShowItems(12);
        await Until(() => _window.Stage?.Scene != null, 20);
        palette.SearchText = "falchion";
        await Frames(4);
        if (_hwnd == 0)
            _hwnd = OperatingSystem.IsWindows() ? _window.TryGetPlatformHandle()?.Handle ?? 0 : 0;
        if (palette.Views.FirstOrDefault(v => v.Tile.Key == "item|12") is { } tileView)
        {
            int before = Count(), edits = doc.Edits;
            var from = new Point(tileView.Bounds.Width / 2, 30);
            var goal = new Point(view.Bounds.Width * 0.6, view.Bounds.Height * 0.55);
            await Mouse(WmMouseMove, tileView, from);
            await Mouse(WmLeftDown, tileView, from, MkLeft);
            bool chosen = palette.Current?.Key == tileView.Tile.Key;
            int ghosts = 0;
            for (int i = 0; i <= 8; i++)
            {
                await Mouse(WmMouseMove, view, goal + new Point(-80 + i * 10, 0), MkLeft);
                ghosts = Math.Max(ghosts, _window.DragGhosts);
            }
            await Mouse(WmLeftUp, view, goal);
            await Until(() => Count() > before && _window.Builder?.Pending == 0, 20);
            await Frames(2);
            bool put = Count() == before + 1 && doc.Edits == edits + 1 && _window.DraggedTile == null;
            Check("плитку библиотеки взяли мышью и отпустили над сценой (сообщения Windows): вещь стоит в уровне", chosen && ghosts > 0 && put,
                $"плитка «{tileView.Tile.Title}» выбрана {chosen}, под указателем {ghosts} дет., вещей {before} → {Count()}; {_window.StatusText}");
            _window.UndoEdit();
            await Frames(2);
        }
        else
            Check("плитку библиотеки взяли мышью и отпустили над сценой (сообщения Windows): вещь стоит в уровне", false, "плитки нет на экране");
        palette.SearchText = "";

        int Count() => doc.Instances.Count + doc.Creatures.Count + doc.Lights.Count + doc.Placements.Count();
        Vector3? Centre(Func<RenderItem, bool> which)
        {
            var parts = _window.World.Items.Where(which).ToList();
            return parts.Count == 0 ? null : (parts.Select(i => i.WorldBounds.Min).Aggregate(Vector3.Min) + parts.Select(i => i.WorldBounds.Max).Aggregate(Vector3.Max)) / 2;
        }
    }
}
