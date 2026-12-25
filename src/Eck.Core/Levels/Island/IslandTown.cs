using System.Numerics;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The houses of the island and what stands between them. A house is some rooms of a level of the game with all that is in them, turned as its place asks, with a front of a set of the game and a roof made for it.
/// The town is laid out as towns are: a wall with gates on the four ways out, a main street from the gate of the sea road through the market to the chapel, a street across it to the harbour, lanes behind the
/// first row of houses, yards behind those.
/// </summary>
public sealed partial class IslandLevel
{
    private const int TownColumn = 21, TownRow = 16, TownColumns = 23, TownRows = 23;
    /// <summary>The corners the wall cuts off: no town is a square.</summary>
    private static readonly HashSet<(int, int)> Corners = [(41, 16), (42, 16), (43, 16), (42, 17), (43, 17), (43, 18), (21, 16), (21, 38), (22, 38), (23, 38), (24, 38)];
    private static bool InTown(int c, int r) => c >= TownColumn && c < TownColumn + TownColumns && r >= TownRow && r < TownRow + TownRows && !Corners.Contains((c, r));

    /// <summary>The towers of the wall: at the gates and on its corners, a cell each.</summary>
    private static readonly (int C, int R)[] Towers = [(30, 39), (33, 39), (30, 15), (33, 15), (20, 25), (20, 28), (44, 25), (44, 28), (21, 16), (21, 38), (41, 16), (43, 18), (44, 38)];

    /// <summary>Where the way into the crypt is, cells.</summary>
    private static readonly (float C, float R) CryptDoor = (18, 7.5f);

    private static readonly Regex Growth = new("^hrta", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string Timber = "GEWS_TSA01", Masonry = "GEWS_UBB02", Ashlar = "GEWS_UBB01", Rubble = "GEWS_StnMsB";
    private static RoofStyle Thatch => new("thatchroofa", 271, 0.72f, 340, 14, 24);
    private static RoofStyle Slate => new("roofsltb01", 330, 0.56f, 330);
    private static RoofStyle OldSlate => new("roof slate b01", 330, 0.6f, 330, 13) { Home = "building ubb a1", Size = 425 };
    private static RoofStyle LowSlate => new("roofsltb01", 278, 0.6f, 330);

    /// <summary>A house of the plan: rooms of a level of the game (any cell of each), the place of its smallest corner after the turn, its front and roof.</summary>
    private sealed record House(string Name, string Level, (int C, int R)[] Rooms, int Column, int Row, int Turn, string Front, RoofStyle Roof)
    {
        /// <summary>The doorways that stay, cells of the level of the game; null — all that lead to a street.</summary>
        public (int C, int R, int Side)[]? Doors { get; init; }
        public (int C, int R, int Side, int Variant)[] Openings { get; init; } = [];
        public int[]? Walls { get; init; }
        public uint LowDoor { get; init; } = 0x47B;
        public Regex? Leave { get; init; }
        public Regex? LeaveThings { get; init; }
    }

    private static readonly House[] Houses =
    [
        // north-west: a row of shops on the lane, a rich man's house on the street, an apothecary at the market
        new("Торговый ряд", "exanima07", [(25, 34), (22, 35), (23, 35), (28, 35), (23, 36), (25, 36), (26, 36)], 21, 16, 2, Masonry, Slate) { Doors = [(25, 34, 0), (23, 35, 0), (28, 35, 0)] },
        new("Игорный дом", "exanima07", [(26, 29)], 29, 18, 1, Timber, Thatch) { Doors = [(27, 30, 2)] },
        new("Дом богача", "exanima08", [(16, 24), (18, 24), (18, 25), (20, 25), (17, 26), (14, 27), (18, 27)], 21, 21, 0, Ashlar, OldSlate),
        new("Аптека", "exanima08", [(9, 32)], 29, 21, 0, Timber, Thatch),
        // north-east: the manor behind the library
        new("Усадьба", "exanima08", [(9, 8), (7, 9), (11, 9), (9, 11), (7, 12), (10, 13), (9, 14)], 35, 16, 0, Ashlar, OldSlate) { Doors = [(10, 16, 2), (14, 14, 3), (9, 15, 1)] },
        new("Библиотека", "exanima08", [(30, 23)], 33, 21, 1, Masonry, Slate),
        // south-west: crafts
        new("Дом каменщика", "exanima07", [(32, 17)], 21, 28, 3, Rubble, LowSlate),
        new("Стеклодувня", "exanima07", [(15, 27)], 21, 32, 1, Masonry, Slate) { Doors = [(20, 29, 2)] },
        new("Кузница", "exanima07", [(24, 18), (22, 21)], 24, 30, 0, Masonry, Slate) { Doors = [(28, 19, 2), (27, 22, 3), (25, 18, 0)] },
        new("Караульня", "arenahub", [(15, 18)], 28, 35, 3, Rubble, LowSlate) { LowDoor = 0x18D },
        // south-east: the tavern at the market, the inn at the gate
        new("Таверна", "exanima07", [(14, 34), (12, 34)], 33, 30, 0, Timber, Thatch) { Doors = [(12, 34, 0), (17, 35, 0)] },
        new("Постоялый двор", "arenahub", [(12, 16), (10, 16), (10, 17), (12, 19)], 33, 34, 2, Timber, Thatch) { LowDoor = 0x18D },
        new("Дом сапожника", "exanima07", [(34, 21)], 39, 28, 3, Timber, Thatch),
        new("Лавка", "exanima07", [(24, 29)], 42, 28, 2, Rubble, LowSlate),
        new("Дом суконщика", "exanima07", [(41, 26), (41, 28)], 40, 35, 3, Masonry, Slate),
        // outside the walls
        new(TraderHouse, "arenahub", [(15, 16), (17, 16), (17, 15), (14, 15)], 25, 42, 2, Timber, Thatch) { Doors = [(16, 15, 0)], Walls = [2, 3, 1, 4], LowDoor = 0x18D, LeaveThings = new Regex("portcullis", RegexOptions.IgnoreCase) },
        new("Часовня", "exanima05", [(20, 15)], 28, 9, 0, Rubble, LowSlate with { Slope = 0.8f, Most = 520, Ceiling = 320, Turrets = [new Turret(31.5f, 10, 190, 960, 620)] }) { Doors = [(20, 19, 2), (21, 19, 2), (22, 19, 2)] },
        new("Склад гавани", "exanima05", [(27, 22)], 45, 22, 0, Rubble, LowSlate),
    ];

    private const string TraderHouse = "Дом торговца", Crypt = "Склеп", Tower = "Башня";

    private void PutHouses()
    {
        _m.Facades[Timber] = ([2, 3, 4, 5], [0]);
        _m.Facades[Masonry] = ([0, 0, 1, 2, 3, 5], [0]);
        _m.Facades[Ashlar] = ([0, 0, 1, 5, 6, 9], [0]);
        _m.Facades[Rubble] = ([0, 1], [0]);
        // what is built outside the walls or on them has the rough stone of the walls
        _m.FrontAt = (c, r) => !InTown(c, r) && c >= TownColumn - 1 && c <= TownColumn + TownColumns && r >= TownRow - 1 && r <= TownRow + TownRows ? Rubble : null;
        foreach (var h in Houses)
        {
            var from = _m.Source(h.Level);
            var cells = h.Rooms.SelectMany(p => from.Room(p.C, p.R)).Distinct().ToList();
            bool town = InTown(h.Column, h.Row);
            _m.Put(h.Name, from, cells, h.Column, h.Row, h.Turn, new PieceOptions
            {
                Facade = h.Front, FacadeWalls = h.Walls, Roof = h.Roof, LowDoor = h.LowDoor, Leave = h.Leave ?? Growth, LeaveThings = h.LeaveThings, Doors = h.Doors, Openings = h.Openings,
                // a door out of the town through its wall is no door
                DoorTo = town ? InTown : null,
            });
        }
        // the crypt: the whole of the game's, inside of a hill
        var crypt = _m.Source("exanima67_c1");
        var halls = Enumerable.Range(0, crypt.Grid.CellCount).Select(i => (Column: i % crypt.Grid.Width, Row: i / crypt.Grid.Width)).Where(c => GridBrush.IsBuilt(crypt.Grid, c.Column, c.Row)).ToList();
        var piece = _m.Put(Crypt, crypt, halls, 9, 7, 1, new PieceOptions
        {
            Facade = Rubble, Doors = [], Openings = [(22, 23, 2, 1)], LowDoor = 0, Leave = new Regex("^(hrta|plnwal)", RegexOptions.IgnoreCase),
        });
        // the stairs of its mouth led up to the level of the fields: here one walks in from the slope
        var (mouth, step) = piece.Doorways.Count > 0 ? (piece.Doorways[0].Column, piece.Doorways[0].Row) : piece.Cells[(22, 23)];
        _m.Plain(mouth, step);
        // two walls of its corners that go up to 450, higher than the hill there: under the ground nobody saw their tops
        foreach (var wall in _m.Furniture.Where(f => f.Name.Text.StartsWith("wallts", StringComparison.OrdinalIgnoreCase) && CellOf(new Vector2(f.Position.X, f.Position.Z)) is var (c, r) && _m.OwnerOf(c, r) == piece.Id))
            wall.LocalMatrix *= Matrix4x4.CreateTranslation(0, -131, 0);
        // rooms that had their doors into what was left behind: shops of the row, the bedroom of the manor, the yard behind the guard house where the watch had its drill
        foreach (var (c, r, side) in new[] { (26, 17, 3), (23, 17, 2), (36, 18, 3), (28, 37, 1) })
        {
            _m.Break(c, r, side);
            ClearDoorway(c, r, side);
        }
        // the towers: rooms nobody goes into
        var room = _m.Source("arenahub");
        var all = new Regex(".");
        foreach (var (c, r) in Towers)
            _m.Put(Tower, room, room.Room(14, 15), c, r, 0, new PieceOptions { Facade = Rubble, Doors = [], Leave = all, Things = false, Lights = false });
        _hill = HillMaker.Filled(piece.Cells.Values);
        _crypt = (piece.Cells.Values.Min(c => c.Column), piece.Cells.Values.Min(c => c.Row), piece.Cells.Values.Max(c => c.Column) + 1, piece.Cells.Values.Max(c => c.Row) + 1);
    }

    private PlacedPiece Piece(string name) => _m.Pieces.First(p => p.Name == name);

    /// <summary>Takes away what stood by a wall that has a doorway now, a step and a half to either side of it.</summary>
    private void ClearDoorway(int c, int r, int side)
    {
        var (middle, out3) = (_m.Middle(c, r), TestFacilityLevel.Outward(side));
        var (at, along) = (new Vector2(middle.X + out3.X * 300, middle.Z + out3.Z * 300), new Vector2(out3.X, out3.Z));
        _m.Furniture.RemoveAll(p =>
        {
            if (Stays.IsMatch(p.Name.Text))
                return false;
            var q = new Vector2(p.Position.X, p.Position.Z) - at;
            float deep = MathF.Abs(Vector2.Dot(q, along)), aside = MathF.Abs(q.X * along.Y - q.Y * along.X), size = MathF.Min(RadiusOf(p.Name.Text) * 0.7f, 110);
            return deep < 150 + size && aside < 62 + size;
        });
    }

    /// <summary>The windows that have been put in, for the notes and the tests.</summary>
    public int Windows { get; private set; }

    /// <summary>
    /// Every hole of a wall with the dark behind it gets a window, seen from a room and seen from the street; where a room has one and its front has none, the front gets it too. Two walls that stand back to back with
    /// a niche each, the one through the other, become plain ones.
    /// </summary>
    private void PutWindows()
    {
        var pieces = _m.Pieces.Where(p => p.Options.Facade != null && p.Name is not (Crypt or Tower)).ToList();
        // the walls of the houses, from both sides
        var walls = new List<(int C, int R, int Side, PlacedPiece Of)>();
        foreach (var piece in pieces)
            foreach (var (c, r) in piece.Cells.Values)
                for (int side = 0; side < 4; side++)
                    if ((_m.Grid.Walls[r * Cells + c] >> (4 * side) & 0xF) == 7)
                    {
                        walls.Add((c, r, side, piece));
                        var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                        if (_m.OwnerOf(nc, nr) == -1)
                            walls.Add((nc, nr, (side + 2) & 3, piece));
                    }
        // a cell with a round or a slanting wall of its own is not seen whole from its middle: what is dark there may stand behind that
        bool Own(int c, int r) => (_m.Grid.Sets[r * Cells + c] & 0x0FFF0000) != 0;
        void Plain(int c, int r, int side) => _m.Grid.Variants[r * Cells + c] &= ~(0xFu << (4 * side));
        var look = new WallLook(_game, _m.Grid);
        // (first the one that reaches through, then the one that is still open)
        for (int k = 0; k < 2; k++)
        {
            bool changed = false;
            foreach (var (c, r, side, _) in walls)
                foreach (var dark in look.DarkOf(c, r, side))
                    if (!dark.Window && dark.Dots > 1000 && !Own(c, r))
                    {
                        var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                        if (dark.Behind && k == 0)
                            Plain(nc, nr, (side + 2) & 3);
                        else
                            Plain(c, r, side);
                        changed = true;
                    }
            if (changed)
                look = new WallLook(_game, _m.Grid);
        }
        var glass = WindowMaker.Materials(_game);
        void Pane(int c, int r, int side, float left, float right, float bottom, float top, float deep, float thick, bool day, PlacedPiece of)
        {
            var node = WindowMaker.Make($"Pane{++Windows:000}", LevelGridBuilder.SideRotation(side, _m.Middle(c, r)), left, right, bottom, top, deep, thick, day, of.Options.Facade is Masonry or Ashlar, glass);
            AddMesh(node, glass[day ? 0 : 1]);
        }
        foreach (var (c, r, side, of) in walls)
        {
            bool room = _m.OwnerOf(c, r) > 0;
            var (nc, nr) = RoomGrid.Neighbour(c, r, side);
            foreach (var dark in look.DarkOf(c, r, side).Where(d => d.Window))
            {
                // (a plate that reaches through a niche stands before its back: the sides of the frame hide that)
                Pane(c, r, side, dark.Left, dark.Right, dark.Bottom, dark.Top, dark.Deep + 1.5f, dark.Deep > -299 ? 24 : 3, room && _m.OwnerOf(nc, nr) == -1, of);
                int back = (side + 2) & 3;
                if (room && _m.OwnerOf(nc, nr) == -1 && look.DarkOf(nc, nr, back).All(d => !d.Window || d.Right < -dark.Right || d.Left > -dark.Left) &&
                    look.Surface(nc, nr, back, -dark.Right - 6, -dark.Left + 6, dark.Bottom - 6, dark.Top + 6) is { } front && front.Near - front.Far < 26)
                    Pane(nc, nr, back, -dark.Right, -dark.Left, dark.Bottom, dark.Top, front.Near + 2.5f, front.Near - front.Far + 8, false, of);
            }
        }
        Notes.Add($"окон в домах {Windows}");
    }

    /// <summary>What is no obstacle or part of the house itself.</summary>
    private static readonly Regex Stays = new("^(pillar|hook|rug|trim|candle|beam|ceil)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private void PutRoofs()
    {
        int number = 0;
        foreach (var piece in _m.Pieces)
        {
            if (piece.Options.Roof is { } style)
                Roof(piece, style, ++number);
            else if (piece.Name == Tower)
            {
                // the shaft over the wall and its cap; between the camera and the player it melts away
                var (c, r) = piece.Cells.Values.First();
                bool gate = Towers.ToList().IndexOf((c, r)) < 8;
                var middle = _m.Middle(c, r);
                var beside = Enumerable.Range(0, 4).Select(k => RoomGrid.Neighbour(c, r, k)).First(n => _m.OwnerOf(n.Column, n.Row) == -1);
                var (node, records) = RoofMaker.MakeTower(_game, $"Tower{++number:00}", new Turret(c + 0.5f, r + 0.5f, 385, gate ? 640 : 560, gate ? 460 : 400), middle, 262, _m.Middle(beside.Column, beside.Row), Slate, _random);
                foreach (var record in records)
                    AddMesh(null, record);
                AddMesh(node, null);
            }
            else if (piece.Name == Crypt)
            {
                // the hill over it: turf that carries whoever walks there, and melts away over him who is below
                var turf = new RoofStyle(HillTurf, 0) { Size = 600, Swell = 34, Boards = ("gothastonesmtha", "column gotha a01", 310), Own = GameMaterials.Make(HillTurf, new Vector3(0.547f, 0.592f, 0.435f), new GameMaterials.Pictures("Trn_GrasA01D", "Trn_GrasA01N"), 0.2f, "stn") };
                var doors = piece.Doorways.Select(d => TestFacilityLevel.Outward(d.Side) is var way ? (_m.Middle(d.Column, d.Row) + way * (Cell / 2), way) : default).ToList();
                var (nodes, records) = HillMaker.Make(_game, $"Roof{++number:00}", piece.Cells.Values.ToList(), doors, _m.Ground.HeightAt, _m.Corner, Near(piece), turf, _random);
                foreach (var record in records)
                    AddMesh(null, record);
                foreach (var node in nodes)
                    AddMesh(node, null);
            }
        }
    }

    private const string HillTurf = "eckhilltop";

    private HashSet<(int, int)>? _outdoors;

    /// <summary>The open cells one can go to under the sky from the beach without a door.</summary>
    private HashSet<(int, int)> Outdoors()
    {
        var from = ((int)(Landing.X / Cell + Cells / 2), (int)(Landing.Y / Cell + Cells / 2));
        var (seen, queue) = (new HashSet<(int, int)> { from }, new Queue<(int C, int R)>([from]));
        while (queue.TryDequeue(out var at))
            for (int side = 0; side < 4; side++)
                if (RoomGrid.Neighbour(at.C, at.R, side) is var next && _m.OwnerOf(next.Column, next.Row) == -1 && (_m.Grid.Walls[at.R * Cells + at.C] >> (4 * side) & 0xF) == 0 && seen.Add((next.Column, next.Row)))
                    queue.Enqueue((next.Column, next.Row));
        return seen;
    }

    private void Roof(PlacedPiece piece, RoofStyle style, int number)
    {
        var cells = piece.Cells.Values.ToList();
        // the nearest open cell: the roof belongs to it
        var (node, records) = RoofMaker.Make(_game, $"Roof{number:00}", cells, (c, r) => _m.OwnerOf(c, r) > 0 && _m.OwnerOf(c, r) != piece.Id, _m.Corner, Near(piece).First(), style, _random);
        foreach (var record in records)
            AddMesh(null, record);
        AddMesh(node, null);
    }

    /// <summary>The open cells of the great outdoors (not those of a closed yard), the nearest to a house first.</summary>
    private IEnumerable<Vector3> Near(PlacedPiece piece)
    {
        _outdoors ??= Outdoors();
        var cells = piece.Cells.Values.ToList();
        var middle = cells.Aggregate(Vector3.Zero, (a, c) => a + _m.Middle(c.Column, c.Row)) / cells.Count;
        return from r in Enumerable.Range(1, Cells - 2) from c in Enumerable.Range(1, Cells - 2) where _outdoors.Contains((c, r)) let at = _m.Middle(c, r) orderby Vector3.DistanceSquared(at, middle) select at;
    }

    private void AddMesh(RfcNode? node, RfcMaterial? record)
    {
        if (node != null)
            _m.Meshes.Add(node);
        if (record != null && _m.Materials.All(m => !m.Name.Text.Equals(record.Name.Text, StringComparison.OrdinalIgnoreCase)))
            _m.Materials.Add(record);
    }

    // ---------------------------------------------------------------- the wall of the town

    /// <summary>The gates: cells of the town, the side of the wall.</summary>
    private static readonly (int C, int R, int Side)[] Gates = [(31, 38, 2), (32, 38, 2), (31, 16, 0), (32, 16, 0), (21, 26, 1), (21, 27, 1), (43, 26, 3), (43, 27, 3)];
    /// <summary>Where the wall has fallen.</summary>
    private static readonly (int C, int R, int Side)[] Breaches = [(21, 22, 1), (43, 19, 3), (38, 38, 2), (43, 32, 3)];

    private void PutTownWall()
    {
        for (int r = TownRow; r < TownRow + TownRows; r++)
            for (int c = TownColumn; c < TownColumn + TownColumns; c++)
                for (int side = 0; side < 4 && InTown(c, r); side++)
                {
                    var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                    if (InTown(nc, nr) || Breaches.Contains((c, r, side)))
                        continue;
                    _m.Wall(c, r, side, Rubble, Gates.Contains((c, r, side)) ? 1 : -1);
                }
    }

    /// <summary>The top of the wall of the town: rows of flat stones over what the game leaves black there.</summary>
    private void CopeWalls()
    {
        const int step = 75, per = 8, side = Cells * per;
        var on = new bool[side * side];
        void Edge(int c, int r, int s)
        {
            // half a wall to either side of the border, and round the corners
            var (x0, z0, x1, z1) = s switch { 0 => (c * per - 1, r * per - 1, (c + 1) * per + 1, r * per + 1), 1 => (c * per - 1, r * per - 1, c * per + 1, (r + 1) * per + 1), 2 => (c * per - 1, (r + 1) * per - 1, (c + 1) * per + 1, (r + 1) * per + 1), _ => ((c + 1) * per - 1, r * per - 1, (c + 1) * per + 1, (r + 1) * per + 1) };
            for (int z = z0; z < z1; z++)
                for (int x = x0; x < x1; x++)
                    if (_m.OwnerOf(x / per, z / per) == -1)
                        on[z * side + x] = true;
        }
        foreach (var (c, r, s) in _m.OwnWalls)
            Edge(c, r, s);
        // a mesh for every quarter of the level: near one another, seen or not together
        int number = 0;
        for (int qz = 0; qz < 4; qz++)
            for (int qx = 0; qx < 4; qx++)
            {
                var model = new SourceModel();
                model.Materials.Add(new SourceMaterial { Name = "walllmsg01" });
                const float size = 440;
                float Top(int x, int z) => 284 + 7 * Noise(x * step, z * step, 210, 95);
                for (int z = qz * side / 4; z < (qz + 1) * side / 4; z++)
                    for (int x = qx * side / 4; x < (qx + 1) * side / 4; x++)
                    {
                        if (!on[z * side + x])
                            continue;
                        Vector3 P(int gx, int gz, float y) => new((gx - side / 2) * step, y, (gz - side / 2) * step);
                        int V(Vector3 p, Vector2 uv)
                        {
                            model.Positions.Add(p);
                            model.Uvs.Add(uv);
                            return model.Positions.Count - 1;
                        }
                        SourceCorner C(int i) => new(i, i, -1);
                        void Quad(Vector3 a, Vector3 b, Vector3 c2, Vector3 d, Func<Vector3, Vector2> uv)
                        {
                            var (i, j, k, l) = (C(V(a, uv(a))), C(V(b, uv(b))), C(V(c2, uv(c2))), C(V(d, uv(d))));
                            model.Triangles.Add(new SourceTriangle(i, j, k, 0));
                            model.Triangles.Add(new SourceTriangle(i, k, l, 0));
                        }
                        Quad(P(x, z, Top(x, z)), P(x, z + 1, Top(x, z + 1)), P(x + 1, z + 1, Top(x + 1, z + 1)), P(x + 1, z, Top(x + 1, z)), p => new Vector2(p.X, -p.Z) / size);
                        void Side(int nx, int nz, int ax, int az, int bx, int bz)
                        {
                            if (nx < 0 || nz < 0 || nx >= side || nz >= side || on[nz * side + nx])
                                return;
                            var (a, b) = (P(ax, az, Top(ax, az)), P(bx, bz, Top(bx, bz)));
                            Quad(a, a with { Y = 262 }, b with { Y = 262 }, b, p => new Vector2(p.X + p.Z, p.Y) / size);
                        }
                        Side(x, z - 1, x + 1, z, x, z);
                        Side(x - 1, z, x, z, x, z + 1);
                        Side(x, z + 1, x, z + 1, x + 1, z + 1);
                        Side(x + 1, z, x + 1, z + 1, x + 1, z);
                    }
                if (model.Triangles.Count == 0)
                    continue;
                var record = RoofMaker.Record(_game, "walllmsg01");
                var node = GameModel.Build(model, $"WallTop{++number}", [("walllmsg01", record)], new GameModelOptions(Solid: false, SmoothAngle: 30)).Nodes.First(n => n.Mesh != null);
                AddMesh(node, record);
            }
    }

    // ---------------------------------------------------------------- the ways

    private void LayWays()
    {
        // from the beach past the trader to the gate; the streets of the town are painted with it
        Way(WayKind.Path, 120, (29.8f, 54), (30.2f, 52.4f), (30.9f, 51), (31.2f, 49.6f));
        Way(WayKind.Road, 210, (31.2f, 49.8f), (31.5f, 48), (31.9f, 46), (32, 43.6f), (32, 41), (32, 38.9f));
        Way(WayKind.Road, 170, (31.8f, 46.8f), (30, 46.7f), (27.5f, 46.1f), (27.5f, 45.1f));
        Way(WayKind.Path, 130, (27.6f, 46.4f), (24.6f, 46.8f), (21.6f, 46.6f), (18.6f, 45.6f));
        // to the mill and the farm
        Way(WayKind.Road, 170, (32, 44.6f), (34, 43.6f), (36.4f, 42.9f), (38.4f, 42.6f));
        // from the northern gate to the chapel, the graveyard, the crypt
        Way(WayKind.Paved, 260, (32, 15.9f), (31.9f, 15), (31.5f, 14.1f));
        Way(WayKind.Road, 160, (31.6f, 14.5f), (29, 14.6f), (27, 13.4f), (25.9f, 11.2f), (24.9f, 10));
        Way(WayKind.Path, 120, (24.4f, 9.2f), (22.6f, 7.9f), (20.4f, 7.5f), (18.2f, 7.5f));
        // from the western gate through the forest to the hamlet
        Way(WayKind.Road, 180, (20.9f, 27), (19.4f, 27.1f), (17.6f, 27.8f));
        Way(WayKind.Path, 130, (17.8f, 27.7f), (16, 28.6f), (14.8f, 29.6f), (15, 32), (16.2f, 34.6f), (16.6f, 37.4f), (17.2f, 39.8f), (17.4f, 42));
        Way(WayKind.Path, 90, (16.4f, 28.3f), (14.6f, 26.4f), (13, 25.4f));
        // to the harbour, along the eastern shore to the ruins on the hill and to the farm
        Way(WayKind.Paved, 300, (44, 27), (46, 27), (49.6f, 27));
        Way(WayKind.Path, 120, (47.6f, 26.4f), (47.9f, 23.6f), (48.6f, 20.6f), (48.2f, 17.6f), (46.6f, 15.4f), (46.8f, 13), (47.3f, 11.8f));
        Way(WayKind.Path, 120, (47.4f, 27.6f), (47.8f, 31), (49.4f, 34.6f), (49.6f, 38), (48, 41), (46.6f, 42.4f));
        // from the northern gate along the wall to the hill
        Way(WayKind.Path, 110, (32.4f, 14.9f), (35.6f, 14.7f), (39.4f, 14.2f), (42.8f, 14.4f), (46, 14.8f));
    }
}
