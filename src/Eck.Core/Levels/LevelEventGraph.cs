namespace Eck.Core.Levels;

/// <summary>A box of the graph of events: an object of the level, or what an event leads to outside it.</summary>
public sealed class EventNode
{
    public required int Id { get; init; }
    public required string Title { get; init; }
    /// <summary>The second line: what it is (an object's category, «уровень», «сохранение», «скрипт»…).</summary>
    public required string Role { get; init; }
    /// <summary>The colour group: the kind of the first event that made the node.</summary>
    public required LevelEventKind Kind { get; init; }
    /// <summary>The object of the level (choosing the node chooses it); null — not an object (another level, a save).</summary>
    public LevelObject? Object { get; init; }
    /// <summary>Column (left to right: what starts → what follows) and row of the laid-out graph.</summary>
    public int Column { get; internal set; }
    public int Row { get; internal set; }
}

/// <summary>An arrow of the graph: from what starts the event to what it acts on (<see cref="Text"/> — how).</summary>
public sealed record EventEdge(int From, int To, string Text, LevelEventKind Kind, LevelEvent Event);

/// <summary>
/// The events of a level as a graph (ТЗ §11 «визуальный Node Graph»): boxes are the level's objects (triggers,
/// levers, buttons, plates, keys, doors) and what events lead to outside the level (another level, a save, a script),
/// arrows are the events (a signal, a key that unlocks, a passage, a save). Laid out in columns: what starts on the
/// left, what follows on the right; connected boxes stay together. Built from <see cref="LevelEvents"/> — what the
/// level's files say, nothing more.
/// </summary>
public sealed class LevelEventGraph
{
    public List<EventNode> Nodes { get; } = new();
    public List<EventEdge> Edges { get; } = new();
    /// <summary>Arrows that go back to an earlier column (a loop of signals).</summary>
    public int BackEdges { get; private set; }
    public int Columns => Nodes.Count == 0 ? 0 : Nodes.Max(n => n.Column) + 1;
    public int Rows => Nodes.Count == 0 ? 0 : Nodes.Max(n => n.Row) + 1;

    public static LevelEventGraph Build(IEnumerable<LevelEvent> events)
    {
        var g = new LevelEventGraph();
        var ofObject = new Dictionary<LevelObject, EventNode>(ReferenceEqualityComparer.Instance);
        var ofKey = new Dictionary<string, EventNode>(StringComparer.Ordinal);

        EventNode Of(LevelObject o, LevelEventKind kind)
        {
            if (!ofObject.TryGetValue(o, out var n))
            {
                n = new EventNode { Id = g.Nodes.Count, Title = o.Label, Role = $"№{o.Index + 1} · {o.CategoryText}", Kind = kind, Object = o };
                g.Nodes.Add(n);
                ofObject[o] = n;
            }
            return n;
        }

        EventNode Outside(string key, string title, string role, LevelEventKind kind)
        {
            if (!ofKey.TryGetValue(key, out var n))
            {
                n = new EventNode { Id = g.Nodes.Count, Title = title, Role = role, Kind = kind };
                g.Nodes.Add(n);
                ofKey[key] = n;
            }
            return n;
        }

        void Arrow(EventNode from, EventNode to, string text, LevelEvent e)
        {
            if (from != to)
                g.Edges.Add(new EventEdge(from.Id, to.Id, text, e.Kind, e));
        }

        static string Pass(LevelEvent e) => e.When.Contains("проход") || e.Then.Contains("проход")
            ? "проход " + (e.Then + " " + e.When).Split("проход ")[1].Split(',', ' ')[0]
            : "переход";

        foreach (var e in events)
        {
            switch (e.Kind)
            {
                case LevelEventKind.Exit:
                    Arrow(Of(e.Subject, e.Kind), Outside("to:" + e.Outcome, e.Outcome ?? "?", "уровень: туда ведёт выход", e.Kind), Pass(e), e);
                    break;
                case LevelEventKind.Arrival:
                    Arrow(Outside("from:" + e.Outcome, e.Outcome ?? "?", "уровень: оттуда приходят", e.Kind), Of(e.Subject, e.Kind), Pass(e), e);
                    break;
                case LevelEventKind.Checkpoint:
                    Arrow(Of(e.Subject, e.Kind), Outside("save", "Сохранение игры", "контрольная точка", e.Kind), "сохраняет", e);
                    break;
                case LevelEventKind.Script or LevelEventKind.Memory or LevelEventKind.Alarm:
                {
                    var subject = Of(e.Subject, e.Kind);
                    if (e.Outcome is { } what)
                    {
                        string role = e.Kind switch { LevelEventKind.Memory => "воспоминание", LevelEventKind.Alarm => "тревога", _ => "скрипт игры" };
                        Arrow(subject, Outside($"{e.Kind}:{what}", what, role, e.Kind), e.Kind == LevelEventKind.Memory ? "пока внутри" : "при входе", e);
                    }
                    break;
                }
                case LevelEventKind.Signal:
                {
                    var from = Of(e.Subject, e.Kind);
                    var to = e.Target != null ? Of(e.Target, LevelEventKind.Other)
                        : Outside("target:" + e.Outcome, e.Outcome ?? "?", "цель не в уровне", LevelEventKind.Other);
                    if (ReferenceEquals(e.Target, e.Subject) && e.Outcome != null)
                        from = Outside("opener:" + e.Outcome, e.Outcome, "что открывает (не в уровне)", e.Kind);
                    Arrow(from, to, e.Then.Contains("вторая цель") ? "сигнал (вторая цель)" : e.Then.StartsWith("открывает") ? "открывает" : "сигнал", e);
                    break;
                }
                case LevelEventKind.Key:
                {
                    var key = e.Target != null ? Of(e.Target, e.Kind) : Outside("key:" + e.Outcome, $"ключ «{e.Outcome}»", "ключ (вещь, не в уровне)", e.Kind);
                    Arrow(key, Of(e.Subject, LevelEventKind.Other), "отпирает", e);
                    break;
                }
                default:
                {
                    var subject = Of(e.Subject, e.Kind);
                    if (e.Outcome is { } broken)
                        Arrow(Outside("broken:" + broken, broken, "ничто не открывает", LevelEventKind.Other), subject, "ссылка", e);
                    break;
                }
            }
        }
        g.Layout();
        return g;
    }

    /// <summary>
    /// Columns by the longest path from the boxes nothing points to (loops broken where the search meets them again),
    /// rows by the mean row of the neighbours (four sweeps), each connected part below the one before; boxes with no
    /// arrow at the end, several to a row.
    /// </summary>
    private void Layout()
    {
        int n = Nodes.Count;
        var outs = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var ins = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var e in Edges)
        {
            outs[e.From].Add(e.To);
            ins[e.To].Add(e.From);
        }
        // connected parts, in the order their first box was made
        var part = Enumerable.Repeat(-1, n).ToArray();
        var parts = new List<List<int>>();
        for (int s = 0; s < n; s++)
        {
            if (part[s] >= 0)
                continue;
            var list = new List<int>();
            var stack = new Stack<int>();
            stack.Push(s);
            part[s] = parts.Count;
            while (stack.Count > 0)
            {
                int v = stack.Pop();
                list.Add(v);
                foreach (int w in outs[v].Concat(ins[v]))
                {
                    if (part[w] < 0)
                    {
                        part[w] = parts.Count;
                        stack.Push(w);
                    }
                }
            }
            list.Sort();
            parts.Add(list);
        }

        // loops: arrows the search meets going back are left out of the columns
        var back = new HashSet<(int, int)>();
        var state = new int[n];
        void Visit(int v)
        {
            state[v] = 1;
            foreach (int w in outs[v])
            {
                if (state[w] == 1)
                    back.Add((v, w));
                else if (state[w] == 0)
                    Visit(w);
            }
            state[v] = 2;
        }
        for (int v = 0; v < n; v++)
        {
            if (state[v] == 0 && ins[v].Count == 0)
                Visit(v);
        }
        for (int v = 0; v < n; v++)
        {
            if (state[v] == 0)
                Visit(v);
        }
        BackEdges = Edges.Count(e => back.Contains((e.From, e.To)));

        // columns: the longest path from a start (in an order where every forward arrow goes later)
        var column = new int[n];
        var order = TopologicalOrder(n, outs, back);
        foreach (int v in order)
        {
            foreach (int w in outs[v])
            {
                if (!back.Contains((v, w)))
                    column[w] = Math.Max(column[w], column[v] + 1);
            }
        }
        // a box whose arrows all go out stands just before the nearest box it points to (an arrival's level next to it)
        foreach (int v in order.AsEnumerable().Reverse())
        {
            var next = outs[v].Where(w => !back.Contains((v, w))).ToList();
            if (ins[v].Count == 0 && next.Count > 0)
                column[v] = next.Min(w => column[w]) - 1;
        }

        int rowBase = 0;
        var loners = new List<int>();
        foreach (var members in parts)
        {
            if (members.Count == 1 && outs[members[0]].Count == 0 && ins[members[0]].Count == 0)
            {
                loners.Add(members[0]);
                continue;
            }
            var byColumn = members.GroupBy(v => column[v]).OrderBy(c => c.Key).ToDictionary(c => c.Key, c => c.ToList());
            var rank = new Dictionary<int, double>();
            foreach (var (_, list) in byColumn)
            {
                for (int k = 0; k < list.Count; k++)
                    rank[list[k]] = k;
            }
            for (int sweep = 0; sweep < 4; sweep++)
            {
                bool down = sweep % 2 == 0;
                var keys = down ? byColumn.Keys.OrderBy(c => c).ToList() : byColumn.Keys.OrderByDescending(c => c).ToList();
                foreach (int c in keys)
                {
                    var list = byColumn[c];
                    double Mean(int v)
                    {
                        var near = (down ? ins[v] : outs[v]).Where(w => rank.ContainsKey(w)).ToList();
                        return near.Count == 0 ? rank[v] : near.Average(w => rank[w]);
                    }
                    var sorted = list.Select(v => (v, m: Mean(v))).OrderBy(x => x.m).ThenBy(x => rank[x.v]).Select(x => x.v).ToList();
                    for (int k = 0; k < sorted.Count; k++)
                        rank[sorted[k]] = k;
                    byColumn[c] = sorted;
                }
            }
            int min = byColumn.Keys.Min();
            int height = 0;
            foreach (var (c, list) in byColumn)
            {
                for (int k = 0; k < list.Count; k++)
                {
                    Nodes[list[k]].Column = c - min;
                    Nodes[list[k]].Row = rowBase + k;
                }
                height = Math.Max(height, list.Count);
            }
            rowBase += height;
        }
        int across = Math.Max(3, Nodes.Where(x => !loners.Contains(x.Id)).Select(x => x.Column + 1).DefaultIfEmpty(0).Max());
        for (int k = 0; k < loners.Count; k++)
        {
            Nodes[loners[k]].Column = k % across;
            Nodes[loners[k]].Row = rowBase + k / across;
        }
    }

    /// <summary>The colour of a kind of event (the boxes' strip and the arrows), as #RRGGBB.</summary>
    public static string Colour(LevelEventKind kind) => kind switch
    {
        LevelEventKind.Exit => "#4FC3F7",
        LevelEventKind.Arrival => "#81C784",
        LevelEventKind.Checkpoint => "#FFD54F",
        LevelEventKind.Script => "#BA9CE8",
        LevelEventKind.Memory => "#F08CC8",
        LevelEventKind.Alarm => "#EF5350",
        LevelEventKind.Signal => "#F2D959",
        LevelEventKind.Key => "#D9B373",
        _ => "#9AA4B0",
    };

    /// <summary>
    /// The graph in the DOT language of Graphviz (<c>dot -Tsvg file.dot</c> draws it): left to right, boxes with their
    /// role on a second line, not-objects dashed, arrows signed and coloured by their kind.
    /// </summary>
    public string ToDot(string title)
    {
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        static string Q(string s) => "\"" + Esc(s) + "\"";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"digraph {Q(title)} {{");
        sb.AppendLine("  rankdir=LR;");
        sb.AppendLine("  bgcolor=\"#121316\";");
        sb.AppendLine("  node [shape=box, style=\"rounded,filled\", fillcolor=\"#1E2025\", fontcolor=\"#DCDCDC\", fontname=\"Arial\", fontsize=11];");
        sb.AppendLine("  edge [fontname=\"Arial\", fontsize=9];");
        foreach (var n in Nodes)
        {
            string label = "\"" + Esc(n.Title) + "\\n" + Esc(n.Role) + "\"";
            sb.AppendLine($"  n{n.Id} [label={label}, color=\"{Colour(n.Kind)}\"{(n.Object == null ? ", style=\"rounded,filled,dashed\"" : "")}];");
        }
        foreach (var e in Edges)
            sb.AppendLine($"  n{e.From} -> n{e.To} [label={Q(e.Text)}, color=\"{Colour(e.Kind)}\", fontcolor=\"{Colour(e.Kind)}\"];");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static List<int> TopologicalOrder(int n, List<int>[] outs, HashSet<(int, int)> back)
    {
        var indegree = new int[n];
        for (int v = 0; v < n; v++)
        {
            foreach (int w in outs[v])
            {
                if (!back.Contains((v, w)))
                    indegree[w]++;
            }
        }
        var queue = new Queue<int>(Enumerable.Range(0, n).Where(v => indegree[v] == 0));
        var order = new List<int>(n);
        while (queue.Count > 0)
        {
            int v = queue.Dequeue();
            order.Add(v);
            foreach (int w in outs[v])
            {
                if (!back.Contains((v, w)) && --indegree[w] == 0)
                    queue.Enqueue(w);
            }
        }
        return order;
    }
}
