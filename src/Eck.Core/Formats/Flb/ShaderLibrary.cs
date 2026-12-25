using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Assets;

namespace Eck.Core.Formats.Flb;

/// <summary>
/// A shader library of the game (<c>Resource.rpk/textures.flb</c>, <c>shading.flb</c>): an RPK whose entries are GLSL
/// templates, scrambled as 32-bit words [VERIFIED: code FUN_1001fa4d0 called from FUN_1001fa6f0 with the key 0x2BCBE389;
/// all 115 entries come out as text]. The kit runs the programs of the items' materials from the player's own files
/// and keeps no copy of them.
/// </summary>
public sealed partial class ShaderLibrary
{
    public static readonly AssetPath Textures = new("Resource.rpk", "textures.flb"), Shading = new("Resource.rpk", "shading.flb");

    private const uint Key = 0x2BCBE389, Factor = 0x10A860C1;

    private readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> Names => _texts.Keys;

    /// <summary>A template as the game has it (with its «{?…?}» marks); null — none of that name.</summary>
    public string? this[string name] => _texts.GetValueOrDefault(name);

    public static ShaderLibrary Load(GameData game, AssetPath path)
    {
        var library = new ShaderLibrary();
        var package = game.Nested(path.Package, path.Entry);
        foreach (var e in package.Entries)
            library._texts[e.Name] = Decode(package.Read(e));
        return library;
    }

    /// <summary>
    /// The words of an entry rotated back: the key goes on from word to word, each word turns by five bits of it; the
    /// text ends at the first zero.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> data)
    {
        var text = data.ToArray();
        uint key = Key;
        for (int i = 0; i + 4 <= text.Length; i += 4)
        {
            key = unchecked(key * Factor);
            int turn = (int)(key >> 13) & 31;
            if (((key >> 13) & 7) == 0)
                turn |= 4;
            var word = text.AsSpan(i, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(word, uint.RotateLeft(BinaryPrimitives.ReadUInt32LittleEndian(word), turn));
        }
        int end = Array.IndexOf(text, (byte)0);
        return Encoding.Latin1.GetString(text, 0, end < 0 ? text.Length : end);
    }

    /// <summary>
    /// A program made of a template: of every «{?name?} … {?ELSE?} … {?END?}» the first half stays when
    /// <paramref name="on"/> says so, else the second. Loops («{%…%}») are not supported: null.
    /// </summary>
    public static string? Expand(string template, Func<string, bool> on)
    {
        if (template.Contains("{%"))
            return null;
        var result = new StringBuilder();
        var states = new Stack<(bool Outer, bool Taken)>();
        bool live = true;
        int at = 0;
        while (at < template.Length)
        {
            int open = template.IndexOf("{?", at, StringComparison.Ordinal);
            if (open < 0)
            {
                if (live)
                    result.Append(template, at, template.Length - at);
                break;
            }
            if (live)
                result.Append(template, at, open - at);
            int close = template.IndexOf("?}", open, StringComparison.Ordinal);
            if (close < 0)
                return null;
            var mark = template[(open + 2)..close].Trim();
            at = close + 2;
            if (mark.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                if (states.Count == 0)
                    return null;
                live = states.Pop().Outer;
            }
            else if (mark.Equals("ELSE", StringComparison.OrdinalIgnoreCase))
            {
                if (states.Count == 0)
                    return null;
                live = states.Peek().Outer && !states.Peek().Taken;
            }
            else
            {
                bool taken = on(mark);
                states.Push((live, taken));
                live = live && taken;
            }
        }
        return states.Count == 0 ? result.ToString() : null;
    }

    /// <summary>
    /// The game writes for desktop OpenGL, where a whole number serves as a real one («2 - shd»); OpenGL ES, which the
    /// editor draws with, has no such change of types: whole numbers in sums get «.0». Indices, vectors of whole numbers
    /// and texture levels that take them stay.
    /// </summary>
    public static string RealNumbers(string glsl) =>
        string.Join('\n', glsl.Replace("\r", "").Split('\n').Select(line =>
            line.Contains("ivec") || line.Contains("int ") || line.TrimStart().StartsWith("uniform") || line.TrimStart().StartsWith("layout")
                ? line : WholeNumber().Replace(line, "$0.0")));

    [GeneratedRegex(@"(?<![\w.\[])\d+(?![\w.\]])")]
    private static partial Regex WholeNumber();
}
