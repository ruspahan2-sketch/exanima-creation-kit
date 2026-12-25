using System.Numerics;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels;

/// <summary>
/// The three pictures of noise by which the game scatters stones over earth and dry grass over green (exe FUN_1001ae3e0, FUN_1000980a0): 480 × 480, made from numbers of its own random row, so the same
/// stones lie here as in the game. A picture repeats every two blocks of the ground.
/// </summary>
public static class GroundNoise
{
    public const int Size = 480;

    /// <summary>Inputs 3 (and 6), 4 and 7 of the trees of a palette.</summary>
    public static byte[] First => _first.Value;
    public static byte[] Second => _second.Value;
    public static byte[] Third => _third.Value;

    private static readonly Lazy<byte[]> _first = new(() => Ridges(Make(0x89))), _second = new(() => Make(0x1DC)), _third = new(() => Make(0x1CBF));

    /// <summary>Random bytes with four larger and larger copies of a corner of themselves laid over, half to half each time.</summary>
    private static byte[] Make(uint seed)
    {
        var raw = new byte[Size * Size];
        for (int i = 0; i < raw.Length; i++)
        {
            seed = unchecked(seed * 0x8088405 + 1);
            raw[i] = (byte)((ulong)seed * 0xFF >> 32);
        }
        var to = (byte[])raw.Clone();
        for (int k = 1; k <= 4; k++)
        {
            int side = Size >> k;
            float step = 1f / (1 << k);
            for (int y = 0; y < Size; y++)
            {
                var (y0, y1, v) = Between(y, step, side);
                for (int x = 0; x < Size; x++)
                {
                    var (x0, x1, u) = Between(x, step, side);
                    float a = raw[y0 * side + x0] * (1 - u) + raw[y0 * side + x1] * u, b = raw[y1 * side + x0] * (1 - u) + raw[y1 * side + x1] * u;
                    int i = y * Size + x;
                    to[i] = (byte)Math.Clamp(MathF.Round((to[i] + a * (1 - v) + b * v) * 0.5f), 0, 255);
                }
            }
        }
        return to;
    }

    /// <summary>The two points of the smaller picture a point lies between, and how near the second.</summary>
    private static (int, int, float) Between(int at, float step, int side)
    {
        int near = (int)((at + 0.5f) * step);
        float part = at * step - near;
        return part < 0.5f ? ((side + near - 1) % side, near, 0.5f + part) : (near, (near + 1) % side, part - 0.5f);
    }

    /// <summary>Dark and light both become dark, what was between them — light: the picture is of ridges.</summary>
    private static byte[] Ridges(byte[] of)
    {
        for (int i = 0; i < of.Length; i++)
        {
            double v = (of[i] < 0x80 ? of[i] : 0xFF - of[i]) * 0.0078740157;
            of[i] = (byte)Math.Round(v * v * 255);
        }
        return of;
    }
}

/// <summary>
/// A tile of the ground (one cell of the grid) to be drawn: each corner has shares of four materials of the palette, the same four for a whole triangle, in the order of the palette — the game lays
/// them one over another in it.
/// </summary>
/// <param name="Kinds">Four numbers of materials in one, eight bits each.</param>
/// <param name="Heights">The heights of the 31 × 31 vertices, row by row.</param>
public sealed record GroundMesh(Vector3[] Positions, Vector3[] Normals, Vector4[] Shares, uint[] Kinds, int[] Indices, float[] Heights)
{
    private const int Side = LevelTerrain.TileQuads + 1;

    /// <summary>The mesh of a tile; null — nothing but a hole.</summary>
    public static GroundMesh? Of(LevelTerrain terrain, TerrainTile tile)
    {
        int count = Math.Max(1, terrain.Palette?.Materials.Count ?? 1);
        var b = tile.Block;
        int r0 = tile.Ty * LevelTerrain.TileQuads, c0 = tile.Tx * LevelTerrain.TileQuads;
        var (shares, heights) = terrain.Look(tile);
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var mixes = new List<Vector4>();
        var kinds = new List<uint>();
        var indices = new List<int>(LevelTerrain.TileQuads * LevelTerrain.TileQuads * 6);
        var at = new Dictionary<(int, uint), int>();
        Span<float> sum = stackalloc float[count];
        Span<int> best = stackalloc int[4];

        void Triangle((int R, int C) p, (int R, int C) q, (int R, int C) s, Span<float> sum, Span<int> best)
        {
            if (b.IsHole(r0 + p.R, c0 + p.C) || b.IsHole(r0 + q.R, c0 + q.C) || b.IsHole(r0 + s.R, c0 + s.C))
                return;
            int i = (p.R * Side + p.C) * count, j = (q.R * Side + q.C) * count, k = (s.R * Side + s.C) * count;
            for (int m = 0; m < count; m++)
                sum[m] = shares[i + m] + shares[j + m] + shares[k + m];
            // the four there is most of; fewer — the last again, with nothing of it
            for (int n = 0; n < 4; n++)
            {
                int top = -1;
                for (int m = 0; m < count; m++)
                    if (sum[m] > 0.003f && (top < 0 || sum[m] > sum[top]))
                        top = m;
                best[n] = top;
                if (top >= 0)
                    sum[top] = 0;
            }
            int found = 4;
            while (found > 1 && best[found - 1] < 0)
                found--;
            if (best[0] < 0)
                best[0] = 0;
            best[..found].Sort();
            uint kind = 0;
            for (int n = 0; n < 4; n++)
                kind |= (uint)(n < found ? best[n] : 255) << (8 * n);
            Corner(p, kind);
            Corner(q, kind);
            Corner(s, kind);
        }

        void Corner((int R, int C) p, uint kind)
        {
            int v = p.R * Side + p.C;
            if (!at.TryGetValue((v, kind), out int index))
            {
                at[(v, kind)] = index = positions.Count;
                var place = terrain.PlaceOf(b, r0 + p.R, c0 + p.C);
                positions.Add(new Vector3(place.X, heights[v], place.Y));
                var (nx, ny, nz) = b.Normal(r0 + p.R, c0 + p.C);
                normals.Add(new Vector3(nx, ny, nz));
                float Share(int n) => (kind >> (8 * n) & 255) is var m and < 255 ? shares[v * count + (int)m] : 0;
                mixes.Add(new Vector4(Share(0), Share(1), Share(2), Share(3)));
                kinds.Add(kind);
            }
            indices.Add(index);
        }

        for (int r = 0; r < LevelTerrain.TileQuads; r++)
            for (int c = 0; c < LevelTerrain.TileQuads; c++)
            {
                Triangle((r, c + 1), (r, c), (r + 1, c), sum, best);
                Triangle((r, c + 1), (r + 1, c), (r + 1, c + 1), sum, best);
            }
        return indices.Count == 0 ? null : new GroundMesh([.. positions], [.. normals], [.. mixes], [.. kinds], [.. indices], heights);
    }
}
