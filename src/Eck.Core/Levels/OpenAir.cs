using System.Numerics;

namespace Eck.Core.Levels;

/// <summary>
/// The haze of the open air, the sky and the look into the water (0.9.78), for the views that look along the ground: the free camera of the editor shows them by the same words and the same numbers as the module does in
/// the game in the views from behind and out of the eyes (<c>eck_air.c</c>, <c>eck_deep.c</c>). The game's own camera looks down from above and keeps the fog the game has.
/// </summary>
public readonly record struct OpenAir(Vector4 Eye, Vector4 Sun, Vector4 Away, Vector4 Towards, Vector4 Shine, Vector4 Ends, Vector4 Light, Vector4 Above, Vector4 More)
{
    /// <summary>So high the haze is thinner by e, cm.</summary>
    public const float Thick = 2400;
    /// <summary>Round the eye there is none, cm.</summary>
    public const float Clear = 900;
    /// <summary>−ln of what is left of a thing at the number the weather gives («Туман, м»).</summary>
    public const float LeftAtItsEnd = 3.7f;
    /// <summary>How light it is against the colour of the sky's edge.</summary>
    public const float AsLight = 0.80f;
    /// <summary>There is no sea.</summary>
    public const float NoSea = -1e9f;
    /// <summary>So near the edge of the ground a wave may let one see past its last cell, cm.</summary>
    public const float Rim = 600;

    /// <summary>The names the shaders know the numbers by, in their order.</summary>
    public const string Names = "eckEye, eckSun, eckAway, eckTowards, eckShine, eckEnds, eckLight, eckAbove, eckMore";

    /// <summary>What <c>Air.glsl</c>, <c>Sky.glsl</c> and <c>Deep.glsl</c> say.</summary>
    public static string HazeText { get; } = Text("Air.glsl");
    public static string SkyText { get; } = Text("Sky.glsl");
    public static string DeepText { get; } = Text("Deep.glsl");

    private static string Text(string name) => System.Text.Encoding.UTF8.GetString(WaterMap.Resource(name)).Replace("\r\n", "\n");

    /// <summary>As <c>Reckon</c> of eck_air.c.</summary>
    /// <param name="sky">The light of the sky.</param>
    /// <param name="weather">What it is made of.</param>
    /// <param name="eye">Where the camera stands.</param>
    /// <param name="on">The haze is laid over what is seen: false — only the water asks what the sky over it is like.</param>
    /// <param name="sea">How high the sheet of the sea lies, or <see cref="NoSea"/>.</param>
    /// <param name="far">How far one sees, cm.</param>
    /// <param name="seconds">A clock.</param>
    /// <param name="land">How far the ground of the level goes from its middle, across and behind, cm; 0 — it has none, or it is not shown.</param>
    public static OpenAir Of(SkyLight sky, LevelSky weather, Vector3 eye, bool on, float sea, float far, double seconds, Vector2 land = default)
    {
        float night = weather.IsNight ? 1 : 0, clouds = Math.Clamp(weather.Clouds, 0, 1);
        var shine = sky.Sun / (1 + (sky.Sun.X + sky.Sun.Y + sky.Sun.Z) * 0.4f) * ((1 - 0.75f * clouds) * (night > 0.5f ? 0.03f : 0.13f));
        // (in the game the last of a thing goes where the module ends its far copies; here everything is drawn as far as it can be seen)
        return new OpenAir(new Vector4(eye, on ? 1 : 0), new Vector4(sky.Direction, sea), new Vector4(sky.FogAway * AsLight, LeftAtItsEnd / MathF.Max(1500, far)), new Vector4(sky.FogTowards * AsLight, 1 / Thick),
            new Vector4(shine, sea > -1e8f ? sea : 0), new Vector4(MathF.Min(Clear, far * 0.1f), 1e8f, 2e8f, (float)(seconds % 100000)), new Vector4(sky.Sun, night), new Vector4(sky.Above + sky.Base * 0.15f, clouds),
            new Vector4(weather.Wind, 1, MathF.Max(land.X - Rim, 0), MathF.Max(land.Y - Rim, 0)));
    }

    /// <summary>How much of a thing at a place is left (<c>eckLeft</c>).</summary>
    public float Left(Vector3 at)
    {
        var eye = new Vector3(Eye.X, Eye.Y, Eye.Z);
        float c = (at.Y - eye.Y) * Towards.W, mean = MathF.Exp(-MathF.Max((eye.Y - Shine.W) * Towards.W, -0.5f)) * (MathF.Abs(c) < 0.01f ? 1 - 0.5f * c : (1 - MathF.Exp(-c)) / c);
        return MathF.Exp(-MathF.Max(Vector3.Distance(at, eye) - Ends.X, 0) * Away.W * mean);
    }

    /// <summary>So far off a thing on the ground is gone in the haze, cm: from high above one sees much farther than along the ground.</summary>
    public float Gone(float height)
    {
        float up = MathF.Max(height, 0) / Thick;
        return Ends.X + 4.6f / Away.W * (up < 0.05f ? 1 : up / (1 - MathF.Exp(-up)));
    }
}
