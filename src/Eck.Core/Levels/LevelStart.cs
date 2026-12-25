using System.Numerics;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>A place to stand: the feet and which way the front looks (radians, the front is (sin, 0, cos), as the game's records have it).</summary>
public sealed record StandPlace(Vector3 Feet, float Yaw)
{
    public Vector3 Front => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
}

/// <summary>
/// Where the player's character stands when the game begins in a level (0.9.50). It is no record of the level's file — the
/// game has the place in its code (<see cref="Playtest.StartPoint"/>) or takes it from the trigger one arrives by — but the
/// user moves and turns it as any other thing of the scene (<see cref="LevelDocument.Start"/>), and the test copy begins there.
/// The project keeps it beside the levels (<see cref="LevelStarts"/>).
/// </summary>
public sealed class LevelStart(Vector3 feet, float yaw, StandPlace? kept = null)
{
    /// <summary>Where the game itself puts the character.</summary>
    public StandPlace Game { get; } = new(feet, yaw);
    /// <summary>Where it stands now.</summary>
    public StandPlace Now { get; private set; } = kept ?? new StandPlace(feet, yaw);

    public Vector3 Feet => Now.Feet;
    public float Yaw => Now.Yaw;
    /// <summary>Not where the game puts it.</summary>
    public bool Moved => Now != Game;
    public Matrix4x4 Matrix => Matrix4x4.CreateRotationY(Yaw) * Matrix4x4.CreateTranslation(Feet);

    public void Put(StandPlace to) => Now = to;

    /// <summary>Takes the place and the turn about the vertical of a matrix (a tilt is not kept: it stands).</summary>
    public void SetPlace(Matrix4x4 m) => Now = PlaceOf(m);

    /// <summary>The place a matrix stands for; the same turn as now stays to the bit.</summary>
    public StandPlace PlaceOf(Matrix4x4 m)
    {
        float yaw = MathF.Atan2(m.M31, m.M33);
        float off = MathF.IEEERemainder(yaw - Yaw, MathF.Tau);
        return new StandPlace(m.Translation, MathF.Abs(off) > 1e-6f ? yaw : Yaw);
    }
}

/// <summary>
/// The places of the character a project keeps (<c>levels/starts.json</c>): only the levels where the user moved it. Written at
/// once, as the project's items are.
/// </summary>
public static class LevelStarts
{
    public const string RelativePath = "levels/starts.json";

    /// <summary>One level's place: centimetres and degrees.</summary>
    public sealed class Entry
    {
        public string Level { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        /// <summary>Which way it looks, degrees: 0 — along +Z, 90 — along +X.</summary>
        public float Turn { get; set; }
    }

    public static StandPlace? Find(EckProject? project, AssetPath level) =>
        project != null && Load(project).FirstOrDefault(e => Same(e, level)) is { } e && float.IsFinite(e.X + e.Y + e.Z + e.Turn)
            ? new StandPlace(new Vector3(e.X, e.Y, e.Z), e.Turn * MathF.PI / 180f) : null;

    /// <summary>Keeps a level's place; null — forgets it (the character is where the game puts it).</summary>
    public static void Keep(EckProject project, AssetPath level, StandPlace? place)
    {
        var all = Load(project);
        int before = all.Count;
        all.RemoveAll(e => Same(e, level));
        if (place == null && all.Count == before)
            return;
        if (place != null)
            all.Add(new Entry { Level = level.ToString(), X = Round(place.Feet.X), Y = Round(place.Feet.Y), Z = Round(place.Feet.Z), Turn = Round(place.Yaw * 180f / MathF.PI) });
        var path = project.ScenePath(RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EckJson.Save(path, all, project.BackupDirectory);
        static float Round(float v) => MathF.Round(v, 3);
    }

    private static bool Same(Entry e, AssetPath level) => string.Equals(e.Level, level.ToString(), StringComparison.OrdinalIgnoreCase);

    private static List<Entry> Load(EckProject project)
    {
        var path = project.ScenePath(RelativePath);
        if (!File.Exists(path))
            return [];
        try
        {
            return EckJson.Load<List<Entry>>(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Log.Warn("level", $"Места персонажа ({RelativePath}) не прочитаны: {ex.Message}");
            return [];
        }
    }
}
