using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit;

namespace Eck.Core.Tests;

/// <summary>
/// The tops of the rooms in the views from behind and out of the eyes (0.9.76, the user's point 75; 0.9.78, point 81): eck_ceiling.c makes them in the game of the black pieces its levels have over their cells,
/// eck_vault.c reckons their shape. Here: that what these rely on is so in every level of the game. Whether the shape has holes is asked by research/scripts/vault_check.
/// </summary>
public class CeilingTests
{
    /// <summary>As in eck_ceiling.c: a cell whose pieces do not reach so high has nothing but what lies on its walls.</summary>
    private const float Flat = 385;

    private static string Source(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", name)))
            root = root.Parent;
        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", name));
    }

    /// <summary>The levels of the game that are built of cells with walls, and the numbers of the sets those are of.</summary>
    private static IEnumerable<(string Name, RfcGridChunk Grid, List<string> Sets)> Levels(GameData game)
    {
        foreach (var entry in game.Package("Resource.rpk").Entries)
        {
            RfcFile file;
            try
            {
                file = game.ReadModel(new AssetPath("Resource.rpk", entry.Name));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
            {
                continue;
            }
            if (file.Grid is not { CellCount: > 0 } grid)
                continue;
            var sets = Enumerable.Range(0, grid.Walls.Length).Where(i => (grid.Walls[i] & LevelGridBuilder.FlagCell) != 0).Select(i => (int)(grid.Sets[i] & 15)).Distinct()
                .Where(n => n < grid.WallSets.Count).Select(n => grid.WallSets[n].Text).ToList();
            if (sets.Count > 0)
                yield return (entry.Name, grid, sets);
        }
    }

    private static Func<string, RfcFile?> Reader(GameData game)
    {
        var files = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        return name =>
        {
            if (!files.TryGetValue(name, out var file))
                files[name] = file = game.FindEntry(new AssetPath("Resource.rpk", name + ".rfc")) == null ? null : game.ReadModel(new AssetPath("Resource.rpk", name + ".rfc"));
            return file;
        };
    }

    [SkippableFact]
    public void Every_set_of_walls_has_a_stone_the_level_can_give()
    {
        using var game = GameData.Open(RealGame.Require());
        var read = Reader(game);
        var kinds = Regex.Matches(Source("eck_vault.c"), "^    \\{\"([^\"]*)\", \\{((?:\"[^\"]+\"(?:, )?)+)\\}, (\\d+), (\\d+), (\\d+), ([0-9.]+)f?, (\\d+)(?:, \\{[0-9.]+f, [0-9.]+f\\})?\\},", RegexOptions.Multiline)
            .Select(m => (Set: m.Groups[1].Value, Stones: Regex.Matches(m.Groups[2].Value, "\"([^\"]+)\"").Select(s => s.Groups[1].Value).ToList())).ToList();
        Assert.True(kinds.Count >= 11, $"{kinds.Count}");
        // the last one is for whatever has none of its own
        Assert.Equal("", kinds[^1].Set);
        Assert.All(kinds, k => Assert.All(k.Stones, s => Assert.InRange(s.Length, 1, 16)));
        int levels = 0;
        foreach (var (name, grid, sets) in Levels(game))
        {
            levels++;
            var files = grid.WallSets.Concat(grid.FloorSets).Select(s => read(s.Text)).Where(f => f != null).ToList();
            foreach (var set in sets)
            {
                var kind = kinds.First(k => set.StartsWith(k.Set, StringComparison.OrdinalIgnoreCase));
                Assert.True(kind.Set != "", $"{name}: nothing is said of {set}");
                Assert.True(kind.Stones.Any(s => files.Any(f => game.FindMaterial(s, f).Material != null)), $"{name}: {set} finds none of {string.Join(", ", kind.Stones)}");
            }
        }
        Assert.True(levels >= 15, $"{levels}");
    }

    /// <summary>What the module calls the middle of a room and what comes down to its walls: the pieces of every set part so.</summary>
    [SkippableFact]
    public void The_black_tops_rise_from_the_walls_to_one_height()
    {
        using var game = GameData.Open(RealGame.Require());
        var read = Reader(game);
        foreach (var set in Levels(game).SelectMany(l => l.Sets).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            var file = read(set)!;
            var nodes = file.Nodes.ToList();
            var places = ModelNode.Of(file);
            float top = 0, low = float.MaxValue;
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].Name.Text.StartsWith("+R", StringComparison.Ordinal) && nodes[i].Mesh?.PositionStream is { } points)
                    for (int k = 0; k < points.Count; k++)
                    {
                        float y = Vector3.Transform(points.Vec3(k), places[i].Place).Y;
                        top = Math.Max(top, y);
                        low = Math.Min(low, y);
                    }
            Assert.True(top is >= Flat and < 800, $"{set}: {top}");
            Assert.True(low < top - 50, $"{set}: {low} {top}");
        }
    }

    /// <summary>No hole is left between the pieces: from within a room nothing is seen past its top.</summary>
    [SkippableTheory]
    [InlineData("exanima02")]
    [InlineData("exanima05")]
    public void Every_cell_with_walls_is_covered_whole(string level)
    {
        using var game = GameData.Open(RealGame.Require());
        var grid = game.ReadModel(new AssetPath("Resource.rpk", level + ".rfc")).Grid!;
        var built = new LevelGridBuilder(grid, Reader(game), ceilings: true).Build();
        const int per = 12;
        const float step = RfcGridChunk.CellSize / per;
        int wide = grid.Width * per, deep = grid.Height * per;
        float x0 = grid.Width / 2 * RfcGridChunk.CellSize, z0 = grid.Height / 2 * RfcGridChunk.CellSize;
        var covered = new bool[wide * deep];
        var nodes = new Dictionary<string, List<RfcNode>>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in built.Meshes.Where(m => m.Kind == GridPieceKind.Ceiling))
        {
            if (!nodes.TryGetValue(piece.Set, out var list))
                nodes[piece.Set] = list = built.SetFileOf(piece.Set)!.Nodes.ToList();
            var mesh = list[piece.Node].Mesh!;
            var points = mesh.PositionStream!;
            var corners = mesh.List(1)!.Indices;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                var p = Enumerable.Range(0, 3).Select(c => Vector3.Transform(points.Vec3(corners[mesh.Triangles[t * 3 + c]]), piece.World) + new Vector3(x0, 0, z0)).ToArray();
                float area = (p[1].X - p[0].X) * (p[2].Z - p[0].Z) - (p[2].X - p[0].X) * (p[1].Z - p[0].Z);
                if (Math.Abs(area) < 1)
                    continue;
                for (int z = Math.Max(0, (int)(p.Min(v => v.Z) / step)); z < deep && z * step < p.Max(v => v.Z); z++)
                    for (int x = Math.Max(0, (int)(p.Min(v => v.X) / step)); x < wide && x * step < p.Max(v => v.X); x++)
                    {
                        float px = (x + 0.5f) * step, pz = (z + 0.5f) * step;
                        covered[z * wide + x] |= Enumerable.Range(0, 3).All(i => ((p[(i + 1) % 3].X - px) * (p[(i + 2) % 3].Z - pz) - (p[(i + 2) % 3].X - px) * (p[(i + 1) % 3].Z - pz)) / area >= -1e-3f);
                    }
            }
        }
        int cells = 0;
        for (int i = 0; i < grid.CellCount; i++)
        {
            // (a cell with a corner cut off has a part that lies outside of its room)
            if ((grid.Walls[i] & LevelGridBuilder.FlagCell) == 0 || (grid.Sets[i] & 0x1F0000) != 0 || ((grid.Sets[i] & 15) == 15 && (grid.Walls[i] & LevelGridBuilder.FlagFallback) == 0))
                continue;
            cells++;
            int row = i / grid.Width, column = i % grid.Width, open = 0;
            for (int z = 0; z < per; z++)
                for (int x = 0; x < per; x++)
                    if (!covered[(row * per + z) * wide + column * per + x])
                        open++;
            Assert.True(open == 0, $"{level}: the cell {column}, {row} is open by {open} of {per * per}");
        }
        Assert.True(cells > 500, $"{cells}");
    }

    [SkippableFact]
    public void Every_place_of_the_game_the_tops_ask_for_is_there()
    {
        var install = RealGame.Require();
        Skip.IfNot(install.Version.IsKnown);
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, "Exanima.exe"));
        int pe = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(0x3C)), count = BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(pe + 6)), first = pe + 24 + BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(pe + 20));
        int At(int rva)
        {
            for (int i = 0; i < count; i++)
            {
                var section = exe.AsSpan(first + i * 40);
                int size = BinaryPrimitives.ReadInt32LittleEndian(section[8..]), va = BinaryPrimitives.ReadInt32LittleEndian(section[12..]), raw = BinaryPrimitives.ReadInt32LittleEndian(section[20..]);
                if (rva >= va && rva < va + size)
                    return raw + rva - va;
            }
            return -1;
        }
        var source = Source("eck_ceiling.c");
        var places = Regex.Matches(source, "\\{\"(\\w+)\", 0x([0-9A-F]+), (\\d+), \"([0-9A-F? ]+)\"\\}").ToDictionary(m => int.Parse(m.Groups[2].Value, NumberStyles.HexNumber), m => m.Groups[4].Value.Split(' '));
        Assert.True(places.Count >= 11, $"{places.Count}");
        foreach (var (rva, bytes) in places)
        {
            Assert.Equal(24, bytes.Length);
            int at = At(rva);
            for (int i = 0; i < bytes.Length; i++)
                Assert.True(exe[at + i] == byte.Parse(bytes[i], NumberStyles.HexNumber), $"{rva:X}+{i}");
        }
        // every function of the game's it calls is one of them, and the two calls it leads away go where it says
        foreach (Match call in Regex.Matches(source, "Fn\\)GAME\\(0x([0-9A-F]+)\\)"))
            Assert.Contains(int.Parse(call.Groups[1].Value, NumberStyles.HexNumber), places.Keys);
        foreach (Match lead in Regex.Matches(source, "Lead\\((\\w+), 0x([0-9A-F]+),"))
        {
            int rva = int.Parse(Regex.Match(source, $"#define {lead.Groups[1].Value} 0x([0-9A-F]+)").Groups[1].Value, NumberStyles.HexNumber), at = At(rva);
            Assert.Contains(rva, places.Keys);
            Assert.Equal(0xE8, exe[at]);
            Assert.Equal(int.Parse(lead.Groups[2].Value, NumberStyles.HexNumber), rva + 5 + BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(at + 1)));
        }
    }

    /// <summary>The game's own view looks from above: it must not see them, nor the lamps when they make their shadows.</summary>
    [Fact]
    public void The_games_own_view_and_its_lamps_do_not_see_them()
    {
        var hide = Source("eck_hide.c");
        Assert.Matches("(?s)static char InView\\(void \\*volume, const float \\*ball\\)\\s*\\{\\s*if \\(CeilingOut\\(\\(const BYTE \\*\\)ball - MIDDLE_THERE, g_tops\\)\\)\\s*return 0;", hide);
        Assert.Matches("(?s)int CeilingOut\\(const BYTE \\*thing, int tops\\)\\s*\\{[^}]*if \\(!tops\\)\\s*return CeilingIs\\(thing\\) \\|\\| CeilingOuter\\(thing\\);", Source("eck_ceiling.c"));
        Assert.Contains("g_tops = g_along && CeilingSeen(sector);", hide);
        Assert.Contains("void HideLooked(void) { g_along = g_tops = 0; }", hide);
        // they are only made when that part of the module is there to leave them out
        Assert.Contains("if (HideTops())", Source("eck_ceiling.c"));
        Assert.Contains("eck_ceiling.c eck_vault.c", Source("build.bat"));
    }

    /// <summary>
    /// The black of a piece of the walls hangs on it as «+R…», in two pieces of the game's as «+W…»; where it lies on the walls it is more than 2 m high, so eck_vault.c finds there what the band of stone goes over. The
    /// flame of a torch hangs on some pieces, too: it is no mesh, and is not to be taken for one.
    /// </summary>
    [SkippableFact]
    public void The_black_of_a_piece_of_the_walls_is_told_by_its_name()
    {
        using var game = GameData.Open(RealGame.Require());
        var read = Reader(game);
        int pieces = 0;
        var odd = new List<string>();
        foreach (var set in Levels(game).SelectMany(l => l.Sets).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            var nodes = read(set)!.Nodes.ToList();
            foreach (var kid in nodes.Where(n => n.Parent > 0 && n.Mesh != null && nodes[(int)n.Parent - 1].Parent == 0 && nodes[(int)n.Parent - 1].Name.Text is ['+', 'W' or 'C' or 'T', ..]))
            {
                string name = kid.Name.Text;
                if (name is ['+', not ('F' or 'R'), ..])
                {
                    odd.Add(name);
                    Assert.Equal('W', name[1]);
                }
                if (name is not ['+', 'R' or 'W', ..])
                    continue;
                pieces++;
                Assert.Contains(kid.Mesh!.Groups, x => x.Material.Text.StartsWith('_'));
                var points = kid.Mesh.PositionStream!;
                float low = Enumerable.Range(0, points.Count).Min(k => Vector3.Transform(points.Vec3(k), kid.LocalMatrix).Y);
                Assert.True(low is > 200 and < 900, $"{set} {name}: {low}");
            }
        }
        Assert.True(pieces > 500, $"{pieces}");
        Assert.InRange(odd.Count, 1, 2);
    }

    /// <summary>What lies under the ground of a level with a sky (the crypt of the island) has a lid; the module knows it and the hill over it by their names.</summary>
    [Fact]
    public void The_module_knows_a_lid_and_its_hill_by_the_names_the_kit_gives_them()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "src", "Eck.Core", "Levels", "Island", "HillMaker.cs")))
            root = root.Parent;
        string maker = File.ReadAllText(Path.Combine(root.FullName, "src", "Eck.Core", "Levels", "Island", "HillMaker.cs")), town = File.ReadAllText(Path.Combine(root.FullName, "src", "Eck.Core", "Levels", "Island", "IslandTown.cs"));
        Assert.Contains("$\"Roof{++number:00}\"", town);
        Assert.Contains("\"Lid\" + name[4..]", maker);
        var module = Source("eck_ceiling.c");
        Assert.Contains("memcmp(lid + NAME, \"Lid\", 3)", module);
        Assert.Contains("strncmp((const char *)roof + NAME + 4, (const char *)g_lids[k] + NAME + 3, 12)", module);
    }
}
