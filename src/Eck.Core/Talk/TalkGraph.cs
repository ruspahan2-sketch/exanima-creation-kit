using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Serialization;
using Eck.Core.IO;

namespace Eck.Core.Talk;

/// <summary>One way to say a line: who says it (1 — the creature with the role, 2 — the other) and the words.</summary>
public sealed class TalkText
{
    public int Who { get; set; } = 1;
    public string Text { get; set; } = "";

    public TalkText()
    {
    }

    public TalkText(int who, string text) => (Who, Text) = (who, text);
}

/// <summary>
/// A line of a talk and what follows it (research talk §3): <c>u32 size; u32 flags; u32 n; n × {u32 who; u32 length; text};
/// u32 length; condition; u32 length; action; u32 n; n × line</c>. The creature says one of its texts at random; the
/// player's texts are the choices of the list.
/// </summary>
public sealed class TalkLine
{
    /// <summary>
    /// Bits 0–2: after this line the talk goes on with that link of the topic (1…7, 0 — no link); 0x200 / 0x600: the creature
    /// may say it while alarmed / while fighting (without them it stays silent then). Bits 0x1F0 are the developers' marks of
    /// the attitude the line is meant for: the code of 0.9.5.2g does not compare them (FUN_1001c16f0).
    /// </summary>
    public uint Flags { get; set; }

    public List<TalkText> Texts { get; set; } = [];

    /// <summary>The line is there only when this sets <c>result</c> to something above 0 (empty — always).</summary>
    public string If { get; set; } = "";

    /// <summary>What happens when the line is said.</summary>
    public string Do { get; set; } = "";

    /// <summary>What can be said next (none — the link, or the end of the talk).</summary>
    public List<TalkLine> Then { get; set; } = [];

    /// <summary>Which link of the topic goes on after this line (1…7), 0 — none.</summary>
    [JsonIgnore]
    public int Next
    {
        get => (int)(Flags & 7);
        set => Flags = Flags & ~7u | (uint)value & 7;
    }

    /// <summary>The creature may say it: 0 — only when calm, 1 — alarmed too, 2 — even in a fight.</summary>
    [JsonIgnore]
    public int Alarm
    {
        get => (Flags & 0x400) != 0 ? 2 : (Flags & 0x200) != 0 ? 1 : 0;
        set => Flags = Flags & ~0x600u | (value switch { >= 2 => 0x600u, 1 => 0x200u, _ => 0u });
    }

    public TalkLine Clone() => new()
    {
        Flags = Flags, If = If, Do = Do,
        Texts = Texts.Select(t => new TalkText(t.Who, t.Text)).ToList(),
        Then = Then.Select(l => l.Clone()).ToList(),
    };

    /// <summary>This line and all that follow it.</summary>
    public IEnumerable<TalkLine> All()
    {
        yield return this;
        foreach (var l in Then.SelectMany(t => t.All()))
            yield return l;
    }
}

/// <summary>How a topic starts, as far as its flags say (<see cref="TalkTopic.Kind"/>).</summary>
public enum TalkTopicKind
{
    /// <summary>Goes on from another topic, or waits for the player's words (its first lines are the player's).</summary>
    Open,
    /// <summary>The creature starts it itself.</summary>
    CreatureStarts,
    /// <summary>No words: the game runs it when something happens (its name is the event's).</summary>
    Event,
}

/// <summary>
/// A topic (research talk §2): <c>u32 size; u32 flags; char name[16]; f32 x; f32 y; u32 n; n × u32 link; u32 n; n × line</c>.
/// </summary>
public sealed class TalkTopic
{
    public const uint CreatureStartsBit = 0x01000000, EventBit = 0x08000000, OnceActiveBit = 0x4000, DistinctBit = 0x2000;
    public const int NameMax = 15;

    /// <summary>
    /// Bits: 0–3 how soon it can be had again (<see cref="TalkTimes.Again"/>); 4–7 how tense the creature may be
    /// (<see cref="Tension"/>); 8–12 how many times it has to be called for (ActivateTopic) before it can start, 13 — counted by
    /// different numbers, 14 — a call does nothing while it waits; 16–19 how long the call holds; 20–22 how long after the call;
    /// 24 — the creature starts it; 27 — an event without words. 25, 28, 29: seen in the game's data, not read by the code we know.
    /// </summary>
    public uint Flags { get; set; }

    public string Name { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }

    /// <summary>Topics this one can go on with: low 16 bits — the topic's place in the talk from 1 (0 — none).</summary>
    public List<uint> Links { get; set; } = [];

    public List<TalkLine> Lines { get; set; } = [];

    [JsonIgnore]
    public TalkTopicKind Kind
    {
        get => (Flags & EventBit) != 0 ? TalkTopicKind.Event : (Flags & CreatureStartsBit) != 0 ? TalkTopicKind.CreatureStarts : TalkTopicKind.Open;
        set => Flags = Flags & ~(EventBit | CreatureStartsBit) |
                       (value switch { TalkTopicKind.Event => EventBit | CreatureStartsBit, TalkTopicKind.CreatureStarts => CreatureStartsBit, _ => 0u });
    }

    [JsonIgnore]
    public int Again
    {
        get => (int)(Flags & 0xF);
        set => Flags = Flags & ~0xFu | (uint)value & 0xF;
    }

    /// <summary>0 — the creature starts only when quite calm; 1, 2 — a bit, more tense; 3 — at any moment.</summary>
    [JsonIgnore]
    public int Tension
    {
        get => (int)(Flags >> 4 & 0xF);
        set => Flags = Flags & ~0xF0u | ((uint)value & 0xF) << 4;
    }

    /// <summary>How many calls (ActivateTopic, ActivateTopicN) it waits for, 0 — none.</summary>
    [JsonIgnore]
    public int Calls
    {
        get => (int)(Flags >> 8 & 0x1F);
        set => Flags = Flags & ~0x1F00u | ((uint)value & 0x1F) << 8;
    }

    /// <summary>How long a call holds (<see cref="TalkTimes.Again"/>, 0 — for good).</summary>
    [JsonIgnore]
    public int Holds
    {
        get => (int)(Flags >> 16 & 0xF);
        set => Flags = Flags & ~0xF0000u | ((uint)value & 0xF) << 16;
    }

    /// <summary>How long after the call it can start (<see cref="TalkTimes.Delays"/>).</summary>
    [JsonIgnore]
    public int Delay
    {
        get => (int)(Flags >> 20 & 7);
        set => Flags = Flags & ~0x700000u | ((uint)value & 7) << 20;
    }

    /// <summary>The topics its links lead to (places from 0), in order; −1 — an empty link.</summary>
    [JsonIgnore]
    public IEnumerable<int> LinkedTopics => Links.Select(l => (int)(l & 0xFFFF) - 1);

    public TalkTopic Clone() => new() { Flags = Flags, Name = Name, X = X, Y = Y, Links = [.. Links], Lines = Lines.Select(l => l.Clone()).ToList() };

    public IEnumerable<TalkLine> AllLines() => Lines.SelectMany(l => l.All());

    public override string ToString() => Name;
}

/// <summary>A side of the talk as the developers' tool names it: <c>char name[16]; u32 colour; u32; u32 length; bytes</c>.</summary>
public sealed class TalkActor
{
    public string Name { get; set; } = "";
    /// <summary>0xAABBGGRR of the developers' tool (the game does not show it).</summary>
    public uint Colour { get; set; }
    public uint Word { get; set; }
    public byte[] Extra { get; set; } = [];

    public TalkActor Clone() => new() { Name = Name, Colour = Colour, Word = Word, Extra = (byte[])Extra.Clone() };
}

/// <summary>
/// A talk of a role with another role — and what the creature does when things happen: the block of a relation entry of
/// charroles.rdb with flag 2 (research talk §2): <c>u32 role; u32 size; u32 actors; …; u32 topics; …</c>. The same structure
/// is the file narrator.rcd. Checked on all the game's talks: written back byte for byte.
/// </summary>
public sealed class TalkGraph
{
    /// <summary>The other side's role (a repeat of the entry's).</summary>
    public uint Target { get; set; }
    public List<TalkActor> Actors { get; set; } = [];
    public List<TalkTopic> Topics { get; set; } = [];

    /// <summary>The two sides as the game's tool makes them.</summary>
    public static List<TalkActor> TwoActors(string first = "Actor 1", string second = "Actor 2") =>
        [new TalkActor { Name = first, Colour = 0x80FF4040 }, new TalkActor { Name = second, Colour = 0x8040C840 }];

    public TalkGraph Clone() => new() { Target = Target, Actors = Actors.Select(a => a.Clone()).ToList(), Topics = Topics.Select(t => t.Clone()).ToList() };

    /// <summary>The place of a topic by its name, −1 — none.</summary>
    public int IndexOf(string name) => Topics.FindIndex(t => t.Name == name);

    /// <summary>Whether another topic leads to this one (then the player cannot begin with it).</summary>
    public bool IsLinked(int topic) => Topics.Any(t => t.LinkedTopics.Contains(topic));

    // ---------------------------------------------------------------- bytes

    public static TalkGraph Read(ReadOnlySpan<byte> b, Encoding text, out int length)
    {
        var g = new TalkGraph { Target = U32(b, 0) };
        length = Length(b, 4, b.Length);
        int actors = Count(b, 8), at = 12;
        for (int i = 0; i < actors; i++)
        {
            int extra = Length(b, at + 24, b.Length - at - 28);
            g.Actors.Add(new TalkActor { Name = Name(b.Slice(at, 16), text), Colour = U32(b, at + 16), Word = U32(b, at + 20), Extra = b.Slice(at + 28, extra).ToArray() });
            at += 28 + extra;
        }
        int topics = Count(b, at);
        at += 4;
        for (int i = 0; i < topics; i++)
        {
            // a topic taken out in the developers' tool leaves an empty word (the code steps over it: FUN_1001c0cc0)
            if (U32(b, at) < 5)
            {
                g.Topics.Add(new TalkTopic { Flags = U32(b, at) });
                at += 4;
                continue;
            }
            int size = Length(b, at, b.Length - at), start = at;
            var t = new TalkTopic
            {
                Flags = U32(b, at + 4), Name = Name(b.Slice(at + 8, 16), text),
                X = BinaryPrimitives.ReadSingleLittleEndian(b[(at + 24)..]), Y = BinaryPrimitives.ReadSingleLittleEndian(b[(at + 28)..]),
            };
            int links = Count(b, at + 32);
            at += 36;
            for (int k = 0; k < links; k++, at += 4)
                t.Links.Add(U32(b, at));
            int lines = Count(b, at);
            at += 4;
            for (int k = 0; k < lines; k++)
                t.Lines.Add(ReadLine(b, ref at, text, 0));
            if (at != start + size)
                throw new InvalidDataException($"Тема «{t.Name}»: длина {at - start}, записано {size}");
            g.Topics.Add(t);
        }
        if (at != length)
            throw new InvalidDataException($"Разговор: длина {at}, записано {length}");
        return g;
    }

    private static TalkLine ReadLine(ReadOnlySpan<byte> b, ref int at, Encoding text, int depth)
    {
        if (depth > 200)
            throw new InvalidDataException("Разговор: реплики вложены слишком глубоко");
        int start = at, size = Length(b, at, b.Length - at);
        var line = new TalkLine { Flags = U32(b, at + 4) };
        int texts = Count(b, at + 8);
        at += 12;
        for (int i = 0; i < texts; i++)
        {
            int n = Length(b, at + 4, b.Length - at - 8);
            line.Texts.Add(new TalkText((int)U32(b, at), text.GetString(b.Slice(at + 8, n))));
            at += 8 + n;
        }
        line.If = Script(b, ref at, text);
        line.Do = Script(b, ref at, text);
        int then = Count(b, at);
        at += 4;
        for (int i = 0; i < then; i++)
            line.Then.Add(ReadLine(b, ref at, text, depth + 1));
        if (at != start + size)
            throw new InvalidDataException($"Реплика: длина {at - start}, записано {size}");
        return line;
    }

    private static string Script(ReadOnlySpan<byte> b, ref int at, Encoding text)
    {
        int n = Length(b, at, b.Length - at - 4);
        var s = text.GetString(b.Slice(at + 4, n));
        at += 4 + n;
        return s;
    }

    /// <summary>The bytes; <paramref name="text"/> turns a text into the game's bytes (throws when it cannot).</summary>
    public byte[] Write(Func<string, byte[]> text)
    {
        var w = new ByteWriter(4096);
        w.U32(Target);
        w.U32(0);
        w.U32((uint)Actors.Count);
        foreach (var a in Actors)
        {
            Name(w, a.Name, text);
            w.U32(a.Colour);
            w.U32(a.Word);
            w.U32((uint)a.Extra.Length);
            w.Bytes(a.Extra);
        }
        w.U32((uint)Topics.Count);
        foreach (var t in Topics)
        {
            if (t.Name.Length == 0 && t.Lines.Count == 0 && t.Flags < 5)
            {
                w.U32(t.Flags);
                continue;
            }
            var body = new ByteWriter(1024);
            body.U32(t.Flags);
            Name(body, t.Name, text);
            body.F32(t.X);
            body.F32(t.Y);
            body.U32((uint)t.Links.Count);
            foreach (uint l in t.Links)
                body.U32(l);
            body.U32((uint)t.Lines.Count);
            foreach (var l in t.Lines)
                body.Bytes(Bytes(l, text));
            var bytes = body.ToArray();
            w.U32((uint)bytes.Length + 4);
            w.Bytes(bytes);
        }
        var all = w.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(all.AsSpan(4), (uint)all.Length);
        return all;
    }

    private static byte[] Bytes(TalkLine l, Func<string, byte[]> text)
    {
        var w = new ByteWriter(256);
        w.U32(0);
        w.U32(l.Flags);
        w.U32((uint)l.Texts.Count);
        foreach (var t in l.Texts)
        {
            w.U32((uint)t.Who);
            var b = text(t.Text);
            w.U32((uint)b.Length);
            w.Bytes(b);
        }
        foreach (var s in new[] { l.If, l.Do })
        {
            var b = text(s);
            w.U32((uint)b.Length);
            w.Bytes(b);
        }
        w.U32((uint)l.Then.Count);
        foreach (var n in l.Then)
            w.Bytes(Bytes(n, text));
        var all = w.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(all, (uint)all.Length);
        return all;
    }

    private static uint U32(ReadOnlySpan<byte> b, int at) =>
        at >= 0 && at + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) : throw new InvalidDataException("Разговор обрывается");

    private static int Length(ReadOnlySpan<byte> b, int at, int max) =>
        U32(b, at) is var n && n <= (uint)Math.Max(max, 0) ? (int)n : throw new InvalidDataException($"Разговор: длина {U32(b, at)} больше остатка {max}");

    private static int Count(ReadOnlySpan<byte> b, int at) =>
        U32(b, at) is var n and <= 4096 ? (int)n : throw new InvalidDataException($"Разговор: число {U32(b, at)} не похоже на счётчик");

    private static string Name(ReadOnlySpan<byte> b, Encoding text)
    {
        int n = b.IndexOf((byte)0);
        return text.GetString(n < 0 ? b : b[..n]);
    }

    private static void Name(ByteWriter w, string name, Func<string, byte[]> text)
    {
        var b = text(name);
        if (b.Length > 16)
            throw new InvalidDataException($"Имя «{name}» длиннее 15 знаков");
        w.Bytes(b);
        w.Bytes(new byte[16 - b.Length]);
    }
}

/// <summary>The times of topics (Exanima.exe 0.9.5.2g: 0x1002e7e00, 0x1002e8290), seconds of the game's clock (one a real second).</summary>
public static class TalkTimes
{
    /// <summary>Bits 0–3 and 16–19 of a topic: seconds, uint.MaxValue — never (again) / for good.</summary>
    public static IReadOnlyList<uint> Again { get; } =
        [uint.MaxValue, 31_536_000, 2_592_000, 604_800, 259_200, 86_400, 10_800, 3_600, 1_800, 600, 300, 60, 30, 10, 0, 0];

    /// <summary>Bits 20–22 of a topic, seconds.</summary>
    public static IReadOnlyList<int> Delays { get; } = [0, 2, 5, 10, 30, 300, 1800, 0];

    /// <summary>The most tension (0 calm … 200 fighting to the death) at which the creature starts a topic of class 0–4 itself (0x1002e7e80).</summary>
    public static IReadOnlyList<float> Tensions { get; } = [1, 10, 20, 200, 200];

    public static string AgainText(int i) => i switch
    {
        0 => "один раз",
        1 => "раз в год",
        2 => "раз в 30 суток",
        3 => "раз в неделю",
        4 => "раз в 3 суток",
        5 => "раз в сутки",
        6 => "раз в 3 часа",
        7 => "раз в час",
        8 => "раз в 30 минут",
        9 => "раз в 10 минут",
        10 => "раз в 5 минут",
        11 => "раз в минуту",
        12 => "раз в 30 секунд",
        13 => "раз в 10 секунд",
        _ => "сколько угодно",
    };

    public static string HoldsText(int i) => i switch
    {
        0 => "пока не состоится",
        1 => "год",
        2 => "30 суток",
        3 => "неделю",
        4 => "3 суток",
        5 => "сутки",
        6 => "3 часа",
        7 => "час",
        8 => "30 минут",
        9 => "10 минут",
        10 => "5 минут",
        11 => "минуту",
        12 => "30 секунд",
        13 => "10 секунд",
        _ => "сразу пропадает",
    };

    public static string DelayText(int i) => i switch
    {
        1 => "через 2 с",
        2 => "через 5 с",
        3 => "через 10 с",
        4 => "через 30 с",
        5 => "через 5 минут",
        6 => "через 30 минут",
        _ => "сразу",
    };
}
