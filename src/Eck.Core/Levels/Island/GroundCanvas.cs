using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The ground of a level while it is made: heights and paint of every vertex, 20 cm apart, over the whole grid. Heights are kept in half centimetres (they pack far better in a project), the paint of a
/// vertex always adds up to a whole: what is left of it the game gives to the first brush of the palette, which on a hill is black.
/// </summary>
public sealed class GroundCanvas
{
    public const int T = LevelTerrain.TileQuads;
    public const float Step = RftFile.Spacing;

    public GroundCanvas(int columns, int rows, string palette, string under)
    {
        if (columns % LevelTerrain.TilesPerBlock != 0 || rows % LevelTerrain.TilesPerBlock != 0)
            throw new ArgumentException("Земля лежит кусками по 8 клеток");
        (Columns, Rows, Palette) = (columns, rows, palette);
        (W, H) = (columns * T + 1, rows * T + 1);
        Heights = new float[W * H];
        Layers[under] = Enumerable.Repeat((byte)255, W * H).ToArray();
    }

    public int Columns { get; }
    public int Rows { get; }
    public string Palette { get; }
    /// <summary>Vertices along X and Z.</summary>
    public int W { get; }
    public int H { get; }
    public float[] Heights { get; }
    public Dictionary<string, byte[]> Layers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Vector2 PlaceOf(int gx, int gz) => new((gx - (W - 1) * 0.5f) * Step, (gz - (H - 1) * 0.5f) * Step);
    public (int X, int Z) VertexAt(float x, float z) => ((int)MathF.Round(x / Step + (W - 1) * 0.5f), (int)MathF.Round(z / Step + (H - 1) * 0.5f));
    public bool Inside(int gx, int gz) => gx >= 0 && gz >= 0 && gx < W && gz < H;

    /// <summary>The height anywhere, between the vertices as the game takes it.</summary>
    public float HeightAt(float x, float z)
    {
        float gx = Math.Clamp(x / Step + (W - 1) * 0.5f, 0, W - 1), gz = Math.Clamp(z / Step + (H - 1) * 0.5f, 0, H - 1);
        int x0 = Math.Min((int)gx, W - 2), z0 = Math.Min((int)gz, H - 2);
        float fx = gx - x0, fz = gz - z0;
        float a = Heights[z0 * W + x0] * (1 - fx) + Heights[z0 * W + x0 + 1] * fx, b = Heights[(z0 + 1) * W + x0] * (1 - fx) + Heights[(z0 + 1) * W + x0 + 1] * fx;
        return a * (1 - fz) + b * fz;
    }

    /// <summary>How steep it is there: metres up for a metre along.</summary>
    public float SlopeAt(float x, float z, float over = 60)
    {
        float dx = (HeightAt(x + over, z) - HeightAt(x - over, z)) / (2 * over), dz = (HeightAt(x, z + over) - HeightAt(x, z - over)) / (2 * over);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Makes what is too steep less so: the paint of a ground is laid from above, on a wall of earth it is drawn out into streaks (the game hides such places behind rocks). What falls from the top of it
    /// lies at its foot.
    /// </summary>
    /// <param name="most">Metres up for a metre along that may stay.</param>
    /// <param name="may">Whether a vertex may move.</param>
    /// <returns>How many vertices moved.</returns>
    public int Ease(float most, Func<int, int, bool> may)
    {
        float high = most * Step;
        var busy = new List<int>();
        var (marked, free, moved) = (new bool[W * H], new sbyte[W * H], new HashSet<int>());
        bool May(int i)
        {
            if (free[i] == 0)
                free[i] = (sbyte)(may(i % W, i / W) ? 1 : -1);
            return free[i] > 0;
        }
        void Call(int x, int z)
        {
            if (x > 0 && z > 0 && x < W - 1 && z < H - 1 && !marked[z * W + x])
            {
                marked[z * W + x] = true;
                busy.Add(z * W + x);
            }
        }
        for (int z = 1; z < H - 1; z++)
            for (int x = 1; x < W - 1; x++)
                if (MathF.Abs(Heights[z * W + x] - Heights[z * W + x + 1]) > high || MathF.Abs(Heights[z * W + x] - Heights[z * W + x + W]) > high)
                {
                    Call(x, z);
                    Call(x + 1, z);
                    Call(x, z + 1);
                }
        int[] round = [1, -1, W, -W];
        for (int turn = 0; turn < 260 && busy.Count > 0; turn++)
        {
            var moves = new float[busy.Count];
            for (int k = 0; k < busy.Count; k++)
            {
                int i = busy[k];
                marked[i] = false;
                if (!May(i))
                    continue;
                foreach (int d in round)
                    if (Heights[i + d] - Heights[i] is var up && MathF.Abs(up) > high)
                        moves[k] += (MathF.Abs(up) - high) * MathF.Sign(up) * 0.22f;
            }
            var was = busy;
            busy = [];
            for (int k = 0; k < was.Count; k++)
            {
                if (MathF.Abs(moves[k]) < 0.15f)
                    continue;
                int i = was[k];
                Heights[i] += moves[k];
                moved.Add(i);
                Call(i % W, i / W);
                foreach (int d in round)
                    Call((i + d) % W, (i + d) / W);
            }
        }
        return moved.Count;
    }

    /// <summary>Lays paint on a vertex: so much (0…1) of what is there gives way to it.</summary>
    public void Lay(string layer, int gx, int gz, float amount)
    {
        if (!(amount > 0.002f) || !Inside(gx, gz))
            return;
        if (!Layers.TryGetValue(layer, out var own))
            Layers[layer] = own = new byte[W * H];
        int i = gz * W + gx, sum = 0;
        float keep = 1 - MathF.Min(1, amount);
        foreach (var (_, w) in Layers)
            if (!ReferenceEquals(w, own) && w[i] != 0)
                sum += w[i] = (byte)(w[i] * keep);
        own[i] = (byte)(255 - sum);
    }

    /// <summary>The paint of a vertex exactly: a layer of another level's ground and what is left of it (to <paramref name="rest"/>).</summary>
    public void Set(int gx, int gz, IEnumerable<(string Layer, byte Weight)> paint, string rest)
    {
        int i = gz * W + gx, sum = 0;
        foreach (var (_, w) in Layers)
            w[i] = 0;
        foreach (var (layer, weight) in paint)
        {
            if (weight == 0)
                continue;
            int take = Math.Min(weight, 255 - sum);
            Of(layer)[i] += (byte)take;
            sum += take;
        }
        Of(rest)[i] += (byte)(255 - sum);
    }

    /// <summary>The paint of another ground laid over what is there, so much of it (0…1).</summary>
    public void Mix(int gx, int gz, IEnumerable<(string Layer, byte Weight)> paint, float amount)
    {
        if (!(amount > 0.002f) || !Inside(gx, gz))
            return;
        int i = gz * W + gx;
        float keep = 1 - MathF.Min(1, amount);
        int sum = 0;
        foreach (var (_, w) in Layers)
            if (w[i] != 0)
                sum += w[i] = (byte)(w[i] * keep);
        // (what rounding leaves goes to the last of the new ones)
        byte[]? last = null;
        foreach (var (layer, weight) in paint)
        {
            var own = Of(layer);
            int take = Math.Min((int)(weight * (1 - keep)), 255 - sum);
            own[i] = (byte)Math.Min(255, own[i] + take);
            sum += take;
            last = own;
        }
        last ??= Layers.Values.First();
        last[i] = (byte)Math.Min(255, last[i] + 255 - sum);
    }

    public byte[] Of(string layer)
    {
        if (!Layers.TryGetValue(layer, out var own))
            Layers[layer] = own = new byte[W * H];
        return own;
    }

    /// <summary>How much of a layer lies at a place, 0…1.</summary>
    public float PaintAt(string layer, float x, float z) => Layers.TryGetValue(layer, out var w) && VertexAt(x, z) is var (gx, gz) && Inside(gx, gz) ? w[gz * W + gx] / 255f : 0;

    /// <summary>The corners of a cell, vertices: from … to, both of them the cell's.</summary>
    public static (int X0, int Z0, int X1, int Z1) VerticesOf(int column, int row) => (column * T, row * T, (column + 1) * T, (row + 1) * T);

    /// <summary>Kinds of a block: the game counts eleven and leaves out the rest, dead black; one is kept free for the brush of the editor.</summary>
    private const int Most = LevelTerrain.MaxLayers - 1;

    /// <summary>Paints that can stand for one another where a block has too many kinds.</summary>
    private static readonly (string From, string To)[] Alike =
    [
        ("mat stint", "grassy"), ("grass", "grassy"), ("mat riverbed", "river"), ("mat riverbed", "stonesearth"), ("mat dirt", "earthy"), ("mat dirt", "stonesearth"), ("mat earth", "earthy"), ("mat stones", "stonesearth"), ("stonesgrass", "grassy"),
        ("mat farm a", "mat farmlnd"), ("mat rockd", "mat rock"), ("mat pvmnb", "mat pvmnt"), ("mat pvmna", "mat pvmnt"), ("mat rockd", "mat rock"), ("rocks", "mat rock"), ("mat surf", "beach flat"), ("beach", "beach flat"), ("riverbed", "river"), ("earthstones", "stonesearth"),
        ("mat frst a", "earthy"), ("river", "stonesearth"), ("earthy", "stonesearth"),
    ];

    /// <summary>
    /// No block may have more kinds of paint than the game takes: those that look alike go together, the rarest first. The edge of a block belongs to its neighbour too, so it is done for the vertices themselves
    /// and again until nothing changes.
    /// </summary>
    private void Reduce()
    {
        const int q = RftFile.Quads;
        int columns = Columns / LevelTerrain.TilesPerBlock, rows = Rows / LevelTerrain.TilesPerBlock;
        for (int turn = 0; turn < 12; turn++)
        {
            bool changed = false;
            for (int by = 0; by < rows; by++)
                for (int bx = 0; bx < columns; bx++)
                    while (true)
                    {
                        long Sum(byte[] w)
                        {
                            long sum = 0;
                            for (int r = 0; r <= q; r++)
                                foreach (byte v in w.AsSpan((by * q + r) * W + bx * q, q + 1))
                                    sum += v;
                            return sum;
                        }
                        var here = Layers.Select(l => (l.Key, l.Value, Sum: Sum(l.Value))).Where(l => l.Sum > 0).ToList();
                        if (here.Count <= Most)
                            break;
                        long Of(string name) => here.FirstOrDefault(l => l.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Sum;
                        var pair = Alike.Where(p => Of(p.From) > 0 && Of(p.To) > 0).OrderBy(p => Of(p.From)).FirstOrDefault();
                        // (nothing alike is left: the rarest goes to the commonest)
                        var (gone, stays) = pair.From != null ? (Layers[pair.From], Layers[pair.To]) : (here.MinBy(l => l.Sum).Value, here.MaxBy(l => l.Sum).Value);
                        for (int r = 0; r <= q; r++)
                            for (int c = 0; c <= q; c++)
                            {
                                int i = (by * q + r) * W + bx * q + c;
                                stays[i] = (byte)Math.Min(255, stays[i] + gone[i]);
                                gone[i] = 0;
                            }
                        changed = true;
                    }
            if (!changed)
                break;
        }
    }

    /// <summary>
    /// The ground as the game keeps it. A block of 8 × 8 cells has room for eleven layers (<see cref="LevelTerrain.MaxLayers"/>): where there are more, those there is least of go to the one there is
    /// most of; they are named in <paramref name="notes"/>.
    /// </summary>
    public RftFile ToFile(List<string> notes)
    {
        const int q = RftFile.Quads, v = RftFile.Vertices, s = RftFile.Samples;
        Reduce();
        var blocks = new List<RftBlock>();
        for (int by = 0; by < Rows / LevelTerrain.TilesPerBlock; by++)
            for (int bx = 0; bx < Columns / LevelTerrain.TilesPerBlock; bx++)
            {
                var heights = new float[s * s];
                for (int r = 0; r < s; r++)
                    for (int c = 0; c < s; c++)
                        heights[r * s + c] = MathF.Round(Heights[Math.Clamp(by * q + r - 1, 0, H - 1) * W + Math.Clamp(bx * q + c - 1, 0, W - 1)] * 2) / 2 / RftFile.HeightScale;
                var all = new List<(string Name, byte[] Weights, long Sum)>();
                foreach (var (name, from) in Layers)
                {
                    var w = new byte[v * v];
                    long sum = 0;
                    for (int r = 0; r < v; r++)
                    {
                        from.AsSpan((by * q + r) * W + bx * q, v).CopyTo(w.AsSpan(r * v));
                        for (int c = 0; c < v; c++)
                            sum += w[r * v + c];
                    }
                    if (sum > 0)
                        all.Add((name, w, sum));
                }
                all.Sort((a, b) => b.Sum != a.Sum ? b.Sum.CompareTo(a.Sum) : string.CompareOrdinal(a.Name, b.Name));
                foreach (var (name, w, _) in all.Skip(Most))
                {
                    notes.Add($"земля {bx}, {by}: слою «{name}» нет места");
                    for (int i = 0; i < w.Length; i++)
                        all[0].Weights[i] = (byte)Math.Min(255, all[0].Weights[i] + w[i]);
                }
                blocks.Add(new RftBlock
                {
                    X = bx, Y = by, Heights = heights, Seed = (uint)(by * 97 + bx * 31 + 11),
                    Layers = all.Take(Most).OrderBy(l => l.Name, StringComparer.Ordinal).Select(l => new RftLayer(l.Name.ToLowerInvariant(), l.Weights)).ToList(),
                });
            }
        return new RftFile { Palette = Palette, Unknown20 = 20, Width = Columns / LevelTerrain.TilesPerBlock, Height = Rows / LevelTerrain.TilesPerBlock, Blocks = blocks };
    }
}
