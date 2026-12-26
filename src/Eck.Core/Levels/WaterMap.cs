using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.IO;
using Eck.Core.Playtest;

namespace Eck.Core.Levels;

/// <summary>Water over a cell of the ground: how high it stands, cm, and whether it is the sea — with waves that go to the shore — or a pool.</summary>
public readonly record struct Pool(float Level, bool Sea = false)
{
    public static implicit operator float(Pool p) => p.Level;
}

/// <summary>
/// What the water of a level is like at every place (0.9.72, the user's point 58): how deep, how far the shore, how strong the waves, what stands in it. The view of the editor and the module in the
/// game draw their water by it with the same words (<c>Water.glsl</c>); the module also knows by it who wades, who drowns and what floats (<c>src/Eck.Runtime/eck_water.c</c>).
/// The samples lie where the vertices of the ground do, 20 cm apart.
/// </summary>
public sealed class WaterMap
{
    public const int Side = LevelTerrain.TileQuads;
    public const float Step = RftFile.Spacing;
    /// <summary>Deeper than this nothing looks different any more, farther from the shore neither.</summary>
    public const float Deepest = 400, Farthest = 3300, Dry = -200;
    /// <summary>What stands in the water is asked for no farther than this.</summary>
    public const float ThingReach = 250;

    private WaterMap(int column, int row, int columns, int rows, Vector2 corner, Dictionary<(int, int), Pool> pools)
    {
        (Column, Row, Columns, Rows, Corner, Pools) = (column, row, columns, rows, corner, pools);
        (Width, Height) = (columns * Side + 1, rows * Side + 1);
        Samples = new float[Width * Height * 4];
    }

    /// <summary>The cells of the level's grid it covers: the first one, and how many.</summary>
    public int Column { get; }
    public int Row { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>Where the first sample lies, X and Z.</summary>
    public Vector2 Corner { get; }
    /// <summary>Samples side by side, and one behind another.</summary>
    public int Width { get; }
    public int Height { get; }
    /// <summary>By the cells of the level's grid.</summary>
    public IReadOnlyDictionary<(int Column, int Row), Pool> Pools { get; }
    /// <summary>Four numbers each, as <c>uWtrMap</c> of the shader has them: depth, cm (below 0 — land over the water); how far the shore is, cm (below 0 — on land); how strong the waves are, 0…1; how far a thing
    /// that stands in the water is, cm.</summary>
    public float[] Samples { get; }

    /// <summary>The numbers of a place, between the samples; null — outside of the map.</summary>
    public Vector4? At(float x, float z)
    {
        float gx = (x - Corner.X) / Step, gz = (z - Corner.Y) / Step;
        if (!(gx >= 0 && gz >= 0 && gx < Width - 1 && gz < Height - 1))
            return null;
        int c = (int)gx, r = (int)gz;
        Vector4 S(int c, int r) => new(Samples.AsSpan((r * Width + c) * 4, 4));
        return Vector4.Lerp(Vector4.Lerp(S(c, r), S(c + 1, r), gx - c), Vector4.Lerp(S(c, r + 1), S(c + 1, r + 1), gx - c), gz - r);
    }

    /// <summary>The sheet of water that lies over a place: how high it is, how high the ground under it (−∞ — deeper than the map tells), whether it is a sea; null — there is none (<c>WaterSheet</c> of eck_water.c).</summary>
    public (float Sheet, float Bottom, bool Sea)? SheetAt(float x, float z) =>
        At(x, z) is { } at && Pools.TryGetValue((Column + (int)((x - Corner.X) / RfcGridChunk.CellSize), Row + (int)((z - Corner.Y) / RfcGridChunk.CellSize)), out var pool)
            ? (GroundWater.SheetOf(pool), at.X > Deepest - 1 ? float.NegativeInfinity : pool.Level - at.X, pool.Sea)
            : null;

    /// <summary>
    /// The map of the pools of a level; null — it has none. <paramref name="heights"/> — the 31 × 31 vertices of a cell of the ground as the game has them, with what its pictures lift
    /// (<see cref="LevelTerrain.Look"/>); null — the cell shows no ground. <paramref name="rims"/> — where things that stand still cut the surface of the water (X, Z), for the foam round them.
    /// </summary>
    public static WaterMap? Of(RfcGridChunk grid, IReadOnlyDictionary<(int Column, int Row), Pool> pools, Func<int, int, float[]?> heights, IEnumerable<Vector2>? rims = null)
    {
        if (pools.Count == 0)
            return null;
        int c0 = pools.Keys.Min(p => p.Column), c1 = pools.Keys.Max(p => p.Column), r0 = pools.Keys.Min(p => p.Row), r1 = pools.Keys.Max(p => p.Row);
        const float half = RfcGridChunk.CellSize / 2;
        var first = grid.CellCentre(c0, r0) - new Vector2(half);
        var map = new WaterMap(c0, r0, c1 - c0 + 1, r1 - r0 + 1, first, new Dictionary<(int, int), Pool>(pools));
        map.Fill(heights);
        map.Shores();
        map.Waves();
        map.Things(rims);
        return map;
    }

    private Pool? Near(int column, int row)
    {
        if (Pools.TryGetValue((column, row), out var own))
            return own;
        for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
                if (Pools.TryGetValue((column + dc, row + dr), out var pool))
                    return pool;
        return null;
    }

    private void Fill(Func<int, int, float[]?> heights)
    {
        var s = Samples;
        for (int i = 0; i < s.Length; i += 4)
            (s[i], s[i + 1], s[i + 3]) = (Dry, -Farthest, ThingReach);
        // (a cell beside a pool tells how the land rises from it; the samples on an edge are those of the cell with the water)
        var cells = new List<(int Column, int Row, Pool Pool, bool Own)>();
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
                if (Near(Column + c, Row + r) is { } pool)
                    cells.Add((c, r, pool, Pools.ContainsKey((Column + c, Row + r))));
        foreach (bool own in new[] { false, true })
            Parallel.ForEach(cells.Where(c => c.Own == own), cell =>
            {
                if (heights(Column + cell.Column, Row + cell.Row) is not { } h)
                {
                    // the outermost cells of a level are never built: where a sea lies over them it is as deep as can be, and so it goes on past the edge
                    if (own && cell.Pool.Sea)
                        for (int r = 0; r <= Side; r++)
                            for (int c = 0; c <= Side; c++)
                                s[((cell.Row * Side + r) * Width + cell.Column * Side + c) * 4] = Deepest;
                    return;
                }
                // (cells beside one another write the same numbers on their common edge)
                for (int r = 0; r <= Side; r++)
                    for (int c = 0; c <= Side; c++)
                        s[((cell.Row * Side + r) * Width + cell.Column * Side + c) * 4] = Math.Clamp(cell.Pool.Level - h[r * (Side + 1) + c], Dry, Deepest);
            });
    }

    /// <summary>How far each sample is from the edge of the water: the edge lies between two samples where the ground goes under, and every sample takes the nearest of its neighbours' edges.</summary>
    private void Shores()
    {
        var near = new Vector2[Width * Height];
        Array.Fill(near, new Vector2(1e6f));
        bool any = false;
        void Edge(int a, int b, Vector2 at)
        {
            foreach (int i in new[] { a, b })
            {
                var own = new Vector2(i % Width, i / Width);
                if (Vector2.DistanceSquared(own, at) < Vector2.DistanceSquared(own, near[i]))
                    near[i] = at;
            }
            any = true;
        }
        for (int r = 0; r < Height; r++)
            for (int c = 0; c < Width; c++)
            {
                int i = r * Width + c;
                float a = Samples[i * 4];
                if (c + 1 < Width && Samples[(i + 1) * 4] is var b && a > 0 != b > 0)
                    Edge(i, i + 1, new Vector2(c + a / (a - b), r));
                if (r + 1 < Height && Samples[(i + Width) * 4] is var d && a > 0 != d > 0)
                    Edge(i, i + Width, new Vector2(c, r + a / (a - d)));
            }
        if (any)
            Spread(near, Width, Height);
        for (int i = 0; i < near.Length; i++)
        {
            float far = any ? MathF.Min(Vector2.Distance(near[i], new Vector2(i % Width, i / Width)) * Step, Farthest) : Farthest;
            Samples[i * 4 + 1] = Samples[i * 4] > 0 ? far : -far;
        }
        if (any)
            Round();
    }

    /// <summary>
    /// Out on the water the lines equally far from the shore have corners where two shores are as near as each other, and a wave has none: the farther out, the more they are rounded.
    /// </summary>
    private void Round()
    {
        const int reach = 8;
        var from = new float[Width * Height];
        var to = new float[Width * Height];
        for (int i = 0; i < from.Length; i++)
            from[i] = Samples[i * 4 + 1];
        // the mean of the neighbours, along the rows, then along the columns, twice
        for (int turn = 0; turn < 2; turn++)
        {
            Parallel.For(0, Height, r => Mean(from, to, r * Width, 1, Width));
            Parallel.For(0, Width, c => Mean(to, from, c, Width, Height));
        }
        static void Mean(float[] a, float[] b, int start, int step, int count)
        {
            float sum = 0;
            int n = 0;
            for (int i = 0; i < Math.Min(reach, count); i++, n++)
                sum += a[start + i * step];
            for (int i = 0; i < count; i++)
            {
                if (i + reach < count)
                {
                    sum += a[start + (i + reach) * step];
                    n++;
                }
                if (i - reach - 1 >= 0)
                {
                    sum -= a[start + (i - reach - 1) * step];
                    n--;
                }
                b[start + i * step] = sum / n;
            }
        }
        for (int i = 0; i < from.Length; i++)
        {
            ref float far = ref Samples[i * 4 + 1];
            if (far <= 60)
                continue;
            float u = Math.Clamp((far - 60) / 440, 0, 1);
            far += (MathF.Max(from[i], 1) - far) * u * u * (3 - 2 * u);
        }
    }

    /// <summary>Every sample gets the nearest place of its neighbours': twice over the picture, there and back.</summary>
    private static void Spread(Vector2[] near, int width, int height)
    {
        void Take(int c, int r, int dc, int dr)
        {
            int nc = c + dc, nr = r + dr;
            if (nc < 0 || nr < 0 || nc >= width || nr >= height)
                return;
            var own = new Vector2(c, r);
            ref var mine = ref near[r * width + c];
            var other = near[nr * width + nc];
            if (Vector2.DistanceSquared(own, other) < Vector2.DistanceSquared(own, mine))
                mine = other;
        }
        for (int r = 0; r < height; r++)
        {
            for (int c = 0; c < width; c++)
            {
                Take(c, r, -1, 0);
                Take(c, r, 0, -1);
                Take(c, r, -1, -1);
                Take(c, r, 1, -1);
            }
            for (int c = width - 1; c >= 0; c--)
                Take(c, r, 1, 0);
        }
        for (int r = height - 1; r >= 0; r--)
        {
            for (int c = width - 1; c >= 0; c--)
            {
                Take(c, r, 1, 0);
                Take(c, r, 0, 1);
                Take(c, r, 1, 1);
                Take(c, r, -1, 1);
            }
            for (int c = 0; c < width; c++)
                Take(c, r, -1, 0);
        }
    }

    /// <summary>The sea is wild, a pool is not; a sea nobody could get lost in has smaller waves; where the two meet the one goes over into the other within a cell.</summary>
    private void Waves()
    {
        var strong = new Dictionary<(int Column, int Row), float>();
        var left = Pools.Keys.ToHashSet();
        while (left.Count > 0)
        {
            var start = left.First();
            bool sea = Pools[start].Sea;
            var body = new List<(int Column, int Row)>();
            var todo = new Queue<(int Column, int Row)>([start]);
            left.Remove(start);
            float wide = 0;
            while (todo.TryDequeue(out var at))
            {
                body.Add(at);
                int i = ((at.Row - Row) * Side + Side / 2) * Width + (at.Column - Column) * Side + Side / 2;
                wide = MathF.Max(wide, Samples[i * 4 + 1]);
                foreach (var next in new[] { (at.Column + 1, at.Row), (at.Column - 1, at.Row), (at.Column, at.Row + 1), (at.Column, at.Row - 1) })
                    if (left.Contains(next) && Pools[next].Sea == sea)
                    {
                        left.Remove(next);
                        todo.Enqueue(next);
                    }
            }
            foreach (var at in body)
                strong[at] = !sea ? 0 : Math.Clamp((wide - 150) / 850, 0.2f, 1);
        }
        for (int r = 0; r < Height; r++)
            for (int c = 0; c < Width; c++)
            {
                float gc = (c - Side * 0.5f) / Side, gr = (r - Side * 0.5f) / Side, sum = 0, weights = 0;
                int bc = (int)MathF.Floor(gc), br = (int)MathF.Floor(gr);
                for (int k = 0; k < 4; k++)
                    if (strong.TryGetValue((Column + bc + (k & 1), Row + br + (k >> 1)), out float v))
                    {
                        float w = ((k & 1) != 0 ? gc - bc : 1 - gc + bc) * (k > 1 ? gr - br : 1 - gr + br) + 1e-4f;
                        sum += v * w;
                        weights += w;
                    }
                Samples[(r * Width + c) * 4 + 2] = weights > 0 ? sum / weights : 0;
            }
    }

    private void Things(IEnumerable<Vector2>? rims)
    {
        if (rims == null)
            return;
        var near = new Vector2[Width * Height];
        Array.Fill(near, new Vector2(1e6f));
        bool any = false;
        foreach (var p in rims)
        {
            var at = (p - Corner) / Step;
            int c = (int)MathF.Round(at.X), r = (int)MathF.Round(at.Y);
            if (c < 0 || r < 0 || c >= Width || r >= Height)
                continue;
            ref var was = ref near[r * Width + c];
            var own = new Vector2(c, r);
            if (Vector2.DistanceSquared(own, at) < Vector2.DistanceSquared(own, was))
                was = at;
            any = true;
        }
        if (!any)
            return;
        Spread(near, Width, Height);
        for (int i = 0; i < near.Length; i++)
            Samples[i * 4 + 3] = MathF.Min(Vector2.Distance(near[i], new Vector2(i % Width, i / Width)) * Step, ThingReach);
    }

    // ---------------------------------------------------------------- for the module of the game

    /// <summary>What the module reads, beside the exe of a copy.</summary>
    public const string ModuleFile = "eck_water.bin";
    private const uint Mark = 0x31545745;       // EWT1

    private static string? _look;

    /// <summary>How the water looks at a place at a moment, GLSL: the view of the editor and the module in the game draw it by the same words.</summary>
    public static string Look
    {
        get
        {
            if (_look != null)
                return _look;
            return _look = System.Text.Encoding.UTF8.GetString(Resource("Water.glsl")).Replace("\r\n", "\n");
        }
    }

    /// <summary>The kit has the sounds of water: one that was built of the open sources has not (Eck.Core.csproj), water is silent in its games.</summary>
    public static bool HasSounds { get; } = typeof(WaterMap).Assembly.GetManifestResourceInfo("WaterSounds.bin") != null;

    internal static byte[] Resource(string name)
    {
        using var s = typeof(WaterMap).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"В комплекте нет {name}");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static Dictionary<string, float>? _floats;

    /// <summary>
    /// What of the game's movable things floats, by the name of its model: how heavy it is against water, 0.2…1.1. Reckoned by what its surfaces are made of (wood, cloth, wicker, wax); what is not here
    /// — metal, stone, glass — goes to the bottom.
    /// </summary>
    public static IReadOnlyDictionary<string, float> Floats => _floats ??= System.Text.Encoding.ASCII.GetString(Resource("Floats.tsv")).Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l.TrimEnd('\r').Split('\t')).ToDictionary(l => l[0], l => float.Parse(l[1], System.Globalization.CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);

    /// <summary>How heavy an own model of a project is against water, by the physical material its author has given it; null — it sinks.</summary>
    public static float? FloatsOf(string physics) => physics.TrimEnd('\0').ToLowerInvariant() switch
    {
        "wod" or "wdl" => 0.6f,
        "wkr" => 0.45f,
        "clt" => 0.75f,
        "wax" => 0.92f,
        "fls" => 1.05f,
        _ => null,
    };

    /// <summary>What the game says to one who drowns, in Russian and in English: his head is under; his breath has run out; he is dead.</summary>
    private static readonly (string Russian, string English)[] Words =
    [
        ("Голова под водой: воздуха хватит ненадолго", "Your head is under water: the air will not last"),
        ("Вы тонете", "You are drowning"),
        ("Вы утонули", "You have drowned"),
    ];

    /// <summary>The file of the module: the maps of levels by the numbers the game knows them by (<see cref="TriggerTemplates.LocaleOfLevel"/>); null — there is no water anywhere.</summary>
    /// <param name="own">What floats of the project's own models (<see cref="FloatsOf"/>).</param>
    public static byte[]? File(IReadOnlyCollection<(uint Locale, WaterMap Map)> maps, IReadOnlyDictionary<string, float>? own = null)
    {
        if (maps.Count == 0)
            return null;
        var w = new ByteWriter(1 << 16);
        w.U32(Mark);
        var look = System.Text.Encoding.ASCII.GetBytes(Plain(Look));
        w.U32((uint)look.Length);
        w.Bytes(look);
        // its small waves: the words that draw them, then the sets — for a sea, for a pool, the long ones of a sea
        var waves = System.Text.Encoding.ASCII.GetBytes(Plain(WaterWaves.Text));
        w.U32((uint)waves.Length);
        w.Bytes(waves);
        w.U32(WaterWaves.Count);
        foreach (var set in new[] { WaterWaves.Sea, WaterWaves.Pool, WaterWaves.Long })
            foreach (var wave in set)
            {
                w.F32(wave.X);
                w.F32(wave.Z);
                w.F32(wave.Lean);
                w.F32(wave.Start);
            }
        w.U32((uint)Words.Length);
        foreach (var (russian, english) in Words)
            foreach (var words in new[] { russian, english })
            {
                var text = Formats.Rdb.GameText.Encode(words) ?? throw new InvalidOperationException("eck_water.bin: знаков нет в шрифте игры");
                w.U32((uint)text.Length);
                w.Bytes(text);
            }
        // what floats: a name of 16 letters, how heavy against water
        var floats = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (var (name, heavy) in Floats.Concat(own ?? new Dictionary<string, float>()))
            floats[name.ToLowerInvariant()] = heavy;
        w.U32((uint)floats.Count);
        foreach (var (name, heavy) in floats)
        {
            w.Bytes(Name16.From(name).Raw);
            w.F32(heavy);
        }
        // the sounds of it (THIRD_PARTY.md): how many; a name, the rate, how many samples, the channels and in the next byte the bits of a sample (16, or 4 — packed), how many bytes, they
        w.Bytes(HasSounds ? Resource("WaterSounds.bin") : new byte[4]);
        w.U32((uint)maps.Count);
        foreach (var (locale, map) in maps)
            map.Write(w, locale);
        return w.ToArray();
    }

    /// <summary>Without the notes: a driver need not read them, and some stumble over letters that are not ASCII.</summary>
    public static string Plain(string look) => string.Join('\n', look.Split('\n').Select(l => (l.IndexOf("//", StringComparison.Ordinal) is >= 0 and var at ? l[..at] : l).TrimEnd()).Where(l => l.Length > 0)) + "\n";

    /// <summary>Cell by cell of those with water; one that is the same all over — far out in the sea — takes one sample.</summary>
    private void Write(ByteWriter w, uint locale)
    {
        w.U32(locale);
        w.U32((uint)Columns);
        w.U32((uint)Rows);
        w.F32(Corner.X);
        w.F32(Corner.Y);
        w.U32((uint)Pools.Count);
        var samples = new byte[Side * Side * 6];
        foreach (var ((column, row), pool) in Pools.OrderBy(p => p.Key.Row).ThenBy(p => p.Key.Column))
        {
            bool flat = true;
            for (int r = 0; r < Side; r++)
                for (int c = 0; c < Side; c++)
                {
                    int i = (((row - Row) * Side + r) * Width + (column - Column) * Side + c) * 4, o = (r * Side + c) * 6;
                    short depth = (short)MathF.Round(Samples[i] * 10), shore = (short)MathF.Round(Samples[i + 1]);
                    (samples[o], samples[o + 1], samples[o + 2], samples[o + 3]) = ((byte)depth, (byte)(depth >> 8), (byte)shore, (byte)(shore >> 8));
                    (samples[o + 4], samples[o + 5]) = ((byte)MathF.Round(Samples[i + 2] * 255), (byte)MathF.Round(Samples[i + 3]));
                    flat &= o == 0 || samples.AsSpan(o, 6).SequenceEqual(samples.AsSpan(0, 6));
                }
            w.U16((ushort)(column - Column));
            w.U16((ushort)(row - Row));
            w.F32(pool.Level);
            w.U16((ushort)(pool.Sea ? 1 : 0));
            w.U16((ushort)(flat ? 1 : 0));
            w.Bytes(samples.AsSpan(0, flat ? 6 : samples.Length));
        }
    }

    // ---------------------------------------------------------------- of the levels of a copy

    /// <summary>
    /// The map of a level as it goes into a copy of the game: its water is told by the sheets that stand in it (<see cref="GroundWater.PoolsOf"/>), its ground is the file beside it. So the author's own
    /// copy and that of a player of a mod get it the same way, each out of what lies there.
    /// </summary>
    public static WaterMap? OfLevel(GameData game, byte[] level, byte[]? ground)
    {
        var file = RfcReader.Parse(level);
        if (file.Grid is not { } grid || GroundWater.PoolsOf(file) is not { Count: > 0 } pools)
            return null;
        if (ground == null)
            return Of(grid, pools, (_, _) => null);
        var terrain = LevelTerrain.Read(game, new AssetPath("Resource.rpk", "level.rfc"), ground, grid);
        var tiles = terrain.Tiles.ToDictionary(t => (t.Column, t.Row));
        return Of(grid, pools, (c, r) => tiles.TryGetValue((c, r), out var tile) ? terrain.Heights(tile) : null, WaterRims.Of(game, file, grid, pools));
    }

    /// <summary>The module's file for the levels of a copy, by what is put into its packages; null — none has water.</summary>
    /// <param name="entries">The entries of Resource.rpk the copy has other than the game's: levels and their grounds.</param>
    /// <param name="removed">Entries the copy does not have.</param>
    /// <param name="own">What floats of the project's own models.</param>
    public static byte[]? FileOf(GameData game, IEnumerable<(string Entry, byte[] Data)> entries, IEnumerable<string>? removed = null, IReadOnlyDictionary<string, float>? own = null)
    {
        var all = new SortedDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entry, data) in entries)
            all[entry] = data;
        var gone = removed?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var maps = new List<(uint, WaterMap)>();
        foreach (var (entry, level) in all.Where(e => e.Key.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase)))
        {
            if (!GroundWater.Has(level) || TriggerTemplates.LocaleOfLevel(entry)?.Id is not { } locale)
                continue;
            var beside = Path.ChangeExtension(entry, ".rft");
            if (!all.TryGetValue(beside, out var ground) && !gone.Contains(beside) && new AssetPath("Resource.rpk", beside) is var there && game.FindEntry(there) != null)
                ground = game.Read(there);
            if (OfLevel(game, level, ground) is { } map)
                maps.Add((locale, map));
        }
        return File(maps, own);
    }

    /// <summary>The same for the levels of a test copy.</summary>
    public static byte[]? FileOf(GameData game, IReadOnlyList<BuiltLevel> levels) =>
        FileOf(game, levels.Where(l => l.Target.Package.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase) && l.Target.Inner == null).Select(l => (l.Target.Entry, l.Data)), levels.SelectMany(l => l.RemoveEntries),
            OwnFloats(levels.Where(l => l.Target.Package.Equals(GameData.OwnModels, StringComparison.OrdinalIgnoreCase)).Select(l => (l.Target.Entry, l.Data))));

    /// <summary>What floats of the models of the kit's own package, by the physical material most of their surfaces have.</summary>
    public static Dictionary<string, float> OwnFloats(IEnumerable<(string Entry, byte[] Data)> models)
    {
        var floats = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, data) in models)
        {
            if (GroundWater.IsSea(name) != null)
                continue;
            try
            {
                var codes = RfcReader.Parse(data).Materials.Where(m => m.Record.Length >= Physics.PhysicsMaterials.CodeOffset + 4)
                    .Select(m => System.Text.Encoding.ASCII.GetString(m.Record, Physics.PhysicsMaterials.CodeOffset, 4)).ToList();
                if (codes.Count > 0 && codes.All(c => FloatsOf(c) != null))
                    floats[name] = codes.Average(c => FloatsOf(c)!.Value);
            }
            catch (Exception ex) when (ex is IO.EckFormatException or InvalidDataException)
            {
            }
        }
        return floats;
    }

    /// <summary>The files of the module with that of the water among them; as they were, when there is none.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? water) =>
        water == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = water };
}
