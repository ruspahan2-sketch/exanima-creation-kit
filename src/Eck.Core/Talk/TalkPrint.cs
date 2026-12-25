namespace Eck.Core.Talk;

/// <summary>A talk as text: topics, how they come up, the lines as a tree (the CLI, notes for a mod's page).</summary>
public static class TalkPrint
{
    public static IEnumerable<string> Lines(OwnTalk talk, Func<uint, string>? thing = null)
    {
        if (talk.Greeting is { } g)
            yield return $"При встрече: «{g}»";
        for (int i = 0; i < talk.Topics.Count; i++)
        {
            var t = talk.Topics[i];
            yield return $"[{t.Name}] {Way(talk, i)}{(t.Kind == TalkTopicKind.Event || talk.IsLinkedIn(i) ? "" : ", " + TalkTimes.AgainText(t.Again))}";
            foreach (var line in t.Lines.SelectMany(l => Tree(talk, t, l, 1, thing)))
                yield return line;
        }
    }

    /// <summary>How a topic comes up.</summary>
    public static string Way(OwnTalk talk, int topic)
    {
        var t = talk.Topics[topic];
        if (t.Kind == TalkTopicKind.Event)
            return $"без слов: {TalkEvents.Find(t.Name)?.Title ?? "событие игры"}";
        if (t.Name == talk.Greeting)
            return "при встрече";
        if (t.Kind == TalkTopicKind.CreatureStarts)
            return TalkEvents.Find(t.Name)?.Title ?? (t.Calls > 0 ? "начинает он, когда позовут" : "начинает он сам");
        return talk.IsLinkedIn(topic) ? "продолжение" : t.Calls > 0 ? "ждёт вызова" : "начинает игрок";
    }

    private static IEnumerable<string> Tree(OwnTalk talk, TalkTopic topic, TalkLine line, int depth, Func<uint, string>? thing)
    {
        var pad = new string(' ', depth * 2);
        var words = string.Join(" | ", line.Texts.Where(x => x.Text.Length > 0).Select(x => $"{(x.Who == 2 ? "Игрок" : "Он")}: {x.Text.Replace("\r\n", " / ").Replace("\n", " / ")}"));
        var notes = new List<string>();
        if (line.If.Trim().Length > 0)
            notes.Add("если: " + TalkScripts.Say(TalkScripts.Conditions, line.If, thing));
        if (line.Do.Trim().Length > 0)
            notes.Add("→ " + TalkScripts.Say(TalkScripts.Actions, line.Do, thing));
        if (line.Next > 0 && line.Next <= topic.Links.Count && (int)(topic.Links[line.Next - 1] & 0xFFFF) - 1 is >= 0 and var to && to < talk.Topics.Count)
            notes.Add($"дальше [{talk.Topics[to].Name}]");
        yield return pad + words + (notes.Count > 0 ? (words.Length > 0 ? "  " : "") + "{" + string.Join("; ", notes) + "}" : "");
        foreach (var next in line.Then.SelectMany(l => Tree(talk, topic, l, depth + 1, thing)))
            yield return next;
    }
}
