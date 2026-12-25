using System.Buffers.Binary;
using System.Text.Json.Serialization;
using Eck.Core.Diagnostics;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Physics;

/// <summary>
/// The numbers of the game's whole physics (spec §10.1, 0.9.49) in the test copy's Exanima.exe (<c>physics/world.json</c>;
/// build V 0.9.5.2g only; a mod cannot carry them). Every body — things and people — is four particles moved by what is
/// left of their last step and by the gravity (FUN_100088d30) [VERIFIED: code; research/evidence/physics_report.md §9]:
/// <list type="bullet">
/// <item>0x1002ae690: the medium of the world, read once when it is made (FUN_1000832b0 → FUN_10007eb00): how much of the speed is
/// left after a second — 0.426 over 40 cm/s, 0.25 from 20 to 40, 0.05 below, so that things come to rest — and the gravity,
/// (0, −980.665, 0) cm/s²;</item>
/// <item>0x1002ae790: 0.75, the grip every new body gets (+0x40c). Against the level half of it counts, between two things the
/// product of theirs, and the flatter the floor, the more (FUN_100084bd0, FUN_100083f90). Feet and things in a hand have
/// numbers of their own.</item>
/// </list>
/// There is no bounce in it: a contact only pushes the body out. Null — the game's value.
/// </summary>
public sealed class WorldPhysics
{
    public const int CurrentFormat = 1;
    public const string File = "physics/world.json";

    public int Format { get; set; } = CurrentFormat;

    /// <summary>Gravity, metres a second squared (game: 9.81).</summary>
    public float? Gravity { get; set; }

    /// <summary>How much of a moving thing's speed the air takes in a second, % (game: 57.4).</summary>
    public float? Resistance { get; set; }

    /// <summary>The grip of things on the floor and on each other (game: 0.75).</summary>
    public float? Friction { get; set; }

    public const float MinGravity = 0, MaxGravity = 100, MinResistance = 0, MaxResistance = 99.9f, MinFriction = 0, MaxFriction = 10;

    /// <summary>The game's numbers.</summary>
    public static readonly (float Gravity, float Resistance, float Friction) Game = (9.80665f, 57.4f, 0.75f);

    private const float Fast = 0.426f, Middle = 0.25f, Slow = 0.05f, GravityCm = -980.665f;

    [JsonIgnore]
    public bool IsEmpty => Gravity == null && Resistance == null && Friction == null;

    public WorldPhysics Clone() => (WorldPhysics)MemberwiseClone();

    /// <summary>Drops values equal to the game's and checks the ranges (throws ArgumentOutOfRangeException).</summary>
    public void Normalize()
    {
        Gravity = Check(Gravity, MinGravity, MaxGravity, Game.Gravity, 0.006f, "Тяжесть, м/с²");
        Resistance = Check(Resistance, MinResistance, MaxResistance, Game.Resistance, 0.05f, "Сопротивление, %");
        Friction = Check(Friction, MinFriction, MaxFriction, Game.Friction, 0.0005f, "Трение");
    }

    private static float? Check(float? v, float min, float max, float game, float same, string what)
    {
        if (v is not { } x)
            return null;
        if (float.IsNaN(x) || x < min || x > max)
            throw new ArgumentOutOfRangeException(null, $"{what}: {x:0.###} вне {min:0.###}…{max:0.###}");
        return MathF.Abs(x - game) < same ? null : x;
    }

    public static WorldPhysics Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new WorldPhysics();
        var s = EckJson.Load<WorldPhysics>(path);
        if (s.Format > CurrentFormat)
            throw new InvalidDataException($"{File}: формат {s.Format} новее, чем знает комплект ({CurrentFormat})");
        return s;
    }

    /// <summary>Writes the numbers (the old file goes to backups); the game's values everywhere remove the file.</summary>
    public static void Save(EckProject project, WorldPhysics s)
    {
        s.Normalize();
        var path = project.ScenePath(File);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        if (s.IsEmpty)
        {
            if (System.IO.File.Exists(path))
            {
                EckJson.Save(path, s, project.BackupDirectory);
                System.IO.File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, s, project.BackupDirectory);
        Log.Info("physics", $"Физика мира сохранена в проект «{project.Name}»: {Describe(s)}");
        project.Note($"Физика мира: {Describe(s)}");
    }

    public static string Describe(WorldPhysics s)
    {
        var parts = new List<string>();
        if (s.Gravity is { } g)
            parts.Add($"тяжесть {g:0.##} м/с²");
        if (s.Resistance is { } r)
            parts.Add($"сопротивление {r:0.#} %");
        if (s.Friction is { } f)
            parts.Add($"трение {f:0.###}");
        return parts.Count == 0 ? "как в игре" : string.Join(", ", parts);
    }

    /// <summary>
    /// What is left of the speed after a second at the three speeds, for a resistance: the slower ones change in step, so that
    /// things still come to rest (1 − r = 0.426ᵏ → 0.25ᵏ, 0.05ᵏ).
    /// </summary>
    public static (float Fast, float Middle, float Slow) Left(float resistance)
    {
        double left = Math.Max(1 - resistance / 100, 0.001), k = Math.Log(left) / Math.Log(Fast);
        return ((float)left, (float)Math.Pow(Middle, k), (float)Math.Pow(Slow, k));
    }

    /// <summary>
    /// How fast a thing on a flat floor has to move to slide, m/s (game: 0.51): a slower sideways step is taken away whole, of a
    /// faster one hardly anything (FUN_100084bd0: the step squared against half the grip, in centimetres; 83 steps a second).
    /// </summary>
    public static float SlidesOver(float friction) => MathF.Sqrt(friction / 2) * (1000f / 12) / 100;

    // file offsets in Exanima.exe 0.9.5.2g
    private const long MediumAt = 0x2acc90, GravityAt = 0x2acca0, FrictionAt = 0x2acd90;

    /// <summary>The exe changes for a test copy (empty — the game's numbers).</summary>
    public List<ExePatch> Patches()
    {
        Normalize();
        var list = new List<ExePatch>();
        if (Resistance is { } r)
        {
            var (fast, middle, slow) = Left(r);
            list.Add(new ExePatch("PH-resistance", MediumAt, $"air resistance: {Fast} of the speed left after a second -> {fast:0.###}", F32(Fast, Middle, Slow), F32(fast, middle, slow)));
        }
        if (Gravity is { } g)
            list.Add(new ExePatch("PH-gravity", GravityAt, $"gravity {-GravityCm} -> {g * 100:0.#} cm/s2", F32(GravityCm), F32(-g * 100)));
        if (Friction is { } f)
            list.Add(new ExePatch("PH-friction", FrictionAt, $"grip of things {Game.Friction} -> {f:0.###}", F32(Game.Friction), F32(f)));
        return list;
    }

    /// <summary>The project's changes (empty when none or the file does not read — then <paramref name="problems"/> says why).</summary>
    public static List<ExePatch> Build(EckProject project, List<string>? problems = null)
    {
        try
        {
            return Load(project).Patches();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            problems?.Add($"{File}: {ex.Message}");
            return [];
        }
    }

    private static byte[] F32(params float[] values)
    {
        var b = new byte[4 * values.Length];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(4 * i), values[i]);
        return b;
    }
}
