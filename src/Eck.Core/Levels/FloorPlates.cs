using System.Numerics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>
/// The pressure plate that lies in the floor (0.9.50): the game's «PressPlate UWA1» fits the hole of one middle tile of the
/// floor set GEFS_UWA01 — every cell of the game's levels where it lies in the floor (exanima01 P6) has that tile, the plate
/// at the cell's middle. Laid on a plain floor it stays up under a standing man (pressed by a fifth) and signals nothing;
/// in its tile it goes down at once [VERIFIED: in the game, 2026-12-23]. «PressPlate U01» needs no hole.
/// </summary>
public static class FloorPlates
{
    public const string Model = "PressPlateUWA1", FloorSet = "GEFS_UWA01";
    /// <summary>The middle tile with the hole («+FMA02»).</summary>
    public const int Tile = 2;

    public static bool Fits(string? model) => string.Equals(model, Model, StringComparison.OrdinalIgnoreCase);

    /// <summary>The cell under a point when its floor can take the plate; null — no floor there or another kind of it.</summary>
    public static (int Column, int Row)? Cell(RfcGridChunk grid, Vector3 at)
    {
        if (GridBrush.CellAt(grid, at) is not var (column, row) || !GridBrush.IsBuilt(grid, column, row))
            return null;
        uint sets = grid.Sets[row * grid.Width + column];
        int floor = (int)(sets >> 4) & 0xF;
        // a special piece (a corridor, a dead end) keeps the middle tile of its cell too: only the set matters
        return floor < grid.FloorSets.Count && grid.FloorSets[floor].Text.Equals(FloorSet, StringComparison.OrdinalIgnoreCase) ? (column, row) : null;
    }

    /// <summary>Where the plate stands in a cell: at its middle, not turned — its hole is to one side of it.</summary>
    public static Matrix4x4 Place(RfcGridChunk grid, (int Column, int Row) cell) =>
        Matrix4x4.CreateTranslation(grid.CellCentre(cell.Column, cell.Row) is var c ? new Vector3(c.X, 0, c.Y) : default);

    /// <summary>The plate stands in its hole.</summary>
    public static bool In(RfcGridChunk grid, Matrix4x4 plate) =>
        Cell(grid, plate.Translation) is { } cell && ((grid.Sets[cell.Row * grid.Width + cell.Column] >> 8) & 0xFF) == Tile &&
        Vector3.Distance(plate.Translation, Place(grid, cell).Translation) < 2 && plate.M11 > 0.999f && plate.M22 > 0.999f && plate.M33 > 0.999f;

    /// <summary>The level's grid with the tile for the plate in a cell.</summary>
    public static GridState WithTile(RfcGridChunk grid, (int Column, int Row) cell)
    {
        var state = GridState.Of(grid);
        int i = cell.Row * grid.Width + cell.Column;
        state.Sets[i] = state.Sets[i] & ~0xFF00u | (uint)Tile << 8;
        return state;
    }
}
