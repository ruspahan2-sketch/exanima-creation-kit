using Avalonia;
using Avalonia.Media;
using Eck.Core.Formats.Rfi;

namespace Eck.Editor.Ui;

/// <summary>
/// Pieces of the game's window skin (<c>guiskin.rfi</c>, 480 × 240, alpha only) at the size the game draws them: the skin is
/// drawn for 2160 lines, so with 1080 it is halved (0.9.50: what the editor's windows and buttons use), with 720 a third
/// (matched against the game's settings window, 0.32–0.34 per piece; small buttons). A piece is the set of the texture's
/// connected strokes inside a box, so a group can be taken with or without
/// one of its strokes (the top-right corner of a window has the close cross instead of the corner's shield).
/// Measured on the game's own windows (<c>work/ingame/ui01</c>, RESEARCH.md §4.13): a window corner is the bottom-left
/// group (shield and curls) — flipped up for the top, mirrored for the right; the top edge is the double line with
/// a flared end at the title; a button corner is the small corner with a diamond notch.
/// <para>
/// Since 0.9.56 a piece is drawn as a shape — the outline of its strokes between the texels — and not as a picture made smaller: smooth at any
/// zoom of the screen, and moved by a part of a pixel so that its straight lines lie on whole pixels (as pictures they lay between two and were
/// smeared over both).
/// </para>
/// </summary>
public sealed class GameSkin
{
    /// <summary>How many texels of the skin make one pixel: 2 or 3.</summary>
    public required int Shrink { get; init; }
    /// <summary>The size against the skin at a third, which the frames' numbers were measured with.</summary>
    public double Unit => 3.0 / Shrink;

    /// <summary>A piece at screen size: how much of every pixel it covers, row by row from the top, and its strokes as a shape.</summary>
    /// <param name="Levels">Where its level straight lines lie, from the top (the middles of pixels).</param>
    public sealed record Piece(string Name, int Width, int Height, byte[] Alpha, Geometry Shape, IReadOnlyList<double> Levels);

    /// <summary>What of a texel is still the stroke: under a half, the strokes come out a little fuller than the skin's — a line is a whole pixel.</summary>
    private const float Inside = 0.4f;

    public required Piece Corner { get; init; }
    public required Piece CornerNoShield { get; init; }
    public required Piece Close { get; init; }
    public required Piece CloseBold { get; init; }
    public required Piece Edge { get; init; }
    public required Piece ButtonCorner { get; init; }
    public required Piece Diamond { get; init; }
    public required Piece Star { get; init; }
    public required Piece Hexagon { get; init; }

    public IEnumerable<Piece> All => new[] { Corner, CornerNoShield, Close, CloseBold, Edge, ButtonCorner, Diamond, Star, Hexagon };

    private static IBrush Fill(Color colour) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(colour);

    /// <summary>Draws a piece at (x, y), mirrored left-right and / or upside down, one texel to one unit.</summary>
    public void Draw(DrawingContext dc, Piece piece, Color colour, double x, double y, bool mirror = false, bool flip = false)
    {
        var m = Matrix.CreateScale(mirror ? -1 : 1, flip ? -1 : 1) *
                Matrix.CreateTranslation(x + (mirror ? piece.Width : 0), y + (flip ? piece.Height : 0));
        using (dc.PushTransform(m))
            dc.DrawGeometry(Fill(colour), null, piece.Shape);
    }

    /// <summary>Draws a part of a piece stretched into a box; mirrored and / or upside down (the part is told in the piece's own texels).</summary>
    public void DrawPart(DrawingContext dc, Piece piece, Color colour, Rect part, Rect to, bool mirror = false, bool flip = false)
    {
        if (part.Width <= 0 || part.Height <= 0 || to.Width <= 0 || to.Height <= 0)
            return;
        var m = Matrix.CreateTranslation(-part.X, -part.Y) * Matrix.CreateScale(to.Width / part.Width, to.Height / part.Height) *
                Matrix.CreateScale(mirror ? -1 : 1, flip ? -1 : 1) * Matrix.CreateTranslation(mirror ? to.Right : to.X, flip ? to.Bottom : to.Y);
        using (dc.PushClip(to))
        using (dc.PushTransform(m))
            dc.DrawGeometry(Fill(colour), null, piece.Shape);
    }

    /// <summary>Draws columns [from, to) of a piece stretched to <paramref name="width"/> (straight runs of an edge).</summary>
    public void DrawSlice(DrawingContext dc, Piece piece, Color colour, int from, int to, double x, double y, double width,
        bool mirror = false, bool flip = false)
    {
        if (width <= 0 || to <= from)
            return;
        DrawPart(dc, piece, colour, new Rect(from, 0, to - from, piece.Height), new Rect(x, y, width, piece.Height), mirror, flip);
    }

    /// <summary>The pieces from the decoded texture (RGBA, rows from the top) at a half or a third, or null when it is not the known skin.</summary>
    public static GameSkin? From(RfiTexture tex, int shrink)
    {
        if (tex.Width != 480 || tex.Height != 240)
            return null;
        var rgba = RfiTexture.FlipRows(tex.DecodeRgba(), tex.Width, tex.Height);
        int w = tex.Width, h = tex.Height;
        var alpha = new byte[w * h];
        for (int i = 0; i < alpha.Length; i++)
            alpha[i] = rgba[i * 4 + 3];
        // a known stroke: the upper line of the edge piece crosses x = 110 at y = 201 (from the top)
        if (alpha[201 * w + 110] < 128)
            return null;
        var (label, boxes) = Strokes(alpha, w, h);

        // snap — the texel column with only its level lines and the row with only its upright ones (−1 — none): they are put on whole pixels
        Piece Take(string name, PixelRect canvas, PixelRect strokesIn, int level = -1, int upright = -1)
        {
            var keep = new HashSet<int>();
            for (int k = 0; k < boxes.Count; k++)
            {
                var b = boxes[k];
                if (b.X >= strokesIn.X && b.Y >= strokesIn.Y && b.Right <= strokesIn.Right && b.Bottom <= strokesIn.Bottom)
                    keep.Add(k + 1);
            }
            int sw = canvas.Width / shrink, sh = canvas.Height / shrink;
            var small = new byte[sw * sh];
            for (int y = 0; y < sh; y++)
            {
                for (int x = 0; x < sw; x++)
                {
                    int sum = 0;
                    for (int dy = 0; dy < shrink; dy++)
                    {
                        for (int dx = 0; dx < shrink; dx++)
                        {
                            int tx = canvas.X + x * shrink + dx, ty = canvas.Y + y * shrink + dy;
                            int i = ty * w + tx;
                            if (keep.Contains(label[i]))
                                sum += alpha[i];
                        }
                    }
                    // the mean of a block, as the game's mipmapped texture gives it: a stroke of 2–3 texels becomes one
                    // pixel at about two thirds (the game's frame lines are dimmer than its text)
                    small[y * sw + x] = (byte)Math.Min(255, sum / (shrink * shrink));
                }
            }
            float At(int x, int y) => x < 0 || y < 0 || x >= w || y >= h || !keep.Contains(label[y * w + x]) ? 0 : alpha[y * w + x] / 255f;
            var levels = level < 0 ? [] : Lines(y => At(level, y), canvas.Y, canvas.Bottom, shrink);
            var sides = upright < 0 ? [] : Lines(x => At(x, upright), canvas.X, canvas.Right, shrink);
            double dy0 = Snap(levels);
            return new Piece(name, sw, sh, small, Outline(At, canvas, shrink, Snap(sides), dy0), levels.Select(l => Math.Floor(l + dy0) + 0.5).ToList());
        }

        return new GameSkin
        {
            Shrink = shrink,
            Corner = Take("corner", new PixelRect(0, 165, 72, 75), new PixelRect(0, 165, 72, 75)),
            CornerNoShield = Take("corner-no-shield", new PixelRect(0, 165, 72, 75), new PixelRect(4, 168, 68, 68)),
            Close = Take("close", new PixelRect(0, 9, 42, 39), new PixelRect(0, 8, 42, 40)),
            CloseBold = Take("close-bold", new PixelRect(51, 4, 42, 39), new PixelRect(51, 3, 42, 41)),
            Edge = Take("edge", new PixelRect(96, 195, 258, 42), new PixelRect(96, 195, 258, 42), level: 200),
            // at a half with a run of both straight lines, which the frame stretches (ChamferFrame)
            ButtonCorner = Take("button-corner", shrink == 2 ? new PixelRect(192, 128, 40, 40) : new PixelRect(189, 129, 36, 39), new PixelRect(190, 90, 100, 80), level: 230, upright: 130),
            Diamond = Take("diamond", new PixelRect(198, 4, 36, 39), new PixelRect(196, 2, 40, 43)),
            Star = Take("star", new PixelRect(419, 12, 24, 24), new PixelRect(418, 10, 27, 27)),
            Hexagon = Take("hexagon", new PixelRect(96, 0, 96, 48), new PixelRect(95, 0, 98, 48)),
        };
    }

    /// <summary>The middles of the lines across a row of texels, in the piece's own pixels.</summary>
    private static List<double> Lines(Func<int, float> at, int from, int to, int shrink)
    {
        var list = new List<double>();
        double sum = 0, where = 0;
        for (int i = from; i <= to; i++)
        {
            float a = i < to ? at(i) : 0;
            if (a >= 0.02f)
            {
                sum += a;
                where += a * (i + 0.5 - from);
            }
            else if (sum > 0)
            {
                list.Add(where / sum / shrink);
                sum = where = 0;
            }
        }
        return list;
    }

    /// <summary>How far to move a piece for the first of its lines to lie in the middle of a pixel.</summary>
    private static double Snap(List<double> lines) => lines.Count == 0 ? 0 : Math.Floor(lines[0]) + 0.5 - lines[0];

    /// <summary>
    /// The outline of what is <see cref="Inside"/> between the middles of the texels (marching squares), in pixels from the corner of
    /// <paramref name="canvas"/>, moved by (<paramref name="dx"/>, <paramref name="dy"/>).
    /// </summary>
    private static Geometry Outline(Func<int, int, float> at, PixelRect canvas, int shrink, double dx, double dy)
    {
        int w = canvas.Width + 3, h = canvas.Height + 3;
        var f = new float[w * h];
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
                f[y * w + x] = at(canvas.X + x - 1, canvas.Y + y - 1);
        // an edge of the grid between two texels: 2·i — to the right of texel i, 2·i + 1 — down of it
        var next = new Dictionary<int, int>();
        Point On(int edge)
        {
            int i = edge / 2, x = i % w, y = i / w, j = (edge & 1) == 0 ? i + 1 : i + w;
            double k = (Inside - f[i]) / (f[j] - f[i]);
            double px = x + ((edge & 1) == 0 ? k : 0), py = y + ((edge & 1) == 0 ? 0 : k);
            return new Point((px - 0.5) / shrink + dx, (py - 0.5) / shrink + dy);
        }
        for (int y = 0; y + 1 < h; y++)
            for (int x = 0; x + 1 < w; x++)
            {
                int a = y * w + x, b = a + 1, d = a + w, c = d + 1;
                int top = 2 * a, right = 2 * b + 1, bottom = 2 * d, left = 2 * a + 1;
                int which = (f[a] >= Inside ? 1 : 0) | (f[b] >= Inside ? 2 : 0) | (f[c] >= Inside ? 4 : 0) | (f[d] >= Inside ? 8 : 0);
                bool middle = f[a] + f[b] + f[c] + f[d] >= 4 * Inside;
                // the inside is always on the left hand
                void Go(int from, int to) => next[from] = to;
                switch (which)
                {
                    case 1: Go(left, top); break;
                    case 2: Go(top, right); break;
                    case 4: Go(right, bottom); break;
                    case 8: Go(bottom, left); break;
                    case 3: Go(left, right); break;
                    case 6: Go(top, bottom); break;
                    case 12: Go(right, left); break;
                    case 9: Go(bottom, top); break;
                    case 7: Go(left, bottom); break;
                    case 11: Go(bottom, right); break;
                    case 13: Go(right, top); break;
                    case 14: Go(top, left); break;
                    case 5 when middle: Go(right, top); Go(left, bottom); break;
                    case 5: Go(left, top); Go(right, bottom); break;
                    case 10 when middle: Go(top, left); Go(bottom, right); break;
                    case 10: Go(top, right); Go(bottom, left); break;
                }
            }
        var shape = new StreamGeometry();
        using var pen = shape.Open();
        pen.SetFillRule(FillRule.EvenOdd);
        while (next.Count > 0)
        {
            int start = next.Keys.First(), edge = start;
            pen.BeginFigure(On(start), true);
            while (next.Remove(edge, out int to) && to != start)
            {
                pen.LineTo(On(to));
                edge = to;
            }
            pen.EndFigure(true);
        }
        return shape;
    }

    // connected strokes: 8-neighbour regions of alpha > 20, then the faint fringe (1..20) joins the stroke next to it
    private static (int[] Label, List<PixelRect> Boxes) Strokes(byte[] alpha, int w, int h)
    {
        var label = new int[w * h];
        var boxes = new List<PixelRect>();
        var stack = new Stack<int>();
        for (int start = 0; start < label.Length; start++)
        {
            if (label[start] != 0 || alpha[start] <= 20)
                continue;
            int id = boxes.Count + 1;
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            label[start] = id;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                            continue;
                        int n = ny * w + nx;
                        if (label[n] == 0 && alpha[n] > 20)
                        {
                            label[n] = id;
                            stack.Push(n);
                        }
                    }
                }
            }
            boxes.Add(new PixelRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
        }
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (label[i] != 0 || alpha[i] == 0)
                    continue;
                for (int k = 0; k < 9 && label[i] == 0; k++)
                {
                    int nx = x + (k % 3) - 1, ny = y + (k / 3) - 1;
                    if (k == 4)
                        continue;
                    if (nx >= 0 && ny >= 0 && nx < w && ny < h && label[ny * w + nx] is > 0 and var l && alpha[ny * w + nx] > 20)
                        label[i] = l;
                }
            }
        }
        return (label, boxes);
    }
}
