using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels;

/// <summary>
/// The ground of a level while it is edited (0.9.70, the user's point 52): heights, holes and paint of every vertex, 20 cm apart. It is the game's own terrain (<see cref="RftFile"/>): a level of the
/// game brings its file, any other gets a new one, flat. Vertices are counted over the whole ground, (0, 0) in the corner of the smallest X and Z.
/// <para>A project keeps only what differs from the game's file (<see cref="Changes"/>), so that neither the project nor a mod carries the game's data; <see cref="Apply"/> puts it back.</para>
/// </summary>
public sealed class Ground
{
    public const int Q = RftFile.Quads, V = RftFile.Vertices, S = RftFile.Samples, Tiles = LevelTerrain.TilesPerBlock, T = LevelTerrain.TileQuads;

    private readonly Dictionary<(int, int), RftBlock> _blocks;

    private Ground(RftFile file, bool isNew)
    {
        File = file;
        IsNew = isNew;
        _blocks = file.Blocks.ToDictionary(b => (b.X, b.Y));
    }

    public RftFile File { get; }
    /// <summary>The game has no ground for this level: all of it is the project's.</summary>
    public bool IsNew { get; }
    public int Width => File.Width;
    public int Height => File.Height;
    private readonly Dictionary<(int X, int Z), Pool> _pools = [];
    /// <summary>Tiles with water over them, how high it stands and what it is (<see cref="GroundWater"/>).</summary>
    public IReadOnlyDictionary<(int X, int Z), Pool> Pools => _pools;

    /// <summary>Water over a tile up to a height, cm; null — none. <paramref name="sea"/> — with waves that go to the shore.</summary>
    public void SetPool(int tx, int tz, float? level, bool sea = false) => SetPool(tx, tz, level is { } y ? new Pool(y, sea) : null);

    public void SetPool(int tx, int tz, Pool? pool)
    {
        if (pool is { } p)
            _pools[(tx, tz)] = p;
        else
            _pools.Remove((tx, tz));
        Version++;
    }

    /// <summary>Counts up with every change: what is drawn of the ground looks at it.</summary>
    public int Version { get; private set; }

    /// <summary>The tiles something was put into since the ground was read: only they can differ from the file.</summary>
    private readonly HashSet<(int X, int Z)> _touched = [];

    private void Changed(int gx, int gz)
    {
        Version++;
        for (int tz = gz % T == 0 ? gz / T - 1 : gz / T; tz <= gz / T; tz++)
            for (int tx = gx % T == 0 ? gx / T - 1 : gx / T; tx <= gx / T; tx++)
                if (tx >= 0 && tz >= 0 && tx < Width * Tiles && tz < Height * Tiles)
                    _touched.Add((tx, tz));
    }

    /// <summary>The ground of a level of the game, to be edited: its file read anew.</summary>
    public static Ground Of(byte[] rft) => new(RftFile.Read(rft), false);

    /// <summary>A flat ground for a level without one; null — such a grid cannot have any (the game puts eight cells to a block, both centred).</summary>
    public static Ground? New(RfcGridChunk grid, string palette)
    {
        int w = (grid.Width + 7) / 8, h = (grid.Height + 7) / 8;
        if (grid.CellCount == 0 || ((w * 8 - grid.Width) & 1) != 0 || ((h * 8 - grid.Height) & 1) != 0)
            return null;
        return new Ground(new RftFile { Palette = palette, Unknown20 = 20, Width = w, Height = h, Blocks = [] }, true);
    }

    /// <summary>A ground made whole by the kit for a level that has none in the game (<see cref="Island.GroundCanvas"/>): every tile of it may differ from a bare one.</summary>
    public static Ground Made(RftFile file)
    {
        var ground = new Ground(file, true);
        foreach (var b in file.Blocks)
            for (int i = 0; i < Tiles * Tiles; i++)
                ground._touched.Add((b.X * Tiles + i % Tiles, b.Y * Tiles + i / Tiles));
        return ground;
    }

    /// <summary>The whole file as the game reads it. In the blocks that were changed layers and holes of which nothing is left are left out: a block has room for eleven layers only.</summary>
    public byte[] Write()
    {
        foreach (var b in _touched.Select(t => Block(t.X / Tiles, t.Z / Tiles)).OfType<RftBlock>().Distinct())
        {
            b.Layers.RemoveAll(l => Array.TrueForAll(l.Weights, w => w == 0));
            if (b.Holes != null && Array.TrueForAll(b.Holes, h => h == 0))
                b.Holes = null;
        }
        return File.Write();
    }

    /// <summary>The same heights, holes, paint and water in every tile.</summary>
    public bool SameAs(Ground o) => Width == o.Width && Height == o.Height && File.Palette.Equals(o.File.Palette, StringComparison.OrdinalIgnoreCase) &&
        Enumerable.Range(0, Width * Tiles * Height * Tiles).All(i => (i % (Width * Tiles), i / (Width * Tiles)) is var (x, z) && Take(x, z).SameAs(o.Take(x, z)));

    // ---------------------------------------------------------------- places

    /// <summary>The nearest vertex to a place of the level; it may lie outside the ground.</summary>
    public (int X, int Z) VertexAt(float x, float z) =>
        ((int)MathF.Round(x / RftFile.Spacing + Width * Q * 0.5f), (int)MathF.Round(z / RftFile.Spacing + Height * Q * 0.5f));

    public Vector2 PlaceOf(int gx, int gz) => new((gx - Width * Q * 0.5f) * RftFile.Spacing, (gz - Height * Q * 0.5f) * RftFile.Spacing);

    public bool Inside(int gx, int gz) => gx >= 0 && gz >= 0 && gx <= Width * Q && gz <= Height * Q;

    /// <summary>The cell of the level's grid a tile of the ground lies in (tiles are counted over the whole ground).</summary>
    public (int Column, int Row) CellOf(RfcGridChunk grid, int tx, int tz) => ((grid.Width - Width * Tiles) / 2 + tx, (grid.Height - Height * Tiles) / 2 + tz);

    public (int X, int Z) TileOf(RfcGridChunk grid, int column, int row) => (column - (grid.Width - Width * Tiles) / 2, row - (grid.Height - Height * Tiles) / 2);

    /// <summary>The cell shows the ground, not a floor of a set.</summary>
    public static bool IsGround(RfcGridChunk grid, int column, int row) =>
        column >= 0 && row >= 0 && column < grid.Width && row < grid.Height && (grid.Walls[row * grid.Width + column] & LevelTerrain.TerrainCell) != 0;

    public RftBlock? Block(int bx, int bz) => _blocks.GetValueOrDefault((bx, bz));

    private RftBlock Need(int bx, int bz)
    {
        if (_blocks.TryGetValue((bx, bz), out var b))
            return b;
        b = RftBlock.Flat(bx, bz);
        _blocks[(bx, bz)] = b;
        File.Blocks.Add(b);
        return b;
    }

    /// <summary>The block a vertex is read from: of two or four that share it, the one it begins.</summary>
    private (RftBlock? Block, int R, int C) Owner(int gx, int gz)
    {
        int bx = Math.Min(gx / Q, Width - 1), bz = Math.Min(gz / Q, Height - 1);
        return (Block(bx, bz), gz - bz * Q, gx - bx * Q);
    }

    // ---------------------------------------------------------------- heights

    /// <summary>The height of a vertex, cm.</summary>
    public float HeightOf(int gx, int gz)
    {
        if (!Inside(gx, gz))
            return 0;
        var (b, r, c) = Owner(gx, gz);
        return b?.VertexY(r, c) ?? 0;
    }

    /// <summary>Puts a vertex to a height, cm, in every block that keeps it: its own, its neighbours' edges, and the row beyond the edge the game reads the slopes by.</summary>
    public void SetHeight(int gx, int gz, float y)
    {
        if (!Inside(gx, gz) || !float.IsFinite(y))
            return;
        float h = y / RftFile.HeightScale;
        for (int bz = Math.Max(0, (gz - 2) / Q - 1); bz <= Math.Min(Height - 1, (gz + 1) / Q); bz++)
            for (int bx = Math.Max(0, (gx - 2) / Q - 1); bx <= Math.Min(Width - 1, (gx + 1) / Q); bx++)
            {
                int r = gz - bz * Q + 1, c = gx - bx * Q + 1;
                if (r < 0 || c < 0 || r >= S || c >= S)
                    continue;
                bool own = r is >= 1 and <= V && c is >= 1 and <= V;
                if (own ? Need(bx, bz) is { } b : (b = Block(bx, bz)) != null)
                    b!.Heights[r * S + c] = h;
            }
        Changed(gx, gz);
    }

    /// <summary>The height anywhere, between the vertices as the game takes it.</summary>
    public float HeightAt(float x, float z)
    {
        float gx = Math.Clamp(x / RftFile.Spacing + Width * Q * 0.5f, 0, Width * Q), gz = Math.Clamp(z / RftFile.Spacing + Height * Q * 0.5f, 0, Height * Q);
        int x0 = Math.Min((int)gx, Width * Q - 1), z0 = Math.Min((int)gz, Height * Q - 1);
        float fx = gx - x0, fz = gz - z0;
        float a = HeightOf(x0, z0) * (1 - fx) + HeightOf(x0 + 1, z0) * fx, b = HeightOf(x0, z0 + 1) * (1 - fx) + HeightOf(x0 + 1, z0 + 1) * fx;
        return a * (1 - fz) + b * fz;
    }

    /// <summary>The height at a place as some tiles have it (those of before a stroke, say); null — the place is on none of them.</summary>
    public float? HeightIn(IReadOnlyDictionary<(int X, int Z), Piece> tiles, float x, float z)
    {
        float gx = x / RftFile.Spacing + Width * Q * 0.5f, gz = z / RftFile.Spacing + Height * Q * 0.5f;
        if (!(gx >= 0 && gz >= 0) || !tiles.TryGetValue(((int)gx / T, (int)gz / T), out var p))
            return null;
        int i = (int)gz % T * N + (int)gx % T;
        float fx = gx - (int)gx, fz = gz - (int)gz;
        return (p.Heights[i] * (1 - fx) + p.Heights[i + 1] * fx) * (1 - fz) + (p.Heights[i + N] * (1 - fx) + p.Heights[i + N + 1] * fx) * fz;
    }

    // ---------------------------------------------------------------- holes

    public bool IsHole(int gx, int gz)
    {
        if (!Inside(gx, gz))
            return true;
        var (b, r, c) = Owner(gx, gz);
        return b?.IsHole(r, c) == true;
    }

    public void SetHole(int gx, int gz, bool hole)
    {
        foreach (var (b, r, c) in Keepers(gx, gz, hole))
        {
            if (b.Holes == null && !hole)
                continue;
            b.Holes ??= new byte[V * RftFile.HoleRow];
            int at = r * RftFile.HoleRow + (c >> 3), bit = 1 << (c & 7);
            b.Holes[at] = (byte)(hole ? b.Holes[at] | bit : b.Holes[at] & ~bit);
        }
        Changed(gx, gz);
    }

    /// <summary>The blocks a vertex belongs to: one, on an edge two, in a corner four.</summary>
    private IEnumerable<(RftBlock Block, int R, int C)> Keepers(int gx, int gz, bool make)
    {
        if (!Inside(gx, gz))
            yield break;
        for (int bz = Math.Max(0, (gz - 1) / Q); bz <= Math.Min(Height - 1, gz / Q); bz++)
            for (int bx = Math.Max(0, (gx - 1) / Q); bx <= Math.Min(Width - 1, gx / Q); bx++)
            {
                int r = gz - bz * Q, c = gx - bx * Q;
                if (r is < 0 or > Q || c is < 0 or > Q)
                    continue;
                if ((make ? Need(bx, bz) : Block(bx, bz)) is { } b)
                    yield return (b, r, c);
            }
    }

    // ---------------------------------------------------------------- paint

    /// <summary>How much of a layer lies on a vertex, 0…1.</summary>
    public float PaintOf(string layer, int gx, int gz)
    {
        if (!Inside(gx, gz))
            return 0;
        var (b, r, c) = Owner(gx, gz);
        return b?.Layer(layer) is { } l ? l.Weights[r * V + c] / 255f : 0;
    }

    /// <summary>
    /// Lays paint on a vertex: so much of what is there gives way to it. Null — the bare ground of the palette (its first brush), which is what is left of the others. False — the block has as many
    /// layers as the game counts, and none of them is empty.
    /// </summary>
    public bool Paint(string? layer, int gx, int gz, float amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        bool ok = true;
        foreach (var (b, r, c) in Keepers(gx, gz, true))
        {
            int i = r * V + c;
            RftLayer? to = null;
            if (layer != null && (to = b.Layer(layer)) == null)
            {
                if (b.Layers.Count >= LevelTerrain.MaxLayers && b.Layers.FindIndex(l => Array.TrueForAll(l.Weights, w => w == 0)) is var empty && empty >= 0)
                    b.Layers.RemoveAt(empty);
                if (b.Layers.Count >= LevelTerrain.MaxLayers)
                {
                    ok = false;
                    continue;
                }
                b.Layers.Add(to = new RftLayer(layer.ToLowerInvariant(), new byte[V * V]));
            }
            // (what is rounded off is not lost: a full stroke ends with 255 of the one and nothing of the others)
            foreach (var l in b.Layers)
            {
                float w = l.Weights[i], goal = ReferenceEquals(l, to) ? 255 : 0;
                l.Weights[i] = (byte)Math.Clamp(goal > w ? MathF.Ceiling(w + (goal - w) * amount - 0.001f) : MathF.Floor(w + (goal - w) * amount + 0.001f), 0, 255);
            }
        }
        Changed(gx, gz);
        return ok;
    }

    private void PutPaint(string layer, int gx, int gz, byte weight)
    {
        foreach (var (b, r, c) in Keepers(gx, gz, true))
        {
            var l = b.Layer(layer);
            if (l == null)
            {
                if (weight == 0)
                    continue;
                b.Layers.Add(l = new RftLayer(layer, new byte[V * V]));
            }
            l.Weights[r * V + c] = weight;
        }
        Changed(gx, gz);
    }

    // ---------------------------------------------------------------- what is on a tile, for undo and for files

    /// <summary>All that a tile (one cell of the grid, 31 × 31 vertices) holds.</summary>
    /// <param name="Pool">The water over it; null — it is dry.</param>
    public sealed record Piece(int X, int Z, float[] Heights, bool[] Holes, IReadOnlyDictionary<string, byte[]> Paint, Pool? Pool = null)
    {
        public bool SameAs(Piece o) => X == o.X && Z == o.Z && Pool == o.Pool && Heights.AsSpan().SequenceEqual(o.Heights) && Holes.AsSpan().SequenceEqual(o.Holes) &&
            Paint.Where(p => Any(p.Value)).All(p => o.Paint.TryGetValue(p.Key, out var w) && w.AsSpan().SequenceEqual(p.Value)) &&
            o.Paint.Where(p => Any(p.Value)).All(p => Paint.ContainsKey(p.Key));

        private static bool Any(byte[] weights) => weights.AsSpan().IndexOfAnyExcept((byte)0) >= 0;
    }

    private const int N = T + 1;

    public Piece Take(int tx, int tz)
    {
        var heights = new float[N * N];
        var holes = new bool[N * N];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int e = 0; e < 4; e++)
            foreach (var (b, _, _) in Keepers(tx * T + (e & 1) * T, tz * T + (e >> 1) * T, false))
                foreach (var l in b.Layers)
                    names.Add(l.Name);
        var paint = names.ToDictionary(n => n, _ => new byte[N * N], StringComparer.OrdinalIgnoreCase);
        foreach (var (bz, r0, r1) in Owners(tz * T, Height))
            foreach (var (bx, c0, c1) in Owners(tx * T, Width))
            {
                if (Block(bx, bz) is not { } b)
                    continue;
                int br = tz * T - bz * Q, bc = tx * T - bx * Q, wide = c1 - c0 + 1;
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        heights[r * N + c] = b.VertexY(br + r, bc + c);
                        holes[r * N + c] = b.Holes != null && b.IsHole(br + r, bc + c);
                    }
                foreach (var l in b.Layers)
                    for (int r = r0; r <= r1; r++)
                        l.Weights.AsSpan((br + r) * V + bc + c0, wide).CopyTo(paint[l.Name].AsSpan(r * N + c0));
            }
        return new Piece(tx, tz, heights, holes, paint, _pools.TryGetValue((tx, tz), out var water) ? water : null);
    }

    /// <summary>The blocks the 31 vertices of a tile are read from, along one side: a vertex on the edge of two belongs to the one it begins.</summary>
    private static IEnumerable<(int Block, int From, int To)> Owners(int start, int blocks)
    {
        int first = Math.Min(start / Q, blocks - 1), last = Math.Min((start + T) / Q, blocks - 1);
        if (first == last)
            return [(first, 0, T)];
        return [(first, 0, T - 1), (last, T, T)];
    }

    /// <summary>Puts a tile back, into every block that keeps some of its vertices. (Block by block: vertex by vertex a level of 64 x 64 cells took half a minute.)</summary>
    public void Put(Piece p)
    {
        SetPool(p.X, p.Z, p.Pool);
        int x0 = p.X * T, z0 = p.Z * T;
        bool hollow = p.Holes.AsSpan().Contains(true);
        for (int bz = Math.Max(0, (z0 - 2) / Q - 1); bz <= Math.Min(Height - 1, (z0 + T + 1) / Q); bz++)
            for (int bx = Math.Max(0, (x0 - 2) / Q - 1); bx <= Math.Min(Width - 1, (x0 + T + 1) / Q); bx++)
            {
                // its vertices, a row before them and two after: heights the game reads the slopes by
                int dz = bz * Q - z0, dx = bx * Q - x0, r0 = Math.Max(-1, -dz), r1 = Math.Min(S - 2, T - dz), c0 = Math.Max(-1, -dx), c1 = Math.Min(S - 2, T - dx);
                if (r0 > r1 || c0 > c1)
                    continue;
                bool own = Math.Max(r0, 0) <= Math.Min(r1, Q) && Math.Max(c0, 0) <= Math.Min(c1, Q);
                if ((own ? Need(bx, bz) : Block(bx, bz)) is not { } b)
                    continue;
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                        if (p.Heights[(r + dz) * N + c + dx] is var y && float.IsFinite(y))
                            b.Heights[(r + 1) * S + c + 1] = y / RftFile.HeightScale;
                if (!own)
                    continue;
                (r0, r1, c0, c1) = (Math.Max(r0, 0), Math.Min(r1, Q), Math.Max(c0, 0), Math.Min(c1, Q));
                if (hollow)
                    b.Holes ??= new byte[V * RftFile.HoleRow];
                if (b.Holes != null)
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                        {
                            int at = r * RftFile.HoleRow + (c >> 3), bit = 1 << (c & 7);
                            b.Holes[at] = (byte)(p.Holes[(r + dz) * N + c + dx] ? b.Holes[at] | bit : b.Holes[at] & ~bit);
                        }
                int wide = c1 - c0 + 1;
                foreach (var l in b.Layers)
                    if (!p.Paint.ContainsKey(l.Name))
                        for (int r = r0; r <= r1; r++)
                            l.Weights.AsSpan(r * V + c0, wide).Clear();
                foreach (var (name, w) in p.Paint)
                {
                    var l = b.Layer(name);
                    if (l == null)
                    {
                        bool any = false;
                        for (int r = r0; r <= r1 && !any; r++)
                            any = w.AsSpan((r + dz) * N + c0 + dx, wide).IndexOfAnyExcept((byte)0) >= 0;
                        if (!any)
                            continue;
                        b.Layers.Add(l = new RftLayer(name, new byte[V * V]));
                    }
                    for (int r = r0; r <= r1; r++)
                        w.AsSpan((r + dz) * N + c0 + dx, wide).CopyTo(l.Weights.AsSpan(r * V + c0));
                }
            }
        Version++;
        for (int tz = Math.Max(0, p.Z - 1); tz <= Math.Min(Height * Tiles - 1, p.Z + 1); tz++)
            for (int tx = Math.Max(0, p.X - 1); tx <= Math.Min(Width * Tiles - 1, p.X + 1); tx++)
                _touched.Add((tx, tz));
    }

    // ---------------------------------------------------------------- what the project keeps

    private static readonly byte[] Mark = "ECKG"u8.ToArray();
    /// <summary>1 — up to 0.9.71, and any ground without a sea; 2 — a pool says whether it is one.</summary>
    private const byte Format = 1, WithSea = 2;

    /// <summary>
    /// What differs from the game's ground (<paramref name="original"/>; null — there is none), tile by tile, as differences: where nothing was changed there are zeros, and nothing of the game's
    /// goes along. Empty — nothing differs.
    /// </summary>
    public byte[] Changes(byte[]? original)
    {
        var was = original == null ? null : Of(original);
        var tiles = new List<(Piece Now, Piece Was)>();
        foreach (var (tx, tz) in _touched.OrderBy(t => t.Z).ThenBy(t => t.X))
        {
            var now = Take(tx, tz) with { Pool = null };
            var then = was?.Take(tx, tz) ?? Bare(tx, tz);
            if (!now.SameAs(then))
                tiles.Add((now, then));
        }
        if (tiles.Count == 0 && _pools.Count == 0)
            return [];
        using var to = new MemoryStream();
        bool sea = _pools.Values.Any(p => p.Sea);
        to.Write(Mark);
        to.WriteByte(sea ? WithSea : Format);
        // (the buffer: a call of the packer for every byte took ten seconds for a level of 64 x 64 cells)
        using (var packed = new BufferedStream(new BrotliStream(to, CompressionLevel.Optimal, leaveOpen: true), 1 << 16))
        using (var w = new BinaryWriter(packed, Encoding.Latin1))
        {
            w.Write(original == null ? 0u : Print(original));
            w.Write(File.Palette);
            w.Write((ushort)Width);
            w.Write((ushort)Height);
            var names = tiles.SelectMany(t => t.Now.Paint.Keys.Concat(t.Was.Paint.Keys)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.Ordinal).ToList();
            w.Write((byte)names.Count);
            names.ForEach(w.Write);
            w.Write((ushort)tiles.Count);
            foreach (var (now, then) in tiles)
            {
                w.Write((ushort)now.X);
                w.Write((ushort)now.Z);
            }
            // (the same kind of numbers together: it packs far better)
            var (numbers, bytes) = (new uint[N * N], new byte[N * N]);
            foreach (var (now, then) in tiles)
            {
                for (int i = 0; i < N * N; i++)
                    numbers[i] = BitConverter.SingleToUInt32Bits(now.Heights[i]) ^ BitConverter.SingleToUInt32Bits(then.Heights[i]);
                w.Write(MemoryMarshal.AsBytes(numbers.AsSpan()));
            }
            foreach (var (now, then) in tiles)
            {
                for (int i = 0; i < N * N; i++)
                    bytes[i] = (byte)((now.Holes[i] ? 1 : 0) ^ (then.Holes[i] ? 1 : 0));
                w.Write(bytes);
            }
            var empty = new byte[N * N];
            foreach (var name in names)
                foreach (var (now, then) in tiles)
                {
                    var (a, b) = (now.Paint.GetValueOrDefault(name), then.Paint.GetValueOrDefault(name));
                    if (b == null)
                    {
                        w.Write(a ?? empty);
                        continue;
                    }
                    for (int i = 0; i < N * N; i++)
                        bytes[i] = (byte)((a?[i] ?? 0) - b[i]);
                    w.Write(bytes);
                }
            w.Write((ushort)_pools.Count);
            foreach (var ((x, z), pool) in _pools.OrderBy(p => p.Key.Z).ThenBy(p => p.Key.X))
            {
                w.Write((ushort)x);
                w.Write((ushort)z);
                w.Write(pool.Level);
                if (sea)
                    w.Write(pool.Sea);
            }
        }
        return to.ToArray();
    }

    private static Piece Bare(int tx, int tz) => new(tx, tz, new float[N * N], new bool[N * N], new Dictionary<string, byte[]>());

    /// <summary>
    /// The ground with the project's changes: of the level's own file (null — the level has none) and what <see cref="Changes"/> has written. An <see cref="InvalidDataException"/> — the file is of another
    /// level, of another build of the game, or spoiled.
    /// </summary>
    public static Ground Apply(byte[]? original, byte[] changes)
    {
        if (changes.Length < 5 || !changes.AsSpan(0, 4).SequenceEqual(Mark))
            throw new InvalidDataException("Не файл земли проекта");
        if (changes[4] is not (Format or WithSea))
            throw new InvalidDataException($"Земля записана более новым комплектом (формат {changes[4]})");
        try
        {
            using var packed = new BufferedStream(new BrotliStream(new MemoryStream(changes, 5, changes.Length - 5), CompressionMode.Decompress), 1 << 16);
            using var r = new BinaryReader(packed, Encoding.Latin1);
            uint print = r.ReadUInt32();
            if (print != (original == null ? 0u : Print(original)))
                throw new InvalidDataException(original == null ? "Земля проекта сделана поверх земли игры, а у этого уровня её нет" : print == 0 ? "Земля проекта сделана для уровня без земли, а в игре она есть" : "Земля уровня в этой игре другая: она из другой сборки");
            string palette = r.ReadString();
            int w = r.ReadUInt16(), h = r.ReadUInt16();
            if (w is 0 or > 64 || h is 0 or > 64)
                throw new InvalidDataException("Размер земли не понят");
            var g = original != null ? Of(original) : new Ground(new RftFile { Palette = palette, Unknown20 = 20, Width = w, Height = h, Blocks = [] }, true);
            if (g.Width != w || g.Height != h)
                throw new InvalidDataException("Размер земли не тот, что у уровня");
            var names = Enumerable.Range(0, r.ReadByte()).Select(_ => r.ReadString()).ToList();
            var tiles = new List<Piece>();
            for (int n = r.ReadUInt16(); n > 0; n--)
            {
                int tx = r.ReadUInt16(), tz = r.ReadUInt16();
                if (tx >= w * Tiles || tz >= h * Tiles)
                    throw new InvalidDataException("Клетка земли вне уровня");
                tiles.Add(g.Take(tx, tz));
            }
            byte[] Next(int count) => r.ReadBytes(count) is var got && got.Length == count ? got : throw new EndOfStreamException();
            foreach (var t in tiles)
            {
                var d = MemoryMarshal.Cast<byte, uint>(Next(N * N * 4));
                for (int i = 0; i < N * N; i++)
                    t.Heights[i] = BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(t.Heights[i]) ^ d[i]);
            }
            foreach (var t in tiles)
            {
                var d = Next(N * N);
                for (int i = 0; i < N * N; i++)
                    t.Holes[i] ^= d[i] != 0;
            }
            var paint = tiles.Select(t => new Dictionary<string, byte[]>(t.Paint, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var name in names)
                for (int k = 0; k < tiles.Count; k++)
                {
                    var d = Next(N * N);
                    if (paint[k].TryGetValue(name, out var was))
                        for (int i = 0; i < d.Length; i++)
                            d[i] += was[i];
                    paint[k][name] = d;
                }
            // (all the blocks first: a tile puts its edge into its neighbours too, and they have to be there)
            foreach (var t in tiles)
                g.Need(t.X / Tiles, t.Z / Tiles);
            for (int k = 0; k < tiles.Count; k++)
                g.Put(tiles[k] with { Paint = paint[k] });
            for (int n = r.ReadUInt16(); n > 0; n--)
            {
                int tx = r.ReadUInt16(), tz = r.ReadUInt16();
                float level = r.ReadSingle();
                bool sea = changes[4] == WithSea && r.ReadBoolean();
                if (tx < w * Tiles && tz < h * Tiles && float.IsFinite(level))
                    g._pools[(tx, tz)] = new Pool(level, sea);
            }
            return g;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or InvalidOperationException && ex is not InvalidDataException)
        {
            throw new InvalidDataException("Файл земли проекта испорчен", ex);
        }
    }

    /// <summary>Tells the game's file of a level from that of another build.</summary>
    private static uint Print(byte[] data) => BitConverter.ToUInt32(System.Security.Cryptography.SHA256.HashData(data)) | 1;
}
