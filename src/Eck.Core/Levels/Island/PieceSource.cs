using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels.Island;

/// <summary>
/// A level of the game that pieces are taken out of (0.9.75, the user's point 59): rooms with their walls, floors, furniture, things and lights, as its authors made them. Read from the user's own
/// copy of the game when a level is made; nothing of it is kept in the kit.
/// </summary>
public sealed class PieceSource
{
    private readonly int[] _room;

    public PieceSource(GameData game, string name)
    {
        Name = name;
        var path = new AssetPath("Resource.rpk", name + ".rfc");
        File = game.ReadModel(path);
        Grid = File.Grid ?? throw new InvalidDataException($"{name}: в уровне игры нет сетки");
        var rft = path with { Entry = name + ".rft" };
        Ground = game.FindEntry(rft) != null ? RftFile.Read(game.Read(rft)) : null;
        Templates = File.ObjectDb?.Templates is { } t ? RdbDatabase.Parse(t) : null;
        Strings = File.ObjectDb?.Strings is { } s ? RdbStrings.Parse(s) : null;
        People = LevelCreatures.BaseChunk(File) is { } b ? CreatureBase.Parse(b) : null;
        Creatures = LevelCreatures.Records(File);
        _room = Rooms(Grid);
        // where the ground lies under the grid, in cells (LEVEL_FORMATS.md §8.3)
        if (Ground != null)
            (GroundColumn, GroundRow) = ((Grid.Width - Ground.Width * LevelTerrain.TilesPerBlock) / 2, (Grid.Height - Ground.Height * LevelTerrain.TilesPerBlock) / 2);
    }

    public string Name { get; }
    public RfcFile File { get; }
    public RfcGridChunk Grid { get; }
    public RftFile? Ground { get; }
    public int GroundColumn { get; }
    public int GroundRow { get; }
    public RdbDatabase? Templates { get; }
    public RdbStrings? Strings { get; }
    public CreatureBase? People { get; }
    public IReadOnlyList<RfcCreature> Creatures { get; }

    /// <summary>The corner of a cell with the smallest X and Z, level space.</summary>
    public Vector3 Corner(int column, int row) => new((column - Grid.Width / 2) * RfcGridChunk.CellSize, 0, (row - Grid.Height / 2) * RfcGridChunk.CellSize);

    /// <summary>The cell a place lies in.</summary>
    public (int Column, int Row) CellOf(Vector3 p) =>
        ((int)MathF.Floor(p.X / RfcGridChunk.CellSize) + Grid.Width / 2, (int)MathF.Floor(p.Z / RfcGridChunk.CellSize) + Grid.Height / 2);

    /// <summary>The height of its ground at a place given in cells; 0 — there is none.</summary>
    public float HeightAt(float c, float r)
    {
        float gx = MathF.Max(0, (c - GroundColumn) * LevelTerrain.TileQuads), gz = MathF.Max(0, (r - GroundRow) * LevelTerrain.TileQuads);
        int x0 = (int)gx, z0 = (int)gz;
        float fx = gx - x0, fz = gz - z0;
        float At(int x, int z) => Ground?.Block(x / RftFile.Quads, z / RftFile.Quads)?.VertexY(z % RftFile.Quads, x % RftFile.Quads) ?? 0;
        return (At(x0, z0) * (1 - fx) + At(x0 + 1, z0) * fx) * (1 - fz) + (At(x0, z0 + 1) * (1 - fx) + At(x0 + 1, z0 + 1) * fx) * fz;
    }

    /// <summary>The cells of the room a cell is in: those joined with it by open sides (a wall or a doorway parts rooms, as in the game).</summary>
    public List<(int Column, int Row)> Room(int column, int row)
    {
        int id = _room[row * Grid.Width + column];
        if (id < 0)
            throw new ArgumentException($"{Name}: клетка {column}, {row} не построена");
        return Enumerable.Range(0, _room.Length).Where(i => _room[i] == id).Select(i => (i % Grid.Width, i / Grid.Width)).ToList();
    }

    /// <summary>The cells of a rectangle that the level builds.</summary>
    public List<(int Column, int Row)> Rectangle(int column, int row, int columns, int rows) =>
        Enumerable.Range(0, columns * rows).Select(i => (Column: column + i % columns, Row: row + i / columns)).Where(c => GridBrush.IsBuilt(Grid, c.Column, c.Row)).ToList();

    /// <summary>The number of the room every cell of a grid is in, −1 — it is not built.</summary>
    public static int[] Rooms(RfcGridChunk grid)
    {
        var id = new int[grid.CellCount];
        Array.Fill(id, -1);
        int count = 0;
        var queue = new Queue<int>();
        for (int i = 0; i < id.Length; i++)
        {
            if (id[i] >= 0 || (grid.Walls[i] & RoomGrid.Built) == 0)
                continue;
            id[i] = count;
            queue.Enqueue(i);
            while (queue.TryDequeue(out int k))
                for (int side = 0; side < 4; side++)
                {
                    if ((grid.Walls[k] >> (4 * side) & 0xF) is 7 or 0xB)
                        continue;
                    var (c, r) = RoomGrid.Neighbour(k % grid.Width, k / grid.Width, side);
                    if (c < 0 || r < 0 || c >= grid.Width || r >= grid.Height || id[r * grid.Width + c] >= 0 || (grid.Walls[r * grid.Width + c] & RoomGrid.Built) == 0)
                        continue;
                    id[r * grid.Width + c] = count;
                    queue.Enqueue(r * grid.Width + c);
                }
            count++;
        }
        return id;
    }
}
