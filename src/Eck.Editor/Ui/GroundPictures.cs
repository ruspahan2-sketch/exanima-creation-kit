using System.Numerics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Editor.Render;

namespace Eck.Editor.Ui;

/// <summary>Pictures of the paints of the ground for the brush (0.9.70): three metres of each, laid as the game lays it on level ground.</summary>
public static class GroundPictures
{
    private const int Side = 72, Finer = 3, Quads = 15, Corners = Quads + 1;
    /// <summary>Which piece of the noise the samples are cut from: one where stones and grass both show.</summary>
    private const int From = 40;
    private static readonly ConditionalWeakTable<GroundSet, Dictionary<string, Bitmap>> Known = [];

    public static Bitmap Of(GroundSet set, string paint)
    {
        var known = Known.GetOrCreateValue(set);
        if (known.TryGetValue(paint, out var ready))
            return ready;
        var bmp = new WriteableBitmap(new PixelSize(Side, Side), new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        var rgba = Draw(set, paint);
        using (var fb = bmp.Lock())
            for (int y = 0; y < Side; y++)
                System.Runtime.InteropServices.Marshal.Copy(rgba, y * Side * 4, fb.Address + y * fb.RowBytes, Side * 4);
        return known[paint] = bmp;
    }

    /// <summary>The picture as RGBA rows.</summary>
    internal static byte[] Draw(GroundSet set, string paint)
    {
        var palette = set.Palette;
        int count = Math.Min(palette.Materials.Count, GroundSet.Most);
        var corners = new float[Corners * Corners * count];
        var all = new float[palette.Materials.Count];
        for (int r = 0; r < Corners; r++)
            for (int c = 0; c < Corners; c++)
            {
                int noise = (r + From) * GroundNoise.Size + c + From;
                ReadOnlySpan<float> inputs = [0, 1, 0.5f, GroundNoise.First[noise] / 255f, GroundNoise.Second[noise] / 255f, 0.5f, GroundNoise.First[noise] / 255f, GroundNoise.Third[noise] / 255f, 0.5f];
                Array.Clear(all);
                palette.Spread(paint, inputs, 1, all);
                all.AsSpan(0, count).CopyTo(corners.AsSpan((r * Corners + c) * count));
            }
        var to = new byte[Side * Side * 4];
        // (a little brighter than a level under torches: it is a sample, not a view)
        static byte Byte(float v) => (byte)MathF.Round(Srgb.FromLinear(MathF.Min(1, v * 1.25f)) * 255);
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                var sum = Vector3.Zero;
                for (int j = 0; j < Finer * Finer; j++)
                    sum += At(set, corners, count, (x + (j % Finer + 0.5f) / Finer) / Side * Quads, (y + (j / Finer + 0.5f) / Finer) / Side * Quads);
                sum /= Finer * Finer;
                int o = (y * Side + x) * 4;
                (to[o], to[o + 1], to[o + 2], to[o + 3]) = (Byte(sum.X), Byte(sum.Y), Byte(sum.Z), 255);
            }
        return to;
    }

    /// <summary>The colour of a point, linear: the materials one over another, as the shader of the ground lays them.</summary>
    private static Vector3 At(GroundSet set, float[] corners, int count, float gx, float gz)
    {
        int c = (int)gx, r = (int)gz, i = r * Corners + c;
        float fx = gx - c, fz = gz - r, under = 0;
        var colour = Vector3.Zero;
        for (int m = 0; m < count; m++)
        {
            float Share(int corner) => corners[corner * count + m];
            float share = (Share(i) * (1 - fx) + Share(i + 1) * fx) * (1 - fz) + (Share(i + Corners) * (1 - fx) + Share(i + Corners + 1) * fx) * fz;
            if (share <= 0.002f)
                continue;
            bool first = under == 0;
            under += share;
            float over = first ? 1 : share / under;
            var (tint, edge, more) = (set.Tints[m], set.Edges[m], set.Mores[m]);
            int layer = (int)(more.W >= 100 ? more.W - 100 : more.W);
            var here = new Vector3(tint.X, tint.Y, tint.Z);
            float mask = 1;
            if (layer >= 0)
            {
                const int side = GroundSet.ColourSide;
                int px = (int)((gx + From) * RftFile.Spacing * tint.W * side) % side, py = side - 1 - (int)((gz + From) * RftFile.Spacing * tint.W * side) % side, o = (py * side + px) * 4;
                var p = set.Colours[layer];
                here *= new Vector3(Srgb.ToLinear(p[o] / 255f), Srgb.ToLinear(p[o + 1] / 255f), Srgb.ToLinear(p[o + 2] / 255f));
                mask = p[o + 3] / 255f;
            }
            if (!first && more.W >= 100)
            {
                float some = Math.Clamp((over * edge.Y - 1 + mask) * edge.X, 0, 1);
                colour = colour * Math.Clamp(1 - some * more.Z, 0, 1) + here * some;
            }
            else
                colour = Vector3.Lerp(colour, here, over);
        }
        return colour;
    }
}
