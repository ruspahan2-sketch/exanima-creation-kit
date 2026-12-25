using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Eck.Core.Formats.Rfi;

namespace Eck.Editor.View;

/// <summary>A picture in memory: RGBA rows from the top, as the screen and PNG files have them.</summary>
public sealed record Picture(int Width, int Height, byte[] Rgba)
{
    public Bitmap ToBitmap()
    {
        var handle = GCHandle.Alloc(Rgba, GCHandleType.Pinned);
        try
        {
            // the bitmap copies the pixels
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Unpremul, handle.AddrOfPinnedObject(),
                new PixelSize(Width, Height), new Vector(96, 96), Width * 4);
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>True when every pixel is (nearly) the same colour — an empty frame.</summary>
    public bool IsFlat(int tolerance = 6)
    {
        if (Rgba.Length < 4)
            return true;
        byte r = Rgba[0], g = Rgba[1], b = Rgba[2];
        for (int i = 4; i < Rgba.Length; i += 4)
        {
            if (Math.Abs(Rgba[i] - r) > tolerance || Math.Abs(Rgba[i + 1] - g) > tolerance || Math.Abs(Rgba[i + 2] - b) > tolerance)
                return false;
        }
        return true;
    }
}

/// <summary>How the browser shows a texture: which stored level, which channels.</summary>
public static class TexturePictures
{
    /// <summary>The first stored mip level whose larger side fits in <paramref name="maxSize"/> (the last one otherwise).</summary>
    public static int LevelFor(RfiTexture t, int maxSize)
    {
        int level = 0;
        while (level + 1 < t.MipCount && Math.Max(t.Width >> level, t.Height >> level) > maxSize)
            level++;
        return level;
    }

    /// <summary>
    /// A texture as a picture. Colour textures are shown opaque: the alpha of the game's colour maps often holds
    /// other data (the walls keep their gloss there). Opacity masks (A8) show their mask as grey;
    /// <paramref name="alphaOnly"/> shows any texture's alpha that way.
    /// </summary>
    public static Picture Decode(RfiTexture t, int maxSize, bool alphaOnly = false)
    {
        int level = LevelFor(t, maxSize);
        var (_, _, w, h) = t.Level(level);
        var rgba = t.DecodeRgba(level);
        bool mask = alphaOnly || t.Format == RfiPixelFormat.A8;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (mask)
                rgba[i] = rgba[i + 1] = rgba[i + 2] = rgba[i + 3];
            rgba[i + 3] = 255;
        }
        return new Picture(w, h, RfiTexture.FlipRows(rgba, w, h));
    }
}
