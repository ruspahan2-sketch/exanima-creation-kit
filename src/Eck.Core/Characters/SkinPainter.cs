using System.Numerics;
using Eck.Core.Assets;

namespace Eck.Core.Characters;

/// <summary>An RGBA8 picture (rows in the order the texture stores them) with wrapped bilinear sampling.</summary>
public sealed class SkinImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public SkinImage(int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4)
            throw new ArgumentException("Размер картинки не сходится с данными");
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    /// <summary>Colour 0…1 at texture coordinates (u, v), wrapped as GL_REPEAT, bilinear.</summary>
    public Vector3 Sample(float u, float v)
    {
        float x = u * Width - 0.5f, y = v * Height - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        var a = Texel(x0, y0);
        var b = Texel(x0 + 1, y0);
        var c = Texel(x0, y0 + 1);
        var d = Texel(x0 + 1, y0 + 1);
        return Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, d, fx), fy);
    }

    private Vector3 Texel(int x, int y)
    {
        x %= Width;
        if (x < 0) x += Width;
        y %= Height;
        if (y < 0) y += Height;
        int o = (y * Width + x) * 4;
        return new Vector3(Rgba[o], Rgba[o + 1], Rgba[o + 2]) * (1 / 255f);
    }

    /// <summary>Alpha 0…1 at (u, v), bilinear, wrapped like the colour.</summary>
    public float Alpha(float u, float v)
    {
        float x = u * Width - 0.5f, y = v * Height - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        float At(int px, int py) => Rgba[((py % Height + Height) % Height * Width + (px % Width + Width) % Width) * 4 + 3] / 255f;
        float top = At(x0, y0) + (At(x0 + 1, y0) - At(x0, y0)) * fx;
        float bottom = At(x0, y0 + 1) + (At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * fx;
        return top + (bottom - top) * fy;
    }
}

/// <summary>A beard to paint: its picture sharp and its mip level 3 (the game's shader reads both), and its colour.</summary>
public sealed record BeardPaint(SkinImage Sharp, SkinImage Soft, Vector3 Colour)
{
    public static BeardPaint Load(GameData game, int beard, Vector3 colour)
    {
        var t = game.ReadTexture(HairLook.BeardPicture(beard));
        SkinImage Level(int level)
        {
            level = Math.Min(level, t.MipCount - 1);
            var (_, _, w, h) = t.Level(level);
            return new SkinImage(w, h, t.DecodeRgba(level));
        }
        return new BeardPaint(Level(0), Level(3), colour);
    }
}

/// <summary>The game's pictures the skin is painted from (Resource.rpk).</summary>
public sealed record SkinSources(SkinImage Diffuse, SkinImage? Seams, SkinImage? DecayNoise, SkinImage? Ancient,
    SkinImage? DeadSkin, SkinImage? Flesh)
{
    public bool CanRot => Seams != null && DecayNoise != null && Ancient != null && DeadSkin != null && Flesh != null;

    public static readonly AssetPath MaleDiffuse = new("Resource.rpk", "humandifm.rfi");
    public static readonly AssetPath FemaleDiffuse = new("Resource.rpk", "humandiff.rfi");

    /// <summary>
    /// The pictures at most <paramref name="size"/> wide (the smallest stored mip level that is not smaller). The rot
    /// set is the one FUN_100208140 loads: humanseams, humandcmpw, ancientdifm, skindecomp, humandcmpf.
    /// <paramref name="body"/> — whose skin (<see cref="RaceInfo.Body"/>): the pictures are named after it.
    /// </summary>
    public static SkinSources Load(GameData game, bool female, int size = 512, bool rot = true, string body = "human")
    {
        SkinImage Read(string name)
        {
            var t = game.ReadTexture(new AssetPath("Resource.rpk", name));
            int level = 0;
            while (level + 1 < t.MipCount && Math.Max(t.Width >> (level + 1), t.Height >> (level + 1)) >= size)
                level++;
            var (_, _, w, h) = t.Level(level);
            return new SkinImage(w, h, t.DecodeRgba(level));
        }

        var diffuse = Read(body.ToLowerInvariant() + (female ? "diff.rfi" : "difm.rfi"));
        if (!rot)
            return new SkinSources(diffuse, null, null, null, null, null);
        return new SkinSources(diffuse, Read("humanseams.rfi"), Read("humandcmpw.rfi"), Read("ancientdifm.rfi"),
            Read("skindecomp.rfi"), Read("humandcmpf.rfi"));
    }
}

/// <summary>
/// Paints a character's skin texture the way the game's TCharDecomp2 / chargen pass does (shaders chargen_d,
/// the exe's decomposition mask and chardecomp_d of textures.flb; texture units by FUN_100208140 / FUN_1002084f0)
/// [VERIFIED: shader text + code; the result is the editor's CPU copy of that pass]:
/// <list type="bullet">
/// <item>Decomp ≤ 0: colour = diffuse × SknCol;</item>
/// <item>otherwise: mask = smooth²(seams × noise(uv + UVOfs) × Decomp); the skin goes grey and blotchy (skindecomp,
/// ancientdifm) with Decomp, and under the mask the flesh picture humandcmpf shows through.</item>
/// </list>
/// Only the colour texture is painted; the normal and gloss maps stay the base ones [editor simplification].
/// </summary>
public static class SkinPainter
{
    public static byte[] Paint(SkinSources src, Vector3 sknCol, float decomp, Vector2 uvOfs, int width, int height)
    {
        var o = new byte[width * height * 4];
        bool rot = decomp > 0 && src.CanRot;
        Parallel.For(0, height, y =>
        {
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                var c = rot ? Rotten(src, u, v, sknCol, decomp, uvOfs) : src.Diffuse.Sample(u, v) * sknCol;
                int p = (y * width + x) * 4;
                o[p] = Byte(c.X);
                o[p + 1] = Byte(c.Y);
                o[p + 2] = Byte(c.Z);
                o[p + 3] = 255;
            }
        });
        return o;
    }

    /// <summary>
    /// The beard over the painted skin, as the game draws it (FUN_100208940, the exe's shader at 0x1003375c0): into the
    /// first quarter of the picture both ways, the chin of the body's texture [VERIFIED: code and shader text].
    /// </summary>
    public static void Beard(byte[] skin, int width, int height, BeardPaint beard)
    {
        int w = width / 4, h = height / 4;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                float a = beard.Sharp.Alpha(u, v);
                a *= a;
                float cover = Math.Min(a * 1.5f, 1f);
                if (cover <= 0)
                    continue;
                float c = beard.Soft.Alpha(u, v);
                float b = 1f - c * 0.5f + a * 0.5f;
                b *= b;
                var colour = Vector3.Lerp(beard.Colour, new Vector3(0.1f), b * 0.4f) * (b * c * (1f + a * 0.3f));
                int p = (y * width + x) * 4;
                skin[p] = Byte(skin[p] / 255f * (1 - cover) + colour.X * cover);
                skin[p + 1] = Byte(skin[p + 1] / 255f * (1 - cover) + colour.Y * cover);
                skin[p + 2] = Byte(skin[p + 2] / 255f * (1 - cover) + colour.Z * cover);
            }
        }
    }

    /// <summary>The exe's mask shader: a = seams × noise(uv + UVOfs) × Decomp, smoothstep twice.</summary>
    public static float Mask(float seams, float noise, float decomp)
    {
        float a = Math.Clamp(seams * noise * decomp, 0, 1);
        a = a * a * (3 - 2 * a);
        return a * a * (3 - 2 * a);
    }

    private static Vector3 Rotten(SkinSources s, float u, float v, Vector3 skn, float decomp, Vector2 ofs)
    {
        float ou = u + ofs.X, ov = v + ofs.Y;
        // chardecomp_d, line by line
        var i0 = s.Diffuse.Sample(u, v);
        float d = 0.4f + decomp * 0.1f;
        var c = Vector3.Lerp(skn, new Vector3(0.5f), d);
        i0 *= c;
        var i1 = s.DeadSkin!.Sample(ou, ov);
        c = i0 * i1 * (2f + decomp * 0.4f);
        c *= new Vector3(0.85f, 1f, 1f);
        c.Z = c.Z * 0.75f + MathF.Sqrt(MathF.Max(c.Z, 0)) * 0.25f;
        i1 = s.Ancient!.Sample(u, v);
        c = Vector3.Lerp(c, new Vector3(c.Y * c.Y) * 2f, 0.3f * decomp);
        d = decomp * 0.25f;
        i1 = i1 * d * 2f + new Vector3(1 - d);
        c *= i1;
        float w = MathF.Sqrt(Mask(s.Seams!.Sample(u, v).X, s.DecayNoise!.Sample(ou, ov).X, decomp));
        i1 = s.Flesh!.Sample(u, v);
        float a = 1f + (w - 1f) * 0.5f;
        i1 = Vector3.One - (Vector3.One - i1) / a;
        d = MathF.Min(decomp, 1.1f);
        a = d * d;
        a = a * d * (2f - a);
        i1.X *= 1f - a * 0.1f;
        d = MathF.Min(decomp * 0.75f, 1.2f);
        d = d * d * (3f - d * d) * 0.35f;
        i1 = Vector3.Lerp(i1, i1 * i1.X * 3f, d);
        i1.X -= d * 0.04f;
        i1.Z -= d * 0.04f;
        i1 = Vector3.Max(i1, Vector3.Zero);
        i1 *= 1f - d * d * 0.5f;
        return Vector3.Lerp(c, i1, w);
    }

    private static byte Byte(float c) => (byte)Math.Clamp((int)MathF.Round(c * 255f), 0, 255);
}
