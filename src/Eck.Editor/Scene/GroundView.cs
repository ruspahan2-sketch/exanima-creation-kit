using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>
/// The ground of a level in the view (0.9.70): a model for each cell of the grid that shows it, and a sheet for each cell of water. A stroke of the brush makes anew only the tiles it touched.
/// </summary>
public sealed class GroundView
{
    private const int Tiles = Ground.Tiles;
    private readonly RenderWorld _world;
    private readonly RfcGridChunk _grid;
    private readonly string _name;
    private readonly GameData _game;
    private readonly Dictionary<(int X, int Z), RenderItem> _tiles = [], _plants = [], _pools = [];
    private readonly Dictionary<(int X, int Z), float[]> _heights = [];
    private LevelTerrain _terrain;
    private CpuModel? _water;

    /// <summary>A tile made: the ground, what grows on it, the heights of its vertices.</summary>
    private sealed record Tile(CpuModel Ground, CpuModel? Plants, float[] Heights);

    /// <summary>What the worker made before the view takes it.</summary>
    private Dictionary<(int, int), Tile> _made = [];

    private GroundView(GameData game, RenderWorld world, Ground ground, RfcGridChunk grid, FtbPalette? palette, GroundSet? set, string name)
    {
        (_game, _world, Ground, _grid, _name, Set) = (game, world, ground, grid, name, set);
        _terrain = LevelTerrain.Of(ground.File, palette, set?.Relief);
    }

    public Ground Ground { get; }
    public GroundSet? Set { get; private set; }
    public FtbPalette? Palette => _terrain.Palette;
    public int TileCount => _tiles.Count;
    public int Triangles => _tiles.Values.Sum(t => t.Model.Indices.Length / 3);
    public int PoolCount => _pools.Count;
    /// <summary>Cells with grass or bushes on them, and the triangles of those.</summary>
    public int PlantedCount => _plants.Count;
    public int PlantTriangles => _plants.Values.Sum(t => t.Model.Indices.Length / 3);

    /// <summary>Makes all the tiles of a level: work for a thread of its own; <see cref="Show"/> puts them into the view.</summary>
    public static GroundView Build(GameData game, RenderWorld world, Ground ground, RfcGridChunk grid, AssetPath near, GpuCaps caps)
    {
        var palette = LevelTerrain.LoadPalette(game, new AssetPath("Resource.rpk", near.Entry), ground.File.Palette);
        var view = new GroundView(game, world, ground, grid, palette, palette == null ? null : GroundSet.Of(game, palette, caps), near.ToString());
        var made = new ConcurrentDictionary<(int, int), Tile>();
        Parallel.ForEach(view.Shown().ToList(), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, t =>
        {
            if (view.Make(t.X, t.Z) is { } tile)
                made[t] = tile;
        });
        view._made = new Dictionary<(int, int), Tile>(made);
        return view;
    }

    public void Show()
    {
        foreach (var (at, tile) in _made)
            Put(at, tile);
        _made = [];
        _world.Touch();
    }

    /// <summary>The tiles whose cells show the ground.</summary>
    private IEnumerable<(int X, int Z)> Shown()
    {
        for (int z = 0; z < Ground.Height * Tiles; z++)
            for (int x = 0; x < Ground.Width * Tiles; x++)
            {
                if (Shows(x, z))
                    yield return (x, z);
            }
    }

    private bool Shows(int x, int z) => Ground.CellOf(_grid, x, z) is var (column, row) && Ground.IsGround(_grid, column, row);

    /// <summary>These tiles are made anew at once: a stroke has gone over them.</summary>
    public void Refresh(IEnumerable<(int X, int Z)> tiles)
    {
        var list = tiles.Distinct().ToList();
        var made = new Tile?[list.Count];
        Parallel.For(0, list.Count, i => made[i] = Shows(list[i].X, list[i].Z) ? Make(list[i].X, list[i].Z) : null);
        for (int i = 0; i < list.Count; i++)
            Put(list[i], made[i]);
    }

    /// <summary>Cells have become ground, or a floor again.</summary>
    public void GridChanged()
    {
        var shown = Shown().ToHashSet();
        var gone = _tiles.Keys.Where(t => !shown.Contains(t)).ToList();
        foreach (var t in gone)
            Put(t, null);
        // (the plants of a block grow of one random row that goes through all its cells: one more or less, and all the others are other ones)
        var blocks = shown.Where(t => !_tiles.ContainsKey(t)).Concat(gone).Select(t => (t.X / Tiles, t.Z / Tiles)).ToHashSet();
        Refresh(shown.Where(t => blocks.Contains((t.X / Tiles, t.Z / Tiles))).ToList());
        Pools();
        _world.Touch();
    }

    /// <summary>Another set of grass and stones over the same ground.</summary>
    public void Repaint(FtbPalette? palette, GroundSet? set)
    {
        _terrain = LevelTerrain.Of(Ground.File, palette, set?.Relief);
        Set = set;
        Refresh(_tiles.Keys.ToList());
    }

    private void Put((int X, int Z) at, Tile? tile)
    {
        Put(_tiles, at, tile?.Ground);
        Put(_plants, at, tile?.Plants);
        if (tile != null)
            _heights[at] = tile.Heights;
        else
            _heights.Remove(at);
    }

    /// <summary>The height of what is shown at a place, with the relief of its pictures; null — no ground is shown there.</summary>
    public float? HeightAt(float x, float z)
    {
        const int quads = RftFile.Quads, side = LevelTerrain.TileQuads;
        float gx = x / RftFile.Spacing + Ground.Width * quads * 0.5f, gz = z / RftFile.Spacing + Ground.Height * quads * 0.5f;
        if (!(gx >= 0 && gz >= 0) || !_heights.TryGetValue(((int)gx / side, (int)gz / side), out var h))
            return null;
        int qx = (int)gx, qz = (int)gz, i = qz % side * (side + 1) + qx % side;
        float fx = gx - qx, fz = gz - qz;
        return (h[i] * (1 - fx) + h[i + 1] * fx) * (1 - fz) + (h[i + side + 1] * (1 - fx) + h[i + side + 2] * fx) * fz;
    }

    /// <summary>
    /// Where a ray meets what the ground is or can be: the ground shown, elsewhere the floor of the cells (their height is 0); null — it goes over it all.
    /// </summary>
    public Vector3? Hit(Vector3 from, Vector3 along)
    {
        float top = 30;
        foreach (var t in _tiles.Values)
            top = MathF.Max(top, t.Model.BoundsMax.Y);
        float t0 = 0;
        if (from.Y > top)
        {
            if (along.Y >= -1e-4f)
                return null;
            t0 = (from.Y - top) / -along.Y;
        }
        const float step = 9, reach = 30_000;
        float Over(float t) => from + along * t is var p ? p.Y - (HeightAt(p.X, p.Z) ?? 0) : 0;
        if (Over(t0) < 0)
            return null;
        for (float t = t0 + step; t < t0 + reach; t += step)
        {
            if (Over(t) > 0)
                continue;
            float a = t - step, b = t;
            for (int i = 0; i < 8; i++)
                if (Over((a + b) / 2) > 0)
                    a = (a + b) / 2;
                else
                    b = (a + b) / 2;
            return from + along * b;
        }
        return null;
    }

    private void Put(Dictionary<(int X, int Z), RenderItem> items, (int X, int Z) at, CpuModel? model)
    {
        if (items.Remove(at, out var was))
        {
            _world.Retire(was.Model);
            int index = _world.Items.IndexOf(was);
            if (index >= 0 && model != null)
            {
                _world.Items[index] = items[at] = new RenderItem(model, Matrix4x4.Identity) { Layer = LevelView.Terrain, Visible = was.Visible };
                return;
            }
            if (index >= 0)
                _world.Items.RemoveAt(index);
        }
        if (model != null)
            _world.Items.Add(items[at] = new RenderItem(model, Matrix4x4.Identity) { Layer = LevelView.Terrain });
    }

    private Tile? Make(int x, int z)
    {
        var (column, row) = Ground.CellOf(_grid, x, z);
        var block = Ground.Block(x / Tiles, z / Tiles) ?? RftBlock.Flat(x / Tiles, z / Tiles);
        var tile = new TerrainTile(block, x % Tiles, z % Tiles, column, row);
        if (GroundMesh.Of(_terrain, tile) is not { } mesh)
            return null;
        CpuModel? leaves = null;
        if (Set is { Plants: { } plants, Shapes: { } shapes, Leaves: { } material } &&
            plants.MeshOf(plants.On(_terrain, block, tile.Tx, tile.Ty, (tx, tz) => Shows(block.X * Tiles + tx, block.Y * Tiles + tz)), shapes, _terrain, tile, mesh.Heights) is { } grown)
            leaves = Mesh($"ground|{_name}|{x},{z}|plants", $"plants {column},{row}", grown.Positions, grown.Normals, grown.Uvs, grown.Indices, material);
        return new Tile(Mesh($"ground|{_name}|{x},{z}", $"terrain {column},{row}", mesh.Positions, mesh.Normals, null, mesh.Indices, Plain, mesh), leaves, mesh.Heights);
    }

    private CpuModel Mesh(string key, string part, Vector3[] positions, Vector3[] normals, Vector2[]? uvs, int[] indices, CpuMaterial material, GroundMesh? ground = null)
    {
        var vertices = new float[positions.Length * CpuModel.Stride];
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int i = 0; i < positions.Length; i++)
        {
            var (p, n) = (positions[i], normals[i]);
            (min, max) = (Vector3.Min(min, p), Vector3.Max(max, p));
            p.CopyTo(vertices, i * CpuModel.Stride);
            n.CopyTo(vertices, i * CpuModel.Stride + 3);
            uvs?[i].CopyTo(vertices, i * CpuModel.Stride + 6);
        }
        return Sheet(key, part, vertices, Array.ConvertAll(indices, i => (uint)i), material, min, max, ground);
    }

    private static readonly CpuMaterial Plain = new() { Name = "земля" };

    private CpuModel Sheet(string key, string part, float[] vertices, uint[] indices, CpuMaterial material, Vector3 min, Vector3 max, GroundMesh? mesh = null, bool water = false) => new()
    {
        Key = key, Passing = true, Plants = material.Plant, IsWater = water, Path = new AssetPath("Resource.rpk", "terrain"), ObjectSpace = false, Vertices = vertices, Indices = indices, Materials = [material], BoundsMin = min, BoundsMax = max,
        // (things fall on the ground and are put on it; grass stops nothing)
        Triangles = mesh == null ? [] : null!, TrianglePart = mesh == null ? [] : null!, MakeTriangles = mesh == null ? null : () => Corners(vertices, indices), Markers = [], Ground = mesh != null ? Set : null, Shares = mesh != null && Set != null ? mesh.Shares : null, Kinds = mesh != null && Set != null ? mesh.Kinds : null,
        Parts =
        [
            new CpuPart
            {
                Name = part, Node = 0, Transform = Matrix4x4.Identity, BoundsMin = min, BoundsMax = max,
                Surfaces = [new CpuSurface { Material = material, FirstIndex = 0, IndexCount = indices.Length }],
            },
        ],
    };

    private static Vector3[] Corners(float[] vertices, uint[] indices) =>
        Array.ConvertAll(indices, i => new Vector3(vertices[i * CpuModel.Stride], vertices[i * CpuModel.Stride + 1], vertices[i * CpuModel.Stride + 2]));

    // ---------------------------------------------------------------- water

    private readonly WaterRims.Known _known = new();
    private bool _pouring, _again;
    private long _asked;

    /// <summary>The furniture of the level as it stands: where it cuts the surface there is foam. Null — nobody has told.</summary>
    public Func<List<(string Name, Matrix4x4 At)>>? Things { get; set; }
    /// <summary>The level is another one meanwhile: nothing is put into the view any more.</summary>
    public Func<bool>? Gone { get; set; }
    /// <summary>The water in the view has changed: it is to be drawn again.</summary>
    public Action? Changed { get; set; }
    /// <summary>The sheets, and what is seen on them, are those of the ground as it is now.</summary>
    public bool WaterStands => !_pouring;
    /// <summary>How long the map of the water took the last time, ms (the self-test).</summary>
    public double LastPour { get; private set; }

    /// <summary>The sheets of water follow the ground: what is seen on them is reckoned aside, and both change when it is ready.</summary>
    public void Pools()
    {
        if (_pouring)
        {
            _again = true;
            return;
        }
        if (Ground.Pools.Count == 0)
        {
            if (_pools.Count > 0 || _world.Water != null)
                Poured([], null);
            return;
        }
        _pouring = true;
        _asked = Stopwatch.GetTimestamp();
        var pools = Ground.Pools.ToDictionary(p => Ground.CellOf(_grid, p.Key.X, p.Key.Z), p => p.Value);
        var sheets = Ground.Pools.ToDictionary();
        // (the heights of a tile are never changed, another array takes their place)
        var heights = _heights.ToDictionary(h => Ground.CellOf(_grid, h.Key.X, h.Key.Z), h => h.Value);
        List<(string, Matrix4x4)>? things = null;
        try
        {
            things = Things?.Invoke();
        }
        catch (InvalidOperationException)
        {
        }
        Task.Run(() =>
        {
            List<Vector2>? rims = null;
            try
            {
                rims = things == null ? null : WaterRims.Of(_game, things, _grid, pools, _known);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or IndexOutOfRangeException or ArgumentException)
            {
                Log.Warn("ground", "Пена вокруг вещей в воде не посчитана: " + ex.Message);
            }
            return WaterMap.Of(_grid, pools, (c, r) => heights.GetValueOrDefault((c, r)), rims);
        }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _pouring = false;
            if (Gone?.Invoke() == true)
                return;
            LastPour = Stopwatch.GetElapsedTime(_asked).TotalMilliseconds;
            if (t.IsCompletedSuccessfully)
                Poured(sheets, t.Result);
            else
                Log.Error("ground", "Вода уровня не посчитана", t.Exception?.GetBaseException());
            if (_again)
            {
                _again = false;
                Pools();
            }
        }), TaskScheduler.Default);
    }

    private void Poured(Dictionary<(int X, int Z), Pool> pools, WaterMap? map)
    {
        foreach (var gone in _pools.Where(p => !pools.TryGetValue(p.Key, out var pool) || GroundWater.SheetOf(pool) != p.Value.World.Translation.Y).ToList())
        {
            _world.Items.Remove(gone.Value);
            _pools.Remove(gone.Key);
        }
        foreach (var (at, pool) in pools)
        {
            if (_pools.ContainsKey(at))
                continue;
            var (column, row) = Ground.CellOf(_grid, at.X, at.Z);
            var middle = _grid.CellCentre(column, row);
            _world.Items.Add(_pools[at] = new RenderItem(_water ??= Water(), Matrix4x4.CreateTranslation(middle.X, GroundWater.SheetOf(pool), middle.Y)) { Layer = LevelView.Terrain, CastShadows = false });
        }
        FarSea(pools);
        _world.Water = map;
        Changed?.Invoke();
    }

    private RenderItem? _far;
    /// <summary>So far the sea is drawn past the edge of the level, cm.</summary>
    private const float FarAway = 60_000;

    /// <summary>A sea that lies all along the rim goes on to the horizon, as it does in the game (<see cref="GroundWater.AtRim"/>): one sheet with a hole for the level.</summary>
    private void FarSea(Dictionary<(int X, int Z), Pool> pools)
    {
        var sea = GroundWater.AtRim(_grid, pools.ToDictionary(p => Ground.CellOf(_grid, p.Key.X, p.Key.Z), p => p.Value));
        if (_far != null && (sea is not { } now || GroundWater.SheetOf(now) != _far.World.Translation.Y))
        {
            _world.Items.Remove(_far);
            _far = null;
        }
        if (sea is not { } pool || _far != null)
            return;
        var (a, b) = (_grid.CellCentre(1, 1), _grid.CellCentre(_grid.Width - 2, _grid.Height - 2));
        float half = RfcGridChunk.CellSize / 2;
        var (lo, hi) = (new Vector2(a.X - half, a.Y - half), new Vector2(b.X + half, b.Y + half));
        var (min, max) = (lo - new Vector2(FarAway), hi + new Vector2(FarAway));
        var vertices = new List<float>();
        var faces = new List<uint>();
        foreach (var (x0, z0, x1, z1) in new[] { (min.X, min.Y, max.X, lo.Y), (min.X, hi.Y, max.X, max.Y), (min.X, lo.Y, lo.X, hi.Y), (hi.X, lo.Y, max.X, hi.Y) })
        {
            uint n = (uint)(vertices.Count / 8);
            foreach (var (x, z) in new[] { (x0, z0), (x1, z0), (x1, z1), (x0, z1) })
                vertices.AddRange([x, 0, z, 0, 1, 0, 0, 0]);
            faces.AddRange([n, n + 3, n + 2, n, n + 2, n + 1]);
        }
        var sheet = Sheet("ground|far sea", GroundWater.Still, [.. vertices], [.. faces], new CpuMaterial { Name = GroundWater.Still, Source = "вода комплекта" }, new Vector3(min.X, 0, min.Y), new Vector3(max.X, 0, max.Y), water: true);
        _world.Items.Add(_far = new RenderItem(sheet, Matrix4x4.CreateTranslation(0, GroundWater.SheetOf(pool), 0)) { Layer = LevelView.Terrain, CastShadows = false });
    }

    /// <summary>The sheet of a cell; what lies on it the renderer knows by the place.</summary>
    private CpuModel Water()
    {
        const float half = RfcGridChunk.CellSize / 2;
        var vertices = new List<float>();
        foreach (var (x, z) in new[] { (-half, -half), (half, -half), (half, half), (-half, half) })
            vertices.AddRange([x, 0, z, 0, 1, 0, 0, 0]);
        return Sheet("ground|water", GroundWater.Still, [.. vertices], [0, 3, 2, 0, 2, 1], new CpuMaterial { Name = GroundWater.Still, Source = "вода комплекта" }, new Vector3(-half, 0, -half), new Vector3(half, 0, half), water: true);
    }
}
