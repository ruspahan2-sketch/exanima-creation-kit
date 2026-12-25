using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Physics;

namespace Eck.Core.Levels;

/// <summary>
/// A doorway of a level seen from one of its two cells: a door stands at the middle of the cell, its leaf toward the side
/// (docs/RESEARCH.md §4.9: 772 of the game's 780 doors), and opens into the room or out of it by which cell that is.
/// </summary>
/// <param name="Side">0 −Z, 1 −X, 2 +Z, 3 +X.</param>
/// <param name="Cell">The middle of the cell on the ground.</param>
public readonly record struct DoorwayPlace(int Column, int Row, int Side, Vector3 Cell)
{
    /// <summary>The middle of the opening on the ground.</summary>
    public Vector3 Middle => Cell + TestFacilityLevel.Outward(Side) * (RfcGridChunk.CellSize / 2);

    /// <summary>Where a door stands in it.</summary>
    public Matrix4x4 Door => LevelGridBuilder.SideRotation(Side, Cell);

    /// <summary>The same doorway from its other cell.</summary>
    public DoorwayPlace Other => RoomGrid.Neighbour(Column, Row, Side) is var (c, r)
        ? new DoorwayPlace(c, r, (Side + 2) & 3, Cell + TestFacilityLevel.Outward(Side) * RfcGridChunk.CellSize)
        : this;
}

/// <summary>The doorways of a level's grid and the doors that belong into them (0.9.50).</summary>
public static class Doorways
{
    /// <summary>Every doorway, from each of its cells that is built.</summary>
    public static IEnumerable<DoorwayPlace> All(RfcGridChunk grid)
    {
        for (int row = 0; row < grid.Height; row++)
        for (int column = 0; column < grid.Width; column++)
        {
            uint walls = grid.Walls[row * grid.Width + column];
            if ((walls & GridBrush.Built) == 0)
                continue;
            for (int side = 0; side < 4; side++)
                if (((walls >> (4 * side)) & 0xF) == (uint)GridSide.Doorway)
                    yield return new DoorwayPlace(column, row, side, grid.CellCentre(column, row) is var c ? new Vector3(c.X, 0, c.Y) : default);
        }
    }

    /// <summary>
    /// The doorway nearest to a point that no door stands in (<paramref name="doors"/> — the matrices of the level's), within a
    /// distance along the floor, from the cell the point is over; null — none.
    /// </summary>
    public static DoorwayPlace? Nearest(RfcGridChunk grid, Vector3 at, float within, IEnumerable<Matrix4x4> doors)
    {
        var taken = new HashSet<(int, int, int)>();
        foreach (var m in doors)
            if (GridBrush.DoorwayOf(grid, m) is var (c, r, side))
            {
                taken.Add((c, r, side));
                var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                taken.Add((nc, nr, (side + 2) & 3));
            }
        float Floor(Vector3 a) => Vector2.Distance(new(a.X, a.Z), new(at.X, at.Z));
        var free = All(grid).Where(d => !taken.Contains((d.Column, d.Row, d.Side))).Select(d => (Place: d, Far: Floor(d.Middle))).Where(d => d.Far <= within).ToList();
        if (free.Count == 0)
            return null;
        float best = free.Min(d => d.Far);
        return free.Where(d => d.Far < best + 1).MinBy(d => Floor(d.Place.Cell)).Place;
    }

    /// <summary>A door made for a doorway: shut, its leaves fill the opening before it, 3 m from its zero (a cell's gate or a trap is not).</summary>
    public static bool Fits(RfcFile model)
    {
        var leaves = DoorLeaf.Of(model);
        if (leaves.Count == 0)
            return false;
        var nodes = model.Nodes.ToList();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var leaf in leaves)
        {
            if (PhysicsBody.Parse(nodes[leaf.Index].SubChunks.First(c => c.Type == PhysicsBody.ChunkType).Data).SphereBounds is not { } box)
                continue;
            var at = leaf.At(0);
            for (int k = 0; k < 8; k++)
            {
                var p = Vector3.Transform(new Vector3((k & 1) != 0 ? box.Max.X : box.Min.X, (k & 2) != 0 ? box.Max.Y : box.Min.Y, (k & 4) != 0 ? box.Max.Z : box.Min.Z), at);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        var middle = (min + max) / 2;
        return MathF.Abs(middle.X) < 40 && middle.Z is > -335 and < -255 && max.Y - min.Y > 100;
    }
}
