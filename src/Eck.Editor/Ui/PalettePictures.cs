using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Eck.Editor.Ui;

/// <summary>Pictures of the library's tiles that have no model: a light — a glow of its colour, a trigger — a frame of lines.</summary>
public static class PalettePictures
{
    private const int Side = 96;
    private static readonly Dictionary<Vector3, Bitmap> Lights = new(), Triggers = new();

    public static Bitmap Light(Vector3 srgb)
    {
        if (Lights.TryGetValue(srgb, out var ready))
            return ready;
        var bmp = new WriteableBitmap(new PixelSize(Side, Side), new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
        {
            var row = new byte[Side * 4];
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    float d = Vector2.Distance(new(x + 0.5f, y + 0.5f), new(Side / 2f)) / (Side / 2f);
                    float glow = MathF.Pow(MathF.Max(0, 1 - d), 2.2f), core = Math.Clamp((0.2f - d) / 0.08f, 0, 1);
                    var c = Vector3.Clamp(Vector3.Lerp(srgb * glow, Vector3.Lerp(srgb, Vector3.One, 0.7f), core), Vector3.Zero, Vector3.One) * 255f;
                    row[x * 4] = (byte)c.X;
                    row[x * 4 + 1] = (byte)c.Y;
                    row[x * 4 + 2] = (byte)c.Z;
                    row[x * 4 + 3] = 255;
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
            }
        }
        return Lights[srgb] = bmp;
    }

    /// <summary>A box of lines, as triggers are drawn in the view.</summary>
    public static Bitmap Trigger(Vector3 colour)
    {
        if (Triggers.TryGetValue(colour, out var ready))
            return ready;
        var target = new RenderTargetBitmap(new PixelSize(Side, Side));
        using (var dc = target.CreateDrawingContext())
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb((byte)(colour.X * 255), (byte)(colour.Y * 255), (byte)(colour.Z * 255))), 2);
            static Point P((double X, double Y, double Z) c) => new(48 + (c.X - c.Z) * 26, 58 + (c.X + c.Z) * 13 - c.Y * 34);
            (double, double, double)[] c = [(-1, 0, -1), (1, 0, -1), (1, 0, 1), (-1, 0, 1), (-1, 1, -1), (1, 1, -1), (1, 1, 1), (-1, 1, 1)];
            foreach (var (a, b) in new[] { (0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7), (7, 4), (0, 4), (1, 5), (2, 6), (3, 7) })
                dc.DrawLine(pen, P(c[a]), P(c[b]));
        }
        return Triggers[colour] = target;
    }
}
