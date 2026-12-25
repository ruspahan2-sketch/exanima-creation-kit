namespace Eck.Core.Mods;

/// <summary>The mods in the order they are installed, or why they cannot be installed together.</summary>
/// <param name="Note">A line for people when the order differs from the given one; null when it is the same.</param>
public sealed record ModOrderResult<T>(IReadOnlyList<T> Mods, IReadOnlyList<string> Problems, string? Note);

/// <summary>
/// Requirements between mods (<see cref="ModManifest.Requires"/>): each required mod must be in the list, not older
/// than asked; the same mod must not be there twice; mods must not require each other in a ring. Required mods go before
/// the mods built on them (a stable order: otherwise the player's), so the later one wins where both change item numbers.
/// </summary>
public static class ModOrder
{
    public static ModOrderResult<T> Arrange<T>(IReadOnlyList<T> mods, Func<T, ModManifest> manifest)
    {
        var problems = new List<string>();
        var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < mods.Count; i++)
        {
            var m = manifest(mods[i]);
            if (m.Id.Length == 0)
                continue;
            if (byId.TryGetValue(m.Id, out var j))
                problems.Add($"{manifest(mods[j]).Title} и {m.Title} — один и тот же мод. Оставьте в списке одну версию.");
            else
                byId[m.Id] = i;
        }
        // after[i]: the mods that must go before mod i
        var after = new List<int>[mods.Count];
        for (int i = 0; i < mods.Count; i++)
        {
            after[i] = new List<int>();
            var m = manifest(mods[i]);
            foreach (var r in m.Requires ?? [])
            {
                if (!byId.TryGetValue(r.Id, out var j))
                {
                    problems.Add($"{m.Title} требует мод {r.Title} — добавьте его в список.");
                    continue;
                }
                var have = manifest(mods[j]);
                if (!string.IsNullOrWhiteSpace(r.MinVersion) && CompareVersions(have.Version, r.MinVersion) < 0)
                    problems.Add($"{m.Title} требует {r.Title}, а в списке {have.Title} — нужна версия новее.");
                if (j != i && !after[i].Contains(j))
                    after[i].Add(j);
            }
        }
        // Kahn's sort taking the first ready mod in the player's order each time
        var order = new List<int>(mods.Count);
        var placed = new bool[mods.Count];
        while (order.Count < mods.Count)
        {
            int next = -1;
            for (int i = 0; i < mods.Count && next < 0; i++)
            {
                if (!placed[i] && after[i].All(j => placed[j]))
                    next = i;
            }
            if (next < 0)
            {
                var ring = Enumerable.Range(0, mods.Count).Where(i => !placed[i]).Select(i => manifest(mods[i]).Title);
                problems.Add($"Моды требуют друг друга по кругу: {string.Join(", ", ring)}. Такие моды вместе не ставятся.");
                break;
            }
            placed[next] = true;
            order.Add(next);
        }
        if (problems.Count > 0)
            return new ModOrderResult<T>(mods, problems, null);
        bool same = order.Select((x, k) => x == k).All(b => b);
        var sorted = order.Select(i => mods[i]).ToList();
        return new ModOrderResult<T>(sorted, problems,
            same ? null : "Порядок установки: " + string.Join(", ", sorted.Select(x => manifest(x).Title)) + " (нужные моды — раньше тех, кто их требует).");
    }

    /// <summary>
    /// Compares versions part by part ("1.10" &gt; "1.9", "1.0" = "1.0.0"): parts split at '.', '-', '_' and spaces;
    /// numbers compare as numbers, other parts as text (ignoring case); a number is newer than text ("1.0" &gt; "1.0-beta").
    /// </summary>
    public static int CompareVersions(string? a, string? b)
    {
        var x = Parts(a);
        var y = Parts(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var p = i < x.Length ? x[i] : "0";
            var q = i < y.Length ? y[i] : "0";
            bool pn = long.TryParse(p, out var pv), qn = long.TryParse(q, out var qv);
            int c = pn && qn ? pv.CompareTo(qv) : pn ? 1 : qn ? -1 : string.Compare(p, q, StringComparison.OrdinalIgnoreCase);
            if (c != 0)
                return Math.Sign(c);
        }
        return 0;
    }

    private static string[] Parts(string? v) =>
        (v ?? "").Trim().TrimStart('v', 'V').Split(['.', '-', '_', ' '], StringSplitOptions.RemoveEmptyEntries);
}
