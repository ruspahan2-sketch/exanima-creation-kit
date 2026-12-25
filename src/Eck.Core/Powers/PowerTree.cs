using System.Buffers.Binary;
using System.Text;

namespace Eck.Core.Powers;

/// <summary>A prerequisite of a node: the node it needs learned, and the tangents of the drawn curve.</summary>
public sealed class PowerLink
{
    /// <summary>The needed node (null when the file's target index is not a node — <see cref="RawTarget"/>).</summary>
    public PowerNode? Target { get; set; }
    /// <summary>The file's 1-based target index as read (used only when <see cref="Target"/> is null).</summary>
    public uint RawTarget { get; set; }
    /// <summary>Tangent angle of the curve at this node, in turns (×2π). Visual only.</summary>
    public float CurveA { get; set; }
    /// <summary>Tangent angle of the curve at the target node, in turns. Visual only.</summary>
    public float CurveB { get; set; }
    /// <summary>Fourth word of the link, 0 in every game file.</summary>
    public uint Reserved { get; set; }
}

/// <summary>One power of the tree (24 bytes + 16 per link in the file).</summary>
public sealed class PowerNode
{
    public PowerKey Key { get; set; }
    /// <summary>Index of the name in the tree's text table.</summary>
    public int NameIndex { get; set; }
    /// <summary>Index of the description (tooltip) in the text table.</summary>
    public int DescriptionIndex { get; set; }
    /// <summary>Position on the tree screen; the root is at (0, 0), the tree grows to negative y (up).</summary>
    public float X { get; set; }
    public float Y { get; set; }
    /// <summary>Prerequisites: the node is offered when ALL their targets are learned.</summary>
    public List<PowerLink> Links { get; } = new();
}

/// <summary>What is wrong with a tree: <see cref="Fatal"/> ones would make the game read garbage or crash.</summary>
public sealed record PowerProblem(bool Fatal, string Text, PowerNode? Node = null);

/// <summary>
/// A power-tree file <c>pwr_&lt;domain&gt;.pwr</c> of Resource.rpk (research pwr, REPORT §2, all VERIFIED-code by the
/// reader FUN_1001de110 and the text table FUN_10026f6c0; every game file parses to its last byte):
/// <code>
/// u32 0xAFCE01CE, u32 0xFE01CD00, u32 tree block size (0x0C .. text), u32 0, u32 0, char[32] icon atlas name
/// u32 N; node[N] {u32 key; u32 name; u32 description; f32 x; f32 y; u32 L; link[L] {f32 a; f32 b; u32 target; u32 0}}
/// text: u32 0xABCD0000, rest | u32 0xABCDAD00, rest | char[4] lang, rest |
///       char[4] lang; u16 code page; u16 1; u32 0; u32 S (last index) | i32 offset[S+1] | u32 pool size; pool {i32 len; bytes}
/// </code>
/// The text block is written back as read unless a text changed (dead offset slots of the game's files survive).
/// Texts: the game's files are Windows-1252; the russifier's are Windows-1251 bytes under the same header — the code
/// page is guessed from the bytes (<see cref="TextCodePage"/>) and kept when writing.
/// </summary>
public sealed class PowerTree
{
    public const uint Magic = 0xAFCE01CE;
    public const uint DefaultTag = 0xFE01CD00;
    private const uint TextTag = 0xABCD0000, LangTag = 0xABCDAD00;

    public uint Tag { get; set; } = DefaultTag;
    public uint Zero0 { get; set; }
    public uint Zero1 { get; set; }
    /// <summary>The 32-byte icon field of the header (the loader skips it; "thmmndico1" in every game file).</summary>
    public byte[] IconField { get; set; } = new byte[32];
    public List<PowerNode> Nodes { get; } = new();

    // ---------------------------------------------------------------- text table

    private readonly List<string?> _strings = new();
    private byte[] _rawText = [];
    private bool _textChanged;

    /// <summary>The table's strings by index; null = a dead slot (an offset that is not a string start).</summary>
    public IReadOnlyList<string?> Strings => _strings;
    public string Language { get; private set; } = "en";
    public ushort HeaderCodePage { get; private set; } = 1252;
    public ushort HeaderFlag { get; private set; } = 1;
    public uint HeaderZero { get; private set; }
    private byte[] _langOuter = Encoding.ASCII.GetBytes("en\0\0"), _langInner = Encoding.ASCII.GetBytes("en\0\0");
    /// <summary>The code page the texts are read and written in (1252 the game's, 1251 the russifier's).</summary>
    public int TextCodePage { get; private set; } = 1252;
    /// <summary>True when a text was changed and the text block will be rebuilt.</summary>
    public bool TextChanged => _textChanged;

    static PowerTree() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private Encoding TextEncoding => Encoding.GetEncoding(TextCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);

    /// <summary>The text at an index ("" for a dead slot or an index out of the table).</summary>
    public string Text(int index) => index >= 0 && index < _strings.Count ? _strings[index] ?? "" : "";

    /// <summary>True when <paramref name="index"/> is a live string of the table.</summary>
    public bool HasText(int index) => index >= 0 && index < _strings.Count && _strings[index] != null;

    /// <summary>How many node fields (names and descriptions) use a string.</summary>
    public int Uses(int index) => Nodes.Count(n => n.NameIndex == index) + Nodes.Count(n => n.DescriptionIndex == index);

    /// <summary>Whether a text can be written in the file's code page (or the code page can switch to hold it).</summary>
    public string? CannotHold(string text)
    {
        if (Fits(text, TextCodePage))
            return null;
        if (AllAscii() && (Fits(text, 1251) || Fits(text, 1252)))
            return null;
        return TextCodePage == 1251
            ? "Эти буквы не помещаются в кодировку файла (Windows-1251: русские и английские)"
            : "Эти буквы не помещаются в кодировку файла (Windows-1252: английский текст игры с буквами Западной Европы)";
    }

    /// <summary>Changes a string of the table. A string used by other node fields too is not changed: use <see cref="SetNodeText"/>.</summary>
    public void SetText(int index, string text)
    {
        if (index < 0 || index >= _strings.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        text = NormalizeNewLines(text);
        if (_strings[index] == text)
            return;
        Prepare(text);
        _strings[index] = text;
        _textChanged = true;
    }

    /// <summary>Appends a string; returns its index.</summary>
    public int AddText(string text)
    {
        text = NormalizeNewLines(text);
        Prepare(text);
        _strings.Add(text);
        _textChanged = true;
        return _strings.Count - 1;
    }

    /// <summary>
    /// Sets a node's name or description. When its string is shared with another field (the game's files share some),
    /// or is index 0 / a dead slot, the node gets a string of its own so nothing else changes.
    /// </summary>
    public void SetNodeText(PowerNode node, bool description, string text)
    {
        text = NormalizeNewLines(text);
        int index = description ? node.DescriptionIndex : node.NameIndex;
        if (HasText(index) && Text(index) == text)
            return;
        if (index > 0 && HasText(index) && Uses(index) == 1)
        {
            SetText(index, text);
            return;
        }
        int added = AddText(text);
        if (description)
            node.DescriptionIndex = added;
        else
            node.NameIndex = added;
    }

    public string NameOf(PowerNode node) => Text(node.NameIndex);
    public string DescriptionOf(PowerNode node) => Text(node.DescriptionIndex);

    private void Prepare(string text)
    {
        if (Fits(text, TextCodePage))
            return;
        // the game's English files are plain ASCII: switching their code page loses nothing
        if (AllAscii())
        {
            int other = Fits(text, 1251) ? 1251 : Fits(text, 1252) ? 1252 : 0;
            if (other != 0)
            {
                TextCodePage = other;
                _textChanged = true;
                return;
            }
        }
        throw new ArgumentException(CannotHold(text));
    }

    private bool AllAscii() => _strings.All(s => s == null || s.All(c => c < 0x80));

    private static bool Fits(string text, int codePage)
    {
        try
        {
            Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>The game's texts use CRLF line ends.</summary>
    private static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");

    // ---------------------------------------------------------------- nodes

    /// <summary>The 1-based index of a node as the file's links use it (0 when it is not in the tree).</summary>
    public int Number(PowerNode node) => Nodes.IndexOf(node) + 1;

    /// <summary>The domain of the tree: its root's domain byte (null for an empty tree).</summary>
    public PowerDomain? Domain => Nodes.Count > 0 ? Nodes[0].Key.Domain : null;

    /// <summary>Nodes that need <paramref name="node"/> (have a link to it).</summary>
    public IEnumerable<PowerNode> Dependents(PowerNode node) => Nodes.Where(n => n.Links.Any(l => l.Target == node));

    /// <summary>Removes a node and every link to it (the links of other nodes that needed it).</summary>
    public void Remove(PowerNode node)
    {
        if (Nodes.IndexOf(node) == 0)
            throw new InvalidOperationException("Корень дерева убрать нельзя: игра считает от него все положения");
        Nodes.Remove(node);
        foreach (var n in Nodes)
            n.Links.RemoveAll(l => l.Target == node);
    }

    /// <summary>Adds a prerequisite (<paramref name="node"/> needs <paramref name="needed"/>); false when it already has it or would make a ring.</summary>
    public bool Link(PowerNode node, PowerNode needed)
    {
        if (node == needed || node.Links.Any(l => l.Target == needed) || Needs(needed, node))
            return false;
        var link = new PowerLink { Target = needed };
        Straighten(node, link);
        node.Links.Add(link);
        return true;
    }

    /// <summary>The angle, in turns, at which the game's curve goes off by (dx, dy): its direction of an angle θ is (sin 2πθ, cos 2πθ), y down the screen (FUN_1001d8c50).</summary>
    public static float Turn(float dx, float dy) => (float)(Math.Atan2(dx, dy) / (2 * Math.PI));

    /// <summary>The line goes straight: at the node it points to the needed one, there — back.</summary>
    public static void Straighten(PowerNode node, PowerLink link)
    {
        if (link.Target is not { } needed)
            return;
        link.CurveA = Turn(needed.X - node.X, needed.Y - node.Y);
        link.CurveB = Turn(node.X - needed.X, node.Y - needed.Y);
    }

    /// <summary>Whether the line goes straight (to less than two degrees).</summary>
    public static bool IsStraight(PowerNode node, PowerLink link)
    {
        if (link.Target is not { } needed)
            return false;
        static bool Near(float a, float b) => MathF.Abs(a - b - MathF.Round(a - b)) < 0.005f;
        return Near(link.CurveA, Turn(needed.X - node.X, needed.Y - node.Y)) && Near(link.CurveB, Turn(node.X - needed.X, node.Y - needed.Y));
    }

    /// <summary>Why <paramref name="node"/> cannot need <paramref name="needed"/>, in words; null — it can. <paramref name="instead"/> — its line that would go away for it.</summary>
    public string? CannotLink(PowerNode node, PowerNode needed, PowerLink? instead = null)
    {
        if (node == needed)
            return "Узел не может требовать сам себя.";
        if (Nodes.IndexOf(node) == 0)
            return "У корня дерева требований быть не может.";
        if (node.Links.Any(l => l != instead && l.Target == needed))
            return "Это требование уже есть.";
        return Needs(needed, node) ? $"Нельзя: «{NameOf(needed)}» сам требует «{NameOf(node)}» — получился бы круг." : null;
    }

    /// <summary>Why one end of a line cannot go over to another node; null — it can. <paramref name="atNeeded"/> — the end at the node that is needed.</summary>
    public string? CannotMoveEnd(PowerNode node, PowerLink link, bool atNeeded, PowerNode to) =>
        atNeeded ? CannotLink(node, to, link) : link.Target is { } needed ? CannotLink(to, needed) : "Требование указывает на узел, которого нет.";

    /// <summary>One end of a line goes over to another node, the line is straight then; false — it cannot.</summary>
    public bool MoveEnd(PowerNode node, PowerLink link, bool atNeeded, PowerNode to)
    {
        if (CannotMoveEnd(node, link, atNeeded, to) != null)
            return false;
        if (atNeeded)
            link.Target = to;
        else
        {
            node.Links.Remove(link);
            to.Links.Add(link);
            node = to;
        }
        Straighten(node, link);
        return true;
    }

    /// <summary>A node and all that grows from it: whoever needs it, and whoever needs them.</summary>
    public HashSet<PowerNode> Branch(PowerNode node)
    {
        var all = new HashSet<PowerNode> { node };
        while (Nodes.Where(n => !all.Contains(n) && n.Links.Any(l => l.Target != null && all.Contains(l.Target))).ToList() is { Count: > 0 } more)
            all.UnionWith(more);
        return all;
    }

    /// <summary>True when <paramref name="node"/> needs <paramref name="other"/> directly or through others.</summary>
    public bool Needs(PowerNode node, PowerNode other)
    {
        var seen = new HashSet<PowerNode>();
        var stack = new Stack<PowerNode>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var l in n.Links)
            {
                if (l.Target == null)
                    continue;
                if (l.Target == other)
                    return true;
                if (seen.Add(l.Target))
                    stack.Push(l.Target);
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- checks

    /// <summary>
    /// What the game would choke on (fatal: it has no checks — REPORT §7) and what would surprise a player.
    /// <paramref name="domain"/> is the file's domain (from its name).
    /// </summary>
    public List<PowerProblem> Problems(PowerDomain? domain = null)
    {
        var list = new List<PowerProblem>();
        if (Nodes.Count == 0)
        {
            list.Add(new(true, "В дереве нет ни одного узла: игре нужен корень"));
            return list;
        }
        domain ??= Domain;
        var root = Nodes[0];
        if (root.Links.Count > 0)
            list.Add(new(true, "У корня дерева есть требования — у корня их быть не должно", root));
        var seen = new Dictionary<uint, PowerNode>();
        foreach (var n in Nodes)
        {
            string who = $"«{Short(NameOf(n))}» ({n.Key})";
            if (!HasText(n.NameIndex))
                list.Add(new(true, $"{who}: имя ссылается на строку {n.NameIndex}, которой нет — игра прочтёт мусор или упадёт", n));
            if (!HasText(n.DescriptionIndex))
                list.Add(new(true, $"{who}: описание ссылается на строку {n.DescriptionIndex}, которой нет — игра прочтёт мусор или упадёт", n));
            if (domain is { } d && n.Key.DomainByte != (int)d)
                list.Add(new(true, $"{who}: домен в ключе {n.Key.DomainByte} не совпадает с доменом файла ({(int)d}, {PowerKey.DomainName(d)}) — сила попадёт не в тот домен", n));
            if (n.Key.Byte2Rest != 0)
                list.Add(new(true, $"{who}: в третьем байте ключа лишние биты (их игра использует для отметки на панели сил) — должно быть 0", n));
            if (n.Key.Number == 0)
                list.Add(new(true, $"{who}: номер силы 0 — у игры значки и силы считаются с 1", n));
            if ((int)n.Key.Binding == 3)
                list.Add(new(true, $"{who}: вид привязки 3 — игра знает только 0, 1, 2", n));
            foreach (var l in n.Links)
            {
                if (l.Target == null || !Nodes.Contains(l.Target))
                    list.Add(new(true, $"{who}: требование указывает на узел {l.RawTarget}, которого нет — игра прочтёт мусор", n));
            }
            if (!seen.TryAdd(n.Key.ProgressKey, n))
                list.Add(new(false, $"{who}: тот же ключ, что у «{Short(NameOf(seen[n.Key.ProgressKey]))}» — игра считает их одним узлом: изучаются вместе (в файле игры так у Crush и Shield)", n));
            if (n.Key.Technique > 7)
                list.Add(new(false, $"{who}: техника {n.Key.Technique} неизвестна — игра проверит навык по этому номеру", n));
            if (Needs(n, n))
                list.Add(new(true, $"{who}: узел требует сам себя через другие — его нельзя будет изучить", n));
        }
        foreach (var n in Nodes.Skip(1))
        {
            if (n.Links.Count == 0)
                list.Add(new(false, $"«{Short(NameOf(n))}» ({n.Key}): нет требований — узел виден сразу, но линия к нему не нарисуется", n));
        }
        return list;
    }

    private static string Short(string s) => s.Length > 30 ? s[..30] + "…" : s;

    // ---------------------------------------------------------------- reading

    public static PowerTree Parse(byte[] data)
    {
        var t = new PowerTree();
        var r = new Reader(data);
        if (data.Length < 0x38 || r.U32() != Magic)
            throw new InvalidDataException("Это не дерево сил Exanima (.pwr): нет подписи AFCE01CE");
        t.Tag = r.U32();
        uint treeSize = r.U32();
        int treeStart = r.Pos;
        t.Zero0 = r.U32();
        t.Zero1 = r.U32();
        t.IconField = r.Bytes(32);
        uint count = r.U32();
        if (count > 4096)
            throw new InvalidDataException($"Дерево сил: {count} узлов — файл повреждён");
        var raw = new List<(PowerNode Node, List<PowerLink> Links)>();
        for (int i = 0; i < count; i++)
        {
            var n = new PowerNode
            {
                Key = new PowerKey(r.U32()),
                NameIndex = (int)r.U32(),
                DescriptionIndex = (int)r.U32(),
                X = r.F32(),
                Y = r.F32(),
            };
            uint links = r.U32();
            if (links > 256)
                throw new InvalidDataException($"Дерево сил: у узла {i + 1} {links} требований — файл повреждён");
            for (int k = 0; k < links; k++)
                n.Links.Add(new PowerLink { CurveA = r.F32(), CurveB = r.F32(), RawTarget = r.U32(), Reserved = r.U32() });
            t.Nodes.Add(n);
        }
        foreach (var n in t.Nodes)
        foreach (var l in n.Links)
            l.Target = l.RawTarget >= 1 && l.RawTarget <= t.Nodes.Count ? t.Nodes[(int)l.RawTarget - 1] : null;
        if (r.Pos != treeStart + treeSize)
            throw new InvalidDataException($"Дерево сил: размер блока узлов {treeSize}, а прочитано {r.Pos - treeStart} — вариант файла не знаком");
        t.ReadText(data, r.Pos);
        return t;
    }

    private void ReadText(byte[] data, int start)
    {
        var r = new Reader(data, start);
        if (r.U32() != TextTag)
            throw new InvalidDataException("Дерево сил: нет таблицы текстов (ABCD0000)");
        Expect(r, data.Length, "таблица текстов");
        if (r.U32() != LangTag)
            throw new InvalidDataException("Дерево сил: нет блока языка (ABCDAD00)");
        Expect(r, data.Length, "блок языка");
        _langOuter = r.Bytes(4);
        Expect(r, data.Length, "язык");
        _langInner = r.Bytes(4);
        Language = Encoding.ASCII.GetString(_langInner).TrimEnd('\0');
        HeaderCodePage = r.U16();
        HeaderFlag = r.U16();
        HeaderZero = r.U32();
        uint last = r.U32();
        if (last > 100_000)
            throw new InvalidDataException($"Дерево сил: {last} строк — файл повреждён");
        var offsets = new int[last + 1];
        for (int i = 0; i <= last; i++)
            offsets[i] = (int)r.U32();
        uint poolSize = r.U32();
        int pool = r.Pos;
        if (pool + poolSize != data.Length)
            throw new InvalidDataException("Дерево сил: строки не доходят до конца файла — вариант файла не знаком");
        // string starts: the pool is a chain of {i32 len; bytes}
        var starts = new HashSet<int>();
        int o = 0;
        while (o + 4 <= poolSize)
        {
            starts.Add(o);
            o += 4 + Math.Max(0, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pool + o)));
        }
        if (o != poolSize)
            throw new InvalidDataException("Дерево сил: цепочка строк не сходится с размером — файл повреждён");
        var bytes = new List<byte[]?>();
        foreach (int off in offsets)
        {
            if (off < 0 || !starts.Contains(off))
            {
                bytes.Add(null);
                continue;
            }
            int len = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pool + off));
            bytes.Add(len > 0 ? data.AsSpan(pool + off + 4, len).ToArray() : []);
        }
        TextCodePage = GuessCodePage(bytes);
        var enc = Encoding.GetEncoding(TextCodePage);
        _strings.Clear();
        _strings.AddRange(bytes.Select(b => b == null ? null : enc.GetString(b)));
        _rawText = data.AsSpan(start).ToArray();
        _textChanged = false;
    }

    private static void Expect(Reader r, int fileLength, string what)
    {
        uint rest = r.U32();
        if (r.Pos + rest != fileLength)
            throw new InvalidDataException($"Дерево сил: размер «{what}» не доходит до конца файла — вариант файла не знаком");
    }

    /// <summary>
    /// 1251 when the texts hold a Russian word (three or more bytes in a row from C0–FF, Ё/ё: А–я in Windows-1251 — the
    /// russifier's files), else 1252. The game's English texts are plain ASCII; a western word rarely has three
    /// accented letters in a row.
    /// </summary>
    public static int GuessCodePage(IEnumerable<byte[]?> strings)
    {
        foreach (var s in strings)
        {
            if (s == null)
                continue;
            int run = 0;
            foreach (byte b in s)
            {
                run = b >= 0xC0 || b is 0xA8 or 0xB8 ? run + 1 : 0;
                if (run >= 3)
                    return 1251;
            }
        }
        return 1252;
    }

    // ---------------------------------------------------------------- writing

    public byte[] Write()
    {
        var text = _textChanged ? BuildText() : _rawText;
        var tree = new MemoryStream();
        var w = new BinaryWriter(tree);
        w.Write(Zero0);
        w.Write(Zero1);
        var icon = new byte[32];
        IconField.AsSpan(0, Math.Min(32, IconField.Length)).CopyTo(icon);
        w.Write(icon);
        w.Write((uint)Nodes.Count);
        foreach (var n in Nodes)
        {
            w.Write(n.Key.Value);
            w.Write((uint)n.NameIndex);
            w.Write((uint)n.DescriptionIndex);
            w.Write(n.X);
            w.Write(n.Y);
            w.Write((uint)n.Links.Count);
            foreach (var l in n.Links)
            {
                w.Write(l.CurveA);
                w.Write(l.CurveB);
                w.Write(l.Target is { } t && Nodes.IndexOf(t) is >= 0 and var i ? (uint)(i + 1) : l.RawTarget);
                w.Write(l.Reserved);
            }
        }
        w.Flush();
        var output = new MemoryStream();
        var o = new BinaryWriter(output);
        o.Write(Magic);
        o.Write(Tag);
        o.Write((uint)tree.Length);
        o.Write(tree.ToArray());
        o.Write(text);
        o.Flush();
        return output.ToArray();
    }

    private byte[] BuildText()
    {
        var enc = TextEncoding;
        var pool = new MemoryStream();
        var pw = new BinaryWriter(pool);
        var offsets = new int[_strings.Count];
        int empty = -1;
        for (int i = 0; i < _strings.Count; i++)
        {
            var s = _strings[i];
            if (s == null)
            {
                offsets[i] = -1; // a dead slot, as the game's files have: never referenced
                continue;
            }
            if (s.Length == 0 && empty >= 0)
            {
                offsets[i] = empty;
                continue;
            }
            offsets[i] = (int)pool.Length;
            if (s.Length == 0)
                empty = offsets[i];
            var b = enc.GetBytes(s);
            pw.Write(b.Length);
            pw.Write(b);
        }
        pw.Flush();
        var body = new MemoryStream();
        var bw = new BinaryWriter(body);
        bw.Write(_langInner);
        bw.Write(HeaderCodePage);
        bw.Write(HeaderFlag);
        bw.Write(HeaderZero);
        bw.Write((uint)(_strings.Count - 1));
        foreach (int off in offsets)
            bw.Write(off);
        bw.Write((uint)pool.Length);
        bw.Write(pool.ToArray());
        bw.Flush();
        var bodyBytes = body.ToArray();
        var outer = new MemoryStream();
        var w = new BinaryWriter(outer);
        w.Write(TextTag);
        w.Write((uint)(8 + 8 + bodyBytes.Length));
        w.Write(LangTag);
        w.Write((uint)(8 + bodyBytes.Length));
        w.Write(_langOuter);
        w.Write((uint)bodyBytes.Length);
        w.Write(bodyBytes);
        w.Flush();
        return outer.ToArray();
    }

    /// <summary>A deep copy (for undo).</summary>
    public PowerTree Clone() => Parse(Write());

    private sealed class Reader(byte[] data, int pos = 0)
    {
        public int Pos => pos;

        private void Need(int n)
        {
            if (pos + n > data.Length)
                throw new InvalidDataException("Дерево сил: файл обрывается — он повреждён или не дочитан");
        }

        public uint U32()
        {
            Need(4);
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            pos += 4;
            return v;
        }

        public ushort U16()
        {
            Need(2);
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
            pos += 2;
            return v;
        }

        public float F32() => BitConverter.Int32BitsToSingle((int)U32());

        public byte[] Bytes(int n)
        {
            Need(n);
            var b = data.AsSpan(pos, n).ToArray();
            pos += n;
            return b;
        }
    }
}
