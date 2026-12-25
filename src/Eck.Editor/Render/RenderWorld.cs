using System.Numerics;
using Eck.Core.Levels;

namespace Eck.Editor.Render;

/// <summary>One drawn copy of a model (or of one part of it — a wall piece is one node of its set file).</summary>
public sealed class RenderItem
{
    private Matrix4x4 _world = Matrix4x4.Identity;
    private bool _boundsValid;
    private Vector3 _min, _max;

    public RenderItem(CpuModel model, Matrix4x4 world, int part = -1)
    {
        Model = model;
        Part = part;
        _world = world;
    }

    public CpuModel Model { get; }
    /// <summary>−1 — the whole model; otherwise the index of one part.</summary>
    public int Part { get; }
    /// <summary>Layer name for show/hide ("walls", "objects", "items", "character", …).</summary>
    public string Layer { get; init; } = "objects";
    public bool Visible { get; set; } = true;
    public bool CastShadows { get; set; } = true;
    /// <summary>Taken away from over the one who stands under it, as the game does with a roof: not drawn, not picked, its shadow stays.</summary>
    public bool Faded { get; set; }
    /// <summary>rgb — the dye of the item's dyed (cloth) materials, other materials ignore it; a — selection glow.</summary>
    public Vector4 Tint { get; set; } = new(1, 1, 1, 0);
    /// <summary>How strongly its materials shine by themselves: 1 — as stored; the wood and embers under a burning fire a little less (r4 §7.3).</summary>
    public float Glow { get; set; } = 1f;
    /// <summary>What the item shows (a scene object, a level record) — for picking.</summary>
    public object? Tag { get; set; }
    /// <summary>Material for the "+…" floor surfaces (the floor set's material, drawn with world UVs); null — own.</summary>
    public CpuMaterial? FloorOverride { get; init; }
    /// <summary>
    /// Material that replaces the model's own material of the same name (a character's skin painted for it, see
    /// <see cref="ModelLibrary.RequestSkin"/>); set when it is ready, null — own.
    /// </summary>
    public CpuMaterial? MaterialOverride { get; set; }

    /// <summary>
    /// Where the item stands inside the record it shows (a part of a weapon the game assembles); the record's
    /// matrix times this is <see cref="World"/>. Identity for a record shown by one model.
    /// </summary>
    public Matrix4x4 Local { get; set; } = Matrix4x4.Identity;

    public Matrix4x4 World
    {
        get => _world;
        set
        {
            _world = value;
            _boundsValid = false;
        }
    }

    public (Vector3 Min, Vector3 Max) WorldBounds
    {
        get
        {
            if (!_boundsValid)
            {
                var (lmin, lmax) = LocalBounds;
                (_min, _max) = Transform(lmin, lmax, _world);
                _ball = new Vector4((_min + _max) * 0.5f, Vector3.Distance(_min, _max) * 0.5f);
                _boundsValid = true;
            }
            return (_min, _max);
        }
    }

    private Vector4 _ball;

    /// <summary>The middle of <see cref="WorldBounds"/> and how far its corners are from there.</summary>
    public Vector4 Ball
    {
        get
        {
            if (!_boundsValid)
                _ = WorldBounds;
            return _ball;
        }
    }

    public (Vector3 Min, Vector3 Max) LocalBounds
    {
        get
        {
            if (Part < 0)
                return (Model.BoundsMin, Model.BoundsMax);
            var p = Model.Parts[Part];
            return Transform(p.BoundsMin, p.BoundsMax, p.Transform);
        }
    }

    public static (Vector3, Vector3) Transform(Vector3 min, Vector3 max, Matrix4x4 m)
    {
        var rmin = new Vector3(float.MaxValue);
        var rmax = new Vector3(float.MinValue);
        for (int i = 0; i < 8; i++)
        {
            var c = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
            var w = Vector3.Transform(c, m);
            rmin = Vector3.Min(rmin, w);
            rmax = Vector3.Max(rmax, w);
        }
        return (rmin, rmax);
    }
}

/// <summary>A point light: the game's "Omni Light" nodes, torch flames.</summary>
public sealed class RenderLight
{
    public Vector3 Position { get; set; }
    /// <summary>Linear colour; multiplied by <see cref="Intensity"/> (and by 2/π, as the game does).</summary>
    public Vector3 Color { get; set; } = new(1f, 0.62f, 0.32f);
    /// <summary>The game's intensity (light file float F(5); a torch 3.578).</summary>
    public float Intensity { get; set; } = 1.8f;
    /// <summary>The game's range: the light falls off as max(1 − 0.8·d/range, 0)⁴, to nothing at 1.25 × range.</summary>
    public float Range { get; set; } = 900f;
    /// <summary>Shadow softness: blur radius (1 + softness) × 0.005 (level lights 0.25, fires 2.0).</summary>
    public float Softness { get; set; } = 0.25f;
    /// <summary>How much of the light goes into the indirect light (the game's GI factor).</summary>
    public float GiFactor { get; set; } = 1f;
    /// <summary>The game's light shape (y, k, 1/(2^k − 1)), see <see cref="Eck.Core.Levels.LevelLight.Shape"/>; (1, 1, 1) = round.</summary>
    public Vector3 Shape { get; set; } = Vector3.One;
    public bool CastShadows { get; set; } = true;
    /// <summary>What stands in the light without a shadow: the item that shines, as the game leaves it out of its own light.</summary>
    public IReadOnlyCollection<RenderItem>? Clear { get; init; }
    /// <summary>Draw a flame at the light (torches).</summary>
    public bool Flame { get; set; }
    /// <summary>Where the flame burns: the model's "_Fire" node (the light itself sits a little above it).</summary>
    public Vector3? FlameAt { get; set; }
    /// <summary>The fire size of the "_Fire" node (sub-chunk 0x3DD0E002; a torch 0.2, braziers 0.25–0.5).</summary>
    public float FlameSize { get; set; } = 0.2f;
    public object? Tag { get; set; }
}

/// <summary>Everything a view draws: models, lights, helper lines.</summary>
public sealed class RenderWorld
{
    private readonly Dictionary<string, bool> _layers = new(StringComparer.OrdinalIgnoreCase);

    public List<RenderItem> Items { get; } = new();
    public List<RenderLight> Lights { get; } = new();
    /// <summary>Helper lines (selection boxes, room plan): pairs of points with a colour.</summary>
    public List<(Vector3 A, Vector3 B, Vector4 Color)> Lines { get; } = new();
    /// <summary>Lines of the editing tool under the pointer (the brush's cell or side), drawn over <see cref="Lines"/>; others leave them alone.</summary>
    public List<(Vector3 A, Vector3 B, Vector4 Color)> ToolLines { get; } = new();
    /// <summary>Where one can walk (the hatching of «Вид → Где можно ходить»), behind the models like <see cref="Lines"/>.</summary>
    public List<(Vector3 A, Vector3 B, Vector4 Color)> WalkLines { get; } = new();
    /// <summary>Lines drawn over everything (no depth test): marks that must be seen inside a model (its physics).</summary>
    public List<(Vector3 A, Vector3 B, Vector4 Color)> OverlayLines { get; } = new();
    /// <summary>The player of the running game (the runtime module's position), drawn over everything like <see cref="OverlayLines"/>.</summary>
    public List<(Vector3 A, Vector3 B, Vector4 Color)> LiveLines { get; } = new();
    /// <summary>
    /// The level's indirect light colour, as the game's "Ambient.xyz" = linear(ambient colour of chunk 0xEC00DC00)
    /// × 15; it multiplies the indirect light (<see cref="IndirectBase"/> and each light's share).
    /// </summary>
    public Vector3 Ambient { get; set; } = LevelEnvironment.Default.IndirectColor;
    /// <summary>
    /// Indirect light where no light reaches. The game takes it from its voxel light volume (not ported): this
    /// level is fitted by eye to game pictures of exanima01, so the dark parts of a level read as in the game.
    /// </summary>
    public Vector3 IndirectBase { get; set; } = DefaultIndirectBase;
    public static readonly Vector3 DefaultIndirectBase = new(0.0005f);
    /// <summary>Scales the scene's light (1 = as the game; an editor aid for close-up pictures).</summary>
    public float Exposure { get; set; } = 1.0f;
    /// <summary>Clear colour, linear: the game's dungeons clear to black (r4 §6.3).</summary>
    public Vector3 Background { get; set; } = Vector3.Zero;
    /// <summary>The game's bloom (on in play).</summary>
    public bool Bloom { get; set; } = true;
    /// <summary>The game's flame particle texture (Textures.rpk/fireprt02); without it flames are drawn as a plain glow.</summary>
    public CpuTexture? FlameTexture { get; set; }

    /// <summary>Takes the level's light environment (chunk 0xEC00DC00); null — the exanima01 values.</summary>
    public void SetEnvironment(LevelEnvironment? env)
    {
        env ??= LevelEnvironment.Default;
        Ambient = env.IndirectColor;
        // base light of the game's volume: 0.0395 in exanima levels; other levels scale the fitted level [assumption]
        float scale = env.BaseLight.X > 0 ? env.BaseLight.X / LevelEnvironment.Default.BaseLight.X : 1f;
        IndirectBase = DefaultIndirectBase * Math.Clamp(scale, 0.2f, 5f);
    }
    /// <summary>The sky over the level (0.9.69): the sun or the moon, the light from above, fog, rain; null — none, as in the levels of the story.</summary>
    public SkyLight? Sky { get; private set; }
    /// <summary>What it is made of: clouds, rain and wind for the picture of the sky and for the drops.</summary>
    public LevelSky? Weather { get; private set; }

    /// <summary>The fog is never nearer than so many metres: from high above the level would be hidden whole; 0 — as in the game.</summary>
    public float FogAtLeast { get; set; }

    /// <summary>It is looked at along the ground, or from anywhere else than the game's own camera stands: the haze, the sky and the sea are those of the views from behind and out of the eyes (<see cref="Core.Levels.OpenAir"/>).</summary>
    public bool OpenView { get; set; }

    /// <summary>What the water of the level is like at every place (0.9.72): its sheets are drawn by this; another one, when it has changed; null — there is none.</summary>
    public Core.Levels.WaterMap? Water { get; set; }

    /// <summary>How far the ground of the level goes from its middle, across and behind, cm; zero — it has none.</summary>
    public Vector2 Land { get; set; }

    /// <summary>Another sky, or none; both or neither.</summary>
    public void SetSky(LevelSky? weather, SkyLight? light)
    {
        // (the shadows of the lamps stay: only the sun has moved, and its map knows by the direction)
        (Weather, Sky) = light == null ? (null, null) : (weather, light);
    }

    /// <summary>
    /// Cut walls between the camera and the character, as the game does: the layer "walls" loses everything above
    /// <see cref="CutHeight"/> on the camera's side of the plane through <see cref="CutPoint"/> (null — no cut).
    /// </summary>
    public Vector3? CutPoint { get; set; }
    public float CutHeight { get; set; } = 60f;
    /// <summary>Changes whenever models, their places or lights change: shadow maps are redrawn then.</summary>
    public int Version { get; private set; }

    public void Touch() => Version++;

    private readonly List<CpuModel> _retired = [];

    /// <summary>A model leaves for good (a tile of the ground that was made anew): the renderer lets it go.</summary>
    public void Retire(CpuModel model)
    {
        lock (_retired)
            _retired.Add(model);
    }

    public IReadOnlyList<CpuModel> TakeRetired()
    {
        lock (_retired)
        {
            if (_retired.Count == 0)
                return [];
            var list = _retired.ToList();
            _retired.Clear();
            return list;
        }
    }

    public bool LayerVisible(string layer) => !_layers.TryGetValue(layer, out var v) || v;

    public void SetLayer(string layer, bool visible)
    {
        _layers[layer] = visible;
        Touch();
    }

    public void Clear()
    {
        // (a level's ground is of that level alone: the GPU lets it go with it)
        foreach (var item in Items)
            if (item.Model.Passing)
                Retire(item.Model);
        Items.Clear();
        Lights.Clear();
        Lines.Clear();
        ToolLines.Clear();
        WalkLines.Clear();
        OverlayLines.Clear();
        LiveLines.Clear();
        SetSky(null, null);
        Water = null;
        Touch();
    }

    public void AddBox(Vector3 min, Vector3 max, Vector4 color)
    {
        Vector3 C(int i) => new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        int[] edges = [0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7];
        for (int i = 0; i < edges.Length; i += 2)
            Lines.Add((C(edges[i]), C(edges[i + 1]), color));
    }

    /// <summary>The layer of the roofs: they melt away over whoever is under them (<see cref="FadeRoofs"/>).</summary>
    public const string Roofs = "roofs";

    /// <summary>
    /// As the game does it (FUN_100090710): a roof that a line from ten metres above a place down to it meets is not drawn. Null — all roofs are there.
    /// </summary>
    public void FadeRoofs(Vector3? under)
    {
        // (asked for every frame: the roofs are looked for when the level has changed)
        if (_roofsOf != (Version, Items.Count))
        {
            _roofs.Clear();
            _roofs.AddRange(Items.Where(i => i.Layer == Roofs));
            _roofsOf = (Version, Items.Count);
        }
        foreach (var item in _roofs)
            item.Faded = under is { } at && Covers(item, at);
    }

    private readonly List<RenderItem> _roofs = [];
    private (int Version, int Count) _roofsOf = (-1, -1);

    private static bool Covers(RenderItem item, Vector3 at)
    {
        const float high = 1000;
        var (min, max) = item.WorldBounds;
        if (at.X < min.X || at.X > max.X || at.Z < min.Z || at.Z > max.Z || at.Y > max.Y || at.Y + high < min.Y || !Matrix4x4.Invert(item.World, out var inv))
            return false;
        var from = Vector3.Transform(at + new Vector3(0, high, 0), inv);
        var down = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitY, inv));
        var (tris, parts) = (item.Model.Triangles, item.Model.TrianglePart);
        for (int t = 0; t + 2 < tris.Length; t += 3)
            if ((item.Part < 0 || parts[t / 3] == item.Part) && RayTriangle(from, down, tris[t], tris[t + 1], tris[t + 2], out float d) && d is > 0 and < high)
                return true;
        return false;
    }

    /// <summary>
    /// Closest hit of a ray with the visible items (CPU, against the models' triangles).
    /// </summary>
    public (RenderItem Item, float Distance, Vector3 Point)? Pick(Vector3 origin, Vector3 dir, Func<RenderItem, bool>? filter = null) =>
        PickTriangle(origin, dir, filter) is { } hit ? (hit.Item, hit.Distance, hit.Point) : null;

    /// <summary>Like <see cref="Pick"/>, plus the index of the hit triangle in <see cref="CpuModel.Triangles"/> (÷ 3).</summary>
    public (RenderItem Item, float Distance, Vector3 Point, int Triangle)? PickTriangle(Vector3 origin, Vector3 dir,
        Func<RenderItem, bool>? filter = null)
    {
        (RenderItem, float, Vector3, int)? best = null;
        float bestT = float.MaxValue;
        foreach (var item in Items)
        {
            if (!item.Visible || item.Faded || !LayerVisible(item.Layer) || (filter != null && !filter(item)))
                continue;
            var (bmin, bmax) = item.WorldBounds;
            if (!RayBox(origin, dir, bmin, bmax, out float tBox) || tBox > bestT)
                continue;
            if (!Matrix4x4.Invert(item.World, out var inv))
                continue;
            var lo = Vector3.Transform(origin, inv);
            var ld = Vector3.Normalize(Vector3.TransformNormal(dir, inv));
            var tris = item.Model.Triangles;
            var parts = item.Model.TrianglePart;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                if (item.Part >= 0 && parts[t / 3] != item.Part)
                    continue;
                if (!RayTriangle(lo, ld, tris[t], tris[t + 1], tris[t + 2], out float lt))
                    continue;
                var hit = Vector3.Transform(lo + ld * lt, item.World);
                float wt = Vector3.Dot(hit - origin, dir);
                if (wt > 0 && wt < bestT)
                {
                    bestT = wt;
                    best = (item, wt, hit, t / 3);
                }
            }
        }
        return best;
    }

    public static bool RayBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max, out float t)
    {
        float t0 = 0, t1 = float.MaxValue;
        for (int a = 0; a < 3; a++)
        {
            float oa = a == 0 ? o.X : a == 1 ? o.Y : o.Z;
            float da = a == 0 ? d.X : a == 1 ? d.Y : d.Z;
            float mn = a == 0 ? min.X : a == 1 ? min.Y : min.Z;
            float mx = a == 0 ? max.X : a == 1 ? max.Y : max.Z;
            if (MathF.Abs(da) < 1e-9f)
            {
                if (oa < mn || oa > mx)
                {
                    t = 0;
                    return false;
                }
                continue;
            }
            float inv = 1f / da;
            float ta = (mn - oa) * inv, tb = (mx - oa) * inv;
            if (ta > tb)
                (ta, tb) = (tb, ta);
            t0 = MathF.Max(t0, ta);
            t1 = MathF.Min(t1, tb);
            if (t0 > t1)
            {
                t = 0;
                return false;
            }
        }
        t = t0;
        return true;
    }

    /// <summary>Möller–Trumbore, both sides.</summary>
    public static bool RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-9f)
            return false;
        float inv = 1f / det;
        var s = o - a;
        // a small tolerance: a ray along a seam of a symmetric mesh must not slip between its two halves
        const float eps = 1e-4f;
        float u = Vector3.Dot(s, p) * inv;
        if (u < -eps || u > 1 + eps)
            return false;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(d, q) * inv;
        if (v < -eps || u + v > 1 + eps)
            return false;
        t = Vector3.Dot(e2, q) * inv;
        return t > 1e-4f;
    }
}
