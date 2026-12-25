using System.Text;

namespace Eck.Core.Game;

/// <summary>Minimal reader of Valve KeyValues text (libraryfolders.vdf, appmanifest_*.acf).</summary>
public sealed class VdfNode
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Value(string key) => Values.GetValueOrDefault(key);
    public VdfNode? Child(string key) => Children.GetValueOrDefault(key);

    public static VdfNode Parse(string text)
    {
        int p = 0;
        var root = new VdfNode();
        ParseBody(text, ref p, root, topLevel: true);
        return root;
    }

    private static void ParseBody(string s, ref int p, VdfNode node, bool topLevel)
    {
        while (true)
        {
            var key = Token(s, ref p);
            if (key == null)
            {
                if (!topLevel)
                    throw new FormatException("VDF: нет закрывающей скобки");
                return;
            }
            if (key == "}")
            {
                if (topLevel)
                    throw new FormatException("VDF: лишняя закрывающая скобка");
                return;
            }
            var next = Token(s, ref p) ?? throw new FormatException($"VDF: нет значения для «{key}»");
            if (next == "{")
            {
                var child = new VdfNode();
                ParseBody(s, ref p, child, topLevel: false);
                node.Children[key] = child;
            }
            else
            {
                node.Values[key] = next;
            }
        }
    }

    private static string? Token(string s, ref int p)
    {
        while (p < s.Length)
        {
            char c = s[p];
            if (char.IsWhiteSpace(c))
            {
                p++;
            }
            else if (c == '/' && p + 1 < s.Length && s[p + 1] == '/')
            {
                while (p < s.Length && s[p] != '\n')
                    p++;
            }
            else
            {
                break;
            }
        }
        if (p >= s.Length)
            return null;
        if (s[p] is '{' or '}')
            return s[p++].ToString();
        var sb = new StringBuilder();
        if (s[p] == '"')
        {
            p++;
            while (p < s.Length && s[p] != '"')
            {
                if (s[p] == '\\' && p + 1 < s.Length)
                {
                    p++;
                    sb.Append(s[p] switch { 'n' => '\n', 't' => '\t', _ => s[p] });
                }
                else
                {
                    sb.Append(s[p]);
                }
                p++;
            }
            p++; // closing quote
            return sb.ToString();
        }
        while (p < s.Length && !char.IsWhiteSpace(s[p]) && s[p] is not ('{' or '}' or '"'))
            sb.Append(s[p++]);
        return sb.ToString();
    }
}
