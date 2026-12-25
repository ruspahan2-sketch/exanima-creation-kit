using Eck.Core.Assets;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels;

/// <summary>
/// What the pictures of the materials add to the ground itself (0.9.70): the game bakes a picture of heights for every block (terrain_hgt of its textures.flb, FUN_1001b0db0) and lifts the vertices by
/// it (FUN_1001ac2d0). Rock stands up to 80 cm over what the .rft says, and people walk on that, so whatever is drawn or put on the ground has to know it.
/// </summary>
public sealed class GroundRelief
{
    /// <summary>A picture of heights as wide as a vertex sees it: two neighbouring stored levels and how near the second.</summary>
    private sealed record Picture(byte[] Near, int NearW, int NearH, byte[] Far, int FarW, int FarH, float Part);

    /// <summary>Height = Base + (picture − Zero) × Scale; without a picture — Base. 127 / 255 changes nothing.</summary>
    private readonly record struct Rise(float Base, float Zero, float Scale, float Tile, Picture? From);

    private readonly Rise[] _of;

    private GroundRelief(Rise[] of) => _of = of;

    /// <summary>Reads the pictures of a palette.</summary>
    public static GroundRelief Of(GameData game, FtbPalette palette)
    {
        var read = new Dictionary<(string, float), Picture?>();
        var of = new Rise[palette.Materials.Count];
        for (int m = 0; m < of.Length; m++)
        {
            var mat = palette.Materials[m];
            float tile = mat.Tile > 0 ? mat.Tile : 1;
            var key = (mat.Relief.ToLowerInvariant(), tile);
            if (!read.TryGetValue(key, out var picture))
                read[key] = picture = Read(game, mat.Relief, tile);
            of[m] = new Rise(mat.Rise.X, mat.Rise.Y, mat.Rise.Z, tile, picture);
        }
        return new GroundRelief(of);
    }

    private static Picture? Read(GameData game, string name, float tile)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        try
        {
            if (game.FindTextureFile(name) is not { } found || game.ReadTexture(found.Path) is not { } t)
                return null;
            // from a vertex to the next — a sixtieth of the twelve metres a picture of one repeat covers
            float level = Math.Clamp(LevelFor(t, tile), 0, t.MipCount - 1);
            int near = (int)level, far = Math.Min(near + 1, t.MipCount - 1);
            var ((a, aw, ah), (b, bw, bh)) = (Red(t, near), Red(t, far));
            return new Picture(a, aw, ah, b, bw, bh, level - near);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Which of the stored levels of a picture has a point to a vertex.</summary>
    internal static float LevelFor(RfiTexture t, float tile) => MathF.Log2(Math.Max(t.Width, t.Height) * tile / 60);

    internal static (byte[] Points, int W, int H) Red(RfiTexture t, int level)
    {
        var (_, _, w, h) = t.Level(level);
        var from = t.DecodeRgba(level);
        var to = new byte[w * h];
        for (int i = 0; i < to.Length; i++)
            to[i] = from[i * 4];
        return (to, w, h);
    }

    /// <summary>What is added to the height of a vertex, cm. <paramref name="shares"/> — how much of every material lies on it (<see cref="LevelTerrain.Mix"/>), <paramref name="ny"/> — how level it is.</summary>
    /// <param name="r">Row and column of the vertex in its block.</param>
    public float Lift(ReadOnlySpan<float> shares, float ny, int r, int c)
    {
        // the first of the palette always lies at the bottom, the others over it in turn, each with a half more than there is of it
        float rise = Of(0, r, c), sum = shares[0];
        for (int m = 1; m < _of.Length && m < shares.Length; m++)
        {
            if (shares[m] <= 0)
                continue;
            sum += shares[m];
            float hides = MathF.Min(shares[m] / sum * 1.5f, 1);
            rise = rise * (1 - hides) + Of(m, r, c) * hides;
        }
        // (the half of a step goes down: bare earth, 0.5, stays where it is)
        return (MathF.Ceiling(Math.Clamp(rise, 0, 1) * 255 - 0.5f) - 127) * 1.25f * (2 - ny);
    }

    private float Of(int m, int r, int c)
    {
        ref readonly var of = ref _of[m];
        if (of.From is not { } p)
            return of.Base;
        float u = (c + 0.5f) / 60 * of.Tile, v = -(r + 0.5f) / 60 * of.Tile;
        float at = At(p.Near, p.NearW, p.NearH, u, v);
        if (p.Part > 0)
            at += (At(p.Far, p.FarW, p.FarH, u, v) - at) * p.Part;
        return of.Base + (at / 255 - of.Zero) * of.Scale;
    }

    private static float At(byte[] of, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f, y = v * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        int l = Wrap(x0, w), n = Wrap(x0 + 1, w), t = Wrap(y0, h) * w, b = Wrap(y0 + 1, h) * w;
        return (of[t + l] * (1 - fx) + of[t + n] * fx) * (1 - fy) + (of[b + l] * (1 - fx) + of[b + n] * fx) * fy;
    }

    private static int Wrap(int i, int n) => (i % n + n) % n;
}
