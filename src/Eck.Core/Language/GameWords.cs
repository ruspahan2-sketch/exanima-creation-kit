using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Fonts;
using Eck.Core.Game;
using Eck.Core.Levels;

namespace Eck.Core.Language;

/// <summary>The language the game speaks in a copy of the kit's.</summary>
public enum GameLanguage
{
    Russian = 1,
    English = 2,
}

/// <summary>
/// The game in Russian (0.9.59): the kit's own translation of its words — the constants of the exe, the names in its tables, the texts of its data. The kit
/// has no English text of the game: a text is known by its length and CRC-32, a constant also by its place in V 0.9.5.2g and by the places that point at
/// it. Nothing of the game is changed on the disk: the module of the copy (<c>src/Eck.Runtime/eck_words.c</c>) reads <see cref="FileName"/>, compares
/// every word with what the game has, and only then turns the pointers to the Russian ones — and back, when the player chooses English in the settings of the game.
/// </summary>
public sealed class GameWords
{
    /// <summary>The file beside the exe of the copy that the module reads.</summary>
    public const string FileName = "eck_words.bin";
    /// <summary>What the player chose in the settings of the game («ru», «en»); in the copy's <c>Userdata</c>.</summary>
    public const string ChoiceFile = "eck_language.txt";

    /// <param name="Rva">The first letter of the constant (its length and its count of owners lie before it).</param>
    /// <param name="Places">The places that point at it: operands of 32 bits (<c>lea</c>) and pointers.</param>
    public sealed record Constant(uint Rva, int Length, uint Crc, IReadOnlyList<(uint Rva, bool Pointer)> Places, string Russian);

    /// <summary>A name in a table of the exe, char[16].</summary>
    public sealed record ShortName(uint Rva, int Length, uint Crc, string Russian);

    /// <param name="Gender">m, f, n, p — of the thing the text names; null — nobody asks.</param>
    public sealed record Text(int Length, uint Crc, char? Gender, string Russian);

    public IReadOnlyList<Constant> Constants { get; private init; } = [];
    public IReadOnlyList<ShortName> Names { get; private init; } = [];
    public IReadOnlyList<Text> Texts { get; private init; } = [];
    /// <summary>What the module puts the descriptions of things together from: how well they are made, in what condition they are.</summary>
    public IReadOnlyDictionary<string, string> Phrases { get; private init; } = new Dictionary<string, string>();

    /// <summary>The phrases in the order the module knows them.</summary>
    public static IReadOnlyList<string> PhraseOrder { get; } =
    [
        .. Enumerable.Range(1, 8).Select(i => "w" + i), .. Enumerable.Range(0, 15).Select(i => "q" + i), .. Enumerable.Range(0, 11).Select(i => "a" + i),
        .. Enumerable.Range(0, 10).Select(i => "b" + i), .. Enumerable.Range(0, 8).Select(i => "k" + i), .. Enumerable.Range(0, 6).Select(i => "d" + i),
        "made", "it", "and", "but", "language", "russian", "english",
    ];

    private static readonly Encoding Cyrillic = Page();

    private static Encoding Page()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    private static readonly Lazy<GameWords> Ours = new(() =>
    {
        using var s = typeof(GameWords).Assembly.GetManifestResourceStream("GameWords.tsv") ?? throw new InvalidOperationException("В комплекте нет перевода игры (GameWords.tsv)");
        using var r = new StreamReader(s, Encoding.UTF8);
        return Parse(r.ReadToEnd());
    });

    /// <summary>The translation of the kit.</summary>
    public static GameWords Kit => Ours.Value;

    public static GameWords Parse(string table)
    {
        var constants = new List<Constant>();
        var names = new List<ShortName>();
        var texts = new List<Text>();
        var phrases = new Dictionary<string, string>(StringComparer.Ordinal);
        static uint Hex(ReadOnlySpan<char> s) => uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
        foreach (var row in table.Split('\n'))
        {
            // (git may give the table lines of Windows)
            var line = row.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;
            var f = line.Split('\t');
            switch (f[0])
            {
                case "c":
                    constants.Add(new Constant(Hex(f[1]), Int(f[2]), Hex(f[3]), f[4].Split(',').Select(p => (Hex(p.AsSpan(1)), p[0] == 'p')).ToList(), Unescape(f[5])));
                    break;
                case "n":
                    names.Add(new ShortName(Hex(f[1]), Int(f[2]), Hex(f[3]), Unescape(f[4])));
                    break;
                case "t":
                    texts.Add(new Text(Int(f[1]), Hex(f[2]), f[3].Length > 0 ? f[3][0] : null, Unescape(f[4])));
                    break;
                case "p":
                    phrases[f[1]] = Unescape(f[2]);
                    break;
                default:
                    throw new InvalidDataException("GameWords.tsv: строка «" + f[0] + "»");
            }
        }
        return new GameWords { Constants = constants, Names = names, Texts = texts, Phrases = phrases };
    }

    private static string Unescape(string s)
    {
        if (!s.Contains('\\'))
            return s;
        var t = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
            t.Append(s[i] != '\\' ? s[i] : s[++i] switch { 'r' => '\r', 'n' => '\n', 't' => '\t', 'p' => '\x10', _ => '\\' });
        return t.ToString();
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++)
            c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1;
        return c;
    }).ToArray();

    public static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint c = uint.MaxValue;
        foreach (byte b in bytes)
            c = c >> 8 ^ CrcTable[(byte)(c ^ b)];
        return ~c;
    }

    /// <summary>The Russian for an English text of the game's data; null — the kit has none.</summary>
    public string? Russian(string english)
    {
        var b = Encoding.GetEncoding(1252).GetBytes(english);
        uint crc = Crc(b);
        return Texts.FirstOrDefault(t => t.Length == b.Length && t.Crc == crc)?.Russian;
    }

    /// <summary>
    /// Why the game of this exe cannot be made to speak Russian by the kit; null — it can: every constant and every place that points at it are as in V 0.9.5.2g.
    /// (A game with somebody else's translation has other words there: it speaks Russian already, and the kit leaves it alone.)
    /// </summary>
    public string? Problem(ReadOnlySpan<byte> exe)
    {
        var image = new ExeImage(exe);
        int wrong = 0;
        foreach (var c in Constants)
        {
            int at = image.Offset(c.Rva);
            if (at < 24 || at + c.Length >= exe.Length || BinaryPrimitives.ReadInt64LittleEndian(exe[(at - 8)..]) != c.Length || Crc(exe.Slice(at, c.Length)) != c.Crc)
            {
                wrong++;
                continue;
            }
            foreach (var (rva, pointer) in c.Places)
            {
                int p = image.Offset(rva);
                long to = p < 0 || p + 8 > exe.Length ? 0 : pointer ? BinaryPrimitives.ReadInt64LittleEndian(exe[p..]) - (long)image.Base : rva + 4L + BinaryPrimitives.ReadInt32LittleEndian(exe[p..]);
                if (to != c.Rva)
                    wrong++;
            }
        }
        foreach (var n in Names)
        {
            int at = image.Offset(n.Rva);
            if (at < 0 || at + 16 > exe.Length || Crc(exe.Slice(at, n.Length)) != n.Crc || exe[at + n.Length] != 0)
                wrong++;
        }
        return wrong == 0 ? null : $"слова игры не те, что в V 0.9.5.2g (отличий: {wrong}): у игры уже есть перевод или это другая её сборка";
    }

    /// <summary>The file for the module: the words with their places, the texts sorted by their CRC, the phrases, the letters of the menu.</summary>
    public byte[] Write(GameLanguage language, bool titles)
    {
        var strings = new MemoryStream();
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        int Put(string s)
        {
            if (known.TryGetValue(s, out int at))
                return at;
            var b = Cyrillic.GetBytes(s);
            at = (int)strings.Length;
            strings.Write(BitConverter.GetBytes(b.Length));
            strings.Write(b);
            strings.WriteByte(0);
            while (strings.Length % 4 != 0)
                strings.WriteByte(0);
            return known[s] = at;
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var letters = titles ? TitleLetters.Letters : null;
        w.Write("ECKWORD1"u8);
        w.Write((int)language);
        w.Write(titles ? 1 : 0);
        w.Write(Constants.Count);
        w.Write(Constants.Sum(c => c.Places.Count));
        w.Write(Names.Count);
        w.Write(Texts.Count);
        w.Write(PhraseOrder.Count);
        w.Write(letters?.Letters.Count ?? 0);
        int first = 0;
        foreach (var c in Constants)
        {
            w.Write(c.Rva);
            w.Write(c.Length);
            w.Write(c.Crc);
            w.Write(first);
            w.Write(c.Places.Count);
            w.Write(Put(c.Russian));
            first += c.Places.Count;
        }
        foreach (var (rva, pointer) in Constants.SelectMany(c => c.Places))
        {
            w.Write(rva);
            w.Write(pointer ? 1 : 0);
        }
        foreach (var n in Names)
        {
            var b = Cyrillic.GetBytes(n.Russian);
            if (b.Length > 15)
                throw new InvalidDataException($"«{n.Russian}» длиннее 15 букв");
            w.Write(n.Rva);
            w.Write(n.Length);
            w.Write(n.Crc);
            w.Write(b);
            w.Write(new byte[16 - b.Length]);
        }
        foreach (var t in Texts.OrderBy(t => t.Crc).ThenBy(t => t.Length))
        {
            w.Write(t.Crc);
            w.Write(t.Length);
            w.Write(t.Gender is { } g ? "mfnp".IndexOf(g) + 1 : 0);
            w.Write(Put(t.Russian));
        }
        foreach (var p in PhraseOrder)
            w.Write(Put(Phrases.TryGetValue(p, out var s) ? s : throw new InvalidDataException("GameWords.tsv: нет фразы " + p)));
        if (letters != null)
        {
            foreach (int n in new[] { letters.CellWidth, letters.CellHeight, letters.Left, letters.Base, letters.Columns, letters.Rows, TitleLetters.Sheet.Side })
                w.Write(n);
            w.Write(Encoding.ASCII.GetBytes(TitleLetters.Target.Entry.PadRight(16, '\0')));
            foreach (var l in letters.Letters)
            {
                w.Write((ushort)l.Code);
                w.Write((ushort)l.Cell);
                w.Write(l.Advance);
            }
        }
        w.Write((int)strings.Length);
        strings.Position = 0;
        strings.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The file of the words for a copy of this game; <paramref name="levels"/> gets the letters of the menu. The other letters are not here: the copy needs
    /// <see cref="RussianLetters.AddTo(GameData, List{BuiltLevel})"/> too. Null — the game cannot be made to speak Russian (<paramref name="why"/> says why).
    /// </summary>
    public static byte[]? ForCopy(GameData game, List<BuiltLevel> levels, GameLanguage language, out string? why)
    {
        why = Kit.Problem(File.ReadAllBytes(Path.Combine(game.Install.Directory, GameInstall.ExeName))) ?? RussianLetters.Problem(game);
        if (why != null)
            return null;
        var title = TitleLetters.Picture(game);
        if (title != null && levels.All(l => !l.Target.Equals(title.Target)))
            levels.Add(title);
        return Kit.Write(language, title != null);
    }

    /// <summary>The files of the kit's own for a copy, with this one among them.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? words) =>
        words == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [FileName] = words };
}
