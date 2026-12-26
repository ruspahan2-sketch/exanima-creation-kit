using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace Eck.Core.Language;

/// <summary>
/// The kit's own interface in English (0.9.60, the user's point 36). The sources speak Russian; what is about to be shown is looked up here: a whole text, or
/// a template with its values («Выбрано {0} из {1}»), values are looked up the same way. The table is <c>EditorWords.tsv</c>: the templates are taken out of the
/// sources by <c>research/tools/TongueMaker</c>. Nothing is found — the text stays Russian: names the user gave are theirs.
/// </summary>
public static class Tongue
{
    private static volatile bool _english;

    /// <summary>The interface is English now.</summary>
    public static bool English => _english;

    /// <summary>The language of the interface has been changed: what is on the screen is to be asked for again.</summary>
    public static event Action? Changed;

    public static void Speak(bool english)
    {
        if (_english == english)
            return;
        _english = english;
        Changed?.Invoke();
    }

    /// <summary>What a program speaks when nobody has chosen: Russian where Windows does (or a language beside it), else English.</summary>
    public static bool EnglishAtFirst =>
        System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName is not ("ru" or "uk" or "be" or "kk" or "ky" or "uz" or "hy" or "tg");

    /// <summary>What to show for a text of the kit's: the text itself, or its English.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? T(string? text) =>
        text is [OwnMark, ..] ? Whole(text[1..]) : !_english || text == null || !HasRussian(text) ? text : Ours.Value.Translate(text);

    public static bool HasRussian(string s)
    {
        foreach (char c in s)
            if (c is >= 'А' and <= 'я' or 'Ё' or 'ё')
                return true;
        return false;
    }

    private static readonly Lazy<TongueBook> Ours = new(() =>
    {
        using var s = typeof(Tongue).Assembly.GetManifestResourceStream("EditorWords.tsv") ?? throw new InvalidOperationException("В комплекте нет английского (EditorWords.tsv)");
        using var r = new StreamReader(s, Encoding.UTF8);
        return new TongueBook(r.ReadToEnd());
    });

    /// <summary>The table of the kit.</summary>
    public static TongueBook Kit => Ours.Value;

    /// <summary>
    /// Words of somebody who is not the kit — what the author of a mod says of it: whole in English, when the table has them (the kit's own mods), else as they were written; never half of each. The mark goes no farther than
    /// <see cref="T"/>.
    /// </summary>
    public static string Own(string text) => HasRussian(text) ? OwnMark + text : text;

    public const char OwnMark = '\u2063';

    /// <summary>
    /// An author's words as the screen shows them now. Written in both languages, line under line, they are read in the one that is spoken; else the English of the text when there is one for all of it, else the text.
    /// </summary>
    public static string Whole(string text)
    {
        var lines = text.Split('\n');
        // (a line of words, not an address or a name)
        static bool English_(string s) => !HasRussian(s) && s.Split(' ').Count(w => w.Any(char.IsAsciiLetter)) >= 5;
        if (lines.Any(HasRussian) && lines.Any(English_))
            text = string.Join('\n', lines.Where(l => !(English ? HasRussian(l) : English_(l)))).Trim('\r', '\n');
        return T(text) is var made && HasRussian(made) ? text : made;
    }
}

/// <summary>A table of texts and templates: Russian, a tab, English.</summary>
public sealed class TongueBook
{
    private sealed record Template(string Russian, string[] Parts, string English, int Letters);

    private readonly Dictionary<string, string> _whole = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Template>> _byStart = new(StringComparer.Ordinal);
    private readonly List<Template> _loose = [];
    /// <summary>What has been asked already: whole texts, pieces of them.</summary>
    private readonly ConcurrentDictionary<string, string> _known = new(StringComparer.Ordinal), _pieces = new(StringComparer.Ordinal);

    /// <summary>Texts and templates, as the table has them.</summary>
    public IReadOnlyList<(string Russian, string English)> Rows { get; }

    private const int StartLength = 3, Deep = 60, MostKnown = 30_000;

    public TongueBook(string table)
    {
        var rows = new List<(string, string)>();
        foreach (var row in table.Split('\n'))
        {
            var line = row.TrimEnd('\r');
            int tab = line.IndexOf('\t');
            if (tab <= 0 || line[0] == '#')
                continue;
            string ru = line[..tab], en = line[(tab + 1)..];
            // («-»: a text of the sources that is never shown)
            if (en == "-")
                continue;
            rows.Add((ru, en));
        }
        foreach (var (ru, en) in rows)
            Put(ru, en);
        // «: одной неприязни не хватает», «({0} км/ч)»: the rest of a sentence is met without the marks before it too, unless the table has it so
        foreach (var (ru, en) in rows)
        {
            int marks = ru.Length - ru.TrimStart(Marks).Length;
            if (marks == 0 || marks > en.Length || en.Length - en.TrimStart(Marks).Length < 1)
                continue;
            string rest = ru[marks..], restEn = en.TrimStart(Marks);
            if (!_whole.ContainsKey(Plain(rest)))
                Put(rest, restEn);
        }
        // «Вид: » — the beginning of a line, too, without what joins it to the rest
        foreach (var (ru, en) in rows.Where(r => r.Item1.EndsWith(": ", StringComparison.Ordinal) && r.Item2.EndsWith(": ", StringComparison.Ordinal)))
            if (!_whole.ContainsKey(Plain(ru[..^2])))
                Put(ru[..^2], en[..^2]);
        Rows = rows;

        void Put(string ru, string en)
        {
            if (!Regex.IsMatch(ru, @"(?<!\{)(?:\{\{)*\{\d+\}"))
            {
                _whole[Plain(ru)] = Plain(en);
                return;
            }
            var parts = Regex.Split(ru, @"(?<=(?:^|[^{])(?:\{\{)*)\{\d+\}").Select(Plain).ToArray();
            int letters = parts.Sum(p => p.Count(char.IsLetter));
            if (letters == 0)
                return;
            var t = new Template(ru, parts, en, letters);
            if (parts[0].Length >= StartLength)
                (_byStart.TryGetValue(parts[0][..StartLength], out var list) ? list : _byStart[parts[0][..StartLength]] = []).Add(t);
            else
                _loose.Add(t);
        }
    }

    private static readonly char[] Marks = [' ', ':', ',', ';', '.', '(', '—', '·', '…'];

    private static string Plain(string s) => s.Replace("{{", "{").Replace("}}", "}");

    public string Translate(string text)
    {
        if (_known.TryGetValue(text, out var known))
            return known;
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var core = lines[i].Trim(' ', '\r', '\t');
            if (core.Length == 0 || !Tongue.HasRussian(core))
                continue;
            int at = lines[i].IndexOf(core, StringComparison.Ordinal);
            lines[i] = lines[i][..at] + Line(core) + lines[i][(at + core.Length)..];
        }
        var made = string.Join('\n', lines);
        // «Взрыв (Blast)» — the kit's word and the game's beside it — is one word in English
        if (made != text)
            made = Regex.Replace(made.Replace('«', '“').Replace('»', '”'), @"(?<![\p{L}\d])([\p{L}][\p{L} '’-]*) \(\1\)", "$1", RegexOptions.IgnoreCase);
        if (_known.Count > MostKnown || _pieces.Count > MostKnown)
        {
            _known.Clear();
            _pieces.Clear();
        }
        return _known[text] = made;
    }

    private static readonly Regex Quoted = new("«([^«»]+)»");

    /// <summary>
    /// One line. A name in quotes that the table does not have — a mod somebody has made, a hero — stays as it was written: «Сохранение и загрузка» became “Save and загрузка”, which is neither language.
    /// </summary>
    private string Line(string core)
    {
        var made = Piece(core, 0);
        if (Left(made) == 0 || !core.Contains('«'))
            return made;
        var own = new List<string>();
        var without = Quoted.Replace(core, m =>
        {
            var name = m.Groups[1].Value;
            if (!Tongue.HasRussian(name) || Left(Piece(name, 0)) == 0)
                return m.Value;
            own.Add(name);
            return $"«\u0003{own.Count - 1}\u0004»";
        });
        if (own.Count == 0 || Piece(without, 0) is var other && Left(other) > Left(made))
            return made;
        return Regex.Replace(other, "\u0003(\\d+)\u0004", m => own[int.Parse(m.Groups[1].Value)]);
    }

    /// <summary>The text whole, as it is or with the first letter of the other size; null — the table has no such text.</summary>
    private string? Whole(string s)
    {
        if (_whole.TryGetValue(s, out var en))
            return en;
        char c = s[0], other = char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
        if (other == c || !_whole.TryGetValue(other + s[1..], out en) || en.Length == 0)
            return null;
        return (char.IsUpper(c) ? char.ToUpperInvariant(en[0]) : en.Length > 1 && char.IsUpper(en[1]) ? en[0] : char.ToLowerInvariant(en[0])) + en[1..];
    }

    /// <summary>How much of it is still Russian.</summary>
    private static int Left(string s) => s.Count(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё');

    private string? Filled(string s, int depth)
    {
        Template? best = null;
        string[]? values = null;
        void Try(Template t)
        {
            if (best != null && (t.Letters < best.Letters || t.Letters == best.Letters && t.Parts.Length >= best.Parts.Length))
                return;
            if (Values(t.Parts, s) is { } v)
                (best, values) = (t, v);
        }
        if (s.Length >= StartLength && _byStart.TryGetValue(s[..StartLength], out var list))
            foreach (var t in list)
                Try(t);
        foreach (var t in _loose)
            Try(t);
        if (best == null)
            return null;
        // the numbers of the holes in the Russian text say which value goes where
        var order = Regex.Matches(best.Russian.Replace("{{", "\u0001\u0001").Replace("}}", "\u0001\u0001"), @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        var by = new Dictionary<int, string>();
        for (int i = 0; i < order.Count; i++)
            by[order[i]] = Tongue.HasRussian(values![i]) ? Value(values[i], depth + 1) : values[i];
        return Plain(Regex.Replace(best.English, @"\{(\d+)\}", m => by.TryGetValue(int.Parse(m.Groups[1].Value), out var v) ? v.Replace("{", "{{").Replace("}", "}}") : ""));
    }

    private string Value(string s, int depth)
    {
        var core = s.Trim();
        return core.Length == 0 ? s : s.Replace(core, Piece(core, depth));
    }

    /// <summary>What stands in the holes when the text is made by this template; null — it is not.</summary>
    private static string[]? Values(string[] parts, string s)
    {
        if (!s.StartsWith(parts[0], StringComparison.Ordinal) || !s.EndsWith(parts[^1], StringComparison.Ordinal) || s.Length < parts[0].Length + parts[^1].Length)
            return null;
        var values = new string[parts.Length - 1];
        bool Next(int k, int at)
        {
            int last = s.Length - parts[^1].Length;
            if (k == parts.Length - 2)
            {
                if (at > last)
                    return false;
                values[k] = s[at..last];
                return true;
            }
            var part = parts[k + 1];
            // (two holes side by side cannot be told apart: the first one takes nothing)
            for (int found = part.Length == 0 ? at : s.IndexOf(part, at, StringComparison.Ordinal); found >= 0 && found + part.Length <= last;
                 found = found + 1 <= s.Length ? s.IndexOf(part, found + 1, StringComparison.Ordinal) : -1)
            {
                values[k] = s[at..found];
                if (Next(k + 1, found + part.Length))
                    return true;
                if (part.Length == 0)
                    return false;
            }
            return false;
        }
        return Next(0, parts[0].Length) ? values : null;
    }

    private static readonly string[] Between = ["\t", " · ", " | ", "    ", ". ", "; ", ": ", " — ", ", ", " (", ") ", " → ", " + ", " и "];

    private string Piece(string s, int depth)
    {
        if (!Tongue.HasRussian(s))
            return s;
        if (Whole(s) is { } whole)
            return whole;
        if (depth > Deep)
            return s;
        if (_pieces.TryGetValue(s, out var made))
            return made;
        var filled = Filled(s, depth);
        if (filled == null || Left(filled) > 0)
        {
            // a weak template («{0} из {1}») may have taken what belongs together: the way that leaves less Russian is the right one
            var apart = Apart(s, depth);
            if (filled == null || Left(apart) < Left(filled))
                filled = apart;
        }
        return _pieces[s] = filled;
    }

    private string Apart(string s, int depth)
    {
        // marks round it: «(…)», «• …», «…:»
        if (s.Length > 1 && !char.IsLetterOrDigit(s[0]))
            return s[0] + Shift(s[1..], depth);
        if (s.Length > 1 && !char.IsLetterOrDigit(s[^1]) && (Whole(s[..^1]) ?? Filled(s[..^1], depth)) is { } bare)
            return bare + s[^1];
        // several texts put side by side: the longest known beginning, then what follows it
        var cuts = new List<(int At, string Mark)>();
        foreach (var mark in Between)
            for (int at = s.IndexOf(mark, StringComparison.Ordinal); at > 0; at = s.IndexOf(mark, at + 1, StringComparison.Ordinal))
                cuts.Add((at, mark));
        // «17:32:09 [INF] look: …»: what has no Russian in it is not to be turned — nor to be in the way of what follows
        int letter = s.TakeWhile(c => !(c is >= 'А' and <= 'я' or 'Ё' or 'ё')).Count();
        if (cuts.Where(c => c.At + c.Mark.Length <= letter).OrderByDescending(c => c.At + c.Mark.Length).FirstOrDefault() is { Mark: { } join } lead)
            return s[..(lead.At + join.Length)] + Shift(s[(lead.At + join.Length)..], depth);
        (string Text, int At, string Mark)? partly = null;
        foreach (var (at, mark) in cuts.OrderByDescending(c => c.At))
        {
            var first = s[..at];
            // a full stop belongs to the sentence before it
            var begin = !Tongue.HasRussian(first) ? null : mark == ". " ? (Whole(first + ".") ?? Filled(first + ".", depth)) is { } sentence ? sentence.TrimEnd('.') : Whole(first) ?? Filled(first, depth)
                // what closes a name or an aside belongs to it: «Силы (жёлтая) 25 %», «цель, «Удар по телу», …»
                : mark == ") " && Whole(first + ")") is { } aside && aside[^1] == ')' ? aside[..^1]
                : Whole(first) ?? Filled(first, depth) ?? (first[^1] is '»' or ')' && Whole(first[..^1]) is { } inside ? inside + first[^1] : null);
            if (begin == null)
                continue;
            if (Left(begin) == 0)
                return begin + (mark == " и " ? " and " : mark) + Shift(s[(at + mark.Length)..], depth);
            // (a weak template may have run over two texts: a shorter beginning known to its last letter is better)
            if (partly is not { } p || Left(begin) < Left(p.Text))
                partly = (begin, at, mark);
        }
        if (partly is { } some)
            return some.Text + (some.Mark == " и " ? " and " : some.Mark) + Shift(s[(some.At + some.Mark.Length)..], depth);
        if (cuts.Count > 0)
        {
            var (at, mark) = cuts.MinBy(c => c.At);
            var first = Words(s[..at]);
            var rest = Shift(s[(at + mark.Length)..], depth);
            // («и» inside of a name nobody knows is its own)
            return mark == " и " && first == s[..at] && rest == s[(at + mark.Length)..] ? s : first + (mark == " и " && (first != s[..at] || rest != s[(at + mark.Length)..]) ? " and " : mark) + rest;
        }
        return Words(s);
    }

    private string Shift(string s, int depth)
    {
        var core = s.TrimStart();
        return core.Length == 0 ? s : s[..(s.Length - core.Length)] + Piece(core, depth + 1);
    }

    /// <summary>«5 правок», «exanima01 с правками»: the Russian words between numbers and names, when the table has them together.</summary>
    private string Words(string s)
    {
        var words = s.Split(' ');
        var made = new List<string>();
        bool changed = false;
        for (int i = 0; i < words.Length;)
        {
            if (!Tongue.HasRussian(words[i]))
            {
                made.Add(words[i++]);
                continue;
            }
            int k = i;
            while (k < words.Length && Tongue.HasRussian(words[k]))
                k++;
            var phrase = string.Join(' ', words[i..k]);
            var known = words.Length == k - i ? null : Whole(phrase);
            changed |= known != null;
            made.Add(known ?? phrase);
            i = k;
        }
        return changed ? string.Join(' ', made) : s;
    }
}
