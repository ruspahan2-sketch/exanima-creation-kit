using System.Buffers.Binary;
using System.Numerics;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.IO;

namespace Eck.Core.Levels.Island;

/// <summary>What of a piece is taken and how it is joined to what lies round it.</summary>
public sealed record PieceOptions
{
    /// <summary>Doorways of its edge that stay doorways: the cell of the source and its side; the others are walled up. Null — all that lead into the open.</summary>
    public IReadOnlyList<(int Column, int Row, int Side)>? Doors { get; init; } = [];
    /// <summary>Whether a doorway may lead to a cell of the level; null — to any open one.</summary>
    public Func<int, int, bool>? DoorTo { get; init; }
    /// <summary>The wall set its outer walls get from outside («GEWS_StnMsB»); null — nothing is built there.</summary>
    public string? Facade { get; init; }
    /// <summary>Furniture that stays behind, by the name of its model.</summary>
    public Regex? Leave { get; init; }
    /// <summary>Things that stay behind, by the name of their template.</summary>
    public Regex? LeaveThings { get; init; }
    public bool Things { get; init; } = true;
    public bool Lights { get; init; } = true;
    /// <summary>Its own ground comes along (paint; heights too, unless they are level).</summary>
    public bool Ground { get; init; } = true;
    /// <summary>Paint of the piece's palette that the level has under another name.</summary>
    public IReadOnlyDictionary<string, string>? Paints { get; init; }
    /// <summary>A light of the piece shines so many times as strong.</summary>
    public float LightScale { get; init; } = 1;
    /// <summary>Walls of the source that become doorways: the cell, its side, the number of the doorway of its set.</summary>
    public IReadOnlyList<(int Column, int Row, int Side, int Variant)> Openings { get; init; } = [];
    /// <summary>The roof over it; doorways to the outside are taken low enough to stay under it. Null — it has none.</summary>
    public RoofStyle? Roof { get; init; }
    /// <summary>The numbers of the facade's walls to choose from; null — those of the set (<see cref="LevelMaker.Facades"/>).</summary>
    public IReadOnlyList<int>? FacadeWalls { get; init; }
    /// <summary>The door leaf that takes the place of one too large for a low doorway, a template of the game's object base; 0 — none.</summary>
    public uint LowDoor { get; init; } = 0x47B;
}

/// <summary>What of an open country comes along and how it meets what lies round it.</summary>
public sealed record CountryOptions
{
    public Regex? Leave { get; init; }
    public Regex? LeaveThings { get; init; }
    public bool Things { get; init; } = true;
    public bool Lights { get; init; } = true;
    public bool Ground { get; init; } = true;
    /// <summary>So much is added to its heights, cm.</summary>
    public float Lift { get; init; }
    /// <summary>Over so many cells from its edge it gives way to what is round it.</summary>
    public float Feather { get; init; } = 1.5f;
    /// <summary>How much of it there is at a place of the source (cells), 0…1; null — the whole rectangle.</summary>
    public Func<float, float, float>? Mask { get; init; }
    public IReadOnlyDictionary<string, string>? Paints { get; init; }
}

/// <summary>A piece as it stands in the level: how its cells and its places lie there.</summary>
public sealed class PlacedPiece
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required PieceSource Source { get; init; }
    public required PieceOptions Options { get; init; }
    /// <summary>The cells taken: of the source → of the level.</summary>
    public required IReadOnlyDictionary<(int Column, int Row), (int Column, int Row)> Cells { get; init; }
    public required int Turn { get; init; }
    /// <summary>From the level space of the source into that of the level (row vectors).</summary>
    public required Matrix4x4 World { get; init; }
    /// <summary>Its doorways to the outside, in the level's cells.</summary>
    public List<(int Column, int Row, int Side)> Doorways { get; } = [];

    public Vector3 At(Vector3 source) => Vector3.Transform(source, World);
}

/// <summary>
/// A level being put together out of pieces of the game's levels and of what is made for it: the grid, the furniture, the things with their templates, the creatures, the lights, the ground. Everything is
/// taken from the user's own game while the level is made.
/// </summary>
public sealed class LevelMaker
{
    private const float Cell = RfcGridChunk.CellSize;
    /// <summary>The cell shows the ground.</summary>
    private const uint GroundCell = LevelTerrain.TerrainCell;
    /// <summary>
    /// The «special piece» of a cell of open ground: type 1, for which the game has no parts of a ceiling (the table at 0x2BA770 leaves out all sides and corners). With its ceilings the ground of a
    /// large open place would not go into one mesh: the game keeps the numbers of its triangles in 16 bits and falls (SEEN: 64 × 64 cells of one zone, FUN_100068730). For want of a piece of that type the
    /// game takes the first special piece of the first wall set of the level: so the first is a set that has none (<see cref="PlainSet"/>).
    /// </summary>
    private const uint NoCeiling = 1u << 16;
    private const string PlainSet = "GEWS_TSA01";
    private const uint NoSets = 0xFF;

    private readonly Dictionary<string, PieceSource> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(uint Id, uint Kind, byte[] Record)> _templates = [];
    private readonly Dictionary<(string Source, uint Id), uint> _taken = [];
    /// <summary>What the templates of this level are: those taken from the game's levels.</summary>
    private readonly Dictionary<uint, (LevelObjectKind Kind, string Name)> _own = [];
    private readonly List<string> _strings = [];
    private readonly CreatureBase _people;
    private readonly List<RfcCreature> _creatures = [];
    private readonly int[] _owner;

    public LevelMaker(GameData game, LevelObjects.Globals globals, int columns, int rows, string palette, string under)
    {
        (Game, Globals) = (game, globals);
        Grid = new RfcGridChunk { Width = columns, Height = rows, Walls = new uint[columns * rows], Variants = new uint[columns * rows], Sets = new uint[columns * rows] };
        Array.Fill(Grid.Sets, NoSets);
        Grid.WallSets.Add(Name16.From(PlainSet));
        _owner = new int[columns * rows];
        Ground = new GroundCanvas(columns, rows, palette, under);
        // the creatures come one by one: an empty base of the same make
        var w = new ByteWriter(64);
        w.U32(CreatureBase.ChunkType);
        w.U32(24);
        w.U32(CreatureBase.Magic);
        w.U32(16);
        w.Bytes(new byte[16]);
        _people = CreatureBase.Parse(w.ToArray())!;
    }

    public GameData Game { get; }
    public LevelObjects.Globals Globals { get; }
    public RfcGridChunk Grid { get; }
    public GroundCanvas Ground { get; }
    public List<RfcPlacement> Furniture { get; } = [];
    public List<RfcObjectInstance> Things { get; } = [];
    public List<RfcNode> Lights { get; } = [];
    /// <summary>Meshes the level has of its own, and their materials.</summary>
    public List<RfcNode> Meshes { get; } = [];
    public List<RfcMaterial> Materials { get; } = [];
    public IReadOnlyList<RfcCreature> Creatures => _creatures;
    public List<PlacedPiece> Pieces { get; } = [];
    public List<string> Notes { get; } = [];

    public PieceSource Source(string level) => _sources.TryGetValue(level, out var s) ? s : _sources[level] = new PieceSource(Game, level);

    public Vector3 Corner(int column, int row) => new((column - Grid.Width / 2) * Cell, 0, (row - Grid.Height / 2) * Cell);
    public Vector3 Middle(int column, int row) => Corner(column, row) + new Vector3(Cell / 2, 0, Cell / 2);
    public (int Column, int Row) CellOf(float x, float z) => ((int)MathF.Floor(x / Cell) + Grid.Width / 2, (int)MathF.Floor(z / Cell) + Grid.Height / 2);
    private bool Inside(int c, int r) => c >= 1 && r >= 1 && c < Grid.Width - 1 && r < Grid.Height - 1;

    /// <summary>What is on a cell: 0 — nothing, −1 — open ground, else the number of a piece.</summary>
    public int OwnerOf(int column, int row) => column < 0 || row < 0 || column >= Grid.Width || row >= Grid.Height ? 0 : _owner[row * Grid.Width + column];

    // ---------------------------------------------------------------- open ground

    /// <summary>A cell of open ground, joined with those round it.</summary>
    public void Open(int column, int row)
    {
        if (!Inside(column, row) || _owner[row * Grid.Width + column] > 0)
            return;
        int i = row * Grid.Width + column;
        _owner[i] = -1;
        Grid.Walls[i] = RoomGrid.Built | GroundCell;
        Grid.Variants[i] = 0;
        Grid.Sets[i] = NoSets | NoCeiling;
    }

    // ---------------------------------------------------------------- pieces

    private static (int Column, int Row) TurnCell(int c, int r, int w, int h, int turn) => (turn & 3) switch { 0 => (c, r), 1 => (r, w - 1 - c), 2 => (w - 1 - c, h - 1 - r), _ => (h - 1 - r, c) };

    private static uint TurnNibbles(uint v, int turn)
    {
        uint low = v & 0xFFFF, high = v >> 16;
        int by = 4 * (turn & 3);
        uint Rotate(uint x) => by == 0 ? x : (x << by | x >> (16 - by)) & 0xFFFF;
        return Rotate(high) << 16 | Rotate(low);
    }

    private static int SetOf(List<Name16> list, string name)
    {
        int i = list.FindIndex(n => n.Text.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
            return i;
        if (list.Count >= GridBrush.MaxSets)
            throw new InvalidOperationException($"Наборов стен или пола больше {GridBrush.MaxSets}");
        list.Add(Name16.From(name));
        return list.Count - 1;
    }

    /// <summary>
    /// Puts some cells of a level of the game into this one, their smallest corner (after the turn) at a cell; <paramref name="turn"/> — quarters, as the game turns the sides of a cell: −Z goes to −X.
    /// </summary>
    public PlacedPiece Put(string name, PieceSource from, IReadOnlyCollection<(int Column, int Row)> cells, int column, int row, int turn, PieceOptions options)
    {
        turn &= 3;
        int c0 = cells.Min(c => c.Column), r0 = cells.Min(c => c.Row), w = cells.Max(c => c.Column) - c0 + 1, h = cells.Max(c => c.Row) - r0 + 1;
        var map = new Dictionary<(int, int), (int, int)>();
        foreach (var (c, r) in cells)
        {
            var (tc, tr) = TurnCell(c - c0, r - r0, w, h, turn);
            tc += column;
            tr += row;
            if (!Inside(tc, tr))
                throw new InvalidOperationException($"«{name}» не помещается в уровень: клетка {tc}, {tr}");
            if (OwnerOf(tc, tr) is > 0 and var other)
                throw new InvalidOperationException($"«{name}» ложится на «{Pieces[other - 1].Name}» в клетке {tc}, {tr}");
            map[(c, r)] = (tc, tr);
        }
        // from the corner of the piece, turned, to the corner it gets
        var shift = turn switch { 0 => Vector3.Zero, 1 => new Vector3(0, 0, w * Cell), 2 => new Vector3(w * Cell, 0, h * Cell), _ => new Vector3(h * Cell, 0, 0) };
        var world = Matrix4x4.CreateTranslation(-from.Corner(c0, r0)) * LevelGridBuilder.SideRotation(turn, shift) * Matrix4x4.CreateTranslation(Corner(column, row));
        var piece = new PlacedPiece { Id = Pieces.Count + 1, Name = name, Source = from, Options = options, Cells = map, Turn = turn, World = world };
        Pieces.Add(piece);
        foreach (var ((c, r), (tc, tr)) in map)
            PutCell(piece, c, r, tc, tr);
        if (options.Ground)
            PutGround(piece);
        PutContents(piece);
        return piece;
    }

    private void PutCell(PlacedPiece piece, int c, int r, int tc, int tr)
    {
        var g = piece.Source.Grid;
        int i = r * g.Width + c, t = tr * Grid.Width + tc;
        uint a = g.Walls[i], b = g.Variants[i], s = g.Sets[i];
        for (int side = 0; side < 4; side++)
        {
            var (nc, nr) = RoomGrid.Neighbour(c, r, side);
            if (piece.Cells.ContainsKey((nc, nr)))
                continue;
            uint kind = a >> (4 * side) & 0xF;
            if (piece.Options.Openings.FirstOrDefault(o => o.Column == c && o.Row == r && o.Side == side) is { } made && made != default)
            {
                (a, b) = (a & ~(0xFu << (4 * side)) | 0xBu << (4 * side), b & ~(0xFu << (4 * side)) | (uint)made.Variant << (4 * side));
                continue;
            }
            // the room went on there: a wall now
            if (kind == 0 && piece.Options.Facade != null)
                (a, b) = (a | 7u << (4 * side), b & ~(0xFu << (4 * side)));
            bool stays = piece.Options.Doors == null || piece.Options.Doors.Contains((c, r, side)) || piece.Options.Doors.Contains((nc, nr, (side + 2) & 3));
            if (kind == 0xB && !stays)
                (a, b) = (a & ~(0xFu << (4 * side)) | 7u << (4 * side), b & ~(0xFu << (4 * side)));
        }
        Grid.Walls[t] = LevelGridBuilder.RotateMask(a & ~0x88800000u, piece.Turn) | a & 0x88800000 | RoomGrid.Built;
        Grid.Variants[t] = TurnNibbles(b, piece.Turn);
        int ws = (int)(s & 0xF), fs = (int)(s >> 4 & 0xF);
        uint sets = ws < g.WallSets.Count ? (uint)SetOf(Grid.WallSets, g.WallSets[ws].Text) : 0xF;
        sets |= (fs < g.FloorSets.Count ? (uint)SetOf(Grid.FloorSets, g.FloorSets[fs].Text) : 0xF) << 4;
        sets |= s & 0x0F9FFF00;
        if ((s & 0x1F0000) != 0)
            sets |= ((s >> 21) + (uint)piece.Turn & 3) << 21;
        // open ground without walls: no ceiling
        if (ws >= g.WallSets.Count && (a & GroundCell) != 0)
            sets = sets & ~0x0FFF0000u | NoCeiling;
        Grid.Sets[t] = sets;
        _owner[t] = piece.Id;
    }

    /// <summary>
    /// The floors of the houses once more: the earth and the paint they had in their own level, over whatever the land of this one has laid there. Where a house has a floor of a set the ground lies a little
    /// under it: a hill over a cellar is no ground of the cellar.
    /// </summary>
    public void PutFloors()
    {
        const int n = GroundCanvas.T;
        foreach (var (tc, tr) in Pieces.SelectMany(p => p.Cells.Values))
            for (int z = 1; z < n; z++)
                for (int x = 1; x < n; x++)
                    if (Ground.Heights[(tr * n + z) * Ground.W + tc * n + x] is var h && h > 0)
                        Ground.Heights[(tr * n + z) * Ground.W + tc * n + x] = -12;
        foreach (var piece in Pieces.Where(p => p.Options.Ground))
            PutGround(piece);
    }

    /// <summary>The lamps that reach into a cell, by the range they have; what stands between is not asked.</summary>
    public IEnumerable<RfcNode> LampsOf(int column, int row)
    {
        var (lo, hi) = (Corner(column, row), Corner(column + 1, row + 1));
        return Lights.Where(l =>
        {
            var p = l.LocalMatrix.Translation;
            float dx = MathF.Max(MathF.Max(lo.X - p.X, p.X - hi.X), 0), dz = MathF.Max(MathF.Max(lo.Z - p.Z, p.Z - hi.Z), 0);
            return dx * dx + dz * dz < l.Radius * l.Radius;
        });
    }

    /// <summary>Takes away the weakest lamps where more than so many reach one cell; how many went.</summary>
    public int ThinLamps(int most)
    {
        int gone = 0;
        for (int r = 1; r < Grid.Height - 1; r++)
            for (int c = 1; c < Grid.Width - 1; c++)
                for (var here = LampsOf(c, r).ToList(); here.Count > most; here = LampsOf(c, r).ToList())
                {
                    Lights.Remove(here.MinBy(l => l.Radius * BinaryPrimitives.ReadSingleLittleEndian(l.TypeData.AsSpan(24)))!);
                    gone++;
                }
        return gone;
    }

    /// <summary>The special piece of a cell goes: stairs that led out of the level it was taken from.</summary>
    public void Plain(int column, int row) => Grid.Sets[row * Grid.Width + column] &= ~0x0FFF0000u;

    /// <summary>
    /// A doorway in a wall of a piece, made before the pieces are joined with the open country; between two rooms it goes through both of their walls. It is of the kind the other doorways of that house are.
    /// </summary>
    public void Break(int column, int row, int side)
    {
        void Through(int c, int r, int s)
        {
            int i = r * Grid.Width + c;
            int variant = Pieces[OwnerOf(c, r) - 1].Cells.Values.Where(k => (Grid.Sets[k.Row * Grid.Width + k.Column] & 0xF) == (Grid.Sets[i] & 0xF))
                .SelectMany(k => Enumerable.Range(0, 4).Where(d => (Grid.Walls[k.Row * Grid.Width + k.Column] >> (4 * d) & 0xF) == 0xB).Select(d => (int)(Grid.Variants[k.Row * Grid.Width + k.Column] >> (4 * d) & 0xF)))
                .DefaultIfEmpty(0).First();
            Grid.Walls[i] = Grid.Walls[i] & ~(0xFu << (4 * s)) | 0xBu << (4 * s);
            Grid.Variants[i] = Grid.Variants[i] & ~(0xFu << (4 * s)) | (uint)variant << (4 * s);
        }
        Through(column, row, side);
        var (nc, nr) = RoomGrid.Neighbour(column, row, side);
        if (OwnerOf(nc, nr) > 0)
            Through(nc, nr, (side + 2) & 3);
    }

    private void PutGround(PlacedPiece piece)
    {
        if (piece.Source.Ground is not { } ground)
            return;
        const int n = GroundCanvas.T;
        string rest = Ground.Layers.Keys.First();
        foreach (var ((c, r), (tc, tr)) in piece.Cells)
        {
            int gc = c - piece.Source.GroundColumn, gr = r - piece.Source.GroundRow;
            if (gc < 0 || gr < 0 || (piece.Source.Grid.Walls[r * piece.Source.Grid.Width + c] & GroundCell) == 0)
                continue;
            if (ground.Block(gc / LevelTerrain.TilesPerBlock, gr / LevelTerrain.TilesPerBlock) is not { } block)
                continue;
            int bx = gc % LevelTerrain.TilesPerBlock * n, bz = gr % LevelTerrain.TilesPerBlock * n;
            for (int z = 0; z <= n; z++)
                for (int x = 0; x <= n; x++)
                {
                    var (tx, tz) = piece.Turn switch { 0 => (x, z), 1 => (z, n - x), 2 => (n - x, n - z), _ => (n - z, x) };
                    int gx = tc * n + tx, gz = tr * n + tz, at = (bz + z) * RftFile.Vertices + bx + x;
                    Ground.Heights[gz * Ground.W + gx] = MathF.Round(block.VertexY(bz + z, bx + x) * 2) / 2;
                    Ground.Set(gx, gz, block.Layers.Where(l => l.Weights[at] != 0).Select(l => (piece.Options.Paints?.GetValueOrDefault(l.Name.ToLowerInvariant()) ?? l.Name, l.Weights[at])), rest);
                }
        }
    }

    private void PutContents(PlacedPiece piece)
    {
        var from = piece.Source;
        bool Mine(Vector3 at) => piece.Cells.ContainsKey(from.CellOf(at));
        foreach (var p in from.File.Placements)
            if (Mine(p.Position) && piece.Options.Leave?.IsMatch(p.Name.Text) != true)
                Furniture.Add(LevelDocument.CopyPlacement(p, p.LocalMatrix * piece.World));
        if (piece.Options.Lights)
            foreach (var n in from.File.Nodes.Where(LevelLight.IsEditable))
                if (Mine(n.LocalMatrix.Translation) && n.Ref == 0)
                    AddLight(LevelLight.CopyNode(n, piece.At(n.LocalMatrix.Translation)), piece.Options.LightScale);
        if (from.File.ObjectDb is not { } db)
            return;
        var doors = piece.Options.Doors?.ToHashSet();
        foreach (var i in db.Instances)
        {
            var info = LevelObjectsOf(from, i);
            if (info.Kind == LevelObjectKind.Trigger)
                continue;
            if (info.Kind == LevelObjectKind.Door)
            {
                // a door belongs to its doorway: both cells of it may keep it
                if (GridBrush.DoorwayOf(from.Grid, i.LocalMatrix) is not var (dc, dr, ds))
                    continue;
                var (nc, nr) = RoomGrid.Neighbour(dc, dr, ds);
                bool own = piece.Cells.ContainsKey((dc, dr)), other = piece.Cells.ContainsKey((nc, nr));
                if (!own && !other || own != other && doors != null && !doors.Contains((dc, dr, ds)) && !doors.Contains((nc, nr, (ds + 2) & 3)))
                    continue;
            }
            else if (!piece.Options.Things || !Mine(i.Position))
                continue;
            if (piece.Options.LeaveThings?.IsMatch(info.Name) == true)
                continue;
            var copy = LevelDocument.CopyInstance(i, i.LocalMatrix * piece.World);
            if (i.UsesLevelTemplate)
                copy.Ref = Take(from, i.Ref);
            // its key and its lever stay behind: nothing of the sources is locked here
            if (info.Kind == LevelObjectKind.Door)
                copy.Variant &= ~1u;
            if (copy.Ref != 0)
                Things.Add(copy);
        }
    }

    private void AddLight(RfcNode n, float scale)
    {
        if (scale != 1)
        {
            float was = BinaryPrimitives.ReadSingleLittleEndian(n.TypeData.AsSpan(24));
            BinaryPrimitives.WriteSingleLittleEndian(n.TypeData.AsSpan(24), was * scale);
        }
        Lights.Add(n);
    }

    private readonly Dictionary<(string, uint), (LevelObjectKind Kind, string Name)> _kinds = [];

    private (LevelObjectKind Kind, string Name) LevelObjectsOf(PieceSource from, RfcObjectInstance i)
    {
        if (_kinds.TryGetValue((i.UsesLevelTemplate ? from.Name : "", i.Ref), out var known))
            return known;
        var db = i.UsesLevelTemplate ? from.Templates! : Globals.Database;
        uint id = i.TemplateId;
        return _kinds[(i.UsesLevelTemplate ? from.Name : "", i.Ref)] =
            (LevelObjects.Classify(db.KindOf(id), db.Model(id), db.Part(id, RdbPart.Trigger) != null), db.Name(id) ?? "");
    }

    /// <summary>What an object of this level is.</summary>
    public (LevelObjectKind Kind, string Name) LevelObjectsOf(RfcObjectInstance i)
    {
        if (i.UsesLevelTemplate)
            return _own.GetValueOrDefault(i.TemplateId, (LevelObjectKind.Item, ""));
        var db = Globals.Database;
        return (LevelObjects.Classify(db.KindOf(i.TemplateId), db.Model(i.TemplateId), db.Part(i.TemplateId, RdbPart.Trigger) != null), db.Name(i.TemplateId) ?? "");
    }

    // ---------------------------------------------------------------- open country and scenes

    /// <summary>
    /// A rectangle of the open country of a level of the game: its ground with all that stands on it, turned by quarters. Heights and paint give way to those of this level towards its edge; what stands where
    /// little of it is left stays behind. Its smallest corner comes to (<paramref name="column"/>, <paramref name="row"/>), cells; all keep their height over the ground.
    /// </summary>
    public Matrix4x4 PutCountry(string name, PieceSource from, float c0, float r0, float c1, float r1, float column, float row, int turn, CountryOptions options)
    {
        turn &= 3;
        const int n = GroundCanvas.T;
        // whole steps of the ground: its vertices lie on those of the source
        static float Whole(float cells) => MathF.Round(cells * n) / n;
        (c0, r0, c1, r1, column, row) = (Whole(c0), Whole(r0), Whole(c1), Whole(r1), Whole(column), Whole(row));
        float w = c1 - c0, h = r1 - r0;
        var shift = turn switch { 0 => Vector3.Zero, 1 => new Vector3(0, 0, w * Cell), 2 => new Vector3(w * Cell, 0, h * Cell), _ => new Vector3(h * Cell, 0, 0) };
        var source = new Vector3((c0 - from.Grid.Width / 2) * Cell, 0, (r0 - from.Grid.Height / 2) * Cell);
        var target = new Vector3((column - Grid.Width / 2) * Cell, 0, (row - Grid.Height / 2) * Cell);
        var world = Matrix4x4.CreateTranslation(-source) * LevelGridBuilder.SideRotation(turn, shift) * Matrix4x4.CreateTranslation(target);
        float Weight(float c, float r)
        {
            // (the corners are round)
            float x = MathF.Min(c - c0, c1 - c) / options.Feather, z = MathF.Min(r - r0, r1 - r) / options.Feather;
            if (x <= 0 || z <= 0)
                return 0;
            float d = x >= 1 && z >= 1 ? 1 : x >= 1 ? z : z >= 1 ? x : 1 - MathF.Sqrt((1 - x) * (1 - x) + (1 - z) * (1 - z));
            d = Math.Clamp(d, 0, 1);
            return d * d * (3 - 2 * d) * (options.Mask?.Invoke(c, r) ?? 1);
        }
        float SourceHeight(float x, float z)
        {
            float gx = (x / Cell + from.Grid.Width / 2 - from.GroundColumn) * n, gz = (z / Cell + from.Grid.Height / 2 - from.GroundRow) * n;
            int x0 = (int)MathF.Floor(gx), z0 = (int)MathF.Floor(gz);
            float fx = gx - x0, fz = gz - z0;
            float At(int a, int b) => from.Ground?.Block(Math.Max(a, 0) / RftFile.Quads, Math.Max(b, 0) / RftFile.Quads) is { } k ? k.VertexY(Math.Max(b, 0) % RftFile.Quads, Math.Max(a, 0) % RftFile.Quads) : 0;
            return (At(x0, z0) * (1 - fx) + At(x0 + 1, z0) * fx) * (1 - fz) + (At(x0, z0 + 1) * (1 - fx) + At(x0 + 1, z0 + 1) * fx) * fz;
        }
        if (options.Ground && from.Ground is { } ground)
        {
            int across = (int)MathF.Round(w * n), down = (int)MathF.Round(h * n), sx0 = (int)MathF.Round((c0 - from.GroundColumn) * n), sz0 = (int)MathF.Round((r0 - from.GroundRow) * n);
            int tx0 = (int)MathF.Round(column * n), tz0 = (int)MathF.Round(row * n);
            for (int z = 0; z <= down; z++)
                for (int x = 0; x <= across; x++)
                {
                    float weight = Weight(c0 + x / (float)n, r0 + z / (float)n);
                    if (weight < 0.004f)
                        continue;
                    var (tx, tz) = turn switch { 0 => (x, z), 1 => (z, across - x), 2 => (across - x, down - z), _ => (down - z, x) };
                    int gx = tx0 + tx, gz = tz0 + tz, sx = sx0 + x, sz = sz0 + z;
                    if (!Ground.Inside(gx, gz) || sx < 0 || sz < 0 || ground.Block(sx / RftFile.Quads, sz / RftFile.Quads) is not { } block)
                        continue;
                    int i = gz * Ground.W + gx, bx = sx % RftFile.Quads, bz = sz % RftFile.Quads;
                    Ground.Heights[i] += (block.VertexY(bz, bx) + options.Lift - Ground.Heights[i]) * weight;
                    Ground.Mix(gx, gz, block.Layers.Where(l => l.Weights[bz * RftFile.Vertices + bx] != 0)
                        .Select(l => (options.Paints?.GetValueOrDefault(l.Name.ToLowerInvariant()) ?? l.Name, l.Weights[bz * RftFile.Vertices + bx])), weight);
                }
        }
        bool Mine(Vector3 p) => Weight(p.X / Cell + from.Grid.Width / 2, p.Z / Cell + from.Grid.Height / 2) > 0.45f;
        CopyAll(from, Mine, world, options, p => options.Ground ? p.Y - SourceHeight(p.X, p.Z) : p.Y + options.Lift, options.Ground);
        return world;
    }

    /// <summary>
    /// A scene of a level of the game — a stall with its goods, a fire with those who sat round it: all that stands in a rectangle of it (cells), moved so that the middle of the rectangle comes to a place and
    /// turned by any angle (radians). It is set on the ground here as it stood on its own.
    /// </summary>
    public void PutScene(PieceSource from, float c0, float r0, float c1, float r1, Vector2 to, float angle, CountryOptions options)
    {
        var middle = new Vector3(((c0 + c1) / 2 - from.Grid.Width / 2) * Cell, 0, ((r0 + r1) / 2 - from.Grid.Height / 2) * Cell);
        var world = Matrix4x4.CreateTranslation(-middle) * Matrix4x4.CreateRotationY(angle) * Matrix4x4.CreateTranslation(to.X, 0, to.Y);
        bool Mine(Vector3 p) => p.X / Cell + from.Grid.Width / 2 is var c && p.Z / Cell + from.Grid.Height / 2 is var r && c >= c0 && c <= c1 && r >= r0 && r <= r1 && (options.Mask?.Invoke(c, r) ?? 1) > 0.5f;
        CopyAll(from, Mine, world, options, p => p.Y + options.Lift, true);
    }

    private void CopyAll(PieceSource from, Func<Vector3, bool> mine, Matrix4x4 world, CountryOptions options, Func<Vector3, float> over, bool onGround)
    {
        Matrix4x4 Set(Matrix4x4 local)
        {
            var m = local * world;
            float up = over(local.Translation);
            if (onGround)
                return m with { M42 = Hanging + up };
            return m with { M42 = up };
        }
        foreach (var p in from.File.Placements)
            if (mine(p.Position) && options.Leave?.IsMatch(p.Name.Text) != true)
                Furniture.Add(LevelDocument.CopyPlacement(p, Set(p.LocalMatrix)));
        if (options.Lights)
            foreach (var l in from.File.Nodes.Where(LevelLight.IsEditable))
                if (mine(l.LocalMatrix.Translation) && l.Ref == 0)
                    AddLight(LevelLight.CopyNode(l, Set(l.LocalMatrix).Translation), 1);
        if (!options.Things || from.File.ObjectDb is not { } db)
            return;
        foreach (var i in db.Instances)
        {
            var info = LevelObjectsOf(from, i);
            if (info.Kind is LevelObjectKind.Trigger or LevelObjectKind.Door || !mine(i.Position) || options.LeaveThings?.IsMatch(info.Name) == true)
                continue;
            var copy = LevelDocument.CopyInstance(i, Set(i.LocalMatrix));
            if (i.UsesLevelTemplate)
                copy.Ref = Take(from, i.Ref);
            if (copy.Ref != 0)
                Things.Add(copy);
        }
    }

    /// <summary>Whatever is higher than this hangs over the ground by the rest: it is set down when the ground is ready (<see cref="Settle"/>).</summary>
    public const float Hanging = 100_000;
    private static readonly Regex Rooted = new("^(brlf_|treedec|bushdec|fern_|tree_dead)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The ground is ready: what was put «so much over it» gets its height.</summary>
    public void Settle()
    {
        float Y(float x, float y, float z) => y > Hanging / 2 ? y - Hanging + Ground.HeightAt(x, z) : y;
        // (copies: the poses of their parts are kept in the space of the level and go with them)
        for (int i = 0; i < Furniture.Count; i++)
            if (Furniture[i].Position is { Y: > Hanging / 2 } q)
            {
                // (what grew at the very edge of a steep place of its own level would stand under the ground of this one)
                if (q.Y - Hanging < -60 && Rooted.IsMatch(Furniture[i].Name.Text))
                    q.Y = Hanging - 12;
                Furniture[i] = LevelDocument.CopyPlacement(Furniture[i], Furniture[i].LocalMatrix with { M42 = Y(q.X, q.Y, q.Z) });
            }
        for (int i = 0; i < Things.Count; i++)
            if (Things[i].Position is { Y: > Hanging / 2 } q)
                Things[i] = LevelDocument.CopyInstance(Things[i], Things[i].LocalMatrix with { M42 = Y(q.X, q.Y, q.Z) });
        foreach (var l in Lights)
            if (l.LocalMatrix.Translation is { Y: > Hanging / 2 } q)
                l.Matrix = RfcMatrix.FromMatrix(l.LocalMatrix with { M42 = Y(q.X, q.Y, q.Z) });
    }

    /// <summary>A piece of furniture of the game, <paramref name="up"/> over the ground.</summary>
    public RfcPlacement Stand(string model, float x, float z, float yaw = 0, float up = 0, Matrix4x4? lean = null)
    {
        if (!Has(model) && !Notes.Contains($"нет модели «{model}»"))
            Notes.Add($"нет модели «{model}»");
        var p = new RfcPlacement { Name = Name16.From(model), LocalMatrix = (lean ?? Matrix4x4.Identity) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(x, Hanging + up, z) };
        Furniture.Add(p);
        return p;
    }

    /// <summary>A thing of the game, <paramref name="up"/> over the ground.</summary>
    public RfcObjectInstance Lay(uint reference, float x, float z, float yaw = 0, float up = 0, Matrix4x4? lean = null)
    {
        var t = new RfcObjectInstance { Ref = reference, LocalMatrix = (lean ?? Matrix4x4.Identity) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(x, Hanging + up, z) };
        Things.Add(t);
        return t;
    }

    // ---------------------------------------------------------------- templates

    /// <summary>
    /// A template of a level of the game in this one, with whatever it names: what lies in a chest, the tables of chance and what they give, the key of a door, its own words. Returns the reference here;
    /// 0 — there is no such template.
    /// </summary>
    public uint Take(PieceSource from, uint reference)
    {
        if ((reference & RfcObjectInstance.LevelTemplateBit) == 0)
            return reference;
        uint id = reference & 0x3FFFFFFF;
        if (_taken.TryGetValue((from.Name, id), out uint known))
            return known;
        if (from.Templates?.Record(id) is not { } record)
            return 0;
        uint mine = RfcObjectInstance.LevelTemplateBit | (uint)(_templates.Count + 1);
        _taken[(from.Name, id)] = mine;
        _own[mine & 0x3FFFFFFF] = (LevelObjects.Classify(from.Templates.KindOf(id), from.Templates.Model(id), from.Templates.Part(id, RdbPart.Trigger) != null), from.Templates.Name(id) ?? "");
        _templates.Add((mine & 0x3FFFFFFF, from.Templates.KindOf(id), record));
        int at = _templates.Count - 1;
        uint Of(uint r) => (r & RfcObjectInstance.LevelTemplateBit) != 0 ? Take(from, r) : r;
        var w = new ByteWriter(record.Length);
        foreach (var (kind, data) in TemplateRecord.Parts(record))
        {
            var d = (byte[])data.Clone();
            void Put(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(o), v);
            uint Get(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
            switch (kind)
            {
                case RdbPart.Item when d.Length >= 28:
                    foreach (int o in new[] { 20, 24 })
                        if (Get(o) is > LevelTemplates.NoText and var text)
                            Put(o, from.Strings?.Text(text & 0x7FFFFFFF) is { Length: > 0 } words ? LevelTemplates.NoText + TextOf(words) : LevelTemplates.NoText);
                    break;
                case RdbPart.Container when ContainerPart.IsValid(d):
                    d = ContainerPart.WithEntries(d, ContainerPart.Entries(d).Select(e => e with { Ref = Of(e.Ref) }).Where(e => e.Ref != 0).ToList());
                    break;
                case RdbPart.LootTable when d.Length >= 16:
                    for (int o = 16; o + 16 <= d.Length; o += 16)
                        if (Get(o) is var r && (r & RfcObjectInstance.LevelTemplateBit) != 0)
                            Put(o, Of(r));
                    break;
                // what opens a door and what a lever is for are tied anew by whoever makes the level
                case RdbPart.Door when d.Length >= 8 && (Get(4) & RfcObjectInstance.LevelTemplateBit) != 0:
                    Put(4, 0);
                    break;
                case RdbPart.Operative when d.Length >= 16 && !OperativePart.IsKey(d):
                    foreach (int o in new[] { 8, 12 })
                        if ((Get(o) & RfcObjectInstance.LevelTemplateBit) != 0)
                            Put(o, 0);
                    break;
            }
            w.U32(kind);
            w.U32((uint)(d.Length + 8));
            w.Bytes(d);
        }
        _templates[at] = (_templates[at].Id, _templates[at].Kind, w.ToArray());
        return mine;
    }

    /// <summary>A template made for this level; returns its reference.</summary>
    public uint AddTemplate(uint kind, byte[] record)
    {
        _templates.Add(((uint)(_templates.Count + 1), kind, record));
        return RfcObjectInstance.LevelTemplateBit | (uint)_templates.Count;
    }

    public byte[] TemplateOf(uint reference) => _templates[(int)(reference & 0x3FFFFFFF) - 1].Record;

    public void ReplaceTemplate(uint reference, byte[] record)
    {
        int i = (int)(reference & 0x3FFFFFFF) - 1;
        _templates[i] = (_templates[i].Id, _templates[i].Kind, record);
    }

    /// <summary>The number of a text of the level's own, from 1.</summary>
    public uint TextOf(string words)
    {
        int i = _strings.IndexOf(words);
        if (i < 0)
        {
            _strings.Add(words);
            i = _strings.Count - 1;
        }
        return (uint)i + 1;
    }

    // ---------------------------------------------------------------- people

    /// <summary>Somebody of a level of the game, with what he holds, wears and carries, at a place of this one: a record of his own.</summary>
    public RfcCreature AddCreature(PieceSource from, uint template, Vector3 at, float yaw, string? name = null, Func<byte[], byte[]>? change = null)
    {
        var record = from.People?.Record(template) ?? throw new ArgumentException($"{from.Name}: нет существа {template}");
        uint Of(uint r) => (r & RfcObjectInstance.LevelTemplateBit) != 0 ? Take(from, r) : r;
        record = (byte[])record.Clone();
        void Fix(int o)
        {
            uint r = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(o));
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(o), Of(r));
        }
        Fix(CharacterRecord.HandsAt);
        Fix(CharacterRecord.HandsAt + 8);
        int worn = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(CharacterRecord.WornCountAt));
        for (int i = 0; i < worn; i++)
            Fix(CharacterRecord.WornAt + 8 * i);
        if (CharacterRecord.Inventory(record) is { Count: > 0 } bag)
            record = CharacterRecord.WithInventory(record, bag.Select(e => e with { Ref = Of(e.Ref) }).Where(e => e.Ref != 0).ToList());
        if (name != null)
            record = CharacterRecord.WithName(record, name);
        if (change != null)
            record = change(record);
        uint id = _people.Add(record, from.People!.Entries.First(e => e.Id == template).X);
        var c = RfcCreature.Plain(id, at, yaw);
        _creatures.Add(c);
        return c;
    }

    public byte[] RecordOf(RfcCreature c) => _people.Record(c.Template)!;

    // ---------------------------------------------------------------- walls between the pieces and the open

    /// <summary>
    /// Joins the pieces with the open ground round them: a wall of the piece has a wall from outside, of the set its options name, a doorway a doorway; the corners by the game's rule. Called once, when
    /// all pieces stand and the ground is open.
    /// </summary>
    public void Join(Random random)
    {
        int w = Grid.Width, h = Grid.Height;
        uint Kind(int c, int r, int side) => c < 0 || r < 0 || c >= w || r >= h ? 0 : Grid.Walls[r * w + c] >> (4 * side) & 0xF;
        void SetKind(int c, int r, int side, uint kind, uint variant)
        {
            int i = r * w + c;
            Grid.Walls[i] = Grid.Walls[i] & ~(0xFu << (4 * side)) | kind << (4 * side);
            Grid.Variants[i] = Grid.Variants[i] & ~(0xFu << (4 * side)) | variant << (4 * side);
        }
        var outside = new Dictionary<(int, int), string>();
        void Face(int c, int r, string set)
        {
            if (!outside.TryAdd((c, r), set))
                return;
            int i = r * w + c;
            Grid.Sets[i] = Grid.Sets[i] & ~0x0FFF000Fu | (uint)SetOf(Grid.WallSets, set);
        }
        foreach (var ((c, r), set) in _wallSet)
            Face(c, r, set);
        string FrontOf(PlacedPiece piece, int c, int r) => FrontAt?.Invoke(c, r) ?? piece.Options.Facade!;
        // a doorway that leads nowhere is a wall, and its leaf goes
        foreach (var piece in Pieces)
            foreach (var (c, r) in piece.Cells.Values)
                for (int side = 0; side < 4; side++)
                {
                    var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                    int other = OwnerOf(nc, nr);
                    if (other == piece.Id || Kind(c, r, side) != 0xB || other == -1 && piece.Options.DoorTo?.Invoke(nc, nr) != false)
                        continue;
                    SetKind(c, r, side, 7, 0);
                    TakeDoor(c, r, side);
                }
        foreach (var piece in Pieces.Where(p => p.Options.Facade != null))
            foreach (var (c, r) in piece.Cells.Values)
                for (int side = 0; side < 4; side++)
                {
                    var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                    int other = OwnerOf(nc, nr);
                    uint kind = Kind(c, r, side);
                    if (other == piece.Id)
                        continue;
                    if (other > 0)
                    {
                        // two pieces side by side: what one has walled up is a wall for both
                        uint theirs = Kind(nc, nr, (side + 2) & 3);
                        if (kind != theirs)
                        {
                            SetKind(c, r, side, 7, 0);
                            SetKind(nc, nr, (side + 2) & 3, 7, 0);
                        }
                        continue;
                    }
                    if (kind == 0xB)
                        piece.Doorways.Add((c, r, side));
                    if (other != -1 || kind == 0)
                        continue;
                    Face(nc, nr, FrontOf(piece, nc, nr));
                    // a cell has one set of walls: where two houses meet at a corner of the street, that of the first
                    string front = outside[(nc, nr)];
                    var pieces = FacadeOf(front);
                    var walls = front == piece.Options.Facade ? piece.Options.FacadeWalls ?? pieces.Walls : pieces.Walls;
                    uint variant = kind == 7 ? (uint)walls[random.Next(walls.Count)] : 0;
                    if (kind == 0xB)
                        variant = (uint)Doorway(piece, front, c, r, side, random, inner => SetKind(c, r, side, 0xB, (uint)inner));
                    SetKind(nc, nr, (side + 2) & 3, kind is 1 ? 2u : kind is 2 ? 1u : kind, variant);
                }
        // the corner where only another cell's wall ends: that cell of the open has the set too
        for (int r = 1; r < h - 1; r++)
            for (int c = 1; c < w - 1; c++)
            {
                if (OwnerOf(c, r) != -1)
                    continue;
                uint corners = 0;
                string? set = outside.GetValueOrDefault((c, r));
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    var (ac, ar) = RoomGrid.Neighbour(c, r, i);
                    var (bc, br) = RoomGrid.Neighbour(c, r, j);
                    uint na = OwnerOf(ac, ar) == -1 ? Kind(ac, ar, j) : 0, nb = OwnerOf(bc, br) == -1 ? Kind(bc, br, i) : 0;
                    uint corner = GridBrush.CornerWithHalves(Kind(c, r, i), Kind(c, r, j), na, nb);
                    if (corner == 0)
                        continue;
                    corners |= corner << (16 + 4 * i);
                    set ??= outside.GetValueOrDefault((ac, ar)) ?? outside.GetValueOrDefault((bc, br));
                }
                if (corners == 0 || set == null)
                    continue;
                Face(c, r, set);
                Grid.Walls[r * w + c] |= corners;
            }
    }

    /// <summary>The doorways of a wall set: number, whether a double door goes into it, how high its stones reach.</summary>
    private readonly Dictionary<string, List<(int Number, bool Wide, float Top)>> _doorways = new(StringComparer.OrdinalIgnoreCase);

    private List<(int Number, bool Wide, float Top)> DoorwaysOf(string set)
    {
        if (_doorways.TryGetValue(set, out var known))
            return known;
        var list = new List<(int, bool, float)>();
        var file = Game.ReadModel(new AssetPath("Resource.rpk", set + ".rfc"));
        var nodes = file.Nodes.ToList();
        var places = ModelNode.Of(file);
        int Top(int n)
        {
            for (int guard = 0; nodes[n].Parent != 0 && guard < 64; guard++)
                n = (int)nodes[n].Parent - 1;
            return n;
        }
        for (int i = 0; i < nodes.Count; i++)
        {
            string name = nodes[i].Name.Text;
            if (nodes[i].Parent != 0 || !name.StartsWith("+WD", StringComparison.OrdinalIgnoreCase) || name.Length < 6 || !int.TryParse(name.AsSpan(4, 2), out int number))
                continue;
            var middle = places[i].Place.Translation;
            float top = 0;
            bool wide = true;
            for (int k = 0; k < nodes.Count; k++)
            {
                if (nodes[k].Mesh is not { PositionStream: { } stream, HasTriangles: true } mesh || Top(k) != i || nodes[k].Name.Text is ['[' or '#', ..])
                    continue;
                var at = mesh.List(stream.ListId)?.Indices;
                foreach (var g in mesh.Groups.Where(g => !g.Material.Text.StartsWith("_black", StringComparison.OrdinalIgnoreCase)))
                    for (int t = g.FirstTriangle * 3; t < g.LastTriangle * 3 + 3; t++)
                    {
                        int v = mesh.Triangles[t];
                        var p = Vector3.Transform(stream.Vec3(at?[v] ?? v), places[k].Place) - middle;
                        top = MathF.Max(top, p.Y);
                        // stones beside the opening of a single door, where a double one would be
                        if (MathF.Abs(p.X) is > 60 and < 100 && p.Y is > 40 and < 200 && p.Z < -200)
                            wide = false;
                    }
            }
            list.Add((number, wide, top));
        }
        return _doorways[set] = list;
    }

    /// <summary>
    /// The doorway from outside that goes with the one the piece has: as wide, and both under the roof. One that would stick out of it is changed for a lower one of its set (<paramref name="inner"/>), and where
    /// that is narrower its leaf for a single door.
    /// </summary>
    private int Doorway(PlacedPiece piece, string front, int c, int r, int side, Random random, Action<int> inner)
    {
        int i = r * Grid.Width + c, ws = (int)(Grid.Sets[i] & 0xF);
        float limit = (piece.Options.Roof?.Eave ?? 1000) + 45;
        var outer = DoorwaysOf(front);
        var own = ws < Grid.WallSets.Count ? DoorwaysOf(Grid.WallSets[ws].Text) : [];
        int number = (int)(Grid.Variants[i] >> (4 * side) & 0xF);
        var now = own.FirstOrDefault(d => d.Number == number);
        bool wide = now.Wide;
        if (wide && !(outer.Any(d => d.Wide && d.Top <= limit) && (now.Top <= limit + 20 || own.Any(d => d.Wide && d.Top <= limit + 20))))
        {
            wide = false;
            LowerDoor(piece, c, r, side);
        }
        if ((now.Wide != wide || now.Top > limit + 20) && own.Where(d => d.Wide == wide && d.Top <= limit + 20).ToList() is { Count: > 0 } lower)
            inner(lower[0].Number);
        var fits = outer.Where(d => d.Wide == wide && d.Top <= limit).ToList();
        if (fits.Count == 0)
            fits = outer.Where(d => d.Wide == wide).ToList();
        if (fits.Count == 0)
            fits = outer;
        return fits.Count == 0 ? 0 : fits[random.Next(fits.Count)].Number;
    }

    private void LowerDoor(PlacedPiece piece, int c, int r, int side)
    {
        TakeDoor(c, r, side);
        if (piece.Options.LowDoor != 0)
            HangDoor(piece.Options.LowDoor, c, r, side);
    }

    /// <summary>A door leaf into a doorway.</summary>
    public RfcObjectInstance HangDoor(uint reference, int c, int r, int side)
    {
        var door = new RfcObjectInstance { Ref = reference, LocalMatrix = LevelGridBuilder.SideRotation(side, Middle(c, r)) };
        Things.Add(door);
        return door;
    }

    /// <summary>The door leaf of a doorway goes, whichever of its two cells it was hung from.</summary>
    public bool TakeDoor(int c, int r, int side) => DoorAt(c, r, side) is { } door && Things.Remove(door);

    public RfcObjectInstance? DoorAt(int c, int r, int side)
    {
        var (nc, nr) = RoomGrid.Neighbour(c, r, side);
        // a leaf hangs at the middle of one of the two cells, or in the doorway itself
        var middle = Middle(c, r) + TestFacilityLevel.Outward(side) * (Cell / 2);
        return Things.FirstOrDefault(t => LevelObjectsOf(t).Kind == LevelObjectKind.Door && (Flat(t.Position, Middle(c, r)) < 100 && Facing(t) == side ||
            Flat(t.Position, Middle(nc, nr)) < 100 && Facing(t) == ((side + 2) & 3) || Flat(t.Position, middle) < 140));
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>The side a door hung at the middle of its cell is on.</summary>
    private static int Facing(RfcObjectInstance t)
    {
        var towards = Vector3.TransformNormal(-Vector3.UnitZ, t.LocalMatrix);
        return Enumerable.Range(0, 4).MaxBy(s => Vector3.Dot(towards, TestFacilityLevel.Outward(s)));
    }

    /// <summary>The front of the houses at a cell when it is not that of the house: the wall of a town; null — the house's own.</summary>
    public Func<int, int, string?>? FrontAt { get; set; }

    /// <summary>Walls that stand in the open: a cell and its side.</summary>
    public List<(int Column, int Row, int Side)> OwnWalls { get; } = [];

    private readonly Dictionary<(int, int), string> _wallSet = [];

    /// <summary>A wall, or a doorway of it, between two cells of the open; called before <see cref="Join"/>.</summary>
    public void Wall(int column, int row, int side, string set, int doorway = -1)
    {
        var (nc, nr) = RoomGrid.Neighbour(column, row, side);
        if (OwnerOf(column, row) != -1 || OwnerOf(nc, nr) != -1)
            return;
        var pieces = FacadeOf(set);
        foreach (var (c, r, s) in new[] { (column, row, side), (nc, nr, (side + 2) & 3) })
        {
            int i = r * Grid.Width + c;
            uint kind = doorway >= 0 ? 0xBu : 7u, variant = doorway >= 0 ? (uint)doorway : (uint)pieces.Walls[(c * 7 + r * 3) % pieces.Walls.Count];
            Grid.Walls[i] = Grid.Walls[i] & ~(0xFu << (4 * s)) | kind << (4 * s);
            Grid.Variants[i] = Grid.Variants[i] & ~(0xFu << (4 * s)) | variant << (4 * s);
            _wallSet[(c, r)] = set;
        }
        if (doorway < 0)
            OwnWalls.Add((column, row, side));
    }

    private readonly Dictionary<string, bool> _has = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Is there such a model of the game's furniture.</summary>
    public bool Has(string model) => _has.TryGetValue(model, out bool has) ? has : _has[model] = Game.FindEntry(new AssetPath("Objlib.rpk", model)) != null || Game.FindEntry(new AssetPath("Objlib.rpk", model + ".rfc")) != null;

    private readonly Dictionary<string, (IReadOnlyList<int> Walls, IReadOnlyList<int> Doors)> _facades = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The pieces of a wall set that are good from outside: chosen by <see cref="Facades"/>, else its first wall and doorway.</summary>
    private (IReadOnlyList<int> Walls, IReadOnlyList<int> Doors) FacadeOf(string set) =>
        _facades.TryGetValue(set, out var f) ? f : _facades[set] = Facades.TryGetValue(set, out var chosen) ? chosen : ([0], [0]);

    public Dictionary<string, (IReadOnlyList<int> Walls, IReadOnlyList<int> Doors)> Facades { get; } = new(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- the file

    /// <summary>The environment of the level, before it is written.</summary>
    public RfcRawTopChunk? Environment { get; set; }

    public RfcFile ToFile()
    {
        var level = new RfcFile { Version = RfcChunkTypes.VersionCurrent };
        Grid.Marker = 600;
        Furniture.RemoveAll(p => !Has(p.Name.Text));
        level.Chunks.Add(Grid);
        if (Materials.Count > 0)
        {
            var materials = new RfcMaterialsChunk();
            materials.Children.AddRange(Materials);
            level.Chunks.Add(materials);
        }
        if (Lights.Count + Meshes.Count > 0)
        {
            var nodes = new RfcNodesChunk();
            nodes.Nodes.AddRange(Lights);
            nodes.Nodes.AddRange(Meshes);
            level.Chunks.Add(nodes);
        }
        var placements = new RfcPlacementsChunk();
        placements.Items.AddRange(Furniture);
        level.Chunks.Add(placements);
        var db = new RfcObjectDbChunk();
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectTemplates, TemplateTable()));
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectStrings, StringTable()));
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));
        db.Instances.AddRange(Things);
        level.Chunks.Add(db);
        var people = new ByteWriter(4096);
        people.U32((uint)_creatures.Count);
        people.Bytes(_people.Write());
        foreach (var c in _creatures)
        {
            people.U32(LevelCreatures.Record);
            people.U32((uint)c.Body.Length);
            people.Bytes(c.Body);
        }
        level.Chunks.Add(new RfcRawTopChunk(new RfcRawChunk(LevelCreatures.Chunk, people.ToArray())));
        if (Environment != null)
            level.Chunks.Add(Environment);
        return level;
    }

    private byte[] TemplateTable()
    {
        var w = new ByteWriter(1 << 16);
        w.U32(RdbDatabase.Magic);
        w.U32((uint)((_templates.Count + 1) * 16));
        int at = 0;
        foreach (var (id, kind, record) in _templates)
        {
            w.U32(id);
            w.U32(kind);
            w.U32((uint)at);
            w.U32((uint)record.Length);
            at += record.Length;
        }
        w.Bytes(new byte[16]);
        foreach (var (_, _, record) in _templates)
            w.Bytes(record);
        return w.ToArray();
    }

    private byte[] StringTable()
    {
        if (_strings.Count == 0)
            return LevelTemplates.EmptyStrings();
        var w = new ByteWriter(4096);
        w.U32(LevelTemplates.StringsMagic);
        w.U32((uint)((_strings.Count + 1) * 16));
        var texts = _strings.Select(s => GameText.Encode(s) ?? System.Text.Encoding.Latin1.GetBytes(s)).ToList();
        int at = 0;
        foreach (var t in texts)
        {
            w.U32(0);
            w.U32(1);
            w.U32((uint)at);
            w.U32((uint)t.Length);
            at += t.Length;
        }
        w.Bytes(new byte[16]);
        texts.ForEach(t => w.Bytes(t));
        return w.ToArray();
    }
}
