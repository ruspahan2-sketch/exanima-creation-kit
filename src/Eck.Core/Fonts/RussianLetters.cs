using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfi;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Core.Talk;

namespace Eck.Core.Fonts;

/// <summary>
/// Russian letters in the game's own font (0.9.52): the English game draws bytes 0xC0…0xFF as Western letters with accents, so a Russian text
/// of an author came out as «Ðûâîê». A copy with such texts gets pictures of the font where those cells are Russian (Windows-1251, as the
/// Russian translation of the game has them) and the widths of the letters. The letters are of Linux Biolinum (OFL, docs/licenses), brought to
/// the height, width and weight of the game's (<c>research/tools/CyrFont</c>); the game's own letters stay as they are. A game with the translation
/// has its letters and is left alone.
/// </summary>
public static class RussianLetters
{
    /// <summary>The licence of the letters goes with every copy that has them.</summary>
    public const string LicenceFile = "RussianLetters-OFL-1.1.txt";

    public static byte[] Licence()
    {
        using var s = typeof(RussianLetters).Assembly.GetManifestResourceStream("RussianLetters.txt")!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The picture of the font that lies in a package; the other five are in the exe.</summary>
    public static readonly AssetPath BaseFont = new("Resource.rpk", "fontbase24r.rfi");

    /// <summary>A picture inside the exe of V 0.9.5.2g: where it is and how much room it has (its resource).</summary>
    private static readonly (string Name, int Offset, int Room)[] Pictures =
    [
        ("RayForm06R", 0x3ac454, 12769), ("RayForm08R", 0x3af638, 16056), ("RayForm10R", 0x3b34f0, 21809), ("RayForm12R", 0x3b8a24, 27387), ("RayForm16R", 0x3bf520, 49083),
    ];

    /// <summary>
    /// The records of the fonts: the numbers of the font, its name (16 letters), then how much wider or narrower than usual each of its 256 letters is (i16).
    /// (Till 0.9.58 the widths were taken for those of the next font: the largest one had no widths of Russian letters at all.)
    /// </summary>
    private static readonly (string Picture, int Offset, string Name)[] Widths =
    [
        ("RayForm06R", 0x2aa940, "Rayform06R_rfi"), ("RayForm08R", 0x2aaba0, "Rayform08R_rfi"), ("RayForm10R", 0x2aae00, "Rayform10R_rfi"), ("RayForm12R", 0x2ab060, "Rayform12R_rfi"),
        ("RayForm16R", 0x2ab2c0, "Rayform16R_rfi"), ("fontbase24r", 0x2ab520, "fontbase24r.rfi"),
    ];

    /// <summary>¼ ½ ¾ ‰ Œ œ Ž ž Š š Ÿ ƒ ¤ ¥ ¢ ‡ † ª ˆ ˜ ¿ ¡ ¦ µ ¶ ¬ ¯ — in the order they are given up.</summary>
    private static readonly byte[] Spare = [0xBC, 0xBD, 0xBE, 0x89, 0x8C, 0x9C, 0x8E, 0x9E, 0x8A, 0x9A, 0x9F, 0x83, 0xA4, 0xA5, 0xA2, 0x87, 0x86, 0xAA, 0x88, 0x98, 0xBF, 0xA1, 0xA6, 0xB5, 0xB6, 0xAC, 0xAF];

    private sealed record Sheet(int CellWidth, int CellHeight, Dictionary<int, byte[]> Cells);

    private static readonly Lazy<Dictionary<string, Sheet>> Ours = new(Load);

    private static Dictionary<string, Sheet> Load()
    {
        using var s = typeof(RussianLetters).Assembly.GetManifestResourceStream("RussianLetters.bin") ?? throw new InvalidOperationException("В комплекте нет русских букв (RussianLetters.bin)");
        using var r = new BinaryReader(new BrotliStream(s, CompressionMode.Decompress));
        if (r.ReadString() != "ECKRU1")
            throw new InvalidDataException("RussianLetters.bin: не тот файл");
        var codes = GameText.Encode(r.ReadString()) ?? throw new InvalidDataException("RussianLetters.bin: чужие буквы");
        var sheets = new Dictionary<string, Sheet>(StringComparer.Ordinal);
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string name = r.ReadString();
            int w = r.ReadInt32(), h = r.ReadInt32();
            sheets[name] = new Sheet(w, h, codes.ToDictionary(c => (int)c, _ => r.ReadBytes(w * h)));
        }
        return sheets;
    }

    /// <summary>Whether a project has texts of its author's in Russian: names of things, powers, abilities, words of talks and of events.</summary>
    public static bool Wanted(EckProject project)
    {
        static bool Has(string? s) => s != null && GameText.HasRussian(s);
        var items = ItemEdits.Load(project);
        return AbilityEdits.Load(project).Any(a => Has(a.Name) || Has(a.Description) || a.Nodes.Any(n => Has(n.Text("text")))) ||
               PowerKey.FileDomains.Any(d => PowerEdits.ProjectTree(project, d)?.TextCodePage == 1251) ||
               items.Items.Any(i => Has(i.Title) || Has(i.Description)) || items.Own?.Any(o => Has(o.Name)) == true ||
               TalkEdits.Load(project).Any(t => t.Topics.SelectMany(x => x.AllLines()).SelectMany(l => l.Texts).Any(x => Has(x.Text))) ||
               Rules.RuleEdits.LoadAll(project).Any(s => s.Rules.Any(r => !r.Off && r.Nodes.Any(n => Has(n.Text("text"))))) ||
               // (what the module says to one who trades is Russian whatever the names are)
               Trade.TradeEdits.Load(project).Levels.Any(l => l.Traders.Count > 0);
    }

    /// <summary>
    /// What makes the exe of a copy of this game draw Russian letters: its pictures of the font and their widths. Empty — it draws them already,
    /// or it is not the exe the places are known for.
    /// </summary>
    public static List<ExePatch> Patches(GameData game)
    {
        var exe = File.ReadAllBytes(Path.Combine(game.Install.Directory, Game.GameInstall.ExeName));
        var list = new List<ExePatch>();
        var fonts = new Dictionary<string, RfiTexture>(StringComparer.Ordinal);
        foreach (var (name, offset, room) in Pictures)
        {
            if (offset + room > exe.Length || !RfiHeader.LooksLikeRfi(exe.AsSpan(offset)))
                return [];
            var t = RfiTexture.Parse(exe.AsSpan(offset, room));
            var ours = Ours.Value[name];
            if (t.Format != RfiPixelFormat.A8 || t.Width != ours.CellWidth * 16 || t.Height != ours.CellHeight * 16 || PixelFont.FromTexture(t).HasCyrillic)
                return [];
            // letters with more strokes take more room than those with accents: signs neither the game's texts nor Russian ones have make way
            int spare = 0;
            var file = With(t, ours);
            while (file.Length > room && spare < Spare.Length)
                file = With(t, ours, ++spare);
            if (file.Length > room)
                throw new InvalidDataException($"Русские буквы не помещаются в {name}: {file.Length} байт, места {room}");
            Diagnostics.Log.Debug("fonts", $"{name}: {file.Length} байт из {room}, убрано знаков {spare}");
            fonts[name] = t;
            if (fonts.Count == 1 && game.FindEntry(BaseFont) != null)
                fonts["fontbase24r"] = RfiTexture.Parse(game.Read(BaseFont));
            list.Add(new ExePatch("R" + name[^3..], offset, $"Russian letters in {name}", exe.AsSpan(offset, file.Length).ToArray(), file));
        }
        foreach (var (picture, offset, name) in Widths)
        {
            if (Encoding.ASCII.GetString(exe, offset - 0x10, 16).TrimEnd('\0') != name)
                return [];
            var original = exe.AsSpan(offset, 0x200).ToArray();
            if (fonts.TryGetValue(picture, out var font) && font.Width == Ours.Value[picture].CellWidth * 16)
                list.Add(new ExePatch("W" + picture[^3..], offset, $"widths of Russian letters in {picture}", original, NewWidths(original, font, Ours.Value[picture])));
        }
        return list;
    }

    /// <summary>Why Russian texts are not seen in copies of this game; null — they are: the game has the letters, or the kit draws them.</summary>
    public static string? Problem(GameData game)
    {
        if (GameFontSource.FromExe(Path.Combine(game.Install.Directory, Game.GameInstall.ExeName)) is { HasCyrillic: true } || Patches(game).Count > 0 && game.Install.Version.IsKnown)
            return null;
        return "Русские буквы игра не покажет: у вас другая её сборка, а комплект знает, где лежит шрифт, только в V 0.9.5.2g.";
    }

    /// <summary>For a copy of the game with a project's changes: when it has Russian texts, the picture of the font goes to <paramref name="levels"/>, what the exe needs comes back.</summary>
    public static List<ExePatch> AddTo(GameData game, EckProject project, List<BuiltLevel> levels) => Wanted(project) ? AddTo(game, levels) : [];

    /// <summary>The same without asking a project (the texts are of a mod).</summary>
    public static List<ExePatch> AddTo(GameData game, List<BuiltLevel> levels)
    {
        // (the author's own picture of the font stays)
        if (levels.All(l => !l.Target.Equals(BaseFont)) && Base(game) is { } picture)
            levels.Add(picture);
        return Patches(game);
    }

    /// <summary>The package's picture of the font with Russian letters; null — it has them.</summary>
    public static BuiltLevel? Base(GameData game)
    {
        if (game.FindEntry(BaseFont) == null)
            return null;
        var t = RfiTexture.Parse(game.Read(BaseFont));
        var ours = Ours.Value["fontbase24r"];
        if (t.Format != RfiPixelFormat.A8 || t.Width != ours.CellWidth * 16 || t.Height != ours.CellHeight * 16 || PixelFont.FromTexture(t).HasCyrillic)
            return null;
        return new BuiltLevel("fonts", BaseFont, With(t, ours), ours.Cells.Count) { Title = "Русские буквы в шрифте игры" };
    }

    private static (int X, int Y) CellAt(Sheet s, int code) => (code % 16 * s.CellWidth, (15 - code / 16) * s.CellHeight);

    /// <summary>The file of a picture with our letters in their cells; the rows of the file go from the bottom.</summary>
    private static byte[] With(RfiTexture game, Sheet ours, int spare = 0)
    {
        var level = game.Level(0);
        var masks = game.Data.AsSpan(level.Offset, level.Size).ToArray();
        foreach (int code in Spare.Take(spare))
        {
            var (x, y) = CellAt(ours, code);
            for (int row = 0; row < ours.CellHeight; row++)
                masks.AsSpan((game.Height - 1 - y - row) * game.Width + x, ours.CellWidth).Clear();
        }
        foreach (var (code, cell) in ours.Cells)
        {
            var (x, y) = CellAt(ours, code);
            for (int row = 0; row < ours.CellHeight; row++)
                cell.AsSpan(row * ours.CellWidth, ours.CellWidth).CopyTo(masks.AsSpan((game.Height - 1 - y - row) * game.Width + x));
        }
        var payload = game.Header.IsRle ? RfiRle.Encode(masks, 1) : masks;
        var file = new byte[RfiHeader.Size + payload.Length];
        game.Header.WriteTo(file);
        payload.CopyTo(file.AsSpan(RfiHeader.Size));
        return file;
    }

    /// <summary>
    /// The widths of our letters: what the game's own Latin letters say about how wide a letter is by where its picture ends (a straight line
    /// through all fifty-two).
    /// </summary>
    private static byte[] NewWidths(byte[] record, RfiTexture game, Sheet ours)
    {
        var known = new List<(double End, double Width)>();
        var level = game.Level(0);
        var masks = game.Data.AsSpan(level.Offset, level.Size).ToArray();
        foreach (int code in Enumerable.Range('A', 26).Concat(Enumerable.Range('a', 26)))
        {
            var (x, y) = CellAt(ours, code);
            var cell = new byte[ours.CellWidth * ours.CellHeight];
            for (int row = 0; row < ours.CellHeight; row++)
                masks.AsSpan((game.Height - 1 - y - row) * game.Width + x, ours.CellWidth).CopyTo(cell.AsSpan(row * ours.CellWidth));
            known.Add((End(cell, ours.CellWidth), BinaryPrimitives.ReadInt16LittleEndian(record.AsSpan(code * 2))));
        }
        double mx = known.Average(k => k.End), my = known.Average(k => k.Width);
        double slope = known.Sum(k => (k.End - mx) * (k.Width - my)) / known.Sum(k => (k.End - mx) * (k.End - mx));
        var made = (byte[])record.Clone();
        foreach (var (code, cell) in ours.Cells)
            BinaryPrimitives.WriteInt16LittleEndian(made.AsSpan(code * 2), (short)Math.Round(my + slope * (End(cell, ours.CellWidth) - mx)));
        return made;
    }

    /// <summary>Where the ink of a letter ends, pixels from the left side of its cell.</summary>
    private static double End(byte[] cell, int width)
    {
        double end = 0;
        for (int i = 0; i < cell.Length; i++)
            if (cell[i] > 40)
                end = Math.Max(end, i % width + 1);
        return end;
    }
}
