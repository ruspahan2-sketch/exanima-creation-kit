using System.Text;

namespace Eck.Core.Diagnostics;

/// <summary>
/// A line typed into the editor's console (ТЗ §4.1 «Нижняя панель: консоль»): the arguments of the kit's command line
/// <c>eck</c>. Split like a Windows command line, with quotes (<c>"…"</c>, <c>\"</c> — a quote inside); a leading
/// <c>eck</c> is dropped; the editor's paths go in place of <c>{проект}</c>, <c>{игра}</c>, <c>{копия}</c>.
/// </summary>
public static class ConsoleCommand
{
    /// <summary>The places the editor fills in, with what each is (for the help and the errors).</summary>
    public static readonly IReadOnlyList<(string Key, string What)> Places =
    [
        ("{проект}", "папка открытого проекта"),
        ("{игра}", "папка игры"),
        ("{копия}", "папка тестовой копии (F5)"),
    ];

    /// <summary>The words of the line (quotes group, a backslash before a quote keeps it).</summary>
    public static List<string> Split(string line)
    {
        var args = new List<string>();
        var word = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] == '"')
            {
                word.Append('"');
                any = true;
                i++;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                any = true; // "" is an empty word
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                    args.Add(word.ToString());
                word.Clear();
                any = false;
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }
        if (quoted)
            throw new ArgumentException("кавычка не закрыта");
        if (any)
            args.Add(word.ToString());
        return args;
    }

    /// <summary>
    /// The arguments for <c>eck</c>: the words with the places filled in (<paramref name="values"/> — by key, null when
    /// the editor has none: then an <see cref="ArgumentException"/> says which), without a leading <c>eck</c>.
    /// </summary>
    public static List<string> Prepare(string line, IReadOnlyDictionary<string, string?> values)
    {
        // (in an English interface the places are called in English)
        var args = Split(line.Replace("{project}", "{проект}").Replace("{game}", "{игра}").Replace("{copy}", "{копия}"));
        if (args.Count > 0 && (args[0].Equals("eck", StringComparison.OrdinalIgnoreCase) || args[0].Equals("eck.exe", StringComparison.OrdinalIgnoreCase)))
            args.RemoveAt(0);
        for (int i = 0; i < args.Count; i++)
        {
            foreach (var (key, what) in Places)
            {
                if (!args[i].Contains(key, StringComparison.Ordinal))
                    continue;
                if (!values.TryGetValue(key, out var value) || string.IsNullOrEmpty(value))
                    throw new ArgumentException($"{key}: {what} — нет (не открыта или не задана)");
                args[i] = args[i].Replace(key, value, StringComparison.Ordinal);
            }
        }
        return args;
    }
}
