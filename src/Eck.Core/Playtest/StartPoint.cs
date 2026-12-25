using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;

namespace Eck.Core.Playtest;

/// <summary>
/// «Начать в открытом уровне»: the test copy's exe starts a new game at a point of the editor instead of the story's
/// start (<see cref="StoryStart"/>), in any level put in place of <c>exanima01</c>. Build V 0.9.5.2g only.
/// <para>
/// Found by the game's code (Ghidra, <c>work/ghidra_out/start1.c</c>, <c>work/research/r1/asm/start2.txt</c>,
/// <c>docs/RESEARCH.md</c> §4.11): FUN_100126050 (new game) copies the matrix DAT_1002b7660 (12 floats; x, y, z at
/// +36, +40, +44), takes 100 from x (DAT_100314308) and turns it by 150° (DAT_100314310) for the first variant of the
/// start (the character lies on the floor), then sets its height to «size · 5 + 25» (DAT_100313ed8, DAT_1003142e0).
/// The torch at its feet is FUN_100125e00 (position DAT_100314280/288/290), the NPC <c>xac_derrin</c> FUN_100125f50.
/// All these constants are read by these two functions only (xrefs): changing them changes nothing else.
/// With the quick start (0.9.50) the character stands: the place is the same, the game finds the floor under it itself
/// (FUN_100180160: from 100 above the given height down 300).
/// </para>
/// </summary>
public static class StartPoint
{
    // file offsets in Exanima.exe V 0.9.5.2g (image base 0x100000000; .data raw 0x2a8600 at RVA 0x2aa000, .rdata raw 0x2f2a00 at RVA 0x2f5000)
    public const long MatrixX = 0x2b5c84;     // VA 0x1002b7684, 8200
    public const long MatrixZ = 0x2b5c8c;     // VA 0x1002b768c, 3920
    public const long Height = 0x311ce0;      // VA 0x1003142e0, 25 (the character's height above y = 0 is size · 5 + this)
    public const long TorchX = 0x311c80;      // VA 0x100314280, 8045
    public const long TorchY = 0x311c88;      // VA 0x100314288, 4.7
    public const long TorchZ = 0x311c90;      // VA 0x100314290, 4075
    public const long TorchCall = 0x1258d9;   // VA 0x1001264d9: CALL FUN_100125e00 (the torch at the start)
    public const long DerrinCall = 0x125c1c;  // VA 0x10012681c: CALL FUN_100125f50 (xac_derrin)

    public const long Angle = 0x311d10;       // VA 0x100314310, 150 (degrees: which way the character faces)
    public const long CameraX = 0x2b5bf0;     // VA 0x1002b75f0, 600 (the camera begins at the character + (600, 600, 1300))
    public const long CameraZ = 0x2b5bf8;     // VA 0x1002b75f8, 1300
    public const float GameAngle = 150f, GameCameraX = 600f, GameCameraZ = 1300f;

    /// <summary>The x the code takes from the matrix's x in the first variant (DAT_100314308).</summary>
    public const float LyingShift = 100f;
    public const float GameHeight = 25f;

    private static readonly byte[] Nop5 = [0x0f, 0x1f, 0x44, 0x00, 0x00];

    /// <summary>
    /// The exe changes for a start at <paramref name="at"/> (the floor point; the game puts the character above it as
    /// it does at the story start). <paramref name="torch"/>: the start torch at the same place beside the character
    /// as in the story (−55, +4.7, +155 cm); false — no start torch (a level with its own <c>TorchA02</c> objects must
    /// not get it, RESEARCH.md §4.11). The NPC xac_derrin of the story start is never made (he belongs to exanima01).
    /// </summary>
    /// <param name="derrin">exanima01 itself with the character moved: the story's NPC stays where the story has him.</param>
    public static List<ExePatch> Patches(Vector3 at, bool torch, bool derrin = false)
    {
        var list = Place(at);
        if (!derrin)
            list.Add(NoDerrin);
        if (torch)
        {
            var t = at + (StoryStart.Torch - StoryStart.Player);
            list.Add(Float("S5", TorchX, StoryStart.Torch.X, t.X, "start torch x"));
            list.Add(Float("S6", TorchY, StoryStart.Torch.Y, t.Y, "start torch y"));
            list.Add(Float("S7", TorchZ, StoryStart.Torch.Z, t.Z, "start torch z"));
        }
        else
            list.Add(NoTorch);
        return list;
    }

    /// <summary>The character begins at a floor point: the three numbers of the code.</summary>
    private static List<ExePatch> Place(Vector3 at)
    {
        if (!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z))
            throw new ArgumentException("Точка начала не задана");
        return
        [
            Float("S1", MatrixX, StoryStart.PlayerOther.X, at.X + LyingShift, "start x"),
            Float("S2", MatrixZ, StoryStart.PlayerOther.Z, at.Z, "start z"),
            Float("S3", Height, GameHeight, at.Y + GameHeight, "start height"),
        ];
    }

    /// <summary>
    /// The kit's own levels in place of <c>exanima01</c> (the start room, the test level): their torches are the level's
    /// objects, so the game's code lays none (<see cref="Levels.StartRoomLevel.WallTorchModel"/> tells why both cannot be),
    /// and the story's NPC xac_derrin, who would stand in the void there, is not made. <paramref name="at"/> — where the user
    /// put the character; null — at the story's point, which both levels are built round.
    /// </summary>
    public static List<ExePatch> TestLevel(Vector3? at = null) => [.. at is { } p ? Place(p) : [], NoDerrin, NoTorch];

    /// <summary>A start at the game's own point, without its torch or its xac_derrin where the level is not made for them.</summary>
    public static List<ExePatch> AsIs(bool torch, bool derrin) => [.. derrin ? (ExePatch[])[] : [NoDerrin], .. torch ? (ExePatch[])[] : [NoTorch]];

    private static ExePatch NoDerrin => new("S4", DerrinCall, "no xac_derrin at the start (CALL FUN_100125f50 -> NOP)", [0xe8, 0x2f, 0xf7, 0xff, 0xff], Nop5);
    private static ExePatch NoTorch => new("S5", TorchCall, "no start torch (CALL FUN_100125e00 -> NOP)", [0xe8, 0x22, 0xf9, 0xff, 0xff], Nop5);

    /// <summary>
    /// The new game begins looking the way the editor's camera looks (<paramref name="forward"/>, its height does not
    /// matter): the character faces it with its back to the camera, as when it walks away from the player.
    /// FUN_100126050 turns the character by DAT_100314310 degrees — front (sin, 0, cos) — and FUN_100123700 puts the camera
    /// at DAT_1002b75f0 from it; both are read there only (xrefs) [seen in the game, 2026-12-23: front (0.50, 0, −0.87) at
    /// 150°, the camera looks along (−0.42, −0.91) from (600, 1300)]. A camera looking straight down gives the
    /// game's own direction of the view.
    /// </summary>
    public static List<ExePatch> Facing(Vector3 forward)
    {
        var f = new Vector2(forward.X, forward.Z);
        float back = MathF.Sqrt(GameCameraX * GameCameraX + GameCameraZ * GameCameraZ);
        if (!float.IsFinite(f.X) || !float.IsFinite(f.Y) || f.Length() < 0.05f)
            f = new Vector2(-GameCameraX, -GameCameraZ);
        f = Vector2.Normalize(f);
        return
        [
            Float("S8", Angle, GameAngle, MathF.Atan2(f.X, f.Y) * 180f / MathF.PI, "start angle"),
            Float("S9", CameraX, GameCameraX, -f.X * back, "start camera x"),
            Float("SA", CameraZ, GameCameraZ, -f.Y * back, "start camera z"),
        ];
    }

    private static ExePatch Float(string id, long offset, float original, float value, string what)
    {
        var a = new byte[4];
        var b = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(a, original);
        BinaryPrimitives.WriteSingleLittleEndian(b, value);
        return new ExePatch(id, offset, $"{what} {original:0.###} -> {value:0.###}", a, b);
    }

    /// <summary>Whether a level has objects of the start torch's model (then the start torch must be left out).</summary>
    public static bool HasStartTorchModel(IEnumerable<LevelObject> objects) =>
        objects.Any(o => string.Equals(Path.GetFileNameWithoutExtension(o.Model ?? ""), "TorchA02", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A level (its bytes as they are now) put in place of <c>exanima01</c> for a start in it: the level file and its
    /// terrain (<c>&lt;level&gt;.rft</c> as <c>exanima01.rft</c>; without one the copy's <c>exanima01.rft</c> is removed).
    /// </summary>
    /// <summary>The game's arena: sand between walls and nobody in it; where one stands in it, looking along it (0.9.68).</summary>
    public static readonly AssetPath Arena = new("Resource.rpk", "arena.rfc");
    public static readonly Vector3 ArenaFeet = new(0, 20, 500);
    public static readonly Vector3 ArenaFront = new(0, 0, -1);

    public static List<BuiltLevel> InPlaceOfFirst(GameData game, AssetPath level, byte[] data, string from)
    {
        var list = new List<BuiltLevel>();
        var terrain = new AssetPath(level.Package, Path.ChangeExtension(level.Entry, ".rft"));
        bool own = !StoryStart.Level.Equals(level) && game.FindEntry(terrain) != null;
        list.Add(new BuiltLevel(from, StoryStart.Level, data, 0)
        {
            Title = $"{Path.GetFileNameWithoutExtension(level.Entry)} на месте первого уровня",
            From = level,
            RemoveEntries = own || StoryStart.Level.Equals(level) ? [] : [StoryStart.Terrain.Entry],
        });
        if (own)
            list.Add(new BuiltLevel(from, StoryStart.Terrain, game.Read(terrain), 0) { Title = "его рельеф" });
        return list;
    }
}
