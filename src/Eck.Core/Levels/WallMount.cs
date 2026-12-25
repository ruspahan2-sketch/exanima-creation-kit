using System.Numerics;

namespace Eck.Core.Levels;

/// <summary>
/// How a thing dropped on a wall stands (0.9.50). The game's models have their back to −Z: in its levels all 40 levers, all 13
/// buttons and nearly every torch holder, hook, shelf and lamp by a wall look away from it with +Z, and the origin of what hangs on
/// a wall is in the wall's plane [VERIFIED: data of the 28 levels].
/// </summary>
public static class WallMount
{
    /// <summary>The walls of the game's sets stand this far inside their cell (cm).</summary>
    public const float Depth = TestFacilityLevel.WallFaceInset;

    /// <summary>Made to hang on a wall: the origin is in the wall's plane, the body before it (a lever, a hook, a shelf, a torch holder).</summary>
    public static bool MadeForWall(Vector3 min, Vector3 max) => max.Z > 1 && min.Z > -0.45f * max.Z && min.Z > -40;

    /// <summary>Stands on the floor by the wall: a cupboard, a barrel, a post up the wall; the rest hangs where it is put.</summary>
    public static bool Stands(Vector3 min, Vector3 max) => !MadeForWall(min, max) || min.Y > -6 && max.Y - min.Y > 60;

    /// <summary>Where a thing with these bounds goes: its back to the wall.</summary>
    /// <param name="at">The point of the wall.</param>
    /// <param name="wall">Away from the wall: level, a unit.</param>
    /// <param name="floor">The height of the floor before the wall there.</param>
    public static Matrix4x4 Place(Vector3 min, Vector3 max, Vector3 at, Vector3 wall, float floor)
    {
        var m = Matrix4x4.CreateRotationY(MathF.Atan2(wall.X, wall.Z));
        // what hangs on walls has its origin where it hangs; the rest goes with its back to the wall, its middle at the point
        var p = MadeForWall(min, max) ? at : at + Vector3.TransformNormal(new Vector3(-(min.X + max.X) / 2, 0, -min.Z), m);
        p.Y = Stands(min, max) ? floor - min.Y : at.Y;
        m.Translation = p;
        return m;
    }

    /// <summary>
    /// The point of the wall of a grid's cell nearest to a point of its relief, and which way the wall looks: the stones stand out
    /// of it by a few centimetres, their faces look every way. Null — no wall of the cells is that near.
    /// </summary>
    public static (Vector3 At, Vector3 Wall)? OnGrid(Formats.Rfc.RfcGridChunk grid, Vector3 point, Vector3 normal)
    {
        if (GridBrush.CellAt(grid, point) is not var (column, row) || !GridBrush.IsBuilt(grid, column, row))
            return null;
        // the way the stone's face looks most, along x or along z
        var wall = MathF.Abs(normal.X) > MathF.Abs(normal.Z) ? new Vector3(MathF.Sign(normal.X), 0, 0) : new Vector3(0, 0, MathF.Sign(normal.Z));
        var c = grid.CellCentre(column, row);
        float way = Formats.Rfc.RfcGridChunk.CellSize / 2 - Depth, along = Vector3.Dot(point - new Vector3(c.X, 0, c.Y), wall);
        if (MathF.Abs(along + way) > 15)
            return null;
        return (point + wall * (-way - along), wall);
    }
}
