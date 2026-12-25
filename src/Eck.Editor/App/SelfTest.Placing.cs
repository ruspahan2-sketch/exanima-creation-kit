using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Things that know their place (0.9.50): a lever dragged onto a wall hangs on it, a table stands with its back to it, a sword falls to
/// the floor before it; the pressure plate goes into a tile with a hole; a gate given to a lever opens by itself (its motor).
/// </summary>
public sealed partial class SelfTest
{
    private async Task PlacingChecks()
    {
        _window.NewStartRoom();
        if (!await WaitLevel(90) || _window.Document is not { Grid: { } grid } doc || _window.Game is not { } game)
        {
            Check("вещи на своих местах", false, "комната не открылась");
            return;
        }
        int start = doc.Edits;
        var written = doc.Write();
        var view = _window.View;
        var palette = _window.Palette;
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : [])).FirstOrDefault(c => Equals(c.Tag, tag));
        async Task Settled()
        {
            await Frames(2);
            await Until(() => _window.Builder?.Pending == 0, 30);
            await Frames(2);
        }
        async Task<PaletteTile?> Tile(string section, string words)
        {
            _window.ShowLibrary(section);
            palette.SearchText = words;
            await Until(() => palette.Tiles.Count > 0, 10);
            await Frames(2);
            return palette.Tiles.FirstOrDefault(t => t.Words.Contains(words, StringComparison.OrdinalIgnoreCase));
        }

        // the wall of the room beyond the character (−Z), seen from the room
        int row = GridBrush.CellAt(grid, StoryStart.Player)!.Value.Row, column = GridBrush.CellAt(grid, StoryStart.Player)!.Value.Column;
        while (GridBrush.IsBuilt(grid, column, row - 1))
            row--;
        float face = grid.CellCentre(column, row).Y - 300 + WallMount.Depth;
        var spot = new Vector3(StoryStart.Player.X + 60, 140, face);
        _window.FreeCameraHere();
        view.Frame(spot - new Vector3(220, 140, 0), spot + new Vector3(220, 120, 260), keepAngle: true, animate: false);
        // a first drag shows its words in the status line, the view under the windows settles by a few pixels: before anything is measured
        if (await Tile(MainWindow.MechanismsSection, "Lever A01") is { } first)
            await _window.DragTo(first, new Avalonia.Point(view.Bounds.Width / 2, view.Bounds.Height / 2), drop: false);
        _window.DropNothing();
        await Frames(3);
        var told = new List<string>();
        int bad = 0;
        foreach (var (section, words, hangs, stands) in new[]
                 {
                     (MainWindow.MechanismsSection, "Lever A01", true, false), (MainWindow.FurnitureSection, "torch holder a1", true, false),
                     (MainWindow.FurnitureSection, "table", false, true), (MainWindow.ItemsSection, "falchion", false, false),
                 })
        {
            var tile = await Tile(section, words);
            if (tile == null || view.ToScreen(spot) is not { } p)
            {
                bad++;
                told.Add($"{words}: плитки нет");
                continue;
            }
            await _window.DragTo(tile, p, drop: false);
            await Frames(2);
            var ghost = Box(i => i.Layer == "ghost");
            _window.DropNothing();
            int edits = doc.Edits;
            var why = await _window.DragTo(tile, p);
            await Until(() => doc.Edits > edits, 20);
            await Settled();
            var box = Box(i => ReferenceEquals(i.Tag, _window.SelectedEntry));
            if (box is not { } b || ghost is not { } g || _window.SelectedRecord is not { } record)
            {
                bad++;
                told.Add($"{tile.Title}: {why ?? "не видно"}");
                continue;
            }
            var m = LevelDocument.MatrixOf(record);
            float gap = b.Min.Z - face, floor = b.Min.Y, moved = Vector3.Distance((b.Min + b.Max) / 2, (g.Min + g.Max) / 2);
            bool looks = Vector3.Dot(Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, m)), Vector3.UnitZ) > 0.999f;
            // (a lever's handle goes up when it is put; its ghost has it half way)
            bool ok = moved < (section == MainWindow.MechanismsSection ? 30 : 3) && (hangs ? looks && MathF.Abs(m.M43 - face) < 1 && MathF.Abs(m.M42 - 140) < 2
                : stands ? looks && gap is > -1 and < 60 && MathF.Abs(floor) < 3
                : gap is > 0 and < 60 && floor < 6);
            if (!ok)
                bad++;
            told.Add($"{tile.Title}: от стены {gap:0} см, низ {floor:0} см, место ({m.M41:0}, {m.M42:0}, {m.M43:0}), призрак мимо на {moved:0} см{(ok ? "" : " ✗")}");
            if (hangs)
                await WindowShot($"window_wall_{(section == MainWindow.MechanismsSection ? "lever" : "holder")}.png");
            _window.UndoEdit();
            await Frames(2);
        }
        Check("перетащили на стену: рычаг и держатель факела висят на ней, стол стоит спиной к ней, меч лёг на пол перед ней", bad == 0, string.Join("; ", told));

        // the pressure plate: the cell gets the tile with the hole, the plate its place in it; one edit
        view.ToCharacterCamera(animate: false);
        await Frames(3);
        var plateTile = await Tile(MainWindow.MechanismsSection, FloorPlates.Model);
        int k = grid.Width * GridBrush.CellAt(grid, StoryStart.Player)!.Value.Row + GridBrush.CellAt(grid, StoryStart.Player)!.Value.Column;
        uint sets = grid.Sets[k];
        int before = doc.Edits;
        if (plateTile != null && view.ToScreen(StoryStart.Player + new Vector3(110, 0, 90)) is { } on)
        {
            await _window.DragTo(plateTile, on);
            await Until(() => doc.Edits > before, 20);
            await Settled();
        }
        var plate = _window.SelectedEntry as LevelObject;
        bool lies = plate != null && FloorPlates.In(doc.Grid!, plate.Instance.LocalMatrix) && doc.Edits == before + 1 && Field<TextBlock>("plate-note") == null;
        await WindowShot("window_plate.png");
        // taken out by hand: it says so and goes back by the button
        bool saysOut = false, back = false;
        if (plate != null)
        {
            doc.Move(plate.Instance, plate.Instance.LocalMatrix * Matrix4x4.CreateTranslation(90, 4, 40));
            await Settled();
            saysOut = Field<TextBlock>("plate-note") != null && Field<Button>("plate-put") != null;
            Field<Button>("plate-put")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => FloorPlates.In(doc.Grid!, plate.Instance.LocalMatrix), 5);
            back = FloorPlates.In(doc.Grid!, plate.Instance.LocalMatrix);
            await Settled();
        }
        while (doc.Edits > before && doc.CanUndo)
            doc.Undo();
        await Settled();
        Check("нажимная плита UWA1 сама встаёт в плитку пола с выемкой (одна правка); вынули — «Вставить в пол» возвращает; Ctrl+Z",
            lies && saysOut && back && doc.Grid!.Sets[k] == sets, $"{plate?.Label}: в выемке {lies}, вынута — сказано {saysOut}, вернулась {back}; плитка снова {(doc.Grid!.Sets[k] >> 8) & 255}");

        // a gate and a lever: chosen as its target the gate gets a motor and is locked, all in one edit
        _window.AddToLevel(new AssetPath("Objects.rpk", "PortCullis UWA"), StoryStart.Player + new Vector3(400, 0, 0));
        await Until(() => _window.SelectedEntry is LevelObject { Model: "PortCullis UWA" }, 20);
        await Settled();
        var gate = _window.SelectedEntry as LevelObject;
        var leverTile = await Tile(MainWindow.MechanismsSection, "Lever A01");
        leverTile?.Put(StoryStart.Player + new Vector3(-120, 0, -100));
        await Until(() => _window.SelectedEntry is LevelObject { Model: "Lever A01" }, 20);
        await Settled();
        int linked = doc.Edits;
        var targets = _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<ComboBox>().Concat(l is ComboBox c ? [c] : []))
            .FirstOrDefault(c => (c.ItemsSource as IEnumerable<string>)?.Any(s => s.StartsWith("дверь «", StringComparison.Ordinal)) == true);
        int index = (targets?.ItemsSource as IEnumerable<string>)?.ToList().FindIndex(s => s.StartsWith("дверь «", StringComparison.Ordinal)) ?? -1;
        if (targets != null && index >= 0)
            targets.SelectedIndex = index;
        await Until(() => doc.Edits > linked, 5);
        await Settled();
        uint Flags() => gate != null && gate.Instance.UsesLevelTemplate && doc.LevelTemplates?.Part(gate.Instance.TemplateId, RdbPart.Door) is { } part ? DoorPart.Flags(part) : 0;
        uint flags = Flags();
        bool one = doc.Edits == linked + 1, locked = gate != null && (gate.Instance.Variant & 1) != 0;
        string said = _window.StatusText ?? "";
        bool wired = _window.SelectedEntry is LevelObject lv && gate != null && doc.LevelTemplates is { } t && LevelLinks.To(t, gate.Instance.Ref).Any(l => l.From == lv.Instance.Ref);
        await WindowShot("window_driven.png");
        doc.Undo();
        await Settled();
        Check("рычагу выбрали решётку: связь, мотор и замок решётки — одной правкой, об этом сказано; Ctrl+Z",
            wired && one && locked && (flags & (DoorPart.Motor | DoorPart.ShutsOnEnd)) == (DoorPart.Motor | DoorPart.ShutsOnEnd) && said.Contains("Мотор включён") && (Flags() & DoorPart.Motor) == 0,
            $"связь {wired}, правок {(one ? 1 : doc.Edits - linked)}, заперта {locked}, флаги {flags:X}; «{said}»");
        while (doc.Edits > start && doc.CanUndo)
            doc.Undo();
        await Settled();
        palette.SearchText = "";
        Check("вещи на своих местах: отмены — комната байт в байт как была", doc.Write().AsSpan().SequenceEqual(written), $"правок {doc.Edits - start}");
        _window.Select(null);
        _window.NewStartRoom();
        await WaitLevel(90);

        (Vector3 Min, Vector3 Max)? Box(Func<Render.RenderItem, bool> which)
        {
            var parts = _window.World.Items.Where(which).ToList();
            return parts.Count == 0 ? null : (parts.Select(i => i.WorldBounds.Min).Aggregate(Vector3.Min), parts.Select(i => i.WorldBounds.Max).Aggregate(Vector3.Max));
        }
    }
}
