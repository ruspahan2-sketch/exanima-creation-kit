using System.Collections.Concurrent;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>One terrain tile the game builds: 30 × 30 quads (600 × 600 units, one grid cell) of a block.</summary>
public sealed record TerrainTile(RftBlock Block, int Tx, int Ty, int Column, int Row);

/// <summary>
/// The ground of a level from its ".rft" (see <see cref="RftFile"/>), built the way the game does
/// (work/research/r5/REPORT.md §4, §10):
/// <list type="bullet">
/// <item>a level with a grid gets a tile only for the cells whose array A has bit 0x800000 (FUN_1001b5790); a
/// block the file lacks is then flat at 0; without a grid every block of the file is built whole;</item>
/// <item>vertex (r, c) of block (bx, by) is at x = centre + 20·(c − 120), z = centre + 20·(r − 120),
/// y = 2 × stored height, and what the pictures of the materials add (<see cref="GroundRelief"/>);</item>
/// <item>each quad gives two triangles (r,c+1)(r,c)(r+1,c) and (r,c+1)(r+1,c)(r+1,c+1), each left out if one of
/// its corners is a hole (FUN_1001a9c50); normals by the game's Sobel filter.</item>
/// </list>
/// Materials: the game bakes a blend of palette textures per tile on the GPU, by the layer weights through the palette's brush trees (FUN_1001ada20, <see cref="Mix"/>).
/// The view blends them too (<see cref="GroundMesh"/>, 0.9.70); <see cref="BuildModel"/>, for files, gives every triangle the one material with the most weight.
/// </summary>
public sealed class LevelTerrain
{
    /// <summary>Grid array A bit: the cell has a terrain tile.</summary>
    public const uint TerrainCell = 0x800000;
    /// <summary>Tiles along a block's side, quads along a tile's side.</summary>
    public const int TilesPerBlock = 8, TileQuads = RftFile.Quads / TilesPerBlock;
    /// <summary>Layers the game takes into account per block ("Maximum brushes exceeded.").</summary>
    public const int MaxLayers = 11;
    /// <summary>Material name used when the level has no readable palette.</summary>
    public const string PlainMaterial = "terrain";

    private readonly Dictionary<(int, int), TerrainTile> _byCell = new();
    private readonly ConcurrentDictionary<TerrainTile, float[]> _heights = new();

    private LevelTerrain(RftFile file, FtbPalette? palette, GroundRelief? relief, List<TerrainTile> tiles)
    {
        File = file;
        Palette = palette;
        Relief = palette == null ? null : relief;
        Tiles = tiles;
        foreach (var t in tiles)
            _byCell[(t.Block.X * TilesPerBlock + t.Tx, t.Block.Y * TilesPerBlock + t.Ty)] = t;
    }

    public RftFile File { get; }
    public FtbPalette? Palette { get; }
    /// <summary>What the pictures of the materials lift the ground by; null — the heights are taken as the file has them.</summary>
    public GroundRelief? Relief { get; }
    public IReadOnlyList<TerrainTile> Tiles { get; }

    /// <summary>Reads "&lt;level&gt;.rft" next to the level and its palette; null when the level has no terrain.</summary>
    public static LevelTerrain? Load(GameData game, AssetPath level, RfcGridChunk? grid)
    {
        var path = level with { Entry = Path.ChangeExtension(level.Entry, ".rft") };
        if (game.FindEntry(path) == null)
            return null;
        return Read(game, path, game.Read(path), grid);
    }

    /// <summary>The ground of a level out of a ".rft" that lies anywhere, with the palette and the pictures of the game.</summary>
    public static LevelTerrain Read(GameData game, AssetPath near, byte[] file, RfcGridChunk? grid)
    {
        var rft = RftFile.Read(file);
        var palette = LoadPalette(game, near, rft.Palette);
        return Create(rft, grid, palette, palette == null ? null : GroundRelief.Of(game, palette));
    }

    /// <summary>"&lt;name&gt;.ftb" of the same package (the game falls back to "default.ftb", version 2, not decoded).</summary>
    public static FtbPalette? LoadPalette(GameData game, AssetPath near, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        // the kit's own set is in no package: it is made of the game's
        if (Island.IslandPalette.Is(name))
            return FtbPalette.Read(Island.IslandPalette.File(game));
        var path = near with { Entry = name.ToLowerInvariant() + ".ftb" };
        if (game.FindEntry(path) == null)
            return null;
        try { return FtbPalette.Read(game.Read(path)); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>The ground without a list of its tiles: who asks knows which he wants.</summary>
    public static LevelTerrain Of(RftFile rft, FtbPalette? palette, GroundRelief? relief = null) => new(rft, palette, relief, []);

    public static LevelTerrain Create(RftFile rft, RfcGridChunk? grid, FtbPalette? palette, GroundRelief? relief = null)
    {
        var tiles = new List<TerrainTile>();
        if (grid == null || grid.CellCount == 0 || grid.Walls.Length < grid.CellCount)
        {
            foreach (var b in rft.Blocks)
                for (int ty = 0; ty < TilesPerBlock; ty++)
                    for (int tx = 0; tx < TilesPerBlock; tx++)
                        tiles.Add(new TerrainTile(b, tx, ty, -1, -1));
            return new LevelTerrain(rft, palette, relief, tiles);
        }
        // the terrain is centred on the grid: integer halves truncate toward zero as in the exe
        int x0 = (grid.Width - rft.Width * TilesPerBlock) / 2;
        int y0 = (grid.Height - rft.Height * TilesPerBlock) / 2;
        var flat = new Dictionary<(int, int), RftBlock>();
        for (int by = 0; by < rft.Height; by++)
        for (int bx = 0; bx < rft.Width; bx++)
        for (int ty = 0; ty < TilesPerBlock; ty++)
        for (int tx = 0; tx < TilesPerBlock; tx++)
        {
            int col = x0 + bx * TilesPerBlock + tx, row = y0 + by * TilesPerBlock + ty;
            if (col < 0 || row < 0 || col >= grid.Width || row >= grid.Height)
                continue;
            if ((grid.Walls[row * grid.Width + col] & TerrainCell) == 0)
                continue;
            var block = rft.Block(bx, by);
            if (block == null && !flat.TryGetValue((bx, by), out block))
                flat[(bx, by)] = block = RftBlock.Flat(bx, by);
            tiles.Add(new TerrainTile(block, tx, ty, col, row));
        }
        return new LevelTerrain(rft, palette, relief, tiles);
    }

    /// <summary>Where a vertex lies, without its height.</summary>
    public Vector2 PlaceOf(RftBlock b, int r, int c)
    {
        var (cx, cz) = File.BlockCentre(b.X, b.Y);
        const int half = RftFile.Quads / 2;
        return new Vector2(cx + RftFile.Spacing * (c - half), cz + RftFile.Spacing * (r - half));
    }

    private const int Side = TileQuads + 1;

    /// <summary>The 31 × 31 vertices of a tile: how much of every material lies on each (<see cref="Mix"/>), and its height as the game has it.</summary>
    public (float[] Shares, float[] Heights) Look(TerrainTile t)
    {
        int count = Math.Max(1, Palette?.Materials.Count ?? 1), r0 = t.Ty * TileQuads, c0 = t.Tx * TileQuads;
        var shares = new float[Side * Side * count];
        var heights = new float[Side * Side];
        var known = LayersOf(t.Block);
        for (int r = 0; r < Side; r++)
            for (int c = 0; c < Side; c++)
            {
                var here = shares.AsSpan((r * Side + c) * count, count);
                Mix(t.Block, r0 + r, c0 + c, known, here);
                heights[r * Side + c] = t.Block.VertexY(r0 + r, c0 + c) + (Relief?.Lift(here, t.Block.Normal(r0 + r, c0 + c).Y, r0 + r, c0 + c) ?? 0);
            }
        return (shares, heights);
    }

    /// <summary>The heights of the vertices of a tile as the game has them, row by row.</summary>
    public float[] Heights(TerrainTile t) => _heights.GetOrAdd(t, t => Look(t).Heights);

    /// <summary>
    /// Ground height at (x, z) on a built tile (bilinear on the vertex heights, like the game's ground query
    /// FUN_1001b5370); null — no tile there or a hole.
    /// </summary>
    public float? HeightAt(float x, float z)
    {
        // vertex coordinates across the whole terrain
        float gx = x / RftFile.Spacing + File.Width * RftFile.Quads * 0.5f;
        float gz = z / RftFile.Spacing + File.Height * RftFile.Quads * 0.5f;
        if (gx < 0 || gz < 0)
            return null;
        int qx = (int)gx, qz = (int)gz;
        int bx = qx / RftFile.Quads, by = qz / RftFile.Quads;
        int c = qx - bx * RftFile.Quads, r = qz - by * RftFile.Quads;
        if (!_byCell.TryGetValue((bx * TilesPerBlock + c / TileQuads, by * TilesPerBlock + r / TileQuads), out var tile))
            return null;
        var b = tile.Block;
        if (b.IsHole(r, c) || b.IsHole(r, c + 1) || b.IsHole(r + 1, c) || b.IsHole(r + 1, c + 1))
            return null;
        float fx = gx - qx, fz = gz - qz;
        var h = Heights(tile);
        int i = (r - tile.Ty * TileQuads) * Side + c - tile.Tx * TileQuads;
        return (h[i] * (1 - fx) + h[i + 1] * fx) * (1 - fz) + (h[i + Side] * (1 - fx) + h[i + Side + 1] * fx) * fz;
    }

    /// <summary>Names of the surfaces <see cref="BuildModel"/> makes, by material slot.</summary>
    public IReadOnlyList<string> MaterialNames =>
        Palette is { Materials.Count: > 0 } p ? p.Materials.Select(m => m.Name).ToList() : [PlainMaterial];

    /// <summary>
    /// Display meshes in level space: one part per tile (part name "terrain col,row", Node = tile index), one
    /// surface per material. UVs repeat the material's texture <see cref="FtbMaterial.Tile"/> times per 1200 units.
    /// </summary>
    public ModelData BuildModel()
    {
        var model = new ModelData();
        var names = MaterialNames;
        int nMat = names.Count;
        var scale = new float[nMat];
        for (int m = 0; m < nMat; m++)
        {
            float tile = Palette is { Materials.Count: > 0 } p ? p.Materials[m].Tile : 1f;
            scale[m] = (tile > 0 ? tile : 1f) / 1200f;
        }
        const int side = Side;
        var dominant = new byte[side * side];
        var remap = new int[nMat * side * side];
        var positions = new List<Vector3>[nMat];
        var normals = new List<Vector3>[nMat];
        var uvs = new List<Vector2>[nMat];
        var indices = new List<int>[nMat];
        for (int m = 0; m < nMat; m++)
        {
            positions[m] = new(); normals[m] = new(); uvs[m] = new(); indices[m] = new();
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        int triangles = 0, vertices = 0;

        for (int ti = 0; ti < Tiles.Count; ti++)
        {
            var tile = Tiles[ti];
            var b = tile.Block;
            int r0 = tile.Ty * TileQuads, c0 = tile.Tx * TileQuads;
            var (shares, heights) = Look(tile);
            for (int i = 0; i < dominant.Length; i++)
                dominant[i] = (byte)Dominant(shares.AsSpan(i * nMat, nMat));
            Array.Fill(remap, -1);
            for (int m = 0; m < nMat; m++)
            {
                positions[m].Clear(); normals[m].Clear(); uvs[m].Clear(); indices[m].Clear();
            }

            int Index(int m, int r, int c)
            {
                ref int slot = ref remap[(m * side + r) * side + c];
                if (slot >= 0)
                    return slot;
                var at = PlaceOf(b, r0 + r, c0 + c);
                var v = new Vector3(at.X, heights[r * side + c], at.Y);
                var (nx, ny, nz) = b.Normal(r0 + r, c0 + c);
                slot = positions[m].Count;
                positions[m].Add(v);
                normals[m].Add(new Vector3(nx, ny, nz));
                uvs[m].Add(new Vector2(v.X * scale[m], -v.Z * scale[m]));
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
                return slot;
            }

            void Triangle((int R, int C) a, (int R, int C) p, (int R, int C) q)
            {
                if (b.IsHole(r0 + a.R, c0 + a.C) || b.IsHole(r0 + p.R, c0 + p.C) || b.IsHole(r0 + q.R, c0 + q.C))
                    return;
                int da = dominant[a.R * side + a.C], dp = dominant[p.R * side + p.C], dq = dominant[q.R * side + q.C];
                int m = dp == dq ? dp : da;
                indices[m].Add(Index(m, a.R, a.C));
                indices[m].Add(Index(m, p.R, p.C));
                indices[m].Add(Index(m, q.R, q.C));
                triangles++;
            }

            for (int r = 0; r < TileQuads; r++)
                for (int c = 0; c < TileQuads; c++)
                {
                    Triangle((r, c + 1), (r, c), (r + 1, c));
                    Triangle((r, c + 1), (r + 1, c), (r + 1, c + 1));
                }

            var part = new ModelPart
            {
                Name = tile.Column >= 0 ? $"terrain {tile.Column},{tile.Row}" : $"terrain {b.X}.{b.Y}/{tile.Tx},{tile.Ty}",
                Node = ti,
                World = Matrix4x4.Identity,
            };
            for (int m = 0; m < nMat; m++)
            {
                if (indices[m].Count == 0)
                    continue;
                part.Surfaces.Add(new ModelSurface
                {
                    Material = names[m],
                    Positions = positions[m].ToArray(),
                    Normals = normals[m].ToArray(),
                    Uvs = uvs[m].ToArray(),
                    Indices = indices[m].ToArray(),
                });
                vertices += positions[m].Count;
            }
            if (part.Surfaces.Count > 0)
                model.Parts.Add(part);
        }
        model.BoundsMin = min.X <= max.X ? min : Vector3.Zero;
        model.BoundsMax = min.X <= max.X ? max : Vector3.Zero;
        model.VertexCount = vertices;
        model.TriangleCount = triangles;
        model.NodeCount = Tiles.Count;
        return model;
    }

    /// <summary>The layers of a block the game counts: those its palette knows, eleven at most.</summary>
    public IReadOnlyList<RftLayer> LayersOf(RftBlock b) => Palette is { } p ? b.Layers.Where(l => p.Knows(l.Name)).Take(MaxLayers).ToList() : [];

    /// <summary>
    /// How much of each material lies on a vertex (FUN_1001ada20): every known layer weighs its byte / 255, what is left of 1 goes to the palette's first brush; each weight walks its brush tree.
    /// Inputs: 0 — height in metres, 1 — normal.y², 3, 4, 6, 7 — noise (<see cref="GroundNoise"/>), 8 — 0.5 (a constant in the exe); 2, a map only «Surf» of the seaside asks, is taken as 0.5, 5 is not set.
    /// </summary>
    public void Mix(RftBlock b, int r, int c, IReadOnlyList<RftLayer> known, Span<float> into)
    {
        into.Clear();
        if (Palette is not { Materials.Count: > 0 } p)
        {
            into[0] = 1;
            return;
        }
        var (_, ny, _) = b.Normal(r, c);
        int noise = (b.Y * RftFile.Quads + r) % GroundNoise.Size * GroundNoise.Size + (b.X * RftFile.Quads + c) % GroundNoise.Size;
        ReadOnlySpan<float> inputs =
        [
            b.VertexY(r, c) * 0.01f, ny * ny, 0.5f, GroundNoise.First[noise] / 255f, GroundNoise.Second[noise] / 255f, 0.5f, GroundNoise.First[noise] / 255f, GroundNoise.Third[noise] / 255f, 0.5f,
        ];
        int i = r * RftFile.Vertices + c;
        float left = 1f;
        foreach (var layer in known)
        {
            float w = layer.Weights[i] / 255f;
            left -= w;
            if (w > 0.001f)
                p.Spread(layer.Name, inputs, w, into);
        }
        if (left > 0.001f)
            p.Spread(p.Brushes.Count > 0 ? p.Brushes[0].Name : p.Materials[0].Name, inputs, left, into);
    }

    /// <summary>The material slot with the most weight at a vertex (<see cref="Mix"/>).</summary>
    private static int Dominant(ReadOnlySpan<float> weights)
    {
        int best = 0;
        for (int m = 1; m < weights.Length; m++)
            if (weights[m] > weights[best])
                best = m;
        return Math.Min(best, 255);
    }
}
