using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>A rectangular room of a level grid: its first cell and its size in cells (600 units each).</summary>
public sealed record GridRoom(string Name, int Column, int Row, int Columns, int Rows)
{
    public bool Contains(int column, int row) =>
        column >= Column && column < Column + Columns && row >= Row && row < Row + Rows;
}

/// <summary>
/// A doorway in the wall on <paramref name="Side"/> of cell (<paramref name="Column"/>, <paramref name="Row"/>)
/// (0 −Z, 1 −X, 2 +Z, 3 +X): both cells of that wall get side kind 0xB and the piece <paramref name="Variant"/> of
/// the wall set's doorway list (`+WD…`).
/// </summary>
public sealed record GridDoorway(int Column, int Row, int Side, int Variant = 0);

/// <summary>
/// Makes a level grid (chunk 0x3DED) for a closed rectangular room, with the same cell codes the game's own rooms
/// use (checked against menuscene, docs/RESEARCH.md §4.9): wall kind 7 on outer sides, at a wall on side i the
/// corner i−1 is CR (2) and the corner i is CL (1), where two walls meet the corner is CI (3).
/// </summary>
public static class RoomGrid
{
    public const uint Built = 0x80000;

    /// <param name="columns">Room width in cells (600 units each), along X.</param>
    /// <param name="rows">Room length in cells, along Z.</param>
    /// <param name="seed">Picks the wall and floor tile variants, so that the room does not look tiled.</param>
    public static RfcGridChunk Create(int columns, int rows, string wallSet, string floorSet, int seed = 1,
        int wallVariants = 4, int floorVariants = 2) =>
        // one empty cell on every side: the game never builds the outer frame
        Place(columns + 2, rows + 2, 1, 1, columns, rows, wallSet, floorSet, seed, wallVariants, floorVariants);

    /// <summary>
    /// The same room put into a bigger grid of <paramref name="gridWidth"/> × <paramref name="gridHeight"/> cells,
    /// its first cell at (<paramref name="firstColumn"/>, <paramref name="firstRow"/>); all other cells stay empty.
    /// Cell centres depend on the grid size (<see cref="RfcGridChunk.CellCentre"/>), so a room meant for a place of a
    /// game level must use that level's grid size.
    /// </summary>
    public static RfcGridChunk Place(int gridWidth, int gridHeight, int firstColumn, int firstRow, int columns, int rows,
        string wallSet, string floorSet, int seed = 1, int wallVariants = 4, int floorVariants = 2)
    {
        if (columns < 1 || rows < 1)
            throw new ArgumentOutOfRangeException(nameof(columns), "Комната — хотя бы одна клетка");
        if (firstColumn < 1 || firstRow < 1 || firstColumn + columns > gridWidth - 1 || firstRow + rows > gridHeight - 1)
            throw new ArgumentOutOfRangeException(nameof(firstColumn),
                "Комната должна лежать внутри сетки, не задевая крайние клетки (их игра не строит)");
        int w = gridWidth, h = gridHeight;
        int lastColumn = firstColumn + columns - 1, lastRow = firstRow + rows - 1;
        var grid = new RfcGridChunk { Width = w, Height = h, Reserved = 0, Marker = 600 };
        grid.WallSets.Add(Name16.From(wallSet));
        grid.FloorSets.Add(Name16.From(floorSet));
        grid.Walls = new uint[w * h];
        grid.Variants = new uint[w * h];
        grid.Sets = new uint[w * h];
        var random = new Random(seed);
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int i = r * w + c;
                bool inside = r >= firstRow && r <= lastRow && c >= firstColumn && c <= lastColumn;
                if (!inside)
                {
                    grid.Sets[i] = 0xFF; // no wall set, no floor set
                    continue;
                }
                // sides: 0 −Z (row − 1), 1 −X (column − 1), 2 +Z, 3 +X
                bool[] wall = [r == firstRow, c == firstColumn, r == lastRow, c == lastColumn];
                uint a = Built;
                uint b = 0;
                var corners = new uint[4];
                for (int s = 0; s < 4; s++)
                {
                    if (!wall[s])
                        continue;
                    a |= 7u << (4 * s);
                    b |= (uint)random.Next(wallVariants) << (4 * s);
                    int before = (s + 3) % 4;
                    if (corners[before] != 3)
                        corners[before] = 2;
                    if (corners[s] != 3)
                        corners[s] = 1;
                    if (wall[(s + 1) % 4])
                        corners[s] = 3;
                    if (wall[before])
                        corners[before] = 3;
                }
                for (int k = 0; k < 4; k++)
                    a |= corners[k] << (16 + 4 * k);
                grid.Walls[i] = a;
                grid.Variants[i] = b;
                grid.Sets[i] = (uint)random.Next(floorVariants) << 8; // wall set 0, floor set 0, tile variant
            }
        }
        return grid;
    }

    /// <summary>The neighbour across side <paramref name="side"/> (0 −Z = row − 1, 1 −X = column − 1, 2 +Z, 3 +X).</summary>
    public static (int Column, int Row) Neighbour(int column, int row, int side) => side switch
    {
        0 => (column, row - 1),
        1 => (column - 1, row),
        2 => (column, row + 1),
        _ => (column + 1, row),
    };

    /// <summary>
    /// A grid of several rooms joined by doorways, with the cell codes of the game's own levels
    /// (docs/RESEARCH.md §4.9): a side between cells of one room is open (0); between two rooms, or at the edge of a
    /// room, it is a wall (7) or a doorway (0xB) written in both cells; corners follow the walls and doorways of the
    /// cell as in <see cref="Place"/> (checked over exanima01: next to a doorway the corners are the same as next to a
    /// wall). Rooms must not overlap and must keep off the grid's outer frame.
    /// </summary>
    public static RfcGridChunk Plan(int gridWidth, int gridHeight, IReadOnlyList<GridRoom> rooms, IReadOnlyList<GridDoorway> doorways,
        string wallSet, string floorSet, int seed = 1, int wallVariants = 1, int floorVariants = 2)
    {
        int w = gridWidth, h = gridHeight;
        var owner = new int[w * h];
        Array.Fill(owner, -1);
        for (int k = 0; k < rooms.Count; k++)
        {
            var room = rooms[k];
            if (room.Columns < 1 || room.Rows < 1 || room.Column < 1 || room.Row < 1 ||
                room.Column + room.Columns > w - 1 || room.Row + room.Rows > h - 1)
                throw new ArgumentOutOfRangeException(nameof(rooms), $"Комната {room.Name} выходит за сетку или задевает её крайние клетки");
            for (int r = room.Row; r < room.Row + room.Rows; r++)
            {
                for (int c = room.Column; c < room.Column + room.Columns; c++)
                {
                    if (owner[r * w + c] >= 0)
                        throw new ArgumentException($"Комнаты {rooms[owner[r * w + c]].Name} и {room.Name} пересекаются в клетке ({c}, {r})");
                    owner[r * w + c] = k;
                }
            }
        }
        // doorway sides of both cells, with the piece variant
        var doors = new Dictionary<(int, int, int), int>();
        foreach (var d in doorways)
        {
            var (nc, nr) = Neighbour(d.Column, d.Row, d.Side);
            int a = Owner(d.Column, d.Row), b = Owner(nc, nr);
            if (a < 0 || b < 0 || a == b)
                throw new ArgumentException($"Проём ({d.Column}, {d.Row}, сторона {d.Side}) должен разделять две разные комнаты");
            doors[(d.Column, d.Row, d.Side)] = d.Variant;
            doors[(nc, nr, (d.Side + 2) % 4)] = d.Variant;
        }

        var grid = new RfcGridChunk { Width = w, Height = h, Reserved = 0, Marker = 600 };
        grid.WallSets.Add(Name16.From(wallSet));
        grid.FloorSets.Add(Name16.From(floorSet));
        grid.Walls = new uint[w * h];
        grid.Variants = new uint[w * h];
        grid.Sets = new uint[w * h];
        var random = new Random(seed);
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int i = r * w + c;
                if (owner[i] < 0)
                {
                    grid.Sets[i] = 0xFF; // no wall set, no floor set
                    continue;
                }
                var kinds = new uint[4];
                uint b = 0;
                for (int s = 0; s < 4; s++)
                {
                    var (nc, nr) = Neighbour(c, r, s);
                    if (Owner(nc, nr) == owner[i])
                        continue;
                    if (doors.TryGetValue((c, r, s), out int variant))
                    {
                        kinds[s] = 0xB;
                        b |= (uint)variant << (4 * s);
                    }
                    else
                    {
                        kinds[s] = 7;
                        b |= (uint)random.Next(wallVariants) << (4 * s);
                    }
                }
                uint a = Built;
                var corners = new uint[4];
                for (int s = 0; s < 4; s++)
                {
                    if (kinds[s] == 0)
                        continue;
                    a |= kinds[s] << (4 * s);
                    int before = (s + 3) % 4;
                    if (corners[before] != 3)
                        corners[before] = 2;
                    if (corners[s] != 3)
                        corners[s] = 1;
                    if (kinds[(s + 1) % 4] != 0)
                        corners[s] = 3;
                    if (kinds[before] != 0)
                        corners[before] = 3;
                }
                for (int k = 0; k < 4; k++)
                    a |= corners[k] << (16 + 4 * k);
                grid.Walls[i] = a;
                grid.Variants[i] = b;
                grid.Sets[i] = (uint)random.Next(floorVariants) << 8; // wall set 0, floor set 0, tile variant
            }
        }
        return grid;

        int Owner(int column, int row) => column < 0 || row < 0 || column >= w || row >= h ? -1 : owner[row * w + column];
    }
}
