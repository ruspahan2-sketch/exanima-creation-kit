using System.IO.Compression;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfi;
using Eck.Core.Levels;

namespace Eck.Core.Fonts;

/// <summary>
/// The Russian capitals of the game's menu (0.9.59): its title font (<c>titlefont.rfi</c>) has only the Latin ones and room for five more, so ours lie
/// in a picture of their own, which the module draws from (<c>src/Eck.Runtime/eck_words.c</c>). The outlines are Gentium Plus Bold (OFL,
/// docs/licenses), the look — a chiselled stroke over a dark glow — is measured on the game's letters (<c>research/tools/CyrFont</c>).
/// </summary>
public static class TitleLetters
{
    /// <summary>The picture in the copy's package: one more entry.</summary>
    public static readonly AssetPath Target = new("Resource.rpk", "eckrutitle.rfi");
    public static readonly AssetPath GameFont = new("Resource.rpk", "titlefont.rfi");

    /// <param name="Code">The letter in Windows-1251.</param>
    /// <param name="Cell">Its cell: rows from the top.</param>
    /// <param name="Advance">How far it moves the pen, in pixels of the picture.</param>
    public readonly record struct Letter(byte Code, int Cell, int Advance);

    /// <param name="Left">Where the ink of a letter begins in its cell.</param>
    /// <param name="Base">The row its foot stands on, from the top of the cell.</param>
    public sealed record Sheet(int CellWidth, int CellHeight, int Left, int Base, int Columns, int Rows, IReadOnlyList<Letter> Letters)
    {
        public const int Side = 1024;
        /// <summary>Light and alpha of the whole picture, rows from the top.</summary>
        internal byte[] Rgba { get; init; } = [];
    }

    private static readonly Lazy<Sheet> Ours = new(Load);

    public static Sheet Letters => Ours.Value;

    private static Sheet Load()
    {
        using var s = typeof(TitleLetters).Assembly.GetManifestResourceStream("TitleLetters.bin") ?? throw new InvalidOperationException("В комплекте нет букв меню (TitleLetters.bin)");
        using var r = new BinaryReader(new BrotliStream(s, CompressionMode.Decompress));
        if (r.ReadString() != "ECKTL1")
            throw new InvalidDataException("TitleLetters.bin: не тот файл");
        int cw = r.ReadInt32(), ch = r.ReadInt32(), left = r.ReadInt32(), foot = r.ReadInt32(), columns = r.ReadInt32(), rows = r.ReadInt32();
        var codes = GameText.Encode(r.ReadString()) ?? throw new InvalidDataException("TitleLetters.bin: чужие буквы");
        if (cw * columns > Sheet.Side || ch * rows > Sheet.Side || codes.Length > columns * rows)
            throw new InvalidDataException("TitleLetters.bin: буквы не помещаются");
        var letters = codes.Select((c, i) => new Letter(c, i, r.ReadUInt16())).ToList();
        var light = codes.Select(_ => r.ReadBytes(cw * ch)).ToList();
        var alpha = codes.Select(_ => r.ReadBytes(cw * ch)).ToList();
        var rgba = new byte[Sheet.Side * Sheet.Side * 4];
        for (int i = 0; i < codes.Length; i++)
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++)
                {
                    int to = ((i / columns * ch + y) * Sheet.Side + i % columns * cw + x) * 4;
                    rgba[to] = rgba[to + 1] = rgba[to + 2] = light[i][y * cw + x];
                    rgba[to + 3] = alpha[i][y * cw + x];
                }
        return new Sheet(cw, ch, left, foot, columns, rows, letters) { Rgba = rgba };
    }

    /// <summary>The picture for a copy of this game, of the kind its own title font has; null — the game has no such font.</summary>
    public static BuiltLevel? Picture(GameData game)
    {
        if (game.FindEntry(GameFont) == null)
            return null;
        var own = RfiTexture.Parse(game.Read(GameFont));
        if (own.Format != RfiPixelFormat.La8 || own.MipCount != 1)
            return null;
        var header = own.Header with { Width = Sheet.Side, Height = Sheet.Side, UnpackedSize = (uint)RfiFormats.LevelSize(own.Format, Sheet.Side, Sheet.Side) };
        return new BuiltLevel("fonts", Target, RfiWriter.Shaped(header, Letters.Rgba, Sheet.Side, Sheet.Side), Letters.Letters.Count) { Title = "Русские буквы меню", Adds = true };
    }
}
