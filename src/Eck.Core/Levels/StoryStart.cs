using System.Numerics;
using Eck.Core.Assets;

namespace Eck.Core.Levels;

/// <summary>
/// How Exanima 0.9.5.2g starts a new story game, read from the game's code with Ghidra (docs/RESEARCH.md §4.11):
/// FUN_100126050 (Hearth's "site.Newgame2") loads the level "exanima01" (FUN_100181450) and puts the player at a
/// fixed point of it. The point depends on the start option picked on the class screen (DAT_1004effb0 = option − 1,
/// set by FUN_10012a8c0 / FUN_10012a960). None of this is stored in the level file, so a level that replaces
/// exanima01 must have a floor around these points.
/// </summary>
public static class StoryStart
{
    /// <summary>The level a new story game loads.</summary>
    public static readonly AssetPath Level = new("Resource.rpk", "exanima01.rfc");

    /// <summary>
    /// The level's ".rft" terrain (0x3EEFAD01, read by <see cref="LevelTerrain"/>; docs/LEVEL_FORMATS.md): after the level the loader (FUN_10017fea0) reads
    /// "&lt;level&gt;.rft" if the package has it (FUN_10017fdc0) and builds a world-wide object from it (FUN_1001b9c50);
    /// without one it clears that object, as for the arenas, which have no .rft. A replacement level with other
    /// geometry should go without the original's.
    /// </summary>
    public static readonly AssetPath Terrain = new("Resource.rpk", "exanima01.rft");

    /// <summary>
    /// Grid size of exanima01. Cell centres depend on the grid size (<see cref="Formats.Rfc.RfcGridChunk.CellCentre"/>),
    /// so a replacement keeps it and its cells sit where the original's do.
    /// </summary>
    public const int GridWidth = 32, GridHeight = 40;

    /// <summary>
    /// The first start option (the character wakes up lying on the floor): matrix DAT_1002b7660 = translation
    /// (8200, 0, 3920), x − 100 (DAT_100314308), height (size·5 + 25), turned 150° (DAT_100314310) about the vertical.
    /// </summary>
    public static readonly Vector3 Player = new(8100, 0, 3920);

    /// <summary>Turn of the player at the first start option, degrees about the vertical.</summary>
    public const float PlayerYawDegrees = 150f;

    /// <summary>The other start options: (8200, 210 or 300, 3920), the character drops in from above.</summary>
    public static readonly Vector3 PlayerOther = new(8200, 0, 3920);

    /// <summary>
    /// A torch (template 31, "Torch A01") the start lays next to the player (FUN_100125e00): first option at
    /// (8045, 4.7, 4075) turned (−48°, 110°, 88°); the fourth option drops it from (8000, 500, 4000).
    /// </summary>
    public static readonly Vector3 Torch = new(8045, 4.7f, 4075);

    /// <summary>
    /// That torch's turns in degrees about X, Y and Z (DAT_1003142a8 = −48, DAT_1003142a0 = 110, DAT_100314298 = 88),
    /// as FUN_100125e00 passes them, × π/180, to <see cref="GameEuler"/>'s FUN_10001dab0.
    /// </summary>
    public static readonly Vector3 TorchAngles = new(-48, 110, 88);

    /// <summary>The start torch's placement: <see cref="TorchAngles"/> turned the game's way, at <see cref="Torch"/>.</summary>
    public static Matrix4x4 TorchMatrix => GameEuler(TorchAngles, Torch);

    /// <summary>
    /// The game's rotation from three angles (FUN_10001dab0(m, x, y, z), radians; decompiled 2026-12-21): with row
    /// vectors, as level matrices are read, it turns about X first, then about Z, then about Y — m = Rx · Rz · Ry.
    /// Its nine products are cz·cy, sz, −cz·sy / sx·sy − cx·sz·cy, cx·cz, sx·cy + cx·sz·sy / cx·sy + sx·sz·cy, −sx·cz,
    /// cx·cy − sx·sz·sy (s, c = sine, cosine of each angle).
    /// </summary>
    public static Matrix4x4 GameEuler(Vector3 degrees, Vector3 position)
    {
        var r = degrees * (MathF.PI / 180f);
        var m = Matrix4x4.CreateRotationX(r.X) * Matrix4x4.CreateRotationZ(r.Z) * Matrix4x4.CreateRotationY(r.Y);
        m.Translation = position;
        return m;
    }

    /// <summary>Template of that torch in objdb.rdb (the same as a torch in a wall holder).</summary>
    public const uint TorchTemplate = 31;

    /// <summary>
    /// The NPC "xac_derrin" the first option creates (FUN_100125f50) at (5808, 0, −4075), facing −90°. A replacement
    /// level without a floor there leaves him in the void (harmless for a test room, he is not needed there).
    /// </summary>
    public static readonly Vector3 Derrin = new(5808, 0, -4075);

    /// <summary>The cell of the start point in the 32 × 40 grid: column 29, row 26 (centre 8100, 3900).</summary>
    public const int StartColumn = 29, StartRow = 26;
}
