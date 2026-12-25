namespace Eck.Core.Talk;

/// <summary>
/// Lines written one after another (0.9.61, the user's point 42). The game goes through the lines of one place from the first (FUN_1001c16f0): the player's
/// become the choices, and at the first of the creature's that may be said it says that one and goes on <i>under</i> it — the rest of the place is never
/// heard. Somebody who writes «he asks — I answer — he growls» as three lines of a topic means them one after another; <see cref="Straighten"/> puts what
/// could never be heard where the talk goes on.
/// </summary>
public static class TalkOrder
{
    /// <summary>A line the creature says whenever the talk comes to it: no condition, no mark of a mood or of an alarm.</summary>
    public static bool Always(TalkLine line) => Speaker(line) == 1 && line.If.Trim().Length == 0 && (line.Flags & 0x7F0) == 0;

    /// <summary>Who says a line: 1 — the creature, 2 — the player.</summary>
    public static int Speaker(TalkLine line) => line.Texts.FirstOrDefault()?.Who ?? 1;

    /// <summary>Nothing goes on after it: the talk ends.</summary>
    public static bool Ends(TalkLine line) => line.Then.Count == 0 && line.Next == 0;

    /// <summary>From which line of a place on nobody hears them, or hears them at a wrong time (the creature speaks without waiting for the player's choice); −1 — all are heard.</summary>
    public static int LostFrom(IReadOnlyList<TalkLine> lines)
    {
        int always = -1;
        for (int k = 0; k < lines.Count && always < 0; k++)
            if (Always(lines[k]))
                always = k;
        if (always < 0)
            return -1;
        // the player's choices before it: it does not wait for any of them
        if (always > 0 && lines.Take(always).All(l => Speaker(l) == 2))
            return always;
        return always + 1 < lines.Count ? always + 1 : -1;
    }

    /// <summary>
    /// Puts the lines of a place that would not be heard under the ones they follow; returns how many moved. What the creature says after several choices of the
    /// player follows each of them that leads nowhere yet; what it says on a condition goes before what it says anyway.
    /// </summary>
    public static int Straighten(List<TalkLine> lines)
    {
        int moved = 0;
        // what he says only when a condition holds comes before what he says anyway: he takes the first that suits
        if (lines.FindIndex(Always) is >= 0 and var anyway)
            while (anyway + 1 < lines.Count && Speaker(lines[anyway + 1]) == 1 && !Always(lines[anyway + 1]))
            {
                (lines[anyway], lines[anyway + 1]) = (lines[anyway + 1], lines[anyway]);
                anyway++;
                moved++;
            }
        if (LostFrom(lines) is > 0 and var from)
        {
            var rest = lines.GetRange(from, lines.Count - from);
            lines.RemoveRange(from, rest.Count);
            moved += rest.Count;
            if (Speaker(lines[^1]) == 1)
                Follow(lines[^1], rest);
            else
            {
                var open = lines.Where(l => Ends(l)).ToList();
                if (open.Count == 0)
                    Follow(lines[^1], rest);
                for (int k = 0; k < open.Count; k++)
                    open[k].Then.AddRange(k == 0 ? rest : rest.Select(l => l.Clone()));
            }
        }
        foreach (var l in lines)
            moved += Straighten(l.Then);
        return moved;
    }

    /// <summary>After a line and all that follows it already; one more choice of the player stands beside the others.</summary>
    private static void Follow(TalkLine line, List<TalkLine> rest)
    {
        while (line.Then.Count > 0 && !(line.Then.All(l => Speaker(l) == 2) && Speaker(rest[0]) == 2))
            line = line.Then[^1];
        line.Then.AddRange(rest);
    }

    /// <summary>The same for all topics of a talk; the ones without words (events) choose one action of several and are left as they are.</summary>
    public static int Straighten(OwnTalk talk) => talk.Topics.Where(t => t.Kind != TalkTopicKind.Event).Sum(t => Straighten(t.Lines));

    /// <summary>The line after which a new one goes when the talk is written on: the end of the last branch; null — there is none yet.</summary>
    public static TalkLine? Last(TalkTopic topic)
    {
        var line = topic.Lines.LastOrDefault();
        while (line is { Then.Count: > 0 })
            line = line.Then[^1];
        return line;
    }
}
