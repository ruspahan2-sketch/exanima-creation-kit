using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>
/// A level grid (chunk 0x3DED), copied: the three arrays (walls and flags, piece variants, sets) and the lists of wall
/// and floor sets the cells' set numbers point into.
/// </summary>
public sealed record GridState(uint[] Walls, uint[] Variants, uint[] Sets, IReadOnlyList<Name16> WallSets, IReadOnlyList<Name16> FloorSets)
{
    public static GridState Of(RfcGridChunk grid) =>
        new((uint[])grid.Walls.Clone(), (uint[])grid.Variants.Clone(), (uint[])grid.Sets.Clone(), grid.WallSets.ToList(), grid.FloorSets.ToList());

    /// <summary>The grid takes these arrays and lists (copies, so the state can be put again).</summary>
    public void Put(RfcGridChunk grid)
    {
        if (Walls.Length != grid.CellCount || Variants.Length != grid.CellCount || Sets.Length != grid.CellCount)
            throw new ArgumentException("Размер сетки не совпадает");
        grid.Walls = (uint[])Walls.Clone();
        grid.Variants = (uint[])Variants.Clone();
        grid.Sets = (uint[])Sets.Clone();
        grid.WallSets.Clear();
        grid.WallSets.AddRange(WallSets);
        grid.FloorSets.Clear();
        grid.FloorSets.AddRange(FloorSets);
    }

    public bool SameAs(GridState other) =>
        Walls.AsSpan().SequenceEqual(other.Walls) && Variants.AsSpan().SequenceEqual(other.Variants) &&
        Sets.AsSpan().SequenceEqual(other.Sets) && WallSets.SequenceEqual(other.WallSets) && FloorSets.SequenceEqual(other.FloorSets);
}

/// <summary>What the boundary between two cells is: open floor, a wall, a doorway.</summary>
public enum GridSide
{
    Open = 0,
    Wall = 7,
    Doorway = 0xB,
}

/// <summary>
/// Paints a level grid (chunk 0x3DED) cell by cell, the way the game's own levels are laid out
/// (docs/RESEARCH.md §4.9): a built cell gets a wall (kind 7) on every side that borders an empty cell, and the side
/// between two built cells is open, a wall or a doorway (kind 0xB) written in both cells; the corners follow the
/// sides by the rule checked on every corner of the game's levels (<see cref="CornerOf"/>).
/// <para>
/// The brush works on a copy of the arrays (<see cref="State"/>); the editor puts it into the level as one edit
/// (<see cref="LevelDocument.SetGrid"/>). Sides and corners it does not touch keep their codes and variants, so
/// special cells (rounded walls, pillars) and half walls of a game level stay as they were.
/// </para>
/// <para>
/// Since 0.9.8 it also puts half walls (<see cref="Stub"/>: the piece of wall at one end of a side, kinds 1 and 2, both
/// — 3) and special pieces (<see cref="PutSpecial"/>: corner cuts, corridors, dead ends, big arches, bits 16–27 of the
/// sets). A special cell whose side the brush changes becomes an ordinary cell: the piece would no longer fit there.
/// </para>
/// </summary>
public sealed class GridBrush
{
    public const uint Built = RoomGrid.Built;
    private const uint NoSets = 0xFF;
    /// <summary>Set numbers are 4 bits and 15 means none: a grid lists at most 15 wall sets and 15 floor sets.</summary>
    public const int MaxSets = 15;
    /// <summary>Bits of a cell's sets field that make it special: type 16–20, turn 21–22, number 23–27.</summary>
    public const uint SpecialBits = 0x0FFF0000;
    /// <summary>Special piece types the brush puts (docs/RESEARCH.md §4.9): a room's corner cut off.</summary>
    public const int CornerCut = 3;
    /// <summary>A cell with walls on two opposite sides.</summary>
    public const int Corridor = 4;
    /// <summary>A cell with walls on three sides.</summary>
    public const int DeadEnd = 5;
    /// <summary>A big arch over a doorway; with walls beside it the brush takes type 7 (both sides), 8 (side 1) or 9 (side 3).</summary>
    public const int Arch = 6;

    private readonly RfcGridChunk _grid;
    private readonly uint[] _a, _b, _c;
    private readonly int _w, _h;
    private readonly Func<string, GridSetPieces?>? _wallPieces, _floorPieces;
    private readonly Random _random;
    /// <summary>Floor tiles the level's cells already use, per floor set index (one entry per cell: the level's mix).</summary>
    private readonly Dictionary<int, List<int>> _tiles = new();
    /// <summary>
    /// Free-standing pillars of the level (cell index, corner): CO with all four sides there open, put by the level's
    /// author. An outer corner the brush makes for a while (next to a wall it then removes) is not one of them.
    /// </summary>
    private readonly HashSet<(int Cell, int Corner)> _pillars = new();
    private readonly List<Name16> _wallSets, _floorSets;

    /// <param name="wallPieces">Pieces of a wall set by name (<see cref="LevelGridBuilder.WallPieces"/>), null when not known.</param>
    /// <param name="floorPieces">Pieces of a floor set by name (<see cref="LevelGridBuilder.FloorPieces"/>).</param>
    /// <param name="seed">Picks the floor tiles of new cells among the ones the level uses.</param>
    public GridBrush(RfcGridChunk grid, Func<string, GridSetPieces?>? wallPieces = null,
        Func<string, GridSetPieces?>? floorPieces = null, int seed = 1)
    {
        _grid = grid;
        _w = grid.Width;
        _h = grid.Height;
        _a = (uint[])grid.Walls.Clone();
        _b = (uint[])grid.Variants.Clone();
        _c = (uint[])grid.Sets.Clone();
        _wallSets = grid.WallSets.ToList();
        _floorSets = grid.FloorSets.ToList();
        _wallPieces = wallPieces;
        _floorPieces = floorPieces;
        _random = new Random(seed);
        for (int i = 0; i < _a.Length; i++)
        {
            if ((_a[i] & Built) == 0 || (_c[i] & 0xF) == 0xF || (_c[i] >> 16) != 0)
                continue;
            int fs = (int)((_c[i] >> 4) & 0xF);
            if (!_tiles.TryGetValue(fs, out var list))
                _tiles[fs] = list = new List<int>();
            list.Add((int)((_c[i] >> 8) & 0xFF));
        }
        for (int r = 0; r < _h; r++)
        {
            for (int c = 0; c < _w; c++)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (Pillar(c, r, i))
                        _pillars.Add((r * _w + c, i));
                }
            }
        }
    }

    /// <summary>The four sides that meet at corner i of a cell: own i and i+1, then side i+1 across i and side i across i+1.</summary>
    private (uint A, uint B, uint Na, uint Nb) SidesAt(int column, int row, int i)
    {
        int j = (i + 1) & 3;
        var (ac, ar) = RoomGrid.Neighbour(column, row, i);
        var (bc, br) = RoomGrid.Neighbour(column, row, j);
        return (SideKind(column, row, i), SideKind(column, row, j), SideKind(ac, ar, j), SideKind(bc, br, i));
    }

    /// <summary><see cref="SidesAt"/> as the corner rule sees them: a half wall counts only at the end it stands at.</summary>
    private (uint A, uint B, uint Na, uint Nb) EndsAt(int column, int row, int i)
    {
        var (a, b, na, nb) = SidesAt(column, row, i);
        return (AtEnd(a, 1), AtEnd(b, 2), AtEnd(na, 1), AtEnd(nb, 2));
    }

    /// <summary>
    /// A side's kind at one of its ends for the corner rule: the left piece of a half wall (1) stands at corner i of side
    /// i, the right one (2) at corner i − 1; at the other end the side is open.
    /// </summary>
    private static uint AtEnd(uint kind, uint piece) => kind is 1 or 2 ? kind == piece ? 7u : 0u : kind;

    /// <summary>A post the level's author put (CO where no wall reaches the corner): kept.</summary>
    private bool Pillar(int column, int row, int i) =>
        IsBuilt(column, row) && ((_a[row * _w + column] >> (16 + 4 * i)) & 7) == 4 && EndsAt(column, row, i) == (0, 0, 0, 0);

    public int Width => _w;
    public int Height => _h;

    /// <summary>The arrays and set lists as the brush has made them (copies).</summary>
    public GridState State => new((uint[])_a.Clone(), (uint[])_b.Clone(), (uint[])_c.Clone(), _wallSets.ToList(), _floorSets.ToList());

    /// <summary>Something differs from the grid the brush started with.</summary>
    public bool Changed =>
        !_a.AsSpan().SequenceEqual(_grid.Walls) || !_b.AsSpan().SequenceEqual(_grid.Variants) || !_c.AsSpan().SequenceEqual(_grid.Sets) ||
        !_wallSets.SequenceEqual(_grid.WallSets) || !_floorSets.SequenceEqual(_grid.FloorSets);

    /// <summary>
    /// The wall set of the cells the brush paints (a file of Resource.rpk without ".rfc": "GEWS_UBB01"); null — the set
    /// of a built neighbour. A set the grid does not list yet is added to its list. Painting over a built cell with a
    /// set given here gives it that set (<see cref="Paint"/>).
    /// </summary>
    public string? WallSet { get; set; }

    /// <summary>The floor set of the cells the brush paints ("GEFS_UB06A1"); null — the set of a built neighbour.</summary>
    public string? FloorSet { get; set; }

    /// <summary>The wall sets the grid lists now (the brush may have added some).</summary>
    public IReadOnlyList<Name16> WallSets => _wallSets;
    public IReadOnlyList<Name16> FloorSets => _floorSets;

    // ---------------------------------------------------------------- where

    /// <summary>The game builds the cell: inside the grid and not on its outer frame.</summary>
    public static bool Buildable(RfcGridChunk grid, int column, int row) =>
        column >= 1 && row >= 1 && column < grid.Width - 1 && row < grid.Height - 1;

    public bool Buildable(int column, int row) => Buildable(_grid, column, row);

    /// <summary>The cell is built now (in the brush's arrays); false outside the grid.</summary>
    public bool IsBuilt(int column, int row) =>
        column >= 0 && row >= 0 && column < _w && row < _h && (_a[row * _w + column] & Built) != 0;

    /// <summary>The cell is built in the level's grid.</summary>
    public static bool IsBuilt(RfcGridChunk grid, int column, int row) =>
        column >= 0 && row >= 0 && column < grid.Width && row < grid.Height && (grid.Walls[row * grid.Width + column] & Built) != 0;

    /// <summary>The cell a point of the level lies over (x, z; game units), null outside the grid.</summary>
    public static (int Column, int Row)? CellAt(RfcGridChunk grid, Vector3 point)
    {
        int column = (int)MathF.Floor(point.X / RfcGridChunk.CellSize) + grid.Width / 2;
        int row = (int)MathF.Floor(point.Z / RfcGridChunk.CellSize) + grid.Height / 2;
        return column >= 0 && row >= 0 && column < grid.Width && row < grid.Height ? (column, row) : null;
    }

    /// <summary>The side of the cell under the point that the point is nearest to (0 −Z, 1 −X, 2 +Z, 3 +X).</summary>
    public static (int Column, int Row, int Side)? EdgeAt(RfcGridChunk grid, Vector3 point)
    {
        if (CellAt(grid, point) is not var (column, row))
            return null;
        var centre = grid.CellCentre(column, row);
        float fx = (point.X - centre.X) / RfcGridChunk.CellSize + 0.5f, fz = (point.Z - centre.Y) / RfcGridChunk.CellSize + 0.5f;
        float[] d = [fz, fx, 1 - fz, 1 - fx];
        int side = 0;
        for (int s = 1; s < 4; s++)
        {
            if (d[s] < d[side])
                side = s;
        }
        return (column, row, side);
    }

    /// <summary>
    /// The doorway a door of the level stands in, the way the game's levels have them (docs/RESEARCH.md §4.9, check 4:
    /// 772 of 780 doors at a cell's centre): within 30 of the centre of a cell, turned by a quarter, its leaf (local −Z)
    /// toward the side. Null for a door standing otherwise.
    /// </summary>
    public static (int Column, int Row, int Side)? DoorwayOf(RfcGridChunk grid, Matrix4x4 door)
    {
        var p = door.Translation;
        if (CellAt(grid, p) is not var (column, row))
            return null;
        if (Vector2.Distance(new Vector2(p.X, p.Z), grid.CellCentre(column, row)) > 30)
            return null;
        // row-vector matrices: the third row is where local +Z goes
        var leaf = -new Vector2(door.M31, door.M33);
        if (leaf.LengthSquared() < 1e-6f)
            return null;
        leaf = Vector2.Normalize(leaf);
        if (MathF.Abs(leaf.X) > 0.98f)
            return (column, row, leaf.X < 0 ? 1 : 3);
        if (MathF.Abs(leaf.Y) > 0.98f)
            return (column, row, leaf.Y < 0 ? 0 : 2);
        return null;
    }

    /// <summary>The two ends of a cell's side on the ground (x, z), for drawing it.</summary>
    public static (Vector2 From, Vector2 To) SideEnds(RfcGridChunk grid, int column, int row, int side)
    {
        var c = grid.CellCentre(column, row);
        const float h = RfcGridChunk.CellSize / 2;
        return side switch
        {
            0 => (c + new Vector2(-h, -h), c + new Vector2(h, -h)),
            1 => (c + new Vector2(-h, -h), c + new Vector2(-h, h)),
            2 => (c + new Vector2(-h, h), c + new Vector2(h, h)),
            _ => (c + new Vector2(h, -h), c + new Vector2(h, h)),
        };
    }

    /// <summary>The kind of a cell's side now: open (0), wall (7), doorway (0xB), half walls (1 left piece, 2 right, 3 both).</summary>
    public uint SideKind(int column, int row, int side) => IsBuilt(column, row) ? (_a[row * _w + column] >> (4 * side)) & 0xF : 0;

    // ---------------------------------------------------------------- the rule of corners

    /// <summary>
    /// The corner between side i and side i+1 of a cell (docs/RESEARCH.md §4.9): <paramref name="a"/>, <paramref name="b"/>
    /// — the kinds of the cell's own sides i and i+1; <paramref name="na"/> — side i+1 of the cell across side i,
    /// <paramref name="nb"/> — side i of the cell across side i+1 (0 for an empty cell). Both own sides closed — inner
    /// corner CI (3), only side i — CL (1), only side i+1 — CR (2), only a neighbour's — outer corner CO (4), none — 0.
    /// Checked on all corners of the game's levels whose four sides are open, walls or doorways: 37 110 of 37 110; the
    /// rest are free-standing pillars (CO with all four open, placed by hand) and half walls.
    /// </summary>
    public static uint CornerOf(uint a, uint b, uint na, uint nb) =>
        a != 0 && b != 0 ? 3u : a != 0 ? 1u : b != 0 ? 2u : na != 0 || nb != 0 ? 4u : 0u;

    /// <summary>
    /// <see cref="CornerOf"/> with half walls: a piece of wall counts at the corner it stands by (the left piece, 1, of
    /// side i by corner i; the right one, 2, of side i + 1 by corner i), the free end of a piece leaves the corner open
    /// (a post there is the level author's, kept like the free-standing pillars). Checked on all corners of the game's
    /// levels, special cells and half walls included: 44 696 of 44 696 (2026-12-22).
    /// </summary>
    public static uint CornerWithHalves(uint a, uint b, uint na, uint nb) => CornerOf(AtEnd(a, 1), AtEnd(b, 2), AtEnd(na, 1), AtEnd(nb, 2));

    /// <summary>
    /// Sets the corners of a cell by <see cref="CornerOf"/> where all four sides that meet there are open, walls or
    /// doorways, and keeps the level's free-standing pillars (CO with all four open, as the grid had them when the
    /// brush started); a corner that changes gets variant 0.
    /// Cells without a wall set are left as they are. Returns the number of corners changed.
    /// </summary>
    public int Corners(int column, int row)
    {
        if (!IsBuilt(column, row))
            return 0;
        int i0 = row * _w + column;
        if ((_c[i0] & 0xF) == 0xF)
            return 0;
        int changed = 0;
        for (int i = 0; i < 4; i++)
        {
            var (a, b, na, nb) = SidesAt(column, row, i);
            if (!Plain(a) || !Plain(b) || !Plain(na) || !Plain(nb))
                continue;
            (a, b, na, nb) = EndsAt(column, row, i);
            if (_pillars.Contains((i0, i)))
            {
                if (a == 0 && b == 0 && na == 0 && nb == 0)
                    continue; // the level's pillar standing on its own
                _pillars.Remove((i0, i)); // a wall reached it: from now on an ordinary corner
            }
            // a corner is 3 bits: the fourth bit of the nibble is a flag (0x80000 of corner 0 — the cell is built)
            int sh = 16 + 4 * i;
            uint now = (_a[i0] >> sh) & 7;
            uint want = CornerOf(a, b, na, nb);
            if (want == now)
                continue;
            _a[i0] = (_a[i0] & ~(7u << sh)) | (want << sh);
            _b[i0] &= ~(0xFu << sh);
            changed++;
        }
        return changed;

        static bool Plain(uint k) => k is 0 or 1 or 2 or 3 or 7 or 0xB;
    }

    /// <summary>The corners of the cell and of the eight around it.</summary>
    private void CornersAround(int column, int row)
    {
        for (int dr = -1; dr <= 1; dr++)
        {
            for (int dc = -1; dc <= 1; dc++)
                Corners(column + dc, row + dr);
        }
    }

    // ---------------------------------------------------------------- painting

    /// <summary>
    /// Builds a cell: floor and the sets of a built neighbour (a wall set and a floor set) or the ones given
    /// (<see cref="WallSet"/>, <see cref="FloorSet"/>), a floor tile the level already uses with that floor set, walls
    /// toward empty cells; the sides toward built cells are opened in both cells — new floor joins the floor next to
    /// it. Over a built cell with a set given: the cell takes that set (<see cref="Repaint"/>). False when nothing
    /// changed or the cell cannot be built.
    /// </summary>
    public bool Paint(int column, int row)
    {
        if (!Buildable(column, row))
            return false;
        if (IsBuilt(column, row))
            return Repaint(column, row);
        int i0 = row * _w + column;
        uint sets = SetsNear(column, row);
        if (WallSet != null)
            sets = (sets & ~0xFu) | (uint)SetIndex(_wallSets, WallSet, "стен");
        if (FloorSet != null)
            sets = (sets & ~0xF0u) | ((uint)SetIndex(_floorSets, FloorSet, "пола") << 4);
        int fs = (int)((sets >> 4) & 0xF);
        _a[i0] = Built;
        _b[i0] = 0;
        _c[i0] = (sets & 0xFF) | ((uint)TileFor(fs) << 8);
        for (int s = 0; s < 4; s++)
        {
            var (nc, nr) = RoomGrid.Neighbour(column, row, s);
            if (IsBuilt(nc, nr))
            {
                Put(column, row, s, 0, 0);
                Put(nc, nr, (s + 2) & 3, 0, 0);
            }
            else
            {
                Put(column, row, s, 7, WallVariant(column, row));
            }
        }
        CornersAround(column, row);
        return true;
    }

    /// <summary>
    /// A built cell takes the sets given (<see cref="WallSet"/>, <see cref="FloorSet"/>): with another wall set its
    /// walls and doorways become that set's plain wall and first doorway (the old variant numbers mean other pieces
    /// there), its corners variant 0; with another floor set — a tile of that set. Special cells (rounded and diagonal
    /// pieces, their numbers point into the old set) and cells without a wall set stay as they are.
    /// </summary>
    public bool Repaint(int column, int row)
    {
        if (!IsBuilt(column, row) || (WallSet == null && FloorSet == null))
            return false;
        int i0 = row * _w + column;
        uint c = _c[i0];
        if ((c & 0xF) == 0xF || (c >> 16) != 0)
            return false;
        uint ws = WallSet != null ? (uint)SetIndex(_wallSets, WallSet, "стен") : c & 0xF;
        uint fs = FloorSet != null ? (uint)SetIndex(_floorSets, FloorSet, "пола") : (c >> 4) & 0xF;
        if (ws == (c & 0xF) && fs == ((c >> 4) & 0xF))
            return false;
        bool newWalls = ws != (c & 0xF), newFloor = fs != ((c >> 4) & 0xF);
        _c[i0] = (c & ~0xFFu) | ws | (fs << 4);
        if (newFloor)
        {
            _c[i0] = (_c[i0] & ~0xFF00u) | ((uint)TileFor((int)fs) << 8);
            _a[i0] &= ~LevelTerrain.TerrainCell;
        }
        if (newWalls)
        {
            for (int s = 0; s < 4; s++)
            {
                uint kind = SideKind(column, row, s);
                Put(column, row, s, kind, kind switch { 7 => WallVariant(column, row), 0xB => DoorwayVariant(column, row), _ => 0 });
            }
            _b[i0] &= 0xFFFF; // corner variants
        }
        return true;
    }

    /// <summary>The number of a set in the grid's list; a set not listed yet is added (at most <see cref="MaxSets"/>).</summary>
    private static int SetIndex(List<Name16> list, string name, string what)
    {
        int i = list.FindIndex(n => n.Text.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
            return i;
        if (list.Count >= MaxSets)
            throw new InvalidOperationException($"В сетке уровня уже {MaxSets} наборов {what} — больше она не вмещает; возьмите один из них");
        if (!Name16.IsValid(name, out var problem))
            throw new ArgumentException(problem);
        list.Add(Name16.From(name));
        return list.Count - 1;
    }

    /// <summary>
    /// A built cell shows the level's ground in place of a floor of a set (0.9.70): the game lays a tile of the ground where this bit is, and no floor where the cell names no set of floors. Most cells
    /// of the game's levels are like that.
    /// </summary>
    public bool MakeGround(int column, int row)
    {
        if (!IsBuilt(column, row) || (_a[row * _w + column] & LevelTerrain.TerrainCell) != 0)
            return false;
        int i = row * _w + column;
        _a[i] |= LevelTerrain.TerrainCell;
        _c[i] = _c[i] & ~0xFFF0u | 0xF0u;
        return true;
    }

    /// <summary>The cell gets a floor of a set again: the one given (<see cref="FloorSet"/>), else the one the level has most of.</summary>
    public bool MakeFloor(int column, int row)
    {
        if (!IsBuilt(column, row) || (_a[row * _w + column] & LevelTerrain.TerrainCell) == 0 || FloorSet == null && _floorSets.Count == 0)
            return false;
        int i = row * _w + column;
        int fs = FloorSet != null ? SetIndex(_floorSets, FloorSet, "пола") : _tiles.Count > 0 ? _tiles.MaxBy(t => t.Value.Count).Key : 0;
        _a[i] &= ~LevelTerrain.TerrainCell;
        _c[i] = _c[i] & ~0xFFF0u | (uint)fs << 4 | (uint)TileFor(fs) << 8;
        return true;
    }

    /// <summary>Removes a cell: it becomes empty (no sets), the built cells around it get a wall on that side.</summary>
    public bool Erase(int column, int row)
    {
        if (!IsBuilt(column, row))
            return false;
        int i0 = row * _w + column;
        _a[i0] = 0;
        _b[i0] = 0;
        _c[i0] = NoSets;
        for (int s = 0; s < 4; s++)
        {
            var (nc, nr) = RoomGrid.Neighbour(column, row, s);
            if (!IsBuilt(nc, nr))
                continue;
            int back = (s + 2) & 3;
            if (SideKind(nc, nr, back) != 7)
                Put(nc, nr, back, 7, WallVariant(nc, nr));
        }
        CornersAround(column, row);
        return true;
    }

    /// <summary>
    /// The boundary on side <paramref name="side"/> of a built cell becomes open, a wall or a doorway, in both cells.
    /// Toward an empty cell only a wall or a doorway (the game would leave a hole). A wall or a doorway already there
    /// keeps its variant. False when nothing changed or it cannot be.
    /// </summary>
    public bool SetSide(int column, int row, int side, GridSide kind)
    {
        if (!IsBuilt(column, row))
            return false;
        var (nc, nr) = RoomGrid.Neighbour(column, row, side);
        bool other = IsBuilt(nc, nr);
        if (!other && kind == GridSide.Open)
            return false;
        uint k = (uint)kind;
        int back = (side + 2) & 3;
        if (SideKind(column, row, side) == k && (!other || SideKind(nc, nr, back) == k))
            return false;
        Set(column, row, side);
        if (other)
            Set(nc, nr, back);
        CornersAround(column, row);
        if (other)
            CornersAround(nc, nr);
        return true;

        void Set(int c, int r, int s)
        {
            if (SideKind(c, r, s) == k)
                return;
            int variant = kind switch { GridSide.Wall => WallVariant(c, r), GridSide.Doorway => DoorwayVariant(c, r), _ => 0 };
            Put(c, r, s, k, variant);
        }
    }

    /// <summary>Special cells that became ordinary because the brush changed one of their sides.</summary>
    public int SpecialsUndone { get; private set; }

    private void Put(int column, int row, int side, uint kind, int variant)
    {
        int i = row * _w + column, sh = 4 * side;
        if (((_a[i] >> sh) & 0xF) != kind && (_c[i] & SpecialBits) != 0)
        {
            _c[i] &= ~SpecialBits;
            SpecialsUndone++;
        }
        _a[i] = (_a[i] & ~(0xFu << sh)) | (kind << sh);
        _b[i] = (_b[i] & ~(0xFu << sh)) | ((uint)variant << sh);
    }

    // ---------------------------------------------------------------- half walls

    /// <summary>
    /// The end of a side a point is nearer to: 1 — the left end, where the game puts the left piece of a half wall
    /// (+WL…, by corner <paramref name="side"/>), 2 — the right end (+WR…, by corner side − 1). The pieces are modelled
    /// for side 0 and turned like walls (<see cref="LevelGridBuilder.SideRotation"/>): left is −x of the piece.
    /// </summary>
    public static int EndAt(RfcGridChunk grid, int column, int row, int side, Vector3 point)
    {
        var centre = grid.CellCentre(column, row);
        float dx = point.X - centre.X, dz = point.Z - centre.Y;
        var (cos, sin) = (side & 3) switch { 0 => (1f, 0f), 1 => (0f, 1f), 2 => (-1f, 0f), _ => (0f, -1f) };
        return dx * cos - dz * sin < 0 ? 1 : 2;
    }

    /// <summary>
    /// Half walls: puts (<paramref name="on"/>) or takes away the piece of wall at one end of a side between two built
    /// cells (<paramref name="end"/>: 1 — left, 2 — right, <see cref="EndAt"/>), in both cells (the left piece of one is
    /// the right piece of the other). On an open side — that piece; next to the piece at the other end — both, a wide
    /// opening between them; a wall or a doorway stays as it is. Taking the piece from a wall, a doorway or both pieces
    /// leaves the piece at the other end. False when nothing changed or the other cell is empty (a half wall toward the
    /// void would leave a hole).
    /// </summary>
    public bool Stub(int column, int row, int side, int end, bool on)
    {
        if (!IsBuilt(column, row) || end is not (1 or 2))
            return false;
        var (nc, nr) = RoomGrid.Neighbour(column, row, side);
        if (!IsBuilt(nc, nr))
            return false;
        uint now = SideKind(column, row, side), e = (uint)end, other = 3 - e;
        uint want = on
            ? now == 0 ? e : now == other ? 3 : now
            : now is 7 or 0xB or 3 ? other : now == e ? 0 : now;
        int back = (side + 2) & 3;
        uint mirror = want is 1 or 2 ? 3 - want : want;
        if (want == now && SideKind(nc, nr, back) == mirror)
            return false;
        Put(column, row, side, want, want == 0 ? 0 : HalfVariant(column, row));
        Put(nc, nr, back, mirror, mirror == 0 ? 0 : HalfVariant(nc, nr));
        CornersAround(column, row);
        CornersAround(nc, nr);
        return true;
    }

    // ---------------------------------------------------------------- special pieces

    /// <summary>The special piece type of a cell (0 — an ordinary cell, or not built).</summary>
    public int SpecialAt(int column, int row) => IsBuilt(column, row) ? (int)((_c[row * _w + column] >> 16) & 0x1F) : 0;

    /// <summary>The turn (0–3) and number of a special cell's piece.</summary>
    public (int Turn, int Number) SpecialPlace(int column, int row)
    {
        uint c = IsBuilt(column, row) ? _c[row * _w + column] : 0;
        return ((int)((c >> 21) & 3), (int)((c >> 23) & 0x1F));
    }

    /// <summary>
    /// What a special piece needs of the cell's sides, in the piece's frame (side j of the piece is side (j + turn) &amp; 3
    /// of the cell), as in the game's levels: W wall, D doorway, O open, C closed by the arch (a wall, a doorway or the
    /// piece of a half wall by that corner), * anything. The piece takes the place of these sides.
    /// </summary>
    private static readonly Dictionary<int, string> Needs = new()
    {
        [CornerCut] = "WWOO",
        [Corridor] = "WOWO",
        [DeadEnd] = "WWWO",
        [6] = "DO*O",
        [7] = "DC*C",
        [8] = "DC*O",
        [9] = "DO*C",
    };

    /// <summary>
    /// Puts a special piece of the cell's wall set into a built cell (<see cref="CornerCut"/>, <see cref="Corridor"/>,
    /// <see cref="DeadEnd"/>, <see cref="Arch"/>), <paramref name="number"/> — which of the set's pieces of that type
    /// (the game takes its last one when there are fewer). It goes in the turn that fits the cell's sides; of several
    /// that fit, the one whose place (the cut corner, the middle of the wall or doorway) is nearest to
    /// <paramref name="near"/> (x, z of the level). For an arch the kind is picked by the sides beside the doorway:
    /// open on both — 6, closed on both — 7, on side 1 of the piece — 8, on side 3 — 9. False and the reason (for the
    /// status line) when it does not fit or the set has no such piece; false without a reason when it is there already.
    /// </summary>
    public bool PutSpecial(int column, int row, int type, int number, Vector2 near, out string? why)
    {
        why = null;
        if (!IsBuilt(column, row) || (_c[row * _w + column] & 0xF) == 0xF)
        {
            why = "Особый кусок ставится в построенную клетку с набором стен";
            return false;
        }
        int i0 = row * _w + column;
        var centre = _grid.CellCentre(column, row);
        int best = -1, bestType = type;
        float bestDistance = float.MaxValue;
        for (int turn = 0; turn < 4; turn++)
        {
            int t = type == Arch ? ArchKind(column, row, turn) : type;
            if (t == 0 || !Needs.TryGetValue(t, out var need) || !Fits(column, row, turn, need))
                continue;
            // where the piece is: the corner it cuts, else the middle of its side 0 (turned like the walls)
            var local = type == CornerCut ? new Vector2(-300, -300) : new Vector2(0, -300);
            var (cos, sin) = turn switch { 0 => (1f, 0f), 1 => (0f, 1f), 2 => (-1f, 0f), _ => (0f, -1f) };
            var at = centre + new Vector2(local.X * cos + local.Y * sin, -local.X * sin + local.Y * cos);
            float d = Vector2.DistanceSquared(at, near);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = turn;
                bestType = t;
            }
        }
        if (best < 0)
        {
            why = type switch
            {
                CornerCut => "Срез угла ставится в угол комнаты: у клетки две соседние стороны — стены, две другие открыты",
                Corridor => "Коридор ставится в клетку со стенами с двух противоположных сторон и открытыми двумя другими",
                DeadEnd => "Тупик ставится в клетку со стенами с трёх сторон и открытой четвёртой",
                _ => "Большая арка ставится в клетку с проёмом (режим «Проём»)",
            };
            return false;
        }
        var set = WallSetOf(column, row);
        if (set != null && !set.Specials.Any(p => p.Type == bestType))
        {
            int ws = (int)(_c[i0] & 0xF);
            why = $"В наборе {_wallSets[ws].Text} нет {SpecialName(bestType)} — выберите другой кусок или клетку другого набора";
            return false;
        }
        uint bits = ((uint)bestType << 16) | ((uint)best << 21) | ((uint)Math.Clamp(number, 0, 31) << 23);
        if ((_c[i0] & SpecialBits) == bits)
            return false;
        _c[i0] = (_c[i0] & ~SpecialBits) | bits;
        return true;
    }

    /// <summary>The special piece leaves the cell: it is built from its sides again. False when it had none.</summary>
    public bool ClearSpecial(int column, int row)
    {
        if (SpecialAt(column, row) == 0)
            return false;
        _c[row * _w + column] &= ~SpecialBits;
        return true;
    }

    /// <summary>"срезанного угла", "арки у стены слева"… — the genitive for the status line.</summary>
    public static string SpecialName(int type) => type switch
    {
        CornerCut => "среза угла",
        Corridor => "куска коридора",
        DeadEnd => "тупика",
        6 => "большой арки",
        7 => "арки между стенами",
        8 => "арки со стеной с одной стороны (вид 8)",
        9 => "арки со стеной с другой стороны (вид 9)",
        _ => $"особого куска вида {type}",
    };

    private bool Fits(int column, int row, int turn, string need)
    {
        for (int j = 0; j < 4; j++)
        {
            int side = (j + turn) & 3;
            uint k = SideKind(column, row, side);
            var (nc, nr) = RoomGrid.Neighbour(column, row, side);
            bool ok = need[j] switch
            {
                'W' => k == 7,
                'D' => k == 0xB,
                'O' => k == 0 && IsBuilt(nc, nr),
                'C' => Closed(k, j),
                _ => true,
            };
            if (!ok)
                return false;
        }
        return true;
    }

    /// <summary>Side j (1 or 3) of the piece closes the arch: a wall, a doorway or the half wall's piece by the doorway's corner.</summary>
    private static bool Closed(uint kind, int j) => AtEnd(kind, j == 1 ? 2u : 1u) != 0;

    /// <summary>The kind of arch a doorway on side 0 of the piece (cell side <paramref name="turn"/>) takes; 0 — no doorway there.</summary>
    private int ArchKind(int column, int row, int turn)
    {
        if (SideKind(column, row, turn) != 0xB)
            return 0;
        bool left = Closed(SideKind(column, row, (turn + 1) & 3), 1), right = Closed(SideKind(column, row, (turn + 3) & 3), 3);
        return left && right ? 7 : left ? 8 : right ? 9 : 6;
    }

    // ---------------------------------------------------------------- what a new cell takes

    /// <summary>Wall set and floor set (bits 0–7 of the sets) of a built neighbour with a wall set, else the level's most used, else 0.</summary>
    private uint SetsNear(int column, int row)
    {
        for (int s = 0; s < 4; s++)
        {
            var (nc, nr) = RoomGrid.Neighbour(column, row, s);
            if (IsBuilt(nc, nr) && (_c[nr * _w + nc] & 0xF) != 0xF)
                return _c[nr * _w + nc] & 0xFF;
        }
        var counts = new Dictionary<uint, int>();
        for (int i = 0; i < _a.Length; i++)
        {
            if ((_a[i] & Built) != 0 && (_c[i] & 0xF) != 0xF)
                counts[_c[i] & 0xFF] = counts.GetValueOrDefault(_c[i] & 0xFF) + 1;
        }
        return counts.Count > 0 ? counts.MaxBy(p => p.Value).Key : 0;
    }

    /// <summary>A tile the level's cells of this floor set use (as often as they use it), among the set's plain tiles.</summary>
    private int TileFor(int floorSet)
    {
        var plain = floorSet < _floorSets.Count ? _floorPieces?.Invoke(_floorSets[floorSet].Text)?.FloorTiles : null;
        if (_tiles.TryGetValue(floorSet, out var used))
        {
            var fit = plain == null ? used : used.Where(plain.Contains).ToList();
            if (fit.Count > 0)
                return fit[_random.Next(fit.Count)];
        }
        return plain == null || plain.Count == 0 || plain.Contains(0) ? 0 : plain[0];
    }

    private GridSetPieces? WallSetOf(int column, int row)
    {
        int ws = (int)(_c[row * _w + column] & 0xF);
        return ws < _wallSets.Count ? _wallPieces?.Invoke(_wallSets[ws].Text) : null;
    }

    /// <summary>The plain wall: variant 0 (the one the game's levels use most), or the set's first wall.</summary>
    private int WallVariant(int column, int row) => First(WallSetOf(column, row)?.Walls);

    /// <summary>The half walls' variant: the first number with both pieces.</summary>
    private int HalfVariant(int column, int row) => First(WallSetOf(column, row)?.Halves);

    /// <summary>The set's first doorway (GEWS_UWA02 has only doorway 1).</summary>
    private int DoorwayVariant(int column, int row) => First(WallSetOf(column, row)?.Doorways);

    private static int First(IReadOnlyList<int>? pieces) => pieces == null || pieces.Count == 0 || pieces.Contains(0) ? 0 : pieces[0];
}
