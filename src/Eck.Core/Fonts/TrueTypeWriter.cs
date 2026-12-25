using System.Buffers.Binary;
using System.Text;

namespace Eck.Core.Fonts;

/// <summary>One glyph for <see cref="TrueTypeWriter"/>: advance and closed contours of on-curve points (font units, y up).
/// Outer contours run clockwise, holes counter-clockwise (TrueType rule).</summary>
public sealed record TtfGlyph(int Advance, IReadOnlyList<IReadOnlyList<(int X, int Y)>> Contours)
{
    public static TtfGlyph Empty(int advance) => new(advance, Array.Empty<IReadOnlyList<(int X, int Y)>>());
}

/// <summary>Names and vertical metrics of a font for <see cref="TrueTypeWriter"/>.</summary>
public sealed record TtfFontInfo(
    string Family,
    string Style,
    int UnitsPerEm,
    int Ascender,
    int Descender,
    int CapHeight,
    int XHeight,
    ushort Weight = 400,
    bool Monospace = false,
    bool Cyrillic = false);

/// <summary>
/// Writes a minimal TrueType font (glyf outlines of straight lines only): head, hhea, maxp, OS/2, hmtx, cmap (format 4),
/// loca, glyf, name, post. Enough for FreeType, Skia and HarfBuzz; no hinting, no kerning.
/// </summary>
public static class TrueTypeWriter
{
    /// <param name="glyphs">Glyph 0 is .notdef.</param>
    /// <param name="cmap">Unicode code point (BMP) → glyph index.</param>
    public static byte[] Build(TtfFontInfo info, IReadOnlyList<TtfGlyph> glyphs, IReadOnlyDictionary<int, int> cmap)
    {
        if (glyphs.Count == 0 || glyphs.Count > 65535)
            throw new ArgumentException("Нужно от 1 до 65535 глифов", nameof(glyphs));
        foreach (var (code, glyph) in cmap)
        {
            if (code is < 0 or > 0xFFFE || glyph < 0 || glyph >= glyphs.Count)
                throw new ArgumentException($"Неверная запись cmap: U+{code:X4} → {glyph}", nameof(cmap));
        }

        // outlines and boxes
        var glyf = new MemoryStream();
        var loca = new List<uint>();
        int xMin = int.MaxValue, yMin = int.MaxValue, xMax = int.MinValue, yMax = int.MinValue;
        int maxPoints = 0, maxContours = 0, minLsb = int.MaxValue, minRsb = int.MaxValue, maxExtent = 0, maxAdvance = 0;
        var lsbs = new int[glyphs.Count];
        for (int g = 0; g < glyphs.Count; g++)
        {
            loca.Add((uint)glyf.Length);
            var glyph = glyphs[g];
            maxAdvance = Math.Max(maxAdvance, glyph.Advance);
            var contours = glyph.Contours.Where(c => c.Count >= 2).ToList();
            if (contours.Count == 0)
                continue;
            int gx0 = contours.SelectMany(c => c).Min(p => p.X), gx1 = contours.SelectMany(c => c).Max(p => p.X);
            int gy0 = contours.SelectMany(c => c).Min(p => p.Y), gy1 = contours.SelectMany(c => c).Max(p => p.Y);
            xMin = Math.Min(xMin, gx0); xMax = Math.Max(xMax, gx1);
            yMin = Math.Min(yMin, gy0); yMax = Math.Max(yMax, gy1);
            lsbs[g] = gx0;
            minLsb = Math.Min(minLsb, gx0);
            minRsb = Math.Min(minRsb, glyph.Advance - gx1);
            maxExtent = Math.Max(maxExtent, gx1);
            int points = contours.Sum(c => c.Count);
            maxPoints = Math.Max(maxPoints, points);
            maxContours = Math.Max(maxContours, contours.Count);
            WriteGlyph(glyf, contours, gx0, gy0, gx1, gy1);
            while (glyf.Length % 4 != 0)
                glyf.WriteByte(0);
        }
        loca.Add((uint)glyf.Length);
        if (xMin == int.MaxValue)
            xMin = yMin = xMax = yMax = 0;
        if (minLsb == int.MaxValue)
            minLsb = minRsb = 0;

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = Head(info, xMin, yMin, xMax, yMax),
            ["hhea"] = Hhea(info, maxAdvance, minLsb, minRsb, maxExtent, glyphs.Count),
            ["maxp"] = Maxp(glyphs.Count, maxPoints, maxContours),
            ["OS/2"] = Os2(info, glyphs, cmap, yMin, yMax),
            ["hmtx"] = Hmtx(glyphs, lsbs),
            ["cmap"] = Cmap(cmap),
            ["loca"] = Loca(loca),
            ["glyf"] = glyf.ToArray(),
            ["name"] = Name(info),
            ["post"] = Post(info),
        };
        return Assemble(tables);
    }

    private static void WriteGlyph(Stream s, List<IReadOnlyList<(int X, int Y)>> contours, int x0, int y0, int x1, int y1)
    {
        var w = new BigEndian(s);
        w.I16(contours.Count);
        w.I16(x0); w.I16(y0); w.I16(x1); w.I16(y1);
        int end = -1;
        foreach (var c in contours)
        {
            end += c.Count;
            w.U16(end);
        }
        w.U16(0); // no instructions
        var flags = new List<byte>();
        var xs = new MemoryStream();
        var ys = new MemoryStream();
        int px = 0, py = 0;
        foreach (var (x, y) in contours.SelectMany(c => c))
        {
            byte f = 0x01; // on curve
            f |= Delta(x - px, xs, 0x02, 0x10);
            f |= Delta(y - py, ys, 0x04, 0x20);
            flags.Add(f);
            px = x;
            py = y;
        }
        foreach (var f in flags)
            s.WriteByte(f);
        xs.Position = 0; xs.CopyTo(s);
        ys.Position = 0; ys.CopyTo(s);
    }

    // short vector (1 byte, sign in the flag), "same" (no bytes) or a full int16
    private static byte Delta(int d, Stream to, byte shortFlag, byte sameOrPositive)
    {
        if (d == 0)
            return sameOrPositive;
        if (Math.Abs(d) <= 255)
        {
            to.WriteByte((byte)Math.Abs(d));
            return (byte)(shortFlag | (d > 0 ? sameOrPositive : 0));
        }
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(b, checked((short)d));
        to.Write(b);
        return 0;
    }

    private static byte[] Head(TtfFontInfo info, int xMin, int yMin, int xMax, int yMax)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U32(0x00010000);
        w.U32(0x00010000);          // font revision 1.0
        w.U32(0);                   // checkSumAdjustment, set at the end
        w.U32(0x5F0F3CF5);
        w.U16(0x000B);              // baseline at y=0, lsb at x=0, integer ppem
        w.U16(info.UnitsPerEm);
        long stamp = (long)(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc) - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        w.I64(stamp);
        w.I64(stamp);
        w.I16(xMin); w.I16(yMin); w.I16(xMax); w.I16(yMax);
        w.U16(info.Weight >= 600 ? 1 : 0); // macStyle bold
        w.U16(8);                   // lowest readable size
        w.I16(2);
        w.I16(1);                   // long loca
        w.I16(0);
        return s.ToArray();
    }

    private static byte[] Hhea(TtfFontInfo info, int maxAdvance, int minLsb, int minRsb, int maxExtent, int count)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U32(0x00010000);
        w.I16(info.Ascender);
        w.I16(info.Descender);
        w.I16(0);
        w.U16(maxAdvance);
        w.I16(minLsb);
        w.I16(minRsb);
        w.I16(maxExtent);
        w.I16(1); w.I16(0); w.I16(0);  // caret upright
        w.I16(0); w.I16(0); w.I16(0); w.I16(0);
        w.I16(0);
        w.U16(count);
        return s.ToArray();
    }

    private static byte[] Maxp(int count, int maxPoints, int maxContours)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U32(0x00010000);
        w.U16(count);
        w.U16(maxPoints);
        w.U16(maxContours);
        w.U16(0); w.U16(0);
        w.U16(2);                   // zones
        for (int i = 0; i < 8; i++)
            w.U16(0);
        return s.ToArray();
    }

    private static byte[] Os2(TtfFontInfo info, IReadOnlyList<TtfGlyph> glyphs, IReadOnlyDictionary<int, int> cmap, int yMin, int yMax)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        int upm = info.UnitsPerEm;
        var used = cmap.Values.Distinct().Select(g => glyphs[g].Advance).Where(a => a > 0).ToList();
        w.U16(4);
        w.I16(used.Count == 0 ? upm / 2 : (int)used.Average());
        w.U16(info.Weight);
        w.U16(5);
        w.U16(0);                                   // installable
        w.I16(upm * 65 / 100); w.I16(upm * 60 / 100); w.I16(0); w.I16(upm * 14 / 100);   // subscript
        w.I16(upm * 65 / 100); w.I16(upm * 60 / 100); w.I16(0); w.I16(upm * 48 / 100);   // superscript
        w.I16(Math.Max(1, upm / 16)); w.I16(info.XHeight / 2);                          // strikeout
        w.I16(0);
        // panose: Latin text, monospaced when asked
        foreach (var b in new byte[] { 2, 0, 5, info.Monospace ? (byte)9 : (byte)0, 0, 0, 0, 0, 0, 0 })
            s.WriteByte(b);
        uint range1 = 0b11;                         // Basic Latin, Latin-1 Supplement
        if (info.Cyrillic)
            range1 |= 1u << 9;
        w.U32(range1); w.U32(0); w.U32(0); w.U32(0);
        s.Write("ECK "u8);
        ushort selection = (ushort)((info.Weight >= 600 ? 0x20 : 0x40) | 0x80); // bold or regular, use typo metrics
        w.U16(selection);
        var codes = cmap.Keys.Where(c => c > 0).ToList();
        w.U16(codes.Count == 0 ? 0x20 : codes.Min());
        w.U16(codes.Count == 0 ? 0x20 : codes.Max());
        w.I16(info.Ascender);
        w.I16(info.Descender);
        w.I16(0);
        w.U16(Math.Max(info.Ascender, yMax));
        w.U16(Math.Max(-info.Descender, -yMin));
        uint pages = 1;                             // 1252
        if (info.Cyrillic)
            pages |= 1u << 2;                       // 1251
        w.U32(pages); w.U32(0);
        w.I16(info.XHeight);
        w.I16(info.CapHeight);
        w.U16(0);
        w.U16(0x20);
        w.U16(1);
        return s.ToArray();
    }

    private static byte[] Hmtx(IReadOnlyList<TtfGlyph> glyphs, int[] lsbs)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        for (int i = 0; i < glyphs.Count; i++)
        {
            w.U16(glyphs[i].Advance);
            w.I16(lsbs[i]);
        }
        return s.ToArray();
    }

    private static byte[] Cmap(IReadOnlyDictionary<int, int> cmap)
    {
        // segments: runs where both the code and the glyph grow by one
        var segs = new List<(int Start, int End, int Delta)>();
        foreach (var (code, glyph) in cmap.Where(kv => kv.Key < 0xFFFF).OrderBy(kv => kv.Key))
        {
            if (segs.Count > 0 && segs[^1].End == code - 1 && segs[^1].Delta == glyph - code)
                segs[^1] = (segs[^1].Start, code, segs[^1].Delta);
            else
                segs.Add((code, code, glyph - code));
        }
        segs.Add((0xFFFF, 0xFFFF, 1));
        int n = segs.Count;
        int pow = 1, sel = 0;
        while (pow * 2 <= n)
        {
            pow *= 2;
            sel++;
        }
        var sub = new MemoryStream();
        var w = new BigEndian(sub);
        w.U16(4);
        w.U16(16 + n * 8);
        w.U16(0);
        w.U16(n * 2);
        w.U16(pow * 2);
        w.U16(sel);
        w.U16(n * 2 - pow * 2);
        foreach (var g in segs) w.U16(g.End);
        w.U16(0);
        foreach (var g in segs) w.U16(g.Start);
        foreach (var g in segs) w.U16((ushort)(g.Delta & 0xFFFF));
        foreach (var _ in segs) w.U16(0);
        var body = sub.ToArray();

        var s = new MemoryStream();
        var t = new BigEndian(s);
        t.U16(0);
        t.U16(2);
        t.U16(0); t.U16(3); t.U32(4 + 2 * 8);   // Unicode BMP
        t.U16(3); t.U16(1); t.U32(4 + 2 * 8);   // Windows Unicode BMP
        s.Write(body);
        return s.ToArray();
    }

    private static byte[] Loca(List<uint> offsets)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        foreach (var o in offsets)
            w.U32(o);
        return s.ToArray();
    }

    private static byte[] Name(TtfFontInfo info)
    {
        string ps = new string((info.Family + "-" + info.Style).Where(c => c is > ' ' and < '\x7f' and not ('[' or ']' or '(' or ')' or '{' or '}' or '<' or '>' or '/' or '%')).ToArray());
        var names = new (int Id, string Text)[]
        {
            (1, info.Family),
            (2, info.Style),
            (3, $"ECK:{info.Family}-{info.Style}"),
            (4, $"{info.Family} {info.Style}"),
            (5, "Version 1.0"),
            (6, ps),
        };
        var strings = new MemoryStream();
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U16(0);
        w.U16(names.Length);
        w.U16(6 + names.Length * 12);
        foreach (var (id, text) in names)
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes(text);
            w.U16(3); w.U16(1); w.U16(0x0409); w.U16(id);
            w.U16(bytes.Length);
            w.U16((int)strings.Length);
            strings.Write(bytes);
        }
        strings.Position = 0;
        strings.CopyTo(s);
        return s.ToArray();
    }

    private static byte[] Post(TtfFontInfo info)
    {
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U32(0x00030000);
        w.U32(0);
        w.I16(-info.UnitsPerEm / 10);
        w.I16(Math.Max(1, info.UnitsPerEm / 16));
        w.U32(info.Monospace ? 1u : 0u);
        w.U32(0); w.U32(0); w.U32(0); w.U32(0);
        return s.ToArray();
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        int n = tables.Count;
        int pow = 1, sel = 0;
        while (pow * 2 <= n)
        {
            pow *= 2;
            sel++;
        }
        var s = new MemoryStream();
        var w = new BigEndian(s);
        w.U32(0x00010000);
        w.U16(n);
        w.U16(pow * 16);
        w.U16(sel);
        w.U16(n * 16 - pow * 16);
        int offset = 12 + n * 16;
        var placed = new List<(byte[] Data, int Offset)>();
        int headOffset = 0;
        foreach (var (tag, data) in tables)
        {
            s.Write(Encoding.ASCII.GetBytes(tag));
            w.U32(Checksum(data));
            w.U32((uint)offset);
            w.U32((uint)data.Length);
            if (tag == "head")
                headOffset = offset;
            placed.Add((data, offset));
            offset += (data.Length + 3) & ~3;
        }
        foreach (var (data, _) in placed)
        {
            s.Write(data);
            while (s.Length % 4 != 0)
                s.WriteByte(0);
        }
        var font = s.ToArray();
        uint adjust = unchecked(0xB1B0AFBA - Checksum(font));
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headOffset + 8), adjust);
        return font;
    }

    public static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        int i = 0;
        for (; i + 4 <= data.Length; i += 4)
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        if (i < data.Length)
        {
            Span<byte> tail = stackalloc byte[4];
            tail.Clear();
            data[i..].CopyTo(tail);
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(tail));
        }
        return sum;
    }

    private readonly struct BigEndian(Stream s)
    {
        public void U16(int v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v);
            s.Write(b);
        }

        public void I16(int v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(b, checked((short)v));
            s.Write(b);
        }

        public void U32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            s.Write(b);
        }

        public void I64(long v)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(b, v);
            s.Write(b);
        }
    }
}
