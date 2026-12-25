using System.Numerics;

namespace Eck.Core.Models;

/// <summary>
/// The game's colour conversion (exe FUN_100269c30): the exact piecewise sRGB curve, not a power of 2.2. Light and
/// material colours are converted with it on load (work/research/r4/REPORT.md §3.5).
/// </summary>
public static class Srgb
{
    public static float ToLinear(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    public static Vector3 ToLinear(Vector3 c) => new(ToLinear(c.X), ToLinear(c.Y), ToLinear(c.Z));

    public static float FromLinear(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }
}
