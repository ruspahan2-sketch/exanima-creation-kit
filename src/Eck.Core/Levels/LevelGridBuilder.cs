using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>What a placed mesh of the level grid belongs to.</summary>
public enum GridPieceKind
{
    Wall,
    /// <summary>Wall with an opening (side kind 0xB): arches, door frames.</summary>
    Door,
    Corner,
    /// <summary>Special cell piece ("+T…": rounded and diagonal walls, pillars…).</summary>
    Special,
    /// <summary>Floor strip or centre tile, merged by the game into the cell's "+Floor" object.</summary>
    Floor,
    /// <summary>Ceiling strip, merged into "+Ceiling" (built only with an engine setting not decoded yet, or always in fallback cells).</summary>
    Ceiling,
    /// <summary>Child of a floor centre tile placed as its own object (grates in the floor).</summary>
    Prop,
}

/// <summary>
/// One mesh node of a wall or floor set placed by the grid: node <see cref="Node"/> (index in the set file's nodes)
/// of <c>Resource.rpk/&lt;Set&gt;.rfc</c> at <see cref="World"/> (level units, row-vector form v' = v · M).
/// </summary>
/// <param name="Helper">Service node ("[…" occluder, "#…" pattern) that the game clones but that is not plain visible geometry.</param>
/// <param name="FloorSet">For floors: the cell's floor set (where <paramref name="FloorMaterial"/> comes from).</param>
/// <param name="FloorMaterial">For floors: the floor set's material that replaces materials named "+…", with the
/// texture laid out per cell (u = x/600 + 0.5, v = 0.5 − z/600, FUN_100145890); null otherwise.</param>
public readonly record struct GridMesh(string Set, int Node, Matrix4x4 World, GridPieceKind Kind, bool Helper,
                                       string? FloorSet, string? FloorMaterial, int Row, int Column);

/// <summary>Piece numbers of a set file: plain walls and doorways of a wall set, plain centre tiles of a floor set.</summary>
public sealed record GridSetPieces(IReadOnlyList<int> Walls, IReadOnlyList<int> Doorways, IReadOnlyList<int> FloorTiles)
{
    public GridSetPieces(IReadOnlyList<int> walls, IReadOnlyList<int> doorways, IReadOnlyList<int> floorTiles,
        IReadOnlyList<int> halves, IReadOnlyList<GridSpecialPiece> specials)
        : this(walls, doorways, floorTiles)
    {
        Halves = halves;
        Specials = specials;
    }

    /// <summary>Variants of the half walls: numbers with both a left (+WL…) and a right (+WR…) piece.</summary>
    public IReadOnlyList<int> Halves { get; init; } = [];

    /// <summary>The set's special pieces (+T…) as a cell's sets field picks them: type, number among that type, node name.</summary>
    public IReadOnlyList<GridSpecialPiece> Specials { get; init; } = [];
}

/// <summary>
/// A special piece of a wall set (+T…): <paramref name="Type"/> as in the cell's sets field (3 — corner cut, 4 — corridor,
/// 5 — dead end, 6 — arch, 7 — arch between walls, 8 / 9 — arch by a wall on one side, 10 — rare), its number among the
/// set's pieces of that type (bits 23–27) and the node's name ("+TCD00.").
/// </summary>
public sealed record GridSpecialPiece(int Type, int Number, string Name);

/// <summary>
/// Rebuilds the walls, floors and ceilings of a level from its grid (chunk 0x3DED) the way the game does
/// (FUN_100148790 cell loop, FUN_100145c90 cell, FUN_100146a50 fallback; docs/RESEARCH.md §4.9). Pieces are the
/// root nodes of the wall sets (GEWS_*) and floor sets (GEFS_*) of Resource.rpk, named "+&lt;kind&gt;&lt;sub&gt;&lt;A|B&gt;&lt;nn&gt;";
/// a piece is modelled for side 0 (−Z) and turned by side · 90° about the vertical, its root put at the cell centre.
/// Checked against the research prototype (research/scripts/grid_pieces.py) on all 29 levels.
/// </summary>
public sealed class LevelGridBuilder
{
    public const uint FlagCell = 0x80000;
    public const uint FlagFallback = 0x800000;
    public const string DefaultWallSet = "GEWS_UWA01";
    public const string DefaultFloorSet = "GEFS_UWA01";

    /// <summary>DAT_1002ba770: sides and corners a special piece replaces, per type 1..10, rotation 0.</summary>
    private static readonly uint[] SpecialMask =
        [0x7777FFFF, 0x7070FFFF, 0x7077FFFF, 0x7777FFFF, 0x7777FFFF, 0x7007000F, 0x7007000F, 0x7007000F, 0x7007000F, 0x00770FFF];

    /// <summary>DAT_1002ba810: the special cell also gets the centre floor tile and the centre ceiling.</summary>
    private static readonly bool[] SpecialCentre = [false, false, false, false, false, true, true, true, true, false];

    private readonly RfcGridChunk _grid;
    private readonly Func<string, RfcFile?> _load;
    private readonly bool _ceilings;
    private readonly Dictionary<string, SetFile?> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WallSet> _wallSets = new();
    private readonly List<FloorSet> _floorSets = new();
    private readonly uint[] _b, _c;

    /// <param name="loadSet">Reads Resource.rpk/&lt;name&gt;.rfc (any case), null when there is no such file.</param>
    /// <param name="ceilings">Build ceilings as the game does with its ceiling setting on (+0x1e34 &amp; 3, meaning not known).</param>
    public LevelGridBuilder(RfcGridChunk grid, Func<string, RfcFile?> loadSet, bool ceilings = false)
    {
        _grid = grid;
        _load = loadSet;
        _ceilings = ceilings;
        _b = (uint[])grid.Variants.Clone();
        _c = (uint[])grid.Sets.Clone();
        if (grid.Reserved == 600)
            ConvertOldLayout();
    }

    public List<GridMesh> Meshes { get; } = new();
    public List<string> Notes { get; } = new();

    public int Cells { get; private set; }
    public int SpecialCells { get; private set; }
    public int FallbackCells { get; private set; }
    public int Walls { get; private set; }
    public int Doors { get; private set; }
    public int Corners { get; private set; }
    public int Specials { get; private set; }
    public int FloorParts { get; private set; }
    public int CeilingParts { get; private set; }
    public int Props { get; private set; }
    /// <summary>Side or corner kinds the game does not build (none in the game's levels).</summary>
    public int UnknownKinds { get; private set; }

    /// <summary>Set files actually used (after the fallbacks), in load order.</summary>
    public IEnumerable<string> SetNames => _files.Where(f => f.Value != null).Select(f => f.Value!.Name);

    public LevelGridBuilder Build()
    {
        foreach (var name in _grid.WallSets)
            _wallSets.Add(new WallSet(Resolve(name.Text, DefaultWallSet, "стен")));
        foreach (var name in _grid.FloorSets)
            _floorSets.Add(new FloorSet(Resolve(name.Text, DefaultFloorSet, "пола")));
        foreach (var ws in _wallSets)
            Notes.AddRange(ws.Warnings);
        if (_wallSets.Count == 0)
        {
            Notes.Add("У уровня нет наборов стен: игра ничего не строит из сетки");
            return this;
        }
        int w = _grid.Width, h = _grid.Height;
        for (int row = 1; row < h - 1; row++)
        {
            for (int col = 1; col < w - 1; col++)
            {
                int i = row * w + col;
                uint a = _grid.Walls[i], b = _b[i], c = _c[i];
                if ((a & FlagCell) == 0)
                    continue;
                Cells++;
                if (!Cell(row, col, a, b, c) && (a & FlagFallback) != 0)
                {
                    FallbackCells++;
                    CeilingOnly(row, col, a, b, c);
                }
            }
        }
        return this;
    }

    /// <summary>The loaded set file (for the display: materials of the floor set).</summary>
    public RfcFile? SetFileOf(string name) => _files.TryGetValue(name, out var f) ? f?.File : null;

    /// <summary>
    /// Piece numbers a wall set file offers (the variants a side may take): plain walls (+WC…) and doorways (+WD…) that
    /// the game builds (slot A present), in order. A variant outside these falls back to 0, and where 0 is empty the
    /// game builds nothing (GEWS_UWA02 has no doorway 0).
    /// </summary>
    public static GridSetPieces WallPieces(string name, RfcFile file)
    {
        var ws = new WallSet(new SetFile(name, file));
        var halves = Numbers(ws.WL).Intersect(Numbers(ws.WR)).ToArray();
        // numbered as FindSpecial counts them: every record of the type, with or without a node
        var specials = new List<GridSpecialPiece>();
        var counts = new Dictionary<int, int>();
        for (int k = 0; k < ws.T.Count; k++)
        {
            int type = (int)((ws.T[k].Code >> 16) & 0x1F);
            if (type == 0)
                continue;
            int number = counts.GetValueOrDefault(type);
            counts[type] = number + 1;
            if (ws.T[k].A >= 0)
                specials.Add(new GridSpecialPiece(type, number, ws.File.NodeName(ws.T[k].A)));
        }
        return new GridSetPieces(Numbers(ws.WC), Numbers(ws.WD), [], halves, specials);

        static int[] Numbers(PieceList list) => Enumerable.Range(0, list.Count).Where(i => list[i].A >= 0).ToArray();
    }

    /// <summary>
    /// Centre floor tiles (+FM…) of a floor set file that are plain: a tile with child nodes brings objects with it
    /// (grates in the floor), so the brush does not pick it.
    /// </summary>
    public static GridSetPieces FloorPieces(string name, RfcFile file)
    {
        var fs = new FloorSet(new SetFile(name, file));
        var tiles = Enumerable.Range(0, fs.Middle.Count)
            .Where(i => fs.Middle[i].A >= 0 && fs.File.Children[fs.Middle[i].A].Count == 0).ToArray();
        return new GridSetPieces([], [], tiles);
    }

    /// <summary>Name of the set node a mesh comes from ("+WCA00.001").</summary>
    public string NodeName(GridMesh m) => _files.TryGetValue(m.Set, out var f) && f != null ? f.NodeName(m.Node) : "";

    // ---------- sets ----------

    private SetFile Resolve(string name, string fallback, string what)
    {
        var f = Load(name);
        if (f != null)
            return f;
        Notes.Add($"Набор {what} {name} не найден — как в игре, взят {fallback}");
        return Load(fallback) ?? throw new InvalidDataException($"Нет запасного набора {what} {fallback}");
    }

    private SetFile? Load(string name)
    {
        if (_files.TryGetValue(name, out var f))
            return f;
        var rfc = _load(name);
        f = rfc == null ? null : new SetFile(name, rfc);
        _files[name] = f;
        return f;
    }

    /// <summary>FUN_1001c7b80: the layout of files with header value 600 (none in 0.9.5.2g; from the code only).</summary>
    private void ConvertOldLayout()
    {
        for (int i = 0; i < _c.Length; i++)
        {
            uint b = _b[i], c = _c[i];
            _b[i] = b & 0x3333FFFF;
            _c[i] = ((c & 0x180000) << 2) | (c & 0x70000) | ((c & 0xE00000) << 2) | ((((b >> 20) & 0xC) | ((b >> 18) & 3)) << 8) | (c & 0xFF);
        }
        Notes.Add("Сетка старого вида (600): поля переведены как в игре (не проверено на данных)");
    }

    // ---------- geometry helpers ----------

    /// <summary>FUN_1001447a0 for i quarter turns: rows (c, 0, −s), (0, 1, 0), (s, 0, c), exact.</summary>
    public static Matrix4x4 SideRotation(int side, Vector3 position)
    {
        var (c, s) = (side & 3) switch { 0 => (1f, 0f), 1 => (0f, 1f), 2 => (-1f, 0f), _ => (0f, -1f) };
        return new Matrix4x4(c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, position.X, position.Y, position.Z, 1);
    }

    /// <summary>FUN_100140520: turns the side and corner fields of a mask by r quarter turns (bits 0x88880000 stay).</summary>
    public static uint RotateMask(uint m, int r)
    {
        uint keep = m & 0x88880000;
        return (r & 3) switch
        {
            0 => m,
            1 => ((m & 0x07770FFF) << 4) | ((m & 0x7000F000) >> 12) | keep,
            2 => ((m & 0x007700FF) << 8) | ((m & 0x7700FF00) >> 8) | keep,
            _ => ((m & 0x0007000F) << 12) | ((m & 0x7770FFF0) >> 4) | keep,
        };
    }

    public Vector3 CellCentre(int row, int col)
    {
        var c = _grid.CellCentre(col, row);
        return new Vector3(c.X, 0, c.Y);
    }

    private static bool IsHelper(string name) => name.Length > 0 && name[0] is '[' or '#';

    private void Add(SetFile f, int node, Matrix4x4 world, GridPieceKind kind, bool helper, int row, int col, FloorSet? floor = null) =>
        Meshes.Add(new GridMesh(f.Name, node, world, kind, helper, floor?.File.Name, floor?.Material, row, col));

    /// <summary>A node and its children (meshes only), children through their own local matrices.</summary>
    private void Subtree(SetFile f, int node, Matrix4x4 world, GridPieceKind kind, int row, int col)
    {
        if (f.HasMesh(node))
            Add(f, node, world, kind, IsHelper(f.NodeName(node)), row, col);
        foreach (int ch in f.Children[node])
            Subtree(f, ch, f.Local(ch) * world, kind, row, col);
    }

    /// <summary>FUN_1001449a0: a copy of a piece at the cell centre turned to the side; returns its "+F…" and "+R…" children.</summary>
    private (int Floor, int Ceiling) Instance(SetFile f, int piece, GridPieceKind kind, int side, Vector3 pos, int row, int col)
    {
        var world = SideRotation(side, pos);
        if (f.HasMesh(piece))
            Add(f, piece, world, kind, false, row, col);
        int floor = -1, ceiling = -1;
        foreach (int ch in f.Children[piece])
        {
            var name = f.NodeName(ch);
            if (name.StartsWith('+'))
            {
                if (name.Length > 1 && name[1] == 'F')
                    floor = ch;
                else if (name.Length > 1 && name[1] == 'R')
                    ceiling = ch;
            }
            else if (name.StartsWith('[') && _ceilings)
            {
                // occluder list of the cell (only with ceilings on), not drawn
            }
            else
            {
                Subtree(f, ch, f.Local(ch) * world, kind, row, col);
            }
        }
        switch (kind)
        {
            case GridPieceKind.Wall: Walls++; break;
            case GridPieceKind.Door: Doors++; break;
            case GridPieceKind.Corner: Corners++; break;
            case GridPieceKind.Special: Specials++; break;
        }
        return (floor, ceiling);
    }

    /// <summary>A floor or ceiling strip merged into the cell's "+Floor" / "+Ceiling": the node's own mesh only.</summary>
    private void Strip(GridPieceKind kind, SetFile? f, int node, int side, Vector3 pos, int row, int col, FloorSet? fs = null, bool always = false)
    {
        if (f == null || node < 0)
            return;
        if (kind == GridPieceKind.Ceiling && !(_ceilings || always))
            return;
        var world = side >= 0 ? SideRotation(side, pos) : Matrix4x4.CreateTranslation(pos);
        if (kind == GridPieceKind.Floor)
            FloorParts++;
        else
            CeilingParts++;
        if (f.HasMesh(node))
            Add(f, node, world, kind, false, row, col, kind == GridPieceKind.Floor ? fs : null);
    }

    // ---------- pieces ----------

    /// <summary>FUN_100144b70: wall of a list; the floor under it — its "+F" child or the side strip, the ceiling — "+R" or R[3].</summary>
    private void Wall(WallSet ws, FloorSet? fs, PieceList list, int side, int variant, Vector3 pos, int row, int col, GridPieceKind kind)
    {
        if (list.Count < 1)
            return;
        if (variant >= list.Count || list[variant].A < 0)
            variant = 0;
        var rec = list[variant];
        int piece = rec.B >= 0 && side >= 2 ? rec.B : rec.A;
        if (piece < 0)
            return;
        var (floor, ceiling) = Instance(ws.File, piece, kind, side, pos, row, col);
        if (fs != null)
        {
            if (floor >= 0)
                Strip(GridPieceKind.Floor, ws.File, floor, side, pos, row, col, fs);
            else
                Strip(GridPieceKind.Floor, fs.File, fs.Edge(3), side, pos, row, col, fs);
        }
        if (ceiling >= 0)
            Strip(GridPieceKind.Ceiling, ws.File, ceiling, side, pos, row, col);
        else
            Strip(GridPieceKind.Ceiling, ws.File, ws.Ceiling(3), side, pos, row, col);
    }

    /// <summary>FUN_100145540: corner piece (always slot A); default floor — the corner strip, default ceiling — R[3] (sic).</summary>
    private void Corner(WallSet ws, FloorSet? fs, PieceList list, int side, int variant, Vector3 pos, int row, int col)
    {
        if (list.Count < 1)
        {
            Notes.Add($"Клетка {row}, {col}: список углов пуст");
            return;
        }
        if (variant >= list.Count || list[variant].A < 0)
            variant = 0;
        int piece = list[variant].A;
        if (piece < 0)
            return;
        var (floor, ceiling) = Instance(ws.File, piece, GridPieceKind.Corner, side, pos, row, col);
        if (fs != null)
        {
            if (floor >= 0)
                Strip(GridPieceKind.Floor, ws.File, floor, side, pos, row, col, fs);
            else
                Strip(GridPieceKind.Floor, fs.File, fs.Edge(4), side, pos, row, col, fs);
        }
        if (ceiling >= 0)
            Strip(GridPieceKind.Ceiling, ws.File, ceiling, side, pos, row, col);
        else
            Strip(GridPieceKind.Ceiling, ws.File, ws.Ceiling(3), side, pos, row, col);
    }

    /// <summary>Centre tile of the floor set (variant from C bits 8–15) and its children as separate objects (FUN_1001468c0).</summary>
    private void CentreFloor(FloorSet fs, Vector3 pos, uint c, int row, int col)
    {
        if (fs.Middle.Count == 0)
            return;
        int v = (int)((c >> 8) & 0xFF);
        if (v >= fs.Middle.Count)
            v = 0;
        int tile = fs.Middle[v].A;
        if (tile < 0)
        {
            Notes.Add($"Клетка {row}, {col}: нет плитки пола № {v}");
            return;
        }
        Strip(GridPieceKind.Floor, fs.File, tile, -1, pos, row, col, fs);
        var f = fs.File;
        foreach (int ch in f.Children[tile])
        {
            // own rotation, position replaced by the cell centre
            var local = f.Local(ch);
            var world = local with { M41 = pos.X, M42 = pos.Y, M43 = pos.Z };
            Props++;
            if (f.HasMesh(ch))
                Add(f, ch, world, GridPieceKind.Prop, IsHelper(f.NodeName(ch)), row, col);
            foreach (int g in f.Children[ch])
                Subtree(f, g, f.Local(g) * world, GridPieceKind.Prop, row, col);
        }
    }

    private void CeilingPart(WallSet ws, int i, int side, Vector3 pos, int row, int col, bool always = false) =>
        Strip(GridPieceKind.Ceiling, ws.File, ws.Ceiling(i), side, pos, row, col, always: always);

    /// <summary>The want-th record of the T list with this type (from 0); the last such if fewer; record 0 if none.</summary>
    private static int FindSpecial(WallSet ws, int special, int want)
    {
        int found = 0;
        for (int k = 0; k < ws.T.Count; k++)
        {
            if ((ws.T[k].Code & 0x1F0000) == (uint)special << 16)
            {
                want--;
                found = k;
                if (want < 0)
                    break;
            }
        }
        return found;
    }

    /// <summary>FUN_100145c90. False when the cell has no wall set (C &amp; 0xF = 0xF): nothing is built.</summary>
    private bool Cell(int row, int col, uint a, uint b, uint c)
    {
        int wi = (int)(c & 0xF);
        if (wi == 0xF)
            return false;
        if (wi >= _wallSets.Count)
        {
            Notes.Add($"Клетка {row}, {col}: набор стен № {wi} вне списка");
            return false;
        }
        var ws = _wallSets[wi];
        int fi = (int)((c >> 4) & 0xF);
        var fs = fi < _floorSets.Count ? _floorSets[fi] : null;
        var pos = CellCentre(row, col);
        int special = (int)((c >> 16) & 0x1F);
        uint mask = 0;
        if (special == 0)
        {
            CeilingPart(ws, 0, -1, pos, row, col);
            if (fs != null)
                CentreFloor(fs, pos, c, row, col);
        }
        else
        {
            SpecialCells++;
            int rot = (int)((c >> 21) & 3);
            int want = (int)((c >> 23) & 0x1F);
            int t = special - 1;
            if (t < SpecialMask.Length)
                mask = RotateMask(SpecialMask[t], rot);
            else
                Notes.Add($"Клетка {row}, {col}: особый кусок типа {special} вне таблицы");
            // FUN_100144e20: like a wall, but floor and ceiling only from the piece's own "+F" / "+R" children
            if (ws.T.Count >= 1)
            {
                int found = FindSpecial(ws, special, want);
                var rec = found < ws.T.Count ? ws.T[found] : ws.T[0];
                int piece = rec.B >= 0 && rot >= 2 ? rec.B : rec.A;
                if (piece >= 0)
                {
                    var (floor, ceiling) = Instance(ws.File, piece, GridPieceKind.Special, rot, pos, row, col);
                    if (fs != null && floor >= 0)
                        Strip(GridPieceKind.Floor, ws.File, floor, rot, pos, row, col, fs);
                    if (ceiling >= 0)
                        Strip(GridPieceKind.Ceiling, ws.File, ceiling, rot, pos, row, col);
                }
            }
            if (t < SpecialCentre.Length && SpecialCentre[t])
            {
                if (fs != null)
                    CentreFloor(fs, pos, c, row, col);
                CeilingPart(ws, 0, -1, pos, row, col);
            }
        }
        for (int side = 0; side < 4; side++)
        {
            int sh = 4 * side;
            uint n = a >> sh;
            if ((mask & (0xFu << sh)) == 0)
            {
                uint kind = n & 0xF;
                int variant = (int)((b >> sh) & 0xF);
                switch (kind)
                {
                    case 0:
                        if (fs != null)
                            Strip(GridPieceKind.Floor, fs.File, fs.Edge(3), side, pos, row, col, fs);
                        CeilingPart(ws, 3, side, pos, row, col);
                        break;
                    case 1: // FUN_100145450
                        Wall(ws, fs, ws.WL, side, variant, pos, row, col, GridPieceKind.Wall);
                        if (fs != null)
                            Strip(GridPieceKind.Floor, fs.File, fs.Edge(2), side, pos, row, col, fs);
                        CeilingPart(ws, 2, side, pos, row, col);
                        break;
                    case 2: // FUN_100145360
                        Wall(ws, fs, ws.WR, side, variant, pos, row, col, GridPieceKind.Wall);
                        if (fs != null)
                            Strip(GridPieceKind.Floor, fs.File, fs.Edge(1), side, pos, row, col, fs);
                        CeilingPart(ws, 1, side, pos, row, col);
                        break;
                    case 3: // FUN_1001452e0
                        Wall(ws, fs, ws.WL, side, variant, pos, row, col, GridPieceKind.Wall);
                        Wall(ws, fs, ws.WR, side, variant, pos, row, col, GridPieceKind.Wall);
                        break;
                    case 7:
                        Wall(ws, fs, ws.WC, side, variant, pos, row, col, GridPieceKind.Wall);
                        break;
                    case 0xB:
                        Wall(ws, fs, ws.WD, side, variant, pos, row, col, GridPieceKind.Door);
                        break;
                    default:
                        UnknownKinds++;
                        break;
                }
            }
            if ((mask & (0x70000u << sh)) == 0)
            {
                uint ck = (n >> 16) & 7;
                int variant = (int)((b >> (sh + 16)) & 0xF);
                if (ck == 0)
                {
                    if (fs != null)
                        Strip(GridPieceKind.Floor, fs.File, fs.Edge(4), side, pos, row, col, fs);
                    CeilingPart(ws, 4, side, pos, row, col);
                }
                else if (ck <= 4)
                {
                    Corner(ws, fs, ck switch { 1 => ws.CL, 2 => ws.CR, 3 => ws.CI, _ => ws.CO }, side, variant, pos, row, col);
                }
                else
                {
                    UnknownKinds++;
                }
            }
        }
        return true;
    }

    /// <summary>FUN_1001450a0 / FUN_100144b00: ceiling over a wall or special piece without the piece (fallback cells).</summary>
    private void PieceCeiling(WallSet ws, PieceList list, int side, int variant, Vector3 pos, int row, int col)
    {
        if (list.Count < 1)
            return;
        if (variant >= list.Count || list[variant].A < 0)
            variant = 0;
        var rec = list[variant];
        int piece = rec.B >= 0 && side >= 2 ? rec.B : rec.A;
        if (piece < 0)
            return;
        int r = ws.File.FirstChild(piece, "+R");
        Strip(GridPieceKind.Ceiling, ws.File, r >= 0 ? r : ws.Ceiling(3), side, pos, row, col);
    }

    /// <summary>FUN_100145770: ceiling over a corner piece (fallback cells; built always, default R[3]).</summary>
    private void CornerCeiling(WallSet ws, PieceList list, int side, int variant, Vector3 pos, int row, int col)
    {
        if (list.Count < 1)
            return;
        if (variant >= list.Count || list[variant].A < 0)
            variant = 0;
        int piece = list[variant].A;
        if (piece < 0)
            return;
        int r = ws.File.FirstChild(piece, "+R");
        Strip(GridPieceKind.Ceiling, ws.File, r >= 0 ? r : ws.Ceiling(3), side, pos, row, col, always: true);
    }

    /// <summary>FUN_100146a50: a cell without a wall set but with A bit 23 — only a "+Ceiling", from the first wall set.</summary>
    private void CeilingOnly(int row, int col, uint a, uint b, uint c)
    {
        var ws = _wallSets[0];
        var pos = CellCentre(row, col);
        int special = (int)((c >> 16) & 0x1F);
        uint mask = 0;
        if (special == 0)
        {
            CeilingPart(ws, 0, -1, pos, row, col, always: true);
        }
        else
        {
            int t = special - 1;
            int rot = (int)((c >> 21) & 3);
            if (t < SpecialCentre.Length && SpecialCentre[t])
                CeilingPart(ws, 0, -1, pos, row, col, always: true);
            PieceCeiling(ws, ws.T, rot, FindSpecial(ws, special, (int)((c >> 23) & 0x1F)), pos, row, col);
            mask = t < SpecialMask.Length ? RotateMask(SpecialMask[t], rot) : 0;
        }
        for (int side = 0; side < 4; side++)
        {
            int sh = 4 * side;
            uint n = a >> sh;
            if ((mask & (0xFu << sh)) == 0)
            {
                int variant = (int)((b >> sh) & 0xF);
                switch (n & 0xF)
                {
                    case 0:
                        CeilingPart(ws, 3, side, pos, row, col);
                        break;
                    case 1: // FUN_100145200
                        PieceCeiling(ws, ws.WL, side, variant, pos, row, col);
                        CeilingPart(ws, 2, side, pos, row, col, always: true);
                        break;
                    case 2: // FUN_100145270
                        PieceCeiling(ws, ws.WR, side, variant, pos, row, col);
                        CeilingPart(ws, 1, side, pos, row, col, always: true);
                        break;
                    case 7:
                        PieceCeiling(ws, ws.WC, side, variant, pos, row, col);
                        break;
                    case 0xB:
                        PieceCeiling(ws, ws.WD, side, variant, pos, row, col);
                        break;
                    // kind 3 (L and R) is not handled by the game's fallback
                }
            }
            if ((mask & (0x70000u << sh)) == 0)
            {
                uint ck = (n >> 16) & 7;
                if (ck == 0)
                    CeilingPart(ws, 4, side, pos, row, col, always: true);
                else if (ck <= 4)
                    CornerCeiling(ws, ck switch { 1 => ws.CL, 2 => ws.CR, 3 => ws.CI, _ => ws.CO }, side, (int)((b >> (sh + 16)) & 0xF), pos, row, col);
            }
        }
    }

    // ---------- set files ----------

    private sealed class SetFile
    {
        public SetFile(string name, RfcFile file)
        {
            Name = name;
            File = file;
            Nodes = file.Nodes.ToList();
            Children = new List<int>[Nodes.Count];
            for (int i = 0; i < Nodes.Count; i++)
                Children[i] = new List<int>();
            for (int i = 0; i < Nodes.Count; i++)
            {
                int p = (int)Nodes[i].Parent - 1;
                if (p >= 0 && p < Nodes.Count && p != i)
                    Children[p].Add(i);
                else
                    Roots.Add(i);
            }
        }

        public string Name { get; }
        public RfcFile File { get; }
        public List<RfcNode> Nodes { get; }
        public List<int>[] Children { get; }
        public List<int> Roots { get; } = new();

        public Matrix4x4 Local(int i) => Nodes[i].LocalMatrix;
        public string NodeName(int i) => Nodes[i].Name.Text;
        public bool HasMesh(int i) => Nodes[i].Mesh != null;

        public int FirstChild(int node, string prefix)
        {
            foreach (int ch in Children[node])
            {
                if (NodeName(ch).StartsWith(prefix, StringComparison.Ordinal))
                    return ch;
            }
            return -1;
        }
    }

    /// <summary>Record of a piece list (0x20 bytes in the game): piece A, piece B for sides 2–3, type code.</summary>
    private struct PieceRecord
    {
        public int A, B;
        public uint Code;
    }

    private sealed class PieceList
    {
        private readonly List<PieceRecord> _items = new();

        public int Count => _items.Count;

        public PieceRecord this[int i] => _items[i];

        public void Set(int index, bool slotB, int node, uint code)
        {
            while (_items.Count <= index)
                _items.Add(new PieceRecord { A = -1, B = -1 });
            var r = _items[index];
            if (slotB)
                r.B = node;
            else
                r.A = node;
            r.Code = code;
            _items[index] = r;
        }
    }

    /// <summary>"+NN" number of a piece name: two digits at 4–5 (the game does not check them; outside 0–99 — skipped).</summary>
    private static int NameIndex(string name)
    {
        if (name.Length < 6)
            return -1;
        int v = (name[4] - '0') * 10 + name[5] - '0';
        return v is >= 0 and < 100 ? v : -1;
    }

    /// <summary>FUN_100147b20 (TGEWallSet): root nodes "+&lt;kind&gt;&lt;sub&gt;&lt;A|B&gt;&lt;nn&gt;" sorted into lists.</summary>
    private sealed class WallSet
    {
        public WallSet(SetFile file)
        {
            File = file;
            foreach (int node in file.Roots)
            {
                var nm = file.NodeName(node);
                if (nm.Length < 4 || nm[0] != '+')
                    continue;
                int idx = NameIndex(nm);
                uint code = 0;
                char k2 = nm[2];
                PieceList? list;
                switch (nm[1])
                {
                    case 'W':
                        list = k2 switch { 'C' => WC, 'D' => WD, 'L' => WL, 'R' => WR, _ => null };
                        break;
                    case 'C':
                        list = k2 switch { 'I' => CI, 'L' => CL, 'O' => CO, 'R' => CR, _ => null };
                        break;
                    case 'R':
                        list = R;
                        idx = k2 switch { 'M' => 0, 'L' => 1, 'R' => 2, 'B' => 3, 'C' => 4, _ => idx };
                        break;
                    case 'T':
                        list = T;
                        code = k2 switch
                        {
                            'A' => nm[3] switch { 'L' => 0x80000u, 'R' => 0x90000u, _ => 0x60000u },
                            'C' => nm[3] == 'R' ? 0x30001u : 0x30000u,
                            'O' => 1u << 16,
                            'W' => 2u << 16,
                            'P' => 4u << 16,
                            'N' => 5u << 16,
                            'E' => 7u << 16,
                            'R' => 10u << 16,
                            _ => 0u,
                        };
                        break;
                    default:
                        continue;
                }
                if (list == null || idx < 0)
                {
                    // the game would reuse a stale list or index here; no such node in the game's sets
                    Warnings.Add($"{file.Name}: кусок {nm} пропущен (вид или номер не из таблицы)");
                    continue;
                }
                list.Set(idx, nm[3] == 'B', node, code);
            }
        }

        public SetFile File { get; }
        public List<string> Warnings { get; } = new();
        public PieceList WC { get; } = new();
        public PieceList WD { get; } = new();
        public PieceList WL { get; } = new();
        public PieceList WR { get; } = new();
        public PieceList CL { get; } = new();
        public PieceList CR { get; } = new();
        public PieceList CI { get; } = new();
        public PieceList CO { get; } = new();
        public PieceList R { get; } = new();
        public PieceList T { get; } = new();

        public int Ceiling(int i) => i < R.Count ? R[i].A : -1;
    }

    /// <summary>FUN_100147790 (TGEFloorSet): "+F&lt;sub&gt;…": M — centre tiles, L/R/B/C — strips 1/2/3/4; the set's "+" material.</summary>
    private sealed class FloorSet
    {
        public FloorSet(SetFile file)
        {
            File = file;
            foreach (int node in file.Roots)
            {
                var nm = file.NodeName(node);
                if (nm.Length < 4 || !nm.StartsWith("+F", StringComparison.Ordinal))
                    continue;
                int idx = NameIndex(nm);
                var list = Edges;
                if (nm[2] == 'M')
                    list = Middle;
                else
                    idx = nm[2] switch { 'L' => 1, 'R' => 2, 'B' => 3, 'C' => 4, _ => idx };
                if (idx < 0)
                    continue;
                if (Material == null && file.Nodes[node].Mesh is { } mesh)
                    Material = mesh.Groups.Select(g => g.Material.Text).FirstOrDefault(m => m.StartsWith('+'));
                list.Set(idx, nm[3] == 'B', node, 0);
            }
        }

        public SetFile File { get; }
        public PieceList Edges { get; } = new();
        public PieceList Middle { get; } = new();
        /// <summary>First "+…" material of the set (+0x40): replaces the "+…" materials of the cell's floor.</summary>
        public string? Material { get; }

        public int Edge(int i) => i < Edges.Count ? Edges[i].A : -1;
    }
}
