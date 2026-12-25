using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels;

/// <summary>
/// A wall set (GEWS_…) or floor set (GEFS_…) of Resource.rpk and where the game's levels use it: built cells per level,
/// and for a wall set the floor set its cells have most often.
/// </summary>
public sealed record GridSetInfo(string Name, bool Walls, IReadOnlyDictionary<string, int> Levels, string? UsualFloor)
{
    /// <summary>No level of the game uses the set: its pieces exist, but how the game shows them is not checked.</summary>
    public bool Unused => Levels.Count == 0;

    /// <summary>"GEWS_UBB01 — exanima05, exanima67, exanima07 и ещё 1" / "… — в уровнях игры не встречается".</summary>
    public string Title
    {
        get
        {
            if (Unused)
                return $"{Name} — в уровнях игры не встречается";
            var top = Levels.OrderByDescending(p => p.Value).Select(p => p.Key).ToList();
            var text = string.Join(", ", top.Take(3));
            return top.Count > 3 ? $"{Name} — {text} и ещё {top.Count - 3}" : $"{Name} — {text}";
        }
    }
}

/// <summary>The wall and floor sets a level grid can name, read from the game (the level scan takes a fraction of a second).</summary>
public static class GridSets
{
    public const string Package = "Resource.rpk";

    public static IReadOnlyList<GridSetInfo> Scan(GameData game)
    {
        var names = game.Package(Package).Entries
            .Select(e => e.Name)
            .Where(n => n.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) &&
                        (n.StartsWith("gews_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("gefs_", StringComparison.OrdinalIgnoreCase)))
            .Select(n => Path.GetFileNameWithoutExtension(n).ToUpperInvariant())
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var cells = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        var floors = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in LevelScene.FindLevels(game, Package))
        {
            RfcGridChunk? grid;
            try
            {
                grid = RfcReader.Parse(game.Read(path)).Grid;
            }
            catch (Exception e) when (e is EckFormatException or EndOfStreamException)
            {
                continue; // a level that does not read is left out of the counts
            }
            if (grid == null)
                continue;
            string level = Path.GetFileNameWithoutExtension(path.Entry);
            Count(grid, level, cells, floors);
        }
        return names.Select(n =>
        {
            var usual = floors.GetValueOrDefault(n) is { Count: > 0 } f ? f.MaxBy(p => p.Value).Key : null;
            return new GridSetInfo(n, n.StartsWith("GEWS_", StringComparison.Ordinal),
                (IReadOnlyDictionary<string, int>?)cells.GetValueOrDefault(n) ?? new Dictionary<string, int>(), usual);
        }).ToList();
    }

    /// <summary>Adds a grid's built cells to the per-set level counts and the wall set → floor set counts.</summary>
    public static void Count(RfcGridChunk grid, string level, Dictionary<string, Dictionary<string, int>> cells,
        Dictionary<string, Dictionary<string, int>> floors)
    {
        for (int i = 0; i < grid.CellCount; i++)
        {
            if ((grid.Walls[i] & RoomGrid.Built) == 0)
                continue;
            int wi = (int)(grid.Sets[i] & 0xF), fi = (int)((grid.Sets[i] >> 4) & 0xF);
            string? ws = wi < grid.WallSets.Count ? grid.WallSets[wi].Text.ToUpperInvariant() : null;
            string? fs = fi < grid.FloorSets.Count ? grid.FloorSets[fi].Text.ToUpperInvariant() : null;
            foreach (var s in new[] { ws, fs })
            {
                if (s == null)
                    continue;
                if (!cells.TryGetValue(s, out var d))
                    cells[s] = d = new Dictionary<string, int>();
                d[level] = d.GetValueOrDefault(level) + 1;
            }
            if (ws != null && fs != null)
            {
                if (!floors.TryGetValue(ws, out var p))
                    floors[ws] = p = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                p[fs] = p.GetValueOrDefault(fs) + 1;
            }
        }
    }
}
