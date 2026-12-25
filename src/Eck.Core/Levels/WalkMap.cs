using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>The points of one thing of a level the game's walk map is made of, in level space.</summary>
/// <param name="Source">What they belong to: a <see cref="GridMesh"/>, an <see cref="RfcPlacement"/>, an <see cref="RfcNode"/>; null — the ground.</param>
public sealed record WalkPoints(object? Source, Vector3[] Points);

/// <summary>
/// Where people can walk in a level: the map the game steers everybody by, the player too (class TPathFinder, 0.9.48).
/// <para>
/// [VERIFIED: code FUN_1000ca450, FUN_1000ca1a0, FUN_1000c8ac0, FUN_1000c8e60, FUN_1000c7ab0; in the game — the stairs of
/// 22.12.2026, research/evidence/walk_height_report.md] The level is cut into columns of 30 × 30 cm, a column into 255 steps of 10 cm
/// that end at the level's own height (<see cref="LevelHeights.WalkTop"/>). The points of everything that stands still
/// (the clouds of the models, a floor's own points) fill steps; what is filled close together makes a layer, the two upper
/// layers count. A layer whose top is in the last 150 cm is a place nobody goes. A step up is 40 cm at most, over the head
/// a metre must be free.
/// </para>
/// </summary>
public sealed class WalkMap
{
    /// <summary>A column of the map, a step of its height, centimetres (DAT_10030aee0, DAT_10030aee8).</summary>
    public const int Cell = 30, Step = 10;
    /// <summary>Steps in a column; a layer higher than <see cref="MostTop"/> is closed.</summary>
    public const int Steps = 255, MostTop = 0xF0, Closed = 0xFF;
    /// <summary>How far up a walker steps, how much room it needs over its feet, how deep it goes down by itself — in steps.</summary>
    public const int StepUp = 4, Headroom = 10, StepDown = 14;
    /// <summary>Gaps up to this many steps do not part a layer; a finished layer that begins this high is left out.</summary>
    private const int Gap = 12, HighBottom = 0xEB;

    private readonly byte[] _tops, _bottoms;

    private WalkMap(int width, int height, int walkTop)
    {
        Width = width;
        Height = height;
        WalkTop = walkTop;
        Base = walkTop - Steps * Step;
        _tops = new byte[width * height * 2];
        _bottoms = new byte[width * height * 2];
    }

    /// <summary>Columns of the map along X and Z.</summary>
    public int Width { get; }
    public int Height { get; }
    /// <summary>The upper end of the columns, and the lower one, centimetres.</summary>
    public int WalkTop { get; }
    public float Base { get; }

    /// <summary>The top and the bottom of a layer (0 — the lower, or the only one; 1 — the upper), in steps; 0 — no layer.</summary>
    public int Top(int x, int z, int layer) => _tops[(z * Width + x) * 2 + layer];
    public int Bottom(int x, int z, int layer) => _bottoms[(z * Width + x) * 2 + layer];

    /// <summary>The height of a step of the map, centimetres.</summary>
    public float HeightOf(int step) => step * Step + Base;
    /// <summary>The step a height falls into.</summary>
    public int StepOf(float y) => (int)Math.Round(y * 0.1 + 0.5 - Base * 0.1);

    /// <summary>The middle of a column on the ground.</summary>
    public Vector2 Centre(int x, int z) => new((x - Width / 2 + 0.5f) * Cell, (z - Height / 2 + 0.5f) * Cell);

    public (int X, int Z) ColumnOf(float x, float z) =>
        (Width / 2 + (int)MathF.Round(x / Cell - 0.5f), Height / 2 + (int)MathF.Round(z / Cell - 0.5f));

    // ---------------------------------------------------------------- the points

    /// <summary>
    /// The points of everything in the level that stands still, as the game takes them: the pieces of the walls (their
    /// clouds), the floor of every cell, the furniture, the level's own meshes, the ground. Doors and things of the object
    /// base are left out: they open and move.
    /// </summary>
    /// <param name="own">A model that is not in the game's library (an own one of the project); null — there is none.</param>
    public static List<WalkPoints> Collect(GameData game, RfcFile level, Func<string, RfcFile?>? own = null, LevelTerrain? terrain = null)
    {
        var all = new List<WalkPoints>();
        var files = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        RfcFile? Read(AssetPath path)
        {
            if (files.TryGetValue(path.ToString(), out var f))
                return f;
            try
            {
                f = game.FindEntry(path) == null ? null : game.ReadModel(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
            {
                f = null;
            }
            return files[path.ToString()] = f;
        }
        if (level.Grid is { } grid && grid.CellCount > 0)
        {
            var builder = new LevelGridBuilder(grid, name => Read(new AssetPath("Resource.rpk", name + ".rfc"))).Build();
            var clouds = new Dictionary<(string, int), Vector3[]?>();
            var setNodes = new Dictionary<string, List<RfcNode>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in builder.Meshes)
            {
                if (m.Kind == GridPieceKind.Ceiling)
                    continue;
                if (!setNodes.TryGetValue(m.Set, out var nodes))
                    setNodes[m.Set] = nodes = builder.SetFileOf(m.Set)?.Nodes.ToList() ?? [];
                if (m.Node >= nodes.Count)
                    continue;
                bool floor = m.Kind == GridPieceKind.Floor;
                if (!clouds.TryGetValue((m.Set, m.Node), out var cloud))
                    clouds[(m.Set, m.Node)] = cloud = floor ? FloorPoints(nodes[m.Node])
                        : !StandsStill(nodes[m.Node]) ? null
                        : CloudOf(nodes[m.Node]) ?? (m.Kind == GridPieceKind.Prop ? MadeCloud(nodes[m.Node]) : null);
                if (cloud != null)
                    all.Add(new WalkPoints(m, cloud.Select(p => Vector3.Transform(p, m.World) + new Vector3(0, floor ? FloorLift : 0, 0)).ToArray()));
            }
        }
        var models = new Dictionary<string, Vector3[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in level.Placements)
        {
            if (!models.TryGetValue(p.Name.Text, out var points))
                models[p.Name.Text] = points = PointsOf(Read(new AssetPath("Objlib.rpk", p.Name.Text)) ?? own?.Invoke(p.Name.Text));
            if (points.Length == 0)
                continue;
            var at = p.LocalMatrix;
            all.Add(new WalkPoints(p, points.Select(q => Vector3.Transform(q, at)).ToArray()));
        }
        var nodes2 = level.Nodes.ToList();
        if (nodes2.Any(n => StandsStill(n) && CloudOf(n) != null))
        {
            var world = ModelBuilder.NodeMatrices(level);
            for (int i = 0; i < nodes2.Count; i++)
                if (StandsStill(nodes2[i]) && CloudOf(nodes2[i]) is { } cloud)
                {
                    var m = world[i];
                    all.Add(new WalkPoints(nodes2[i], cloud.Select(q => Vector3.Transform(q, m)).ToArray()));
                }
        }
        if (terrain != null)
        {
            var ground = new List<Vector3>();
            const int half = RftFile.Quads / 2;
            foreach (var t in terrain.Tiles)
            {
                var (cx, cz) = terrain.File.BlockCentre(t.Block.X, t.Block.Y);
                float x0 = cx + RftFile.Spacing * (t.Tx * LevelTerrain.TileQuads - half), z0 = cz + RftFile.Spacing * (t.Ty * LevelTerrain.TileQuads - half);
                float side = RftFile.Spacing * LevelTerrain.TileQuads;
                for (float z = Cell / 2f; z < side; z += Cell)
                    for (float x = Cell / 2f; x < side; x += Cell)
                        if (terrain.HeightAt(x0 + x, z0 + z) is { } y)
                            ground.Add(new Vector3(x0 + x, y, z0 + z));
            }
            if (ground.Count > 0)
                all.Add(new WalkPoints(null, ground.ToArray()));
        }
        return all;
    }

    /// <summary>
    /// A floor is entered half a step under itself: its cloud lies ten centimetres down and is lifted by half a step
    /// (+0x36C = 0.5, FUN_100145C90) [VERIFIED: the map of the running game].
    /// </summary>
    private const float FloorLift = -Step / 2f;

    /// <summary>The bit of flags2 the leaves of trees have: their clouds are not in the running game's map.</summary>
    private const uint Leaves = 0x20000000;

    /// <summary>
    /// What counts for the map: a mesh of type 0x89 that is not one of the things that move and not leaves. A thing one can
    /// walk through counts too when it has a cloud: people stop before it [VERIFIED: in the game, 22.12.2026].
    /// </summary>
    internal static bool StandsStill(RfcNode n) =>
        (n.Flags1 & 0xFFF) == GameModel.MeshNode && ((n.Flags2 & 0x10) == 0 || (n.Flags1 & 0x80000) != 0) && (n.Flags2 & Leaves) == 0;

    /// <summary>The cloud of points of a mesh node (0x3D0CEC05), null — it has none.</summary>
    public static Vector3[]? CloudOf(RfcNode n)
    {
        if (n.SubChunks.FirstOrDefault(c => c.Type == GameModel.ShadePoints)?.Data is not { Length: >= 8 } d)
            return null;
        int count = Math.Min(BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(4)), (d.Length - 8) / 12);
        if (count <= 0)
            return null;
        var points = new Vector3[count];
        for (int i = 0; i < count; i++)
            points[i] = new Vector3(BitConverter.ToSingle(d, 8 + i * 12), BitConverter.ToSingle(d, 12 + i * 12), BitConverter.ToSingle(d, 16 + i * 12));
        return points;
    }

    /// <summary>The clouds of a model's still nodes, relative to its first root (as a level places it).</summary>
    public static Vector3[] PointsOf(RfcFile? file)
    {
        if (file == null)
            return [];
        var nodes = file.Nodes.ToList();
        if (!nodes.Any(n => StandsStill(n) && CloudOf(n) != null))
            return [];
        var world = ModelBuilder.NodeMatrices(file, objectSpace: true);
        var points = new List<Vector3>();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (!StandsStill(nodes[i]) || CloudOf(nodes[i]) is not { } cloud)
                continue;
            var m = world[i];
            points.AddRange(cloud.Select(p => Vector3.Transform(p, m)));
        }
        return points.ToArray();
    }

    /// <summary>
    /// The cloud of a thing in the floor (a grate): the set files keep none, the game makes them while it builds the cell
    /// [VERIFIED: the map of the running game].
    /// </summary>
    private static Vector3[]? MadeCloud(RfcNode node)
    {
        if (node.Mesh is not { PositionStream: { Count: > 0 } stream, HasTriangles: true } mesh)
            return null;
        var positions = new List<Vector3>(stream.Count);
        for (int i = 0; i < stream.Count; i++)
            positions.Add(stream.Vec3(i));
        var list = mesh.List(stream.ListId)?.Indices;
        var of = Enumerable.Range(0, mesh.VertexCount).Select(v => Math.Clamp(list?[v] ?? v, 0, stream.Count - 1)).ToList();
        var cloud = GameModel.Cloud(positions, of, mesh.Triangles.ToList(), positions.Aggregate(Vector3.Min), positions.Aggregate(Vector3.Max));
        return cloud.Count > 0 ? cloud.ToArray() : null;
    }

    /// <summary>
    /// Points over the triangles of a floor piece, ten centimetres apart: the game makes a cloud of the merged floor of a
    /// cell (FUN_100289AF0); for the map only the columns it covers and its height count.
    /// </summary>
    private static Vector3[]? FloorPoints(RfcNode node)
    {
        if (node.Mesh is not { PositionStream: { } stream, HasTriangles: true } mesh)
            return null;
        var list = mesh.List(stream.ListId)?.Indices;
        Vector3 At(int v)
        {
            int k = list?[v] ?? v;
            return k < stream.Count ? stream.Vec3(k) : Vector3.Zero;
        }
        var points = new List<Vector3>();
        var t = mesh.Triangles;
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            var (a, b, c) = (At(t[i]), At(t[i + 1]), At(t[i + 2]));
            float area = Vector3.Cross(b - a, c - a).Length() / 2;
            if (area < 1)
                continue;
            int n = Math.Clamp((int)MathF.Ceiling(MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a))) / 10f), 1, 120);
            for (int u = 0; u <= n; u++)
                for (int v = 0; v <= n - u; v++)
                {
                    // a little inside: a piece does not reach into the next column by its edge
                    float s = 0.001f + (u / (float)n) * 0.997f, w = 0.001f + (v / (float)n) * 0.997f;
                    points.Add(a + (b - a) * s + (c - a) * w);
                }
        }
        return points.Count > 0 ? points.ToArray() : null;
    }

    // ---------------------------------------------------------------- the map

    /// <param name="gridWidth">Cells of the level along X and Z (of 600 cm); 0 — 16, as the game takes a level without a grid.</param>
    public static WalkMap Build(IEnumerable<WalkPoints> things, int gridWidth, int gridHeight, int walkTop)
    {
        const int per = (int)RfcGridChunk.CellSize / Cell;
        var map = new WalkMap((gridWidth > 0 ? gridWidth : 16) * per, (gridHeight > 0 ? gridHeight : 16) * per, walkTop);
        int w = map.Width, h = map.Height;
        double floor = map.Base * 0.1;
        var filled = new ulong[w * h * 4];
        foreach (var thing in things)
        {
            bool ground = thing.Source == null;
            foreach (var p in thing.Points)
            {
                var (x, z) = map.ColumnOf(p.X, p.Z);
                int y = (int)Math.Round(p.Y * 0.1 + (ground ? 0 : 0.5) - floor);
                if (x <= 0 || x >= w - 1 || z <= 0 || z >= h - 1 || y < 0 || y >= Steps)
                    continue;
                int at = (z * w + x) * 4;
                if (ground)
                {
                    // the ground is full down to the bottom
                    for (int k = 0; k < y >> 6; k++)
                        filled[at + k] = ulong.MaxValue;
                    filled[at + (y >> 6)] |= (y & 63) == 63 ? ulong.MaxValue : (1UL << ((y & 63) + 1)) - 1;
                }
                else
                {
                    filled[at + (y >> 6)] |= 1UL << (y & 63);
                }
            }
        }
        Span<(int Top, int Bottom)> layers = stackalloc (int, int)[3];
        for (int c = 0; c < w * h; c++)
        {
            var column = filled.AsSpan(c * 4, 4);
            if ((column[0] | column[1] | column[2] | column[3]) == 0)
                continue;
            int n = Layers(MemoryMarshal.AsBytes(column), layers);
            // the topmost layer is the second of the pair, unless it is the only one
            var lower = layers[n > 1 ? 1 : 0];
            map._tops[c * 2] = (byte)lower.Top;
            map._bottoms[c * 2] = (byte)lower.Bottom;
            if (n > 1)
            {
                map._tops[c * 2 + 1] = (byte)layers[0].Top;
                map._bottoms[c * 2 + 1] = (byte)layers[0].Bottom;
            }
        }
        return map;
    }

    /// <summary>
    /// The layers of a column from the top, three at most. FUN_1000C8AC0 step by step, with its ways: it looks at the column
    /// byte by byte, and a layer goes on down to the end of the byte its last filled step is in.
    /// </summary>
    private static int Layers(ReadOnlySpan<byte> column, Span<(int Top, int Bottom)> layers)
    {
        bool search = true;
        int found = 0, top = 0, bottom = 0, last = int.MaxValue, at = 31, bit = 7;
        do
        {
            byte now = column[at];
            if (search)
            {
                if (now == 0)
                {
                    at--;
                    continue;
                }
                for (int k = bit; k >= 0; k--)
                    if ((now & 1 << k) != 0)
                    {
                        (at, bit) = k == 0 ? (at - 1, 7) : (at, k - 1);
                        break;
                    }
                search = false;
                int y = at * 8 + bit + 1;
                if (last - (long)y > Gap)
                {
                    if (top > 0 && bottom < HighBottom)
                    {
                        layers[found++] = (top > MostTop ? Closed : top, bottom);
                        if (found == 3)
                            return 3;
                    }
                    bottom = 0;
                    top = y;
                }
                last = y;
            }
            else if (now == 0xFF)
            {
                at--;
            }
            else
            {
                for (int k = bit; k >= 0; k--)
                    if ((now & 1 << k) == 0)
                    {
                        (at, bit) = k == 0 ? (at - 1, 7) : (at, k - 1);
                        break;
                    }
                search = true;
                last = bottom = at * 8 + bit + 1;
            }
        }
        while (at >= 0);
        if (top > 0)
            layers[found++] = (top > MostTop ? Closed : top, bottom);
        return found;
    }

    /// <summary>
    /// The layer a walker standing at step <paramref name="from"/> comes to in the next column, and its height; −1 — it is
    /// stopped there or has nothing to stand on (FUN_1000C7AB0).
    /// </summary>
    public (int Layer, int Height) Go(int from, int x, int z)
    {
        int c = (z * Width + x) * 2;
        int a = _tops[c], aLow = _bottoms[c], b = _tops[c + 1], bLow = _bottoms[c + 1];
        int layer = -1, height = -1;
        if (a != 0)
        {
            if (a > from + StepUp)
            {
                if (aLow < from + Headroom)
                    return (-1, -1);
            }
            else
            {
                (layer, height) = (0, a);
            }
        }
        if (b != 0)
        {
            if (b > from + StepUp)
            {
                if (bLow < from + Headroom && !(bLow == 0 && a <= b))
                    return (-1, -1);
            }
            else if (b > height)
            {
                (layer, height) = (1, b);
            }
        }
        return height == Closed ? (-1, -1) : (layer, height);
    }

    /// <summary>
    /// Everything that can be reached on foot from the given places, by column and layer (index (z · width + x) · 2 + layer):
    /// up by <see cref="StepUp"/>, down by <see cref="StepDown"/>.
    /// </summary>
    public bool[] Reach(IEnumerable<(int X, int Z, int Layer)> from)
    {
        var reached = new bool[Width * Height * 2];
        var queue = new Queue<int>();
        foreach (var (x, z, layer) in from)
        {
            int i = (z * Width + x) * 2 + layer;
            if (x > 0 && z > 0 && x < Width - 1 && z < Height - 1 && _tops[i] is not 0 and not Closed && !reached[i])
            {
                reached[i] = true;
                queue.Enqueue(i);
            }
        }
        while (queue.TryDequeue(out int i))
        {
            int c = i / 2, x = c % Width, z = c / Width, h = _tops[i];
            for (int d = 0; d < 4; d++)
            {
                int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (nx <= 0 || nz <= 0 || nx >= Width - 1 || nz >= Height - 1)
                    continue;
                var (layer, height) = Go(h, nx, nz);
                if (layer < 0 || height < h - StepDown)
                    continue;
                int k = (nz * Width + nx) * 2 + layer;
                if (reached[k])
                    continue;
                reached[k] = true;
                queue.Enqueue(k);
            }
        }
        return reached;
    }

    /// <summary>The layer somebody standing at a place of the level is on: the nearest top not further than a step up or half a metre down; null — nothing there.</summary>
    public (int X, int Z, int Layer)? Under(Vector3 feet)
    {
        var (x, z) = ColumnOf(feet.X, feet.Z);
        if (x <= 0 || z <= 0 || x >= Width - 1 || z >= Height - 1)
            return null;
        int at = StepOf(feet.Y), best = -1;
        for (int layer = 0; layer < 2; layer++)
        {
            int top = Top(x, z, layer);
            if (top is 0 or Closed || top > at + StepUp || top < at - 5)
                continue;
            if (best < 0 || Math.Abs(top - at) < Math.Abs(Top(x, z, best) - at))
                best = layer;
        }
        return best < 0 ? null : (x, z, best);
    }
}
