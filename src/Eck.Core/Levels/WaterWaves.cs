using System.Numerics;

namespace Eck.Core.Levels;

/// <summary>
/// The small waves of the kit's water (0.9.74, the user's point 68: «Волны имею ввиду нормал карту, выглядит не очень»). A piece of water that meets itself at its edges is reckoned anew for every moment as the
/// sum of many waves, each as fast as a wave of its length goes, with crests sharper than hollows (<c>WaterWaves.glsl</c>); <c>Water.glsl</c> lays it over the water as what is called a normal map. This is the
/// table of those waves: the view of the editor and the module in the game (eck_water_draw.c) draw by the same one.
/// </summary>
public static class WaterWaves
{
    /// <summary>So many waves are in a set (as in <c>WaterWaves.glsl</c>).</summary>
    public const int Count = 36;
    /// <summary>Texels along a side of a picture.</summary>
    public const int Side = 256;
    /// <summary>Centimetres the picture of the ripples covers, and that of the long waves of a sea (as in <c>Water.glsl</c>).</summary>
    public const float Ripples = 640, Swell = 3200;

    /// <summary>One wave: how many of it lie along X and along Z of the picture, how much it leans (all of a set together lean by 1 along either way on the average), where it begins, radians.</summary>
    public readonly record struct Wave(int X, int Z, float Lean, float Start);

    private static IReadOnlyList<Wave>? _sea, _pool, _swell;

    /// <summary>What the wind draws on a sea: the longer they are, the more they go one way.</summary>
    public static IReadOnlyList<Wave> Sea => _sea ??= Make(1, Ripples, 9, 180, 48, 0.62f, 0.75f, 2.1f);
    /// <summary>What there is on a pool: it comes back from every side.</summary>
    public static IReadOnlyList<Wave> Pool => _pool ??= Make(2, Ripples, 9, 150, 42, 0.58f, MathF.PI, MathF.PI);
    /// <summary>Under them, far out on a sea.</summary>
    public static IReadOnlyList<Wave> Long => _swell ??= Make(3, Swell, 110, 1100, 420, 0.7f, 0.45f, 1.1f);

    /// <param name="size">Centimetres the picture covers.</param>
    /// <param name="least">The shortest and the longest wave, cm; <paramref name="most"/>: the one that leans the water most; <paramref name="wide"/> — how much less those far from it do.</param>
    /// <param name="spreadLong">How far from the wind's way the longest go, radians, and the shortest.</param>
    private static List<Wave> Make(uint seed, float size, float least, float longest, float most, float wide, float spreadLong, float spreadShort)
    {
        uint dice = seed * 2654435761u + 12345;
        float Dice()
        {
            dice ^= dice << 13;
            dice ^= dice >> 17;
            dice ^= dice << 5;
            return (dice >> 8) / 16777216f;
        }
        var waves = new List<Wave>();
        var taken = new HashSet<(int, int)>();
        for (int i = 0, tries = 0; waves.Count < Count && tries < 4000; tries++)
        {
            // evenly by the logarithm of their lengths; each way once
            float u = (i + Dice()) / Count, length = longest * MathF.Pow(least / longest, u), spread = spreadLong + (spreadShort - spreadLong) * u;
            float turn = 0.62f + (spread >= MathF.PI ? 2 * MathF.PI * Dice() : spread * (Dice() + Dice() - 1));
            int x = (int)MathF.Round(size / length * MathF.Cos(turn)), z = (int)MathF.Round(size / length * MathF.Sin(turn));
            if (x == 0 && z == 0 || !taken.Add((x, z)))
                continue;
            float off = MathF.Log(length / most) / wide;
            waves.Add(new Wave(x, z, MathF.Exp(-off * off / 2) * (0.75f + 0.5f * Dice()), 2 * MathF.PI * Dice()));
            i++;
        }
        // together: 1 on the average along either way
        float all = MathF.Sqrt(waves.Sum(w => w.Lean * w.Lean) / 4);
        return waves.ConvertAll(w => w with { Lean = w.Lean / all });
    }

    /// <summary>
    /// A set as the shader takes it at a moment: how many radians a centimetre along X and along Z is worth, where in the wave the corner of the picture is, how much it leans. A wave of water on which weight and the
    /// skin of the water work goes by √(g·k + σ·k³).
    /// </summary>
    public static float[] At(IReadOnlyList<Wave> set, float size, double seconds)
    {
        var o = new float[Count * 4];
        for (int i = 0; i < Count; i++)
        {
            var w = i < set.Count ? set[i] : new Wave(1, 0, 0, 0);
            double kx = 2 * Math.PI * w.X / size, kz = 2 * Math.PI * w.Z / size, k = Math.Sqrt(kx * kx + kz * kz);
            (o[i * 4], o[i * 4 + 1], o[i * 4 + 2], o[i * 4 + 3]) = ((float)kx, (float)kz, (float)((w.Start - seconds * Math.Sqrt(981 * k + 74 * k * k * k)) % (2 * Math.PI)), w.Lean);
        }
        return o;
    }

    private static string? _text;

    /// <summary>The words of the shader that draws the pictures.</summary>
    public static string Text => _text ??= System.Text.Encoding.UTF8.GetString(WaterMap.Resource("WaterWaves.glsl")).Replace("\r\n", "\n");
}
