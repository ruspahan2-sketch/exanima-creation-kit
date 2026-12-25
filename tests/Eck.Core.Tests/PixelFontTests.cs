using System.Buffers.Binary;
using System.Text;
using Eck.Core.Fonts;

namespace Eck.Core.Tests;

/// <summary>The game's bitmap font turned into TrueType (0.9.7): outlines, code pages, the file itself.</summary>
public class PixelFontTests
{
    private static bool[,] Mask(params string[] rows)
    {
        var m = new bool[rows.Length, rows[0].Length];
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
                m[y, x] = rows[y][x] == '#';
        }
        return m;
    }

    // signed area on screen (y down): positive = clockwise as seen
    private static long Area(List<(int X, int Y)> c)
    {
        long a = 0;
        for (int i = 0; i < c.Count; i++)
        {
            var p = c[i];
            var q = c[(i + 1) % c.Count];
            a += (long)p.X * q.Y - (long)q.X * p.Y;
        }
        return a;
    }

    [Fact]
    public void Pixels_merge_into_outlines_with_holes_turning_the_other_way_and_corner_neighbours_apart()
    {
        var square = PixelOutline.Trace(Mask("##", "##"));
        Assert.Single(square);
        Assert.Equal(4, square[0].Count);
        Assert.Equal(8, Area(square[0]));             // 2 × 2, clockwise on screen

        var ring = PixelOutline.Trace(Mask("###", "#.#", "###"));
        Assert.Equal(2, ring.Count);
        Assert.Equal(new long[] { -2, 18 }, ring.Select(Area).OrderBy(a => a).ToArray()); // hole 1 × 1 the other way round

        var diagonal = PixelOutline.Trace(Mask("#.", ".#"));
        Assert.Equal(2, diagonal.Count);
        Assert.All(diagonal, c => Assert.Equal(4, c.Count));
        Assert.All(diagonal, c => Assert.Equal(2, Area(c)));

        var ell = PixelOutline.Trace(Mask("#..", "#..", "###"));
        Assert.Single(ell);
        Assert.Equal(6, ell[0].Count);                 // straight runs keep only their ends
    }

    private static byte[,] Grey(params int[][] rows)
    {
        var a = new byte[rows.Length, rows[0].Length];
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[0].Length; x++)
                a[y, x] = (byte)rows[y][x];
        }
        return a;
    }

    [Fact]
    public void Smoothed_signs_become_full_pixels_merged_and_grey_squares_whose_area_is_their_alpha()
    {
        // a stroke: two full pixels with a grey one below and a faint one beside
        var loops = PixelOutline.Coverage(Grey([255, 10], [255, 0], [128, 0]), 64);
        Assert.Equal(2, loops.Count);                                   // the faint pixel is dropped
        Assert.Contains(loops, c => Area(c) == 2 * 64 * 128);           // the two full pixels as one outline, clockwise
        var grey = Assert.Single(loops, c => Area(c) < 2 * 64 * 128);
        long side = grey[1].X - grey[0].X;
        Assert.Equal(Math.Round(Math.Sqrt(128 / 255.0) * 64), side);    // area = alpha
        Assert.Equal(2 * side * side, Area(grey));                      // the same turning as the pixel outlines
        Assert.InRange(grey[0].Y + grey[2].Y - 2 * (64 + 64 + 32), -1, 1);   // centred in its pixel (row 2) to a unit
        Assert.InRange(grey[0].X + grey[1].X - 2 * 32, -1, 1);
    }

    [Fact]
    public void Cells_of_the_translation_are_Cyrillic_only_where_it_redrew_them_and_boxes_are_left_to_a_fallback()
    {
        Assert.Equal('А', PixelFont.CharOf(0xC0, 1251));
        Assert.Equal('я', PixelFont.CharOf(0xFF, 1251));
        Assert.Equal('Ё', PixelFont.CharOf(0xA8, 1251));
        Assert.Equal('ё', PixelFont.CharOf(0xB8, 1251));
        Assert.Equal('¹', PixelFont.CharOf(0xB9, 1251));  // not № — that cell keeps the game's ¹
        Assert.Equal('«', PixelFont.CharOf(0xAB, 1251));
        Assert.Equal('—', PixelFont.CharOf(0x97, 1251));
        Assert.Equal('À', PixelFont.CharOf(0xC0, 1252));
        Assert.Null(PixelFont.CharOf(0x81, 1252));          // undefined in 1252
        Assert.True(PixelFont.IsPlaceholder(Mask("###", "#.#", "#.#", "###")));
        Assert.False(PixelFont.IsPlaceholder(Mask("#.#", "###", "#.#", "#.#")));
    }

    // a 128 × 256 atlas (8 × 16 cells) with H, x, a plain or accented 0xC0 and a box at 0x80
    private static byte[] Atlas(bool accentAt0xC0)
    {
        var a = new byte[128 * 256];
        void Ink(int code, int x, int y)
        {
            int row = 15 - code / 16, col = code % 16;
            a[(row * 16 + y) * 128 + col * 8 + x] = 255;
        }
        foreach (int code in new[] { 'H', 0xC0 })
        {
            for (int y = 4; y <= 12; y++)
            {
                Ink(code, 0, y);
                Ink(code, 4, y);
            }
            for (int x = 0; x <= 4; x++)
                Ink(code, x, 8);
        }
        if (accentAt0xC0)
            Ink(0xC0, 2, 1);
        for (int y = 6; y <= 12; y++)
            Ink('x', 2, y);
        for (int y = 4; y <= 12; y++)
        {
            Ink(0x80, 0, y);
            Ink(0x80, 4, y);
        }
        for (int x = 0; x <= 4; x++)
        {
            Ink(0x80, x, 4);
            Ink(0x80, x, 12);
        }
        return a;
    }

    [Fact]
    public void An_atlas_tells_its_code_page_by_the_cell_0xC0_and_becomes_a_valid_TrueType_font()
    {
        var latin = PixelFont.FromAlpha(Atlas(accentAt0xC0: true), 128, 256);
        Assert.Equal(1252, latin.CodePage);
        Assert.Contains(latin.Glyphs, g => g.Char == 'À');
        var russian = PixelFont.FromAlpha(Atlas(accentAt0xC0: false), 128, 256);
        Assert.Equal(1251, russian.CodePage);
        Assert.True(russian.HasCyrillic);
        Assert.Equal((8, 16, 13, 9, 7), (russian.CellWidth, russian.CellHeight, russian.Baseline, russian.CapHeight, russian.XHeight));
        Assert.Contains(russian.Glyphs, g => g.Char == 'А');
        Assert.DoesNotContain(russian.Glyphs, g => g.Code == 0x80);   // the box
        Assert.Contains(russian.Glyphs, g => g.Char == ' ');
        Assert.DoesNotContain(russian.Glyphs, g => g.Smooth);        // whole pixels only: square outlines

        var ttf = russian.ToTrueType("Test Font");
        var tables = Tables(ttf);
        Assert.Equal(new[] { "OS/2", "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "name", "post" }, tables.Keys.ToArray());
        Assert.Equal(0xB1B0AFBAu, TrueTypeWriter.Checksum(ttf));     // checkSumAdjustment makes the whole file sum to the magic
        foreach (var (tag, (offset, length)) in tables)
        {
            if (tag != "head")
                Assert.Equal(BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(DirectoryEntry(ttf, tag) + 4)), TrueTypeWriter.Checksum(ttf.AsSpan(offset, (length + 3) & ~3)));
        }
        var head = tables["head"];
        Assert.Equal(0x5F0F3CF5u, BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(head.Offset + 12)));
        Assert.Equal(832, BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(head.Offset + 18))); // 13 px em of 64-unit pixels
        int glyphs = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(tables["maxp"].Offset + 4));
        Assert.Equal(russian.Glyphs.Count + 1, glyphs);
        var map = Cmap(ttf, tables["cmap"].Offset);
        Assert.True(map.ContainsKey('А') && map.ContainsKey('H') && map.ContainsKey(' '));
        Assert.False(map.ContainsKey('À'));
        // every glyph is 8 pixels wide: the game's monospaced step
        var hmtx = tables["hmtx"].Offset;
        for (int g = 0; g < glyphs; g++)
            Assert.Equal(8 * 64, BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(hmtx + g * 4)));
        // H: two posts and a bar make one outline of 12 corners
        var loca = tables["loca"].Offset;
        int gh = map['H'];
        int at = tables["glyf"].Offset + (int)BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(loca + gh * 4));
        Assert.Equal(1, BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(at)));
        Assert.Equal(11, BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(at + 10)));
        Assert.Equal((0, 0, 5 * 64, 9 * 64), (BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(at + 2)), BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(at + 4)),
            BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(at + 6)), BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(at + 8))));
    }

    [SkippableFact]
    public void The_Steam_game_has_its_font_in_the_exe_with_Latin_letters_only()
    {
        var game = RealGame.Require();
        var font = GameFontSource.FromGameFolder(game.Directory);
        Assert.NotNull(font);
        Assert.Equal((8, 16), (font!.CellWidth, font.CellHeight));   // the smallest atlas of the exe: the pixel design
        Assert.Equal(1252, font.CodePage);
        Assert.False(font.HasCyrillic);
        Assert.True(font.Glyphs.Count > 180, $"букв {font.Glyphs.Count}");
        Assert.Contains(font.Glyphs, g => g.Char == 'é');
        var ttf = font.ToTrueType("Exanima ECK");
        Assert.Equal(0xB1B0AFBAu, TrueTypeWriter.Checksum(ttf));
        var res = GameFontSource.FromResource(Path.Combine(game.Directory, "Resource.rpk"));
        Assert.NotNull(res);
        Assert.Equal((64, 64, 1252), (res!.CellWidth, res.CellHeight, res.CodePage));   // fontbase24r.rfi: 1024 × 1024
    }

    private static Dictionary<string, (int Offset, int Length)> Tables(byte[] ttf)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(4));
        var res = new Dictionary<string, (int, int)>();
        for (int i = 0; i < n; i++)
        {
            int e = 12 + i * 16;
            res[Encoding.ASCII.GetString(ttf, e, 4)] = ((int)BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(e + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(e + 12)));
        }
        return res;
    }

    private static int DirectoryEntry(byte[] ttf, string tag)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            if (Encoding.ASCII.GetString(ttf, 12 + i * 16, 4) == tag)
                return 12 + i * 16;
        }
        throw new KeyNotFoundException(tag);
    }

    // format 4 subtable of the Windows record
    private static Dictionary<char, int> Cmap(byte[] ttf, int cmap)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(cmap + 2));
        int sub = -1;
        for (int i = 0; i < n; i++)
        {
            int r = cmap + 4 + i * 8;
            if (BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(r)) == 3)
                sub = cmap + (int)BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(r + 4));
        }
        Assert.Equal(4, BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(sub)));
        int segs = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(sub + 6)) / 2;
        int ends = sub + 14, starts = ends + segs * 2 + 2, deltas = starts + segs * 2;
        var map = new Dictionary<char, int>();
        for (int s = 0; s < segs; s++)
        {
            int end = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(ends + s * 2));
            int start = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(starts + s * 2));
            int delta = BinaryPrimitives.ReadInt16BigEndian(ttf.AsSpan(deltas + s * 2));
            for (int c = start; c <= end && c < 0xFFFF; c++)
                map[(char)c] = (c + delta) & 0xFFFF;
        }
        return map;
    }
}
