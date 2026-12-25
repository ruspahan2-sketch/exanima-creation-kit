using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels.Island;

namespace Eck.Core.Levels;

/// <summary>
/// Levels under the open sky (0.9.75): houses with roofs in a country, not rooms in the rock. The game covers with black whatever cannot be seen from the room the player is in; for these the kit's module
/// (<c>src/Eck.Runtime/eck_open.c</c>) leaves the black out and keeps the open country in sight. They are known by their cells: hundreds of them have no ceiling (the kind 1 of a cell's special piece, which
/// no level of the game uses for its ground).
/// </summary>
public static class OpenLevels
{
    public const string ModuleFile = "eck_open.txt";
    private const uint KindOfCell = 0x1F0000, NoCeiling = 0x10000;
    private const int Least = 200;

    public static bool Is(RfcGridChunk? grid) =>
        grid != null && Enumerable.Range(0, grid.CellCount).Count(i => (grid.Walls[i] & RoomGrid.Built) != 0 && (grid.Sets[i] & KindOfCell) == NoCeiling) >= Least;

    /// <summary>The file the module reads: the names the levels have in the game; null — none is of this kind.</summary>
    public static byte[]? Text(IEnumerable<(string Entry, byte[] Data)> levels)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var roofs = new List<string>();
        foreach (var (entry, data) in levels)
            if (entry.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) && Open(data) is { } file && names.Add(Path.GetFileNameWithoutExtension(entry).ToLowerInvariant()))
                roofs.AddRange(RoofsOf(Path.GetFileNameWithoutExtension(entry).ToLowerInvariant(), file));
        return names.Count == 0 ? null : Encoding.ASCII.GetBytes("eck-open 2\n" + string.Concat(names.Select(n => $"open {n}\n")) + string.Concat(roofs));
    }

    /// <summary>
    /// The roofs of a level: nodes of its own named Roof… and Tower…. The name, the box round the mesh as it is (its file says another middle: <see cref="Island.RoofMaker"/>), the cells whose middle it
    /// covers; a tower has no cells, it goes while it is between the camera and the player. A hill over a cellar (<see cref="Island.HillMaker"/>) goes on over the land: its cells are those its ceiling covers, and
    /// after them stands how high that ceiling lies — who is higher stands on the hill.
    /// </summary>
    private static IEnumerable<string> RoofsOf(string level, RfcFile file)
    {
        if (file.Grid is not { } grid)
            yield break;
        foreach (var node in file.Nodes)
        {
            string name = node.Name.Text;
            bool tower = name.StartsWith("Tower", StringComparison.Ordinal);
            if (!tower && !name.StartsWith("Roof", StringComparison.Ordinal) || node.Mesh is not { PositionStream: { } stream, HasTriangles: true } mesh || name.Contains(' '))
                continue;
            var place = node.LocalMatrix;
            var points = Enumerable.Range(0, stream.Count).Select(i => Vector3.Transform(stream.Vec3(i), place)).ToArray();
            // (the box holds the triangle under the ground, too, that has the middle of a roof in the street: the game hangs a mesh on the room its middle lies in, RoofMaker.LeanOut. The lowest is where the
            // eaves hang: up to there the walls of the house hide what is behind them)
            var (lo, hi) = (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
            lo.Y = points.Where(p => p.Y > RoofMaker.LeanDepth + 1).Select(p => p.Y).DefaultIfEmpty(lo.Y).Min();
            var line = new StringBuilder(FormattableString.Invariant($"roof {level} {name} {lo.X:0.#} {lo.Y:0.#} {lo.Z:0.#} {hi.X:0.#} {hi.Y:0.#} {hi.Z:0.#}"));
            if (!tower)
            {
                float? top = null;
                // («Roof19b» — the plants on it)
                if (file.Nodes.FirstOrDefault(n => n.Name.Text == "Lid" + name[4..].TrimEnd('b')) is { Mesh: { PositionStream: { } below, HasTriangles: true } } lid)
                {
                    (mesh, stream, place) = (lid.Mesh, below, lid.LocalMatrix);
                    points = Enumerable.Range(0, stream.Count).Select(i => Vector3.Transform(stream.Vec3(i), place)).ToArray();
                    top = points.Max(p => p.Y);
                }
                var of = mesh.List(stream.ListId)?.Indices;
                var covered = new HashSet<(int, int)>();
                for (int t = 0; t + 2 < mesh.Triangles.Length; t += 3)
                {
                    Vector2 P(int k) => points[of?[mesh.Triangles[t + k]] ?? mesh.Triangles[t + k]] is var p ? new Vector2(p.X, p.Z) : default;
                    var (a, b, c) = (P(0), P(1), P(2));
                    int c0 = Column(MathF.Min(a.X, MathF.Min(b.X, c.X))), c1 = Column(MathF.Max(a.X, MathF.Max(b.X, c.X))), r0 = Row(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), r1 = Row(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
                    for (int r = r0; r <= r1; r++)
                        for (int k = c0; k <= c1; k++)
                            // (a hair off the middle: edges of the mesh go through it)
                            if (Inside(new Vector2((k - grid.Width / 2 + 0.5f) * RfcGridChunk.CellSize + 3, (r - grid.Height / 2 + 0.5f) * RfcGridChunk.CellSize + 7), a, b, c))
                                covered.Add((k, r));
                }
                foreach (var (c, r) in covered.Order())
                    line.Append(FormattableString.Invariant($" {c},{r}"));
                if (top is { } height)
                    line.Append(FormattableString.Invariant($" over {height:0.#}"));
            }
            yield return line.Append('\n').ToString();
        }
        int Column(float x) => (int)MathF.Floor(x / RfcGridChunk.CellSize) + grid.Width / 2;
        int Row(float z) => (int)MathF.Floor(z / RfcGridChunk.CellSize) + grid.Height / 2;
        static float Side(Vector2 p, Vector2 a, Vector2 b) => (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
        static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c) => (Side(p, a, b), Side(p, b, c), Side(p, c, a)) is var (x, y, z) && (x > 0 && y > 0 && z > 0 || x < 0 && y < 0 && z < 0);
    }

    public static byte[]? Text(IEnumerable<BuiltLevel> levels) => Text(levels.Where(l => l.IsLevel).Select(l => (l.Target.Entry, l.Data)));

    private static RfcFile? Open(byte[] data)
    {
        try
        {
            return RfcReader.Parse(data) is var file && Is(file.Grid) ? file : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IO.EckFormatException)
        {
            return null;
        }
    }

    /// <summary>The files of the module with this one among them.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? open) =>
        open == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = open };
}
