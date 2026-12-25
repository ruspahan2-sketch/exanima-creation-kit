using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rft;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>
/// The grass and the bushes the game grows on the ground by itself (0.9.70; TTerrainGrass, FUN_1001b2840, FUN_1001b3030): no file has them, they come of the paint. In every block of every level the same
/// 21 035 places wait for a plant; it grows where the materials let it, and what it is, how large and how turned is taken from the game's own random row, so here stand the same plants as in the game.
/// </summary>
public sealed class GroundPlants
{
    /// <summary>The models: a tuft of grass, six small plants, twenty-nine larger ones — each node of a file is a plant.</summary>
    public static readonly string[] Models = ["trn_grassa02.rfc", "trn_splnta02.rfc", "trn_lplnta02.rfc"];
    /// <summary>All of them have one picture and one relief.</summary>
    public const string Picture = "PlantSet_01D", Relief = "PlantSet_01N";
    private const int Grasses = 1, Small = 6, Others = 35;
    public const int Kinds = Grasses + Others;
    /// <summary>The tuft is made smaller when the game loads it (0x2e7bb0).</summary>
    public const float GrassScale = 0.75f;

    /// <summary>A plant: which model (the tuft, then the small, then the larger ones), where in its block (in quads), how turned and how large.</summary>
    public readonly record struct Plant(int Kind, Vector2 At, float Sin, float Cos, float Size);

    private readonly record struct Edge(byte[]? Mask, int W, int H, float Tile, Vector2 Sharp, float Thick);

    private readonly Edge[] _of;

    private GroundPlants(Edge[] of) => _of = of;

    /// <summary>What a palette grows; null — nothing, it has no such material.</summary>
    public static GroundPlants? Of(GameData game, FtbPalette palette)
    {
        if (!palette.Materials.Any(m => m.Plants.Y > 0))
            return null;
        var read = new Dictionary<(string, float), (byte[] Points, int W, int H)?>();
        return new GroundPlants([.. palette.Materials.Select(m =>
        {
            float tile = m.Tile > 0 ? m.Tile : 1;
            if (!read.TryGetValue((m.Mask, tile), out var p))
                read[(m.Mask, tile)] = p = ReadMask(game, m.Mask, tile);
            return new Edge(p?.Points, p?.W ?? 0, p?.H ?? 0, tile, m.Edge, m.Plants.Y);
        })]);
    }

    /// <summary>The level of a mask twice as fine as the picture made with it: the game takes the nearest point of that one [measured in its memory, 24.12.2026].</summary>
    private static (byte[], int, int)? ReadMask(GameData game, string name, float tile)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        try
        {
            return game.FindTextureFile(name) is { } found && game.ReadTexture(found.Path) is { } t
                ? GroundRelief.Red(t, Math.Clamp((int)MathF.Round(GroundRelief.LevelFor(t, tile) - 1), 0, t.MipCount - 1)) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- the places

    private static readonly Lazy<(Vector2[] Points, int[] First)> _places = new(() =>
    {
        var points = Scatter(0x17972D3E, 1.3f, RftFile.Quads);
        return (points, Sort(points));
    });

    /// <summary>Where plants may stand in a block, in quads; those of a tile (x, z) — from First[z × 8 + x] to First[z × 8 + x + 1].</summary>
    public static (Vector2[] Points, int[] First) Places => _places.Value;

    private static float Next(ref uint seed)
    {
        seed = unchecked(seed * 0x8088405 + 1);
        return (float)(seed * 2.3283064365386963e-10);
    }

    /// <summary>Points no nearer to each other than a distance, thrown around those already there (FUN_100094fa0, after Bridson).</summary>
    private static Vector2[] Scatter(uint seed, float apart, float side)
    {
        float cell = (float)(apart * 0.70710678118654757);
        int n = (int)MathF.Round(side / cell) + 1;
        var near = new List<Vector2>?[n * n];
        var all = new List<Vector2>();
        var live = new List<Vector2>();
        void Add(Vector2 p, int cx, int cz)
        {
            var at = near[cz * n + cx] ??= new List<Vector2>(4);
            if (at.Count < 4)
                at.Add(p);
            all.Add(p);
            live.Add(p);
        }
        float fx = Next(ref seed) * side, fz = Next(ref seed) * side;
        Add(new Vector2(fx, fz), (int)MathF.Round(fx / cell), (int)MathF.Round(fz / cell));
        float edge = apart * 0.25f;
        while (live.Count > 0)
        {
            seed = unchecked(seed * 0x8088405 + 1);
            int of = (int)((ulong)seed * (ulong)live.Count >> 32);
            for (int attempt = 0; attempt < 30; attempt++)
            {
                var (sin, cos) = SinCos(Next(ref seed) * 6.2831855f);
                float far = (Next(ref seed) + 1) * apart;
                float x = live[of].X + cos * far, z = live[of].Y + sin * far;
                if (!(edge < x && x < side - edge && edge < z && z < side - edge))
                    continue;
                int cx = (int)MathF.Round(x / cell), cz = (int)MathF.Round(z / cell);
                bool free = true;
                for (int j = Math.Max(0, cz - 2); free && j <= Math.Min(n - 1, cz + 2); j++)
                    for (int i = Math.Max(0, cx - 2); free && i <= Math.Min(n - 1, cx + 2); i++)
                        foreach (var p in near[j * n + i] ?? [])
                        {
                            float dx = x - p.X, dz = z - p.Y;
                            if (dx * dx + dz * dz < apart * apart)
                            {
                                free = false;
                                break;
                            }
                        }
                if (free)
                    Add(new Vector2(x, z), cx, cz);
            }
            live[of] = live[^1];
            live.RemoveAt(live.Count - 1);
        }
        return [.. all];
    }

    /// <summary>The points in the order of the tiles, as the game puts them in place (FUN_1001b2630).</summary>
    private static int[] Sort(Vector2[] points)
    {
        const int tiles = LevelTerrain.TilesPerBlock;
        var first = new int[tiles * tiles + 1];
        int at = 0;
        for (int z = 0; z < tiles; z++)
        {
            float below = (z + 1) * (RftFile.Quads / (float)tiles);
            int end = at;
            for (int k = at; k < points.Length; k++)
                if (points[k].Y < below)
                {
                    (points[k], points[end]) = (points[end], points[k]);
                    end++;
                }
            for (int x = 0; x < tiles; x++)
            {
                float left = (x + 1) * (RftFile.Quads / (float)tiles);
                for (int k = at; k < end; k++)
                    if (points[k].X < left)
                    {
                        (points[k], points[at]) = (points[at], points[k]);
                        at++;
                    }
                first[z * tiles + x + 1] = at;
            }
            first[(z + 1) * tiles] = at = end;
        }
        return first;
    }

    /// <summary>The game's own sine and cosine (FUN_10001c3e0): the last digits of its places depend on them.</summary>
    private static (float Sin, float Cos) SinCos(float x)
    {
        uint sign = BitConverter.SingleToUInt32Bits(x) & 0x80000000;
        float a = MathF.Abs(x);
        int j = (int)MathF.Round(a * 1.2732394933700562f) + 1 & ~1;
        a -= j * 0.7853981852531433f;
        float z = a * a;
        float c = (2.443315711809948e-5f * z - 1.388731625493765e-3f) * z + 4.166664568298827e-2f;
        c = c * z * z - 0.5f * z + 1;
        float s = ((-1.9515295891e-4f * z + 8.3321608736e-3f) * z - 1.6666654611e-1f) * z * a + a;
        bool same = (j & 2) == 0;
        sign ^= (uint)(j & 4) << 29;
        uint other = (uint)(~(j - 2) & 4) << 29;
        static float Signed(float v, uint sign) => BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(v) ^ sign);
        return (Signed(same ? s : c, sign), Signed(same ? c : s, other));
    }

    // ---------------------------------------------------------------- what has grown

    /// <summary>
    /// The plants of a tile. <paramref name="shown"/> — which tiles of the block show the ground: the random row goes through all of them in turn, so it matters what lies before.
    /// </summary>
    public List<Plant> On(LevelTerrain terrain, RftBlock b, int tx, int tz, Func<int, int, bool> shown)
    {
        const int tiles = LevelTerrain.TilesPerBlock;
        var (points, first) = Places;
        int before = 0, all = 0;
        for (int i = 0; i < tiles * tiles; i++)
            if (shown(i % tiles, i / tiles))
            {
                int count = first[i + 1] - first[i];
                all += count;
                if (i < tz * tiles + tx)
                    before += count;
            }
        // (two numbers are taken for every place, whether anything grows there or not, in two rounds: what grows, then how it stands)
        uint what = Skip(b.Seed, 2 * before), how = Skip(b.Seed, 2 * all + 2 * before);
        var plants = new List<Plant>();
        int from = first[tz * tiles + tx], to = first[tz * tiles + tx + 1];
        var thick = new Density(this, terrain, b, tx * LevelTerrain.TileQuads - 1, tz * LevelTerrain.TileQuads - 1);
        for (int i = from; i < to; i++)
        {
            var at = points[i];
            what = unchecked(what * 0x8088405 + 1);
            uint one = what;
            what = unchecked(what * 0x8088405 + 1);
            float turn = Next(ref how) * 6.2831855f, more = Next(ref how);
            float d = b.IsHole((int)MathF.Round(at.Y), (int)MathF.Round(at.X)) ? -1 : thick.At((int)MathF.Round(at.X * 0.99583334f), (int)MathF.Round(at.Y * 0.99583334f));
            if (d < 0.35)
                continue;
            float size = (float)(d * 2f + 0.1);
            int kind = (int)((ulong)one * (ulong)(int)MathF.Round(d * d * 50) >> 32) < 10 ? (int)((ulong)what * Grasses >> 32) : Grasses + (int)((ulong)what * Others >> 32);
            size = (float)(size * (more * 0.33 + 0.4));
            var (sin, cos) = SinCos(turn * 6.2831855f);
            plants.Add(new Plant(kind, at, sin, cos, size));
        }
        return plants;
    }

    // ---------------------------------------------------------------- their shapes

    /// <summary>A mesh: of one plant, or of all those of a tile.</summary>
    public sealed record Shape(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices)
    {
        /// <summary>The mean height of its points.</summary>
        public float Middle { get; } = Positions.Length == 0 ? 0 : Positions.Average(p => p.Y);
    }

    /// <summary>The thirty-six plants out of the models of the game; null — it has not all of them.</summary>
    public static Shape[]? Shapes(GameData game)
    {
        var all = new List<Shape>();
        foreach (var name in Models)
        {
            var path = new AssetPath("Resource.rpk", name);
            if (game.FindEntry(path) == null)
                return null;
            foreach (var part in ModelBuilder.Build(game.ReadModel(path)).Parts)
            {
                var (at, up, uv, tri) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<int>());
                foreach (var s in part.Surfaces)
                {
                    tri.AddRange(s.Indices.Select(i => i + at.Count));
                    at.AddRange(all.Count < Grasses ? s.Positions.Select(p => p * GrassScale) : s.Positions);
                    // (the tuft and the small ones are lit as the ground is, whatever way their leaves look)
                    up.AddRange(all.Count <= Small ? s.Positions.Select(_ => Vector3.UnitY) : s.Normals);
                    uv.AddRange(s.Uvs ?? new Vector2[s.Positions.Length]);
                }
                all.Add(new Shape([.. at], [.. up], [.. uv], [.. tri]));
            }
        }
        return all.Count == Kinds ? [.. all] : null;
    }

    /// <summary>All the plants of a tile in one mesh, standing on its ground; null — nothing grows there.</summary>
    public Shape? MeshOf(IReadOnlyList<Plant> plants, Shape[] shapes, LevelTerrain terrain, TerrainTile tile, float[] heights)
    {
        if (plants.Count == 0)
            return null;
        int points = plants.Sum(p => shapes[p.Kind].Positions.Length), corners = plants.Sum(p => shapes[p.Kind].Indices.Length);
        var (at, up, uv, tri) = (new Vector3[points], new Vector3[points], new Vector2[points], new int[corners]);
        var origin = terrain.PlaceOf(tile.Block, 0, 0);
        int v = 0, k = 0;
        // (they are blended over one another without a depth of their own: the low ones first, FUN_1001b2fe0)
        foreach (var p in plants.OrderBy(p => p.Kind < Grasses ? 0 : p.Kind < Grasses + Small ? -1 : 1 + shapes[p.Kind].Middle * p.Size))
        {
            var shape = shapes[p.Kind];
            // the point of the triangle it stands on
            float gx = p.At.X - tile.Tx * LevelTerrain.TileQuads, gz = p.At.Y - tile.Ty * LevelTerrain.TileQuads;
            const int side = LevelTerrain.TileQuads + 1;
            int c = Math.Clamp((int)gx, 0, side - 2), r = Math.Clamp((int)gz, 0, side - 2), i = r * side + c;
            float fx = gx - c, fz = gz - r;
            float y = fx + fz < 1 ? heights[i] + (heights[i + 1] - heights[i]) * fx + (heights[i + side] - heights[i]) * fz
                : heights[i + side + 1] + (heights[i + side] - heights[i + side + 1]) * (1 - fx) + (heights[i + 1] - heights[i + side + 1]) * (1 - fz);
            var foot = new Vector3(origin.X + p.At.X * RftFile.Spacing, y, origin.Y + p.At.Y * RftFile.Spacing);
            var (nx, ny, nz) = p.Kind < Grasses ? tile.Block.Normal((int)MathF.Round(p.At.Y), (int)MathF.Round(p.At.X)) : default;
            for (int j = 0; j < shape.Indices.Length; j++)
                tri[k++] = v + shape.Indices[j];
            for (int j = 0; j < shape.Positions.Length; j++, v++)
            {
                var (q, n) = (shape.Positions[j], shape.Normals[j]);
                at[v] = foot + new Vector3(q.X * p.Cos + q.Z * p.Sin, q.Y, q.Z * p.Cos - q.X * p.Sin) * p.Size;
                up[v] = p.Kind < Grasses ? new Vector3(nx, ny, nz) : new Vector3(n.X * p.Cos + n.Z * p.Sin, n.Y, n.Z * p.Cos - n.X * p.Sin);
                uv[v] = shape.Uvs[j];
            }
        }
        return new Shape(at, up, uv, tri);
    }

    private static uint Skip(uint seed, int steps)
    {
        // the row goes x → a·x + c; so many steps at once are again such a rule
        uint a = 0x8088405, c = 1, ra = 1, rc = 0;
        for (; steps > 0; steps >>= 1)
        {
            if ((steps & 1) != 0)
                (ra, rc) = unchecked((ra * a, rc * a + c));
            (a, c) = unchecked((a * a, c * a + c));
        }
        return unchecked(seed * ra + rc);
    }

    /// <summary>How thick the plants are: the picture the game bakes for a block (terrain_msk of its textures.flb, FUN_1001b06e0), a point of it when it is asked for.</summary>
    private sealed class Density(GroundPlants of, LevelTerrain terrain, RftBlock b, int c0, int r0)
    {
        private const int N = LevelTerrain.TileQuads + 4;
        private readonly int _count = of._of.Length;
        private readonly float[] _over = new float[N * N * of._of.Length];
        private readonly bool[] _known = new bool[N * N];
        private readonly IReadOnlyList<RftLayer> _layers = terrain.LayersOf(b);

        /// <summary>How much each material hides of what lies under it, at a vertex.</summary>
        private ReadOnlySpan<float> Over(int r, int c)
        {
            r = Math.Min(r, RftFile.Quads);
            c = Math.Min(c, RftFile.Quads);
            int i = (r - r0) * N + c - c0;
            var over = _over.AsSpan(i * _count, _count);
            if (!_known[i])
            {
                _known[i] = true;
                terrain.Mix(b, r, c, _layers, over);
                float sum = 0;
                for (int m = 0; m < _count; m++)
                {
                    sum += over[m];
                    over[m] = sum > 0 ? over[m] / sum : 0;
                }
            }
            return over;
        }

        public float At(int px, int pz)
        {
            // (a point of the picture lies in the middle of four vertices)
            ReadOnlySpan<float> a = Over(pz, px), e = Over(pz, px + 1), d = Over(pz + 1, px), f = Over(pz + 1, px + 1);
            float thick = of._of[0].Thick;
            for (int m = 1; m < _count; m++)
            {
                float over = (a[m] + e[m] + d[m] + f[m]) * 0.25f;
                if (over <= 0)
                    continue;
                ref readonly var edge = ref of._of[m];
                if (edge.Mask != null)
                {
                    // (a point on the very border of two belongs to the first)
                    int x = (int)((px + 0.49f) / 60 * edge.Tile * edge.W) % edge.W, y = edge.H - 1 - (int)((pz + 0.49f) / 60 * edge.Tile * edge.H) % edge.H;
                    float some = Math.Clamp((over * edge.Sharp.Y - 1 + edge.Mask[y * edge.W + x] / 255f) * edge.Sharp.X, 0, 1);
                    thick += (edge.Thick - thick) * some;
                }
                else
                    thick += (edge.Thick - thick) * over;
            }
            // (the picture is written as pictures are, brighter in the dark)
            thick = Math.Clamp(thick, 0, 1);
            return (float)(MathF.Round((thick <= 0.0031308f ? thick * 12.92f : 1.055f * MathF.Pow(thick, 1 / 2.4f) - 0.055f) * 255) * 0.00392156862745098 - 0.2);
        }
    }
}
