using System.Text;
using Eck.Core.Formats.Rfi;

namespace Eck.Core.Fonts;

/// <summary>One character cell of a game font atlas: ink as a pixel mask, rows top-down.</summary>
public sealed class PixelGlyph
{
    internal PixelGlyph(int code, char ch, bool[,] ink, byte[,] alpha)
    {
        Code = code;
        Char = ch;
        Ink = ink;
        Alpha = alpha;
        int grey = 0;
        foreach (var a in alpha)
        {
            if (a is > 30 and < 200)
                grey++;
        }
        Smooth = grey > 2;
    }

    /// <summary>Byte code of the cell (16 × 16 atlas, code page of the font).</summary>
    public int Code { get; }
    public char Char { get; }
    /// <summary>[row, column], row 0 at the top of the cell.</summary>
    public bool[,] Ink { get; }
    /// <summary>The cell's alpha as stored, [row, column].</summary>
    public byte[,] Alpha { get; }
    /// <summary>Drawn with grey edges (the game's own smoothed signs) rather than in whole pixels (the translation's letters).</summary>
    public bool Smooth { get; }
    public bool Empty
    {
        get
        {
            foreach (var b in Ink)
            {
                if (b)
                    return false;
            }
            return true;
        }
    }
}

/// <summary>
/// A bitmap font of the game: a 16 × 16 grid of byte codes in one A8 texture (code 0x00 in the bottom row of the stored
/// texture, i.e. the last row of the picture; the cell of code c is row 15 − c / 16, column c % 16 counted from the top).
/// Monospaced like the game draws it (step = cell width). The Steam game has Windows-1252 letters; the community Russian
/// translation (DragonZH) replaces the atlas with Windows-1251 ones — <see cref="CodePage"/> tells them apart by the cell
/// 0xC0 (1252: À with an accent above the capitals, 1251: plain А).
/// </summary>
public sealed class PixelFont
{
    private PixelFont(int cellWidth, int cellHeight, int codePage, List<PixelGlyph> glyphs, int baseline, int capHeight, int xHeight)
    {
        CellWidth = cellWidth;
        CellHeight = cellHeight;
        CodePage = codePage;
        Glyphs = glyphs;
        Baseline = baseline;
        CapHeight = capHeight;
        XHeight = xHeight;
    }

    public int CellWidth { get; }
    public int CellHeight { get; }
    public int CodePage { get; }
    public IReadOnlyList<PixelGlyph> Glyphs { get; }
    /// <summary>Pixel rows from the top of a cell to the baseline (bottom edge of the ink of 'H').</summary>
    public int Baseline { get; }
    public int CapHeight { get; }
    public int XHeight { get; }
    public bool HasCyrillic => CodePage == 1251;

    /// <summary>The font of an A8 (or any alpha) texture of 16 × 16 cells.</summary>
    public static PixelFont FromTexture(RfiTexture texture, int? codePage = null, byte threshold = 100)
    {
        var rgba = RfiTexture.FlipRows(texture.DecodeRgba(), texture.Width, texture.Height);
        var alpha = new byte[texture.Width * texture.Height];
        for (int i = 0; i < alpha.Length; i++)
            alpha[i] = rgba[i * 4 + 3];
        return FromAlpha(alpha, texture.Width, texture.Height, codePage, threshold);
    }

    /// <param name="alpha">One byte per pixel, rows top-down.</param>
    public static PixelFont FromAlpha(byte[] alpha, int width, int height, int? codePage = null, byte threshold = 100)
    {
        if (width % 16 != 0 || height % 16 != 0 || width < 64 || height < 64)
            throw new ArgumentException($"Атлас шрифта должен быть сеткой 16 × 16 клеток, а он {width}×{height}");
        if (alpha.Length < width * height)
            throw new ArgumentException("Мало данных атласа");
        int cw = width / 16, ch = height / 16;
        var masks = new bool[256][,];
        var cells = new byte[256][,];
        for (int code = 0; code < 256; code++)
        {
            int row = 15 - code / 16, col = code % 16;
            var m = new bool[ch, cw];
            var a = new byte[ch, cw];
            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    a[y, x] = alpha[(row * ch + y) * width + col * cw + x];
                    m[y, x] = a[y, x] >= threshold;
                }
            }
            masks[code] = m;
            cells[code] = a;
        }
        var (hTop, hBottom) = RowSpan(masks['H']);
        if (hBottom < 0)
            throw new ArgumentException("В атласе нет буквы H — это не шрифт игры");
        int baseline = hBottom + 1;
        int cap = baseline - hTop;
        var (xTop, xBottom) = RowSpan(masks['x']);
        int xh = xBottom < 0 ? cap * 2 / 3 : baseline - xTop;
        int page = codePage ?? Detect(masks, hTop);
        var glyphs = new List<PixelGlyph>();
        for (int code = 0x20; code < 256; code++)
        {
            if (code == 0x7F || CharOf(code, page) is not { } c)
                continue;
            var g = new PixelGlyph(code, c, masks[code], cells[code]);
            if (g.Empty ? c is not (' ' or '\u00A0') : IsPlaceholder(g.Ink))
                continue; // an empty cell or the author's "no such letter" box: let a fallback font draw it
            glyphs.Add(g);
        }
        return new PixelFont(cw, ch, page, glyphs, baseline, cap, xh);
    }

    private static readonly Encoding Latin = Page(1252);
    private static readonly Encoding Cyrillic = Page(1251);

    private static Encoding Page(int page)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    }

    /// <summary>
    /// The character of a cell. The Russian translation redraws only А–я (0xC0–0xFF), Ё (0xA8) and ё (0xB8) in Windows-1251
    /// places; its signs 0x80–0xBF stay those of the game's Windows-1252 atlas (its 0xB9 is ¹, not №).
    /// </summary>
    public static char? CharOf(int code, int codePage)
    {
        bool russian = codePage == 1251 && (code >= 0xC0 || code is 0xA8 or 0xB8);
        string s = (russian ? Cyrillic : Latin).GetString(new[] { (byte)code });
        return s.Length != 1 || s[0] == '\uFFFD' || char.IsControl(s[0]) ? null : s[0];
    }

    /// <summary>A hollow rectangle: the author's mark of a letter the font does not have.</summary>
    public static bool IsPlaceholder(bool[,] ink)
    {
        int h = ink.GetLength(0), w = ink.GetLength(1);
        int x0 = w, x1 = -1, y0 = h, y1 = -1;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!ink[y, x])
                    continue;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            }
        }
        if (x1 - x0 < 2 || y1 - y0 < 3)
            return false;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                bool edge = y == y0 || y == y1 || x == x0 || x == x1;
                if (ink[y, x] != edge)
                    return false;
            }
        }
        return true;
    }

    // 1252 puts À (accent above the capitals) at 0xC0, 1251 puts a plain А there
    private static int Detect(bool[][,] masks, int capTop)
    {
        var (top, bottom) = RowSpan(masks[0xC0]);
        if (bottom < 0)
            return 1252;
        return top < capTop - 1 ? 1252 : 1251;
    }

    private static (int Top, int Bottom) RowSpan(bool[,] m)
    {
        int top = -1, bottom = -1;
        for (int y = 0; y < m.GetLength(0); y++)
        {
            for (int x = 0; x < m.GetLength(1); x++)
            {
                if (!m[y, x])
                    continue;
                if (top < 0)
                    top = y;
                bottom = y;
                break;
            }
        }
        return (top, bottom);
    }

    /// <summary>
    /// The font as TrueType: every ink pixel is a square of <paramref name="unitsPerPixel"/> units, merged into outlines,
    /// glyph step = cell width. The em is 13/16 of the cell height, so at font size 13 one font pixel is one screen pixel
    /// for the 8 × 16 atlas (the game draws that one in a 1280 × 720 window).
    /// </summary>
    public byte[] ToTrueType(string family, int unitsPerPixel = 64)
    {
        int u = unitsPerPixel;
        int advance = CellWidth * u;
        var glyphs = new List<TtfGlyph> { NotDef(u) };
        var cmap = new Dictionary<int, int>();
        foreach (var g in Glyphs)
        {
            // whole-pixel letters: merged pixel squares; the game's smoothed signs: full pixels merged the same way, each grey
            // pixel a square of its own whose area is its alpha, so at 1:1 a grey-smoothing rasteriser gives back the alpha
            var contours = g.Smooth
                ? PixelOutline.Coverage(g.Alpha, u)
                    .Select(c => (IReadOnlyList<(int X, int Y)>)c.Select(p => (p.X, Baseline * u - p.Y)).ToList())
                    .ToList()
                : PixelOutline.Trace(g.Ink)
                    .Select(c => (IReadOnlyList<(int X, int Y)>)c.Select(p => (p.X * u, (Baseline - p.Y) * u)).ToList())
                    .ToList();
            cmap[g.Char] = glyphs.Count;
            glyphs.Add(new TtfGlyph(advance, contours));
        }
        int em = (int)Math.Round(CellHeight * 13.0 / 16.0 * u);
        var info = new TtfFontInfo(
            family,
            "Regular",
            em,
            Ascender: Baseline * u,
            Descender: -(CellHeight - Baseline) * u,
            CapHeight: CapHeight * u,
            XHeight: XHeight * u,
            Weight: 400,
            Monospace: true,
            Cyrillic: HasCyrillic);
        return TrueTypeWriter.Build(info, glyphs, cmap);


        TtfGlyph NotDef(int unit)
        {
            int w = (CellWidth - 2) * unit, h = CapHeight * unit, t = unit;
            var outer = new List<(int, int)> { (unit, 0), (unit, h), (unit + w - unit, h), (unit + w - unit, 0) };
            var inner = new List<(int, int)> { (unit + t, t), (unit + w - unit - t, t), (unit + w - unit - t, h - t), (unit + t, h - t) };
            return new TtfGlyph(advance, new List<IReadOnlyList<(int, int)>> { outer, inner });
        }
    }
}

/// <summary>Outlines of the union of the ink pixels of a mask: rectilinear contours, corners only.</summary>
public static class PixelOutline
{
    /// <summary>Contours in pixel corner coordinates (x right, y down). Seen on screen, outer contours run clockwise and holes
    /// counter-clockwise; with y flipped up that is the TrueType direction. Pixels touching only by a corner stay apart.</summary>
    public static List<List<(int X, int Y)>> Trace(bool[,] ink)
    {
        int h = ink.GetLength(0), w = ink.GetLength(1);
        bool In(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && ink[y, x];
        // directed boundary edges with the ink on their right (screen coordinates, y down)
        var next = new Dictionary<(int, int), List<(int, int)>>();
        void Edge(int x0, int y0, int x1, int y1)
        {
            if (!next.TryGetValue((x0, y0), out var list))
                next[(x0, y0)] = list = new List<(int, int)>(2);
            list.Add((x1, y1));
        }
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!ink[y, x])
                    continue;
                if (!In(x, y - 1)) Edge(x, y, x + 1, y);             // top, going right
                if (!In(x + 1, y)) Edge(x + 1, y, x + 1, y + 1);     // right, going down
                if (!In(x, y + 1)) Edge(x + 1, y + 1, x, y + 1);     // bottom, going left
                if (!In(x - 1, y)) Edge(x, y + 1, x, y);             // left, going up
            }
        }
        var loops = new List<List<(int X, int Y)>>();
        while (next.Count > 0)
        {
            var start = next.Keys.OrderBy(p => p.Item2).ThenBy(p => p.Item1).First();
            var loop = new List<(int X, int Y)>();
            var at = start;
            (int dx, int dy) dir = (0, 0);
            while (true)
            {
                loop.Add(at);
                var outs = next[at];
                var to = outs[0];
                if (outs.Count > 1)
                {
                    // two contours meet at a corner: turn right (towards the ink) so they stay separate
                    var right = (-dir.dy, dir.dx);
                    foreach (var o in outs)
                    {
                        if ((o.Item1 - at.Item1, o.Item2 - at.Item2) == right)
                            to = o;
                    }
                }
                outs.Remove(to);
                if (outs.Count == 0)
                    next.Remove(at);
                dir = (to.Item1 - at.Item1, to.Item2 - at.Item2);
                at = to;
                if (at == start)
                    break; // the start is the top-left corner of a pixel: never a corner shared by two contours
            }
            loops.Add(Simplify(loop));
        }
        return loops;
    }

    /// <summary>
    /// Outlines in font units (y down from the top of the cell) for a cell with grey edges: pixels at full alpha merged as
    /// in <see cref="Trace"/>, every grey one a square centred in its pixel with the area alpha / 255 (faint ones below
    /// <paramref name="faint"/> dropped). Same turning as <see cref="Trace"/>.
    /// </summary>
    public static List<List<(int X, int Y)>> Coverage(byte[,] alpha, int unitsPerPixel, byte full = 250, byte faint = 20)
    {
        int h = alpha.GetLength(0), w = alpha.GetLength(1), u = unitsPerPixel;
        var solid = new bool[h, w];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
                solid[y, x] = alpha[y, x] >= full;
        }
        var loops = Trace(solid).Select(c => c.Select(p => (p.X * u, p.Y * u)).ToList()).ToList();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                byte a = alpha[y, x];
                if (a < faint || a >= full)
                    continue;
                int side = (int)Math.Round(Math.Sqrt(a / 255.0) * u);
                if (side < 2)
                    continue;
                int x0 = x * u + (u - side) / 2, y0 = y * u + (u - side) / 2;
                loops.Add([(x0, y0), (x0 + side, y0), (x0 + side, y0 + side), (x0, y0 + side)]);
            }
        }
        return loops;
    }

    // drop the middle points of straight runs
    private static List<(int X, int Y)> Simplify(List<(int X, int Y)> loop)
    {
        var res = new List<(int X, int Y)>();
        int n = loop.Count;
        for (int i = 0; i < n; i++)
        {
            var a = loop[(i + n - 1) % n];
            var b = loop[i];
            var c = loop[(i + 1) % n];
            bool straight = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) == 0;
            if (!straight)
                res.Add(b);
        }
        return res;
    }
}
