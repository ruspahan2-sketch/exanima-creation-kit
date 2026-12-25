namespace Eck.Core.Assets;

/// <summary>
/// How the game sounds, by its own code (0.9.61; V 0.9.5.2g, the numbers read from the exe): fires by their size (FUN_1000f2a70 and the four kinds of
/// flames in the data), a blow by its speed and the weight of what struck (FUN_10008afe0).
/// </summary>
public static class GameSounds
{
    public const string Package = "Sound.rpk";

    /// <summary>One of the sounds of a fire: the entry of Sound.rpk, how loud.</summary>
    public readonly record struct FireSound(string Entry, float Gain);

    /// <summary>
    /// What a fire of this size (<c>_Fire</c> node; a torch 0.2, a brazier to 0.5, a pyre over 1) sounds like. The game has one sound for each kind: a small flame
    /// roars softly (<c>fires02</c>, 0.03 of its loudness while it stands still), a middling one crackles (<c>fires01</c>, 0.5), a larger one roars (<c>fires02</c>, 0.1), a
    /// pyre has its own (<c>firel01</c>, 0.6). Under the steps and the music of the game that is enough; in the quiet editor a torch would hardly be made out, so
    /// here all are louder and crackle.
    /// </summary>
    public static IReadOnlyList<FireSound> Fire(float size) => size switch
    {
        > 1 => [new("firel01", 0.45f)],
        >= 0.5f => [new("fires02", 0.22f), new("fires01", 1.2f)],
        > 0.35f => [new("fires01", 1.6f), new("fires02", 0.14f)],
        _ => [new("fires01", 1.4f), new("fires02", 0.11f)],
    };

    /// <summary>
    /// How loud and how high a blow sounds. <paramref name="speed"/> — how fast the thing went against what it struck, centimetres a second;
    /// <paramref name="mass"/> — kilograms: a heavy thing sounds low.
    /// </summary>
    public static (float Gain, float Pitch) Blow(float speed, float mass)
    {
        // the game's own k grows evenly to 1; its unit of speed is a step of the world — here it is as loud as can be at a fall from a metre
        float k = MathF.Pow(Math.Clamp(speed / 450f, 0, 1), 1.25f);
        float gain = k * 1.5f, pitch = k * 0.6f + 0.7f, light = 1 / Math.Max(mass, 0.01f);
        return light >= 0.1f ? (gain, pitch * (Math.Min(light, 5) * 0.02f + 0.9f)) : (gain * (light * 8f + 0.2f), pitch * (light * 7f + 0.3f));
    }

    /// <summary>How long a thing keeps still after a blow, seconds, unless a much stronger one comes: the louder the shorter (the game: 220 − 170·k and up to 100 ms more by chance).</summary>
    public static float Rest(float speed) => 0.22f - 0.17f * Math.Clamp(speed / 450f, 0, 1);

    /// <summary>Slower than this it only leans on what is under it, centimetres a second.</summary>
    public const float Softest = 22f;
}
