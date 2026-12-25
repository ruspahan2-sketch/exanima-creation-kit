using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The walls and floor brush (B, 1.0.0) in the start room: two new cells to the −X of the room, painted through the
/// view's ray onto the ground, become one edit and new wall pieces; a wall and a doorway between cells go into both
/// cells; undo brings the grid back to the byte and the pieces with it. Since 0.9.8: a half wall by the pointer's end of a
/// side, a corner cut of the UBB01 set at the room's corner (refused in the room's middle), Ctrl takes it off.
/// </summary>
public sealed partial class SelfTest
{
    private async Task BrushChecks()
    {
        var view = _window.View;
        var world = _window.World;
        if (!_window.StartRoomOpen || _window.Document is not { Grid: { } grid } doc)
        {
            Check("кисть стен и пола", false, "стартовая комната не открыта");
            return;
        }
        var before = GridState.Of(grid);
        int edits = doc.Edits;
        int piecesBefore = world.Items.Count(i => i.Layer == "walls");
        _window.SetBrush(true);
        var paint = _window.Paint;
        Check("B: кисть включается в стартовой комнате", _window.BrushOn && paint != null && view.Brush == paint, $"кусков стен и пола {piecesBefore}");
        if (paint == null)
            return;

        // the room from above: the ground points come from the view's rays, as under the pointer
        const int c0 = StartRoomLevel.FirstColumn, r0 = StartRoomLevel.FirstRow;
        var a = grid.CellCentre(c0 - 3, r0 - 2);
        var b = grid.CellCentre(c0 + 3, r0 + 4);
        view.Frame(new Vector3(a.X, 0, a.Y), new Vector3(b.X, 300, b.Y), animate: false);
        view.LookFrom(Eck.Editor.View.ViewSide.Top);
        await Frames(3);
        Vector3? Ground(int c, int r, float dx = 0, float dz = 0)
        {
            var centre = grid.CellCentre(c, r);
            return view.ToScreen(new Vector3(centre.X + dx, 0, centre.Y + dz)) is { } p ? view.PlaneAt(p, Vector3.Zero, Vector3.UnitY) : null;
        }

        // a stroke over two cells to the −X of the room: they join the room's floor
        _window.SetBrushMode(BrushMode.Floor);
        var g1 = Ground(c0 - 1, r0);
        var g2 = Ground(c0 - 1, r0 + 1);
        paint.Hover(view.ToScreen(new Vector3(g1?.X ?? 0, 0, g1?.Z ?? 0)) ?? default, Avalonia.Input.KeyModifiers.None);
        int hoverLines = world.ToolLines.Count;
        paint.Begin(erase: false);
        if (g1 is { } p1)
            paint.At(p1);
        if (g2 is { } p2)
            paint.At(p2);
        int strokeLines = world.ToolLines.Count;
        paint.End(keep: true);
        bool built = GridBrush.IsBuilt(grid, c0 - 1, r0) && GridBrush.IsBuilt(grid, c0 - 1, r0 + 1);
        Check("мазок кистью: две клетки пола — одна правка", built && doc.Edits == edits + 1 && doc.UndoText == "Кисть: пол, 2 клетки" &&
                                                          hoverLines > 0 && strokeLines > hoverLines,
            $"клетки построены: {built}, правок {doc.Edits - edits}, «{doc.UndoText}», линий под указателем {hoverLines}, в мазке {strokeLines}");
        // the room's −X wall is open now: its torch holder hangs in the air (as in the game) — the status says so
        string status = _window.StatusText;
        Check("кисть предупреждает: на убранной стене висел держатель факела", status.Contains("На убранных стенах висело") &&
                                                                              status.Contains(StartRoomLevel.HolderName), status);
        bool rebuilt = await Until(() => (_window.Builder?.Pending ?? 1) == 0 && world.Items.Count(i => i.Layer == "walls") > piecesBefore, 30);
        int piecesAfter = world.Items.Count(i => i.Layer == "walls");
        Check("после мазка стены и пол собраны заново", rebuilt && _window.Builder?.Problems.Count == 0,
            $"кусков было {piecesBefore}, стало {piecesAfter}");

        // a wall between the new cell and the room, then a doorway in it: both cells, the set's doorway (GEWS_UWA02 — 1)
        _window.SetBrushMode(BrushMode.Wall);
        paint.Begin(erase: false);
        if (Ground(c0 - 1, r0, dx: 280) is { } edge)
            paint.At(edge);
        paint.End(keep: true);
        uint Side(int c, int r, int s) => (grid.Walls[r * grid.Width + c] >> (4 * s)) & 0xF;
        uint Variant(int c, int r, int s) => (grid.Variants[r * grid.Width + c] >> (4 * s)) & 0xF;
        bool wall = Side(c0 - 1, r0, 3) == 7 && Side(c0, r0, 1) == 7;
        _window.SetBrushMode(BrushMode.Doorway);
        paint.Begin(erase: false);
        if (Ground(c0, r0, dx: -270) is { } edge2)
            paint.At(edge2);
        paint.End(keep: true);
        bool door = Side(c0 - 1, r0, 3) == 0xB && Side(c0, r0, 1) == 0xB && Variant(c0 - 1, r0, 3) == 1 && Variant(c0, r0, 1) == 1;
        Check("кисть: стена между клетками, затем проём в ней (в обеих клетках, арка набора)", wall && door && doc.Edits == edits + 3,
            $"стена {wall}, проём {door}, правок {doc.Edits - edits}, «{doc.UndoText}»");
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(3);
        await WindowShot("window_brush.png");

        // another wall set in the list: its usual floor comes with it; one stroke repaints a built cell and adds a new one
        _window.SetBrushMode(BrushMode.Floor);
        _window.SetBrushSets("GEWS_UBB01");
        string? autoFloor = _window.FloorSetChoice;
        int listed = _window.WallSetList.Count;
        bool unusedLast = _window.WallSetList.SkipWhile(x => !x.Unused).All(x => x.Unused);
        paint.Begin(erase: false);
        if (Ground(c0 - 1, r0 + 1) is { } q1)
            paint.At(q1);
        if (Ground(c0 - 1, r0 + 2) is { } q2)
            paint.At(q2);
        paint.End(keep: true);
        uint Sets(int c, int r) => grid.Sets[r * grid.Width + c];
        int ws = grid.WallSets.FindIndex(n => n.Text == "GEWS_UBB01"), fs = grid.FloorSets.FindIndex(n => n.Text == "GEFS_UB06A1");
        bool painted = ws > 0 && fs > 0 && (Sets(c0 - 1, r0 + 1) & 0xFF) == (uint)(ws | fs << 4) && (Sets(c0 - 1, r0 + 2) & 0xFF) == (uint)(ws | fs << 4) &&
                       (Sets(c0 - 1, r0) & 0xF) == 0;
        Check("набор стен из списка: пол подобран сам, мазок перекрашивает готовую клетку и строит новую",
            autoFloor == "GEFS_UB06A1" && listed >= 30 && unusedLast && painted &&
            doc.UndoText == "Кисть: пол, 1 клетка, перекрашено 1 клетка (GEWS_UBB01 / GEFS_UB06A1)",
            $"пол к GEWS_UBB01: {autoFloor}, наборов стен в списке {listed}, неиспользуемые в конце: {unusedLast}, " +
            $"наборы сетки: {string.Join(", ", grid.WallSets.Select(n => n.Text))} / {string.Join(", ", grid.FloorSets.Select(n => n.Text))}, «{doc.UndoText}»");
        bool setBuilt = await Until(() => (_window.Builder?.Pending ?? 1) == 0 &&
                                           world.Items.Any(i => i.Tag is GridMesh m && m.Set.Contains("UBB01", StringComparison.OrdinalIgnoreCase)), 60);
        Check("куски нового набора собраны в окне", setBuilt && _window.Builder?.Problems.Count == 0,
            $"кусков GEWS_UBB01: {world.Items.Count(i => i.Tag is GridMesh m && m.Set.Contains("UBB01", StringComparison.OrdinalIgnoreCase))}, " +
            $"сообщений сборки {_window.Builder?.Problems.Count}");
        await Frames(3);
        await WindowShot("window_brush_sets.png");

        // 0.9.8: a half wall between the old cell and the new one, by the end the pointer is at, in both cells
        _window.SetBrushMode(BrushMode.HalfWall);
        var halfAt = Ground(c0 - 1, r0, dx: -200, dz: 285);
        paint.Begin(erase: false);
        if (halfAt is { } h1)
            paint.At(h1);
        paint.End(keep: true);
        int end = halfAt is { } hh ? GridBrush.EndAt(grid, c0 - 1, r0, 2, hh) : 0;
        bool half = end != 0 && Side(c0 - 1, r0, 2) == (uint)end && Side(c0 - 1, r0 + 1, 0) == (uint)(3 - end);
        bool halfBuilt = await Until(() => (_window.Builder?.Pending ?? 1) == 0 &&
                                           world.Items.Count(i => i.Tag is GridMesh m && m.Kind == GridPieceKind.Wall && m.Row == r0 && m.Column == c0 - 1 &&
                                                                  _window.Builder?.NodeName(m) is { } n && (n.StartsWith("+WL") || n.StartsWith("+WR"))) == 1, 30);
        Check("простенок: кусок стены у края под указателем, в обеих клетках (левый ↔ правый), собран", half && halfBuilt &&
                                                                                                    doc.UndoText == "Кисть: простенки у 1 стороны",
            $"край {end}, стороны {Side(c0 - 1, r0, 2)} / {Side(c0 - 1, r0 + 1, 0)}, собран {halfBuilt}, «{doc.UndoText}»");

        // a corner cut in the new UBB01 cell at the room's corner (walls on −X and +Z): turn 1; refused in the room's middle
        _window.SetBrushMode(BrushMode.Special);
        var specials = _window.SpecialList;
        _window.SetSpecialChoice(GridBrush.CornerCut, 0);
        int editsNow = doc.Edits;
        paint.Begin(erase: false);
        if (Ground(c0 + 1, r0 + 1) is { } mid)
            paint.At(mid);
        paint.End(keep: true);
        bool refused = doc.Edits == editsNow && _window.StatusText.Contains("угол комнаты");
        string refusal = _window.StatusText;
        paint.Begin(erase: false);
        if (Ground(c0 - 1, r0 + 2, dx: -250, dz: 250) is { } corner)
            paint.At(corner);
        paint.End(keep: true);
        uint cut = Sets(c0 - 1, r0 + 2);
        bool special = ((cut >> 16) & 0x1F) == GridBrush.CornerCut && ((cut >> 21) & 3) == 1 && ((cut >> 23) & 0x1F) == 0 && doc.Edits == editsNow + 1;
        bool cutBuilt = await Until(() => (_window.Builder?.Pending ?? 1) == 0 &&
                                          world.Items.Any(i => i.Tag is GridMesh m && m.Kind == GridPieceKind.Special && m.Row == r0 + 2 && m.Column == c0 - 1), 30);
        Check("особый кусок: в списке срезы угла, тупики, арки набора; срез угла встаёт в угол комнаты, в середине — отказ с причиной",
            specials.Any(c => c.Type == GridBrush.CornerCut) && specials.Any(c => c.Type == GridBrush.Arch) && refused && special && cutBuilt,
            $"в списке {specials.Count}: {string.Join("; ", specials.Take(4).Select(c => c.Text))}…; отказ: {refused} («{refusal}»); " +
            $"клетка: вид {(cut >> 16) & 0x1F}, поворот {(cut >> 21) & 3}, номер {(cut >> 23) & 0x1F}; собран {cutBuilt}; «{doc.UndoText}»");
        await Frames(3);
        await WindowShot("window_brush_special.png");
        paint.Begin(erase: true);
        if (Ground(c0 - 1, r0 + 2) is { } cutCell)
            paint.At(cutCell);
        paint.End(keep: true);
        Check("Ctrl + особый: клетка снова обычная", ((Sets(c0 - 1, r0 + 2) >> 16) & 0x1F) == 0 && doc.UndoText == "Кисть: 1 клетка снова обычная",
            $"«{doc.UndoText}»");
        _window.SetBrushMode(BrushMode.Floor);
        _window.SetBrushSets(null);
        Check("«как у соседней клетки» снова: подобранный пол уходит тоже", _window.WallSetChoice == null && _window.FloorSetChoice == null,
            $"стены {_window.WallSetChoice}, пол {_window.FloorSetChoice}");

        // seven undos: the grid as it was, to the byte (its set lists too), and its pieces
        for (int k = 0; k < 7; k++)
            _window.UndoEdit();
        bool same = GridState.Of(doc.Grid!).SameAs(before);
        bool back = await Until(() => (_window.Builder?.Pending ?? 1) == 0 && world.Items.Count(i => i.Layer == "walls") == piecesBefore, 30);
        Check("Ctrl+Z ×7: сетка как была (до байта, со списками наборов), куски стен тоже", same && back && doc.Edits == edits,
            $"сетка совпадает: {same}, кусков {world.Items.Count(i => i.Layer == "walls")} (было {piecesBefore})");

        _window.SetBrush(false);
        Check("кисть выключается: левая кнопка снова выбирает", !_window.BrushOn && view.Brush == null && world.ToolLines.Count == 0, "");
        view.ToCharacterCamera(animate: false);
        await Frames(2);
    }
}
