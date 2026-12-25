using System.Text;

namespace Eck.Core.Formats.Rdb;

/// <summary>
/// Text as the game stores it (item names and descriptions, <c>objstrings.rdb</c>): one byte a letter, Windows-1252
/// (the game's own font), line breaks CRLF. Russian letters go as Windows-1251 bytes: the community's Russian
/// translation redraws those cells of the font (<see cref="Fonts.PixelFont"/>); without it the game shows Latin
/// letters with accents in their place.
/// <para>
/// How the game shows a description (FUN_1001f0f30, the item's tooltip): one starting with a lowercase letter is a
/// noun phrase — the game puts "A"/"An" before it and, for a thing with quality and condition, the words of them
/// ("falchion" → "A … falchion in great condition"); a sentence ending with " [sq]" or " [sc]" gets "It is …" (quality
/// and condition, condition only); byte 0x10 marks where the quality words go ("A pair of \x10 plate greaves.").
/// The editor shows that byte as <see cref="QualityToken"/>. Only weapons and garments have a quality: at the end of a shield's
/// description the game leaves " ]" of " [sc]" (seen in the game, 0.9.49; <see cref="RatingMark"/>).
/// </para>
/// </summary>
public static class GameText
{
    /// <summary>The game's mark of the place of the quality words in a description.</summary>
    public const char QualityMark = '\x10';

    /// <summary>How the editor and the project write <see cref="QualityMark"/>.</summary>
    public const string QualityToken = "{качество}", EnglishToken = "{quality}";

    /// <summary>The mark at the end of a description that asks for words of quality and condition («[sq]», «[sc]», «[pq]»); null — none.</summary>
    public static string? RatingMark(string? text) =>
        text?.TrimEnd().TrimEnd('.') is { Length: > 4 } t && t[^1] == ']' && t[^4] == '[' && char.IsAsciiLetterLower(t[^3]) && char.IsAsciiLetterLower(t[^2]) ? t[^4..] : null;

    /// <summary>The text as the editor shows it: the quality mark as <see cref="QualityToken"/>.</summary>
    public static string Shown(string text) => text.Replace(QualityMark.ToString(), Language.Tongue.English ? EnglishToken : QualityToken);

    /// <summary>The (normalized) text as the game stores it: <see cref="QualityToken"/> as the mark byte.</summary>
    public static string ToGame(string text) => Normalize(text).Replace(QualityToken, QualityMark.ToString()).Replace(EnglishToken, QualityMark.ToString());

    private static readonly Encoding Western = Page(1252);
    private static readonly Encoding Cyrillic = Page(1251);

    private static Encoding Page(int codePage)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    }

    /// <summary>Trimmed, every line break as CRLF (as the game's descriptions have them).</summary>
    public static string Normalize(string text) =>
        text.Trim().Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

    /// <summary>Whether the text has Russian letters (they need the Russian translation of the game).</summary>
    public static bool HasRussian(string text) => text.Replace(QualityToken, "").Any(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё');

    /// <summary>
    /// Why the text cannot go into the game (null when it can): empty, longer than <paramref name="max"/>, a line break
    /// where none may be, other control characters, letters neither code page of the game has. The quality mark
    /// (<see cref="QualityToken"/>) may stand in a description (<paramref name="lines"/>) only, once.
    /// </summary>
    public static string? Problem(string text, int max, bool lines)
    {
        var t = ToGame(text);
        if (t.Length == 0)
            return "пустой текст";
        if (t.Length > max)
            return $"длиннее {max} знаков ({t.Length})";
        if (!lines && t.Contains('\n'))
            return "перенос строки в названии";
        int marks = t.Count(c => c == QualityMark);
        if (marks > 0 && !lines)
            return $"метка {QualityToken} бывает только в описании";
        if (marks > 1)
            return $"метка {QualityToken} — не больше одной";
        if (t.Any(c => c < ' ' && c is not '\r' and not '\n' and not QualityMark))
            return "служебные знаки в тексте";
        return Encode(t) == null ? "в тексте есть знаки, которых нет в шрифте игры (можно латиницу и русские буквы)" : null;
    }

    /// <summary>
    /// The code page of texts of the game: Windows-1251 when one byte in twenty or more is a Russian letter of it (a translated
    /// game), else Windows-1252 (its few accents: «façade»).
    /// </summary>
    public static Encoding PageOf(ReadOnlySpan<byte> texts)
    {
        int high = 0;
        foreach (byte b in texts)
            high += b >= 0xC0 ? 1 : 0;
        return high * 20 > texts.Length ? Cyrillic : Western;
    }

    /// <summary>One text of the game's or of the kit's own: Russian when half of its letters are Russian ones of Windows-1251, else Windows-1252.</summary>
    public static string Read(ReadOnlySpan<byte> text)
    {
        int high = 0, letters = 0;
        foreach (byte b in text)
        {
            high += b >= 0xC0 || b is 0xA8 or 0xB8 ? 1 : 0;
            letters += b >= 0xC0 || b is 0xA8 or 0xB8 || (b | 32) is >= (byte)'a' and <= (byte)'z' ? 1 : 0;
        }
        return high * 2 > letters ? Cyrillic.GetString(text) : RdbStrings.Cp1252(text);
    }

    /// <summary>The game's bytes of the (normalized) text: Windows-1252 when it holds every letter, else Windows-1251; null when neither does.</summary>
    public static byte[]? Encode(string text)
    {
        foreach (var page in new[] { Western, Cyrillic })
        {
            try
            {
                return page.GetBytes(text);
            }
            catch (EncoderFallbackException)
            {
            }
        }
        return null;
    }
}
