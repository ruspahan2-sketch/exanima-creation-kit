using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>Puts game models, wall grids, lights and the character into a <see cref="RenderWorld"/>.</summary>
public sealed class WorldBuilder
{
    /// <summary>
    /// A torch's light as the game makes it from the model's "_Fire" node (size 0.2, FUN_1000f2a70; r4 §7.3):
    /// colour (1, 0.68, 0.43) sRGB, intensity 8·√0.2, range 1500·√0.2·1.25, softness 2, 5 units above the node.
    /// </summary>
    public static readonly Vector3 TorchColor = Srgb.ToLinear(new Vector3(1f, 0.68f, 0.43f));
    public const float TorchIntensity = 3.578f, TorchRange = 838.5f, TorchSoftness = 2f, TorchLift = 5f;
    /// <summary>The glow of what a fire burns on: 0.8 × 0.9 of the material's own (r4 §7.3), without the flicker.</summary>
    private const float FireGlow = 0.72f;
    /// <summary>The torch models' "_Fire" size (torcha01/02, r4 §7.3).</summary>
    public const float TorchFireSize = 0.2f;
    /// <summary>The small fires' particle texture (the exe's "_FirePrt02" / "FirePrt02.rfi").</summary>
    public const string FlameTextureName = "FirePrt02.rfi";

    private readonly RenderWorld _world;
    private readonly ModelLibrary _library;
    private int _pending;
    private bool _cancelled;

    public WorldBuilder(RenderWorld world, ModelLibrary library)
    {
        _world = world;
        _library = library;
    }

    /// <summary>Called on the UI thread whenever something new was added (the view redraws).</summary>
    public event Action? Changed;

    public int Pending => _cancelled ? 0 : _pending;

    /// <summary>
    /// Stops this builder (another scene was opened): what it still loads is dropped when it arrives, so it does not
    /// land in the new scene.
    /// </summary>
    public void Cancel() => _cancelled = true;

    public bool Cancelled => _cancelled;
    public int WallPieces { get; private set; }
    public List<string> Problems { get; } = new();

    /// <summary>
    /// An object of a level's database as the game shows it: a burning torch, its model of Objects.rpk, or a weapon the
    /// game assembles ("@…") — by its own seeds, pieces and materials (<see cref="Forge"/>). Returns false when there is
    /// nothing to show (logic, no recipe).
    /// </summary>
    public bool AddLevelObject(LevelObject o, Matrix4x4 world, string layer, bool castShadows = true)
    {
        if (o.Trigger != null)
            return false;
        if (o.ModelPath is { } path)
        {
            if (StartRoom.IsTorch(o.Model))
                AddTorch(path, world, tag: o);
            else
                AddObject(path, world, layer, tag: o, castShadows: castShadows, added: o.Category == LevelObjectKind.Apparel ? item => Dye(item, o) : null, poses: o.Instance.SubChunks,
                          fire: () => _library.Game is { } g ? ModelGlow.OperativeFire(Outfit.Operative(g, o.Instance.Ref, LevelTemplates)) : null);
            return true;
        }
        if (!o.BuiltFromParts || _library.Game is not { } game)
            return false;
        if (FactoryRecipe.Load(game, o.Model) == null)
        {
            Problems.Add($"{o.Model}: рецепт сборки не найден или пуст");
            return false;
        }
        uint reference = o.Instance.Ref;
        var templates = LevelTemplates;
        AddWeapon(o.Model!, () => Outfit.Weapon(game, reference, templates), reference, world, layer, o, castShadows);
        return true;
    }

    /// <summary>Weapons put together from their pieces so far.</summary>
    public int ForgedWeapons { get; private set; }

    /// <summary>
    /// A weapon the game assembles, as one model. <paramref name="part"/> gives its part 0x4000 (on a worker),
    /// <paramref name="reference"/> — its template: weapons the game picks at random look the same for the same one.
    /// </summary>
    private void AddWeapon(string model, Func<byte[]?> part, uint reference, Matrix4x4 world, string layer, object? tag, bool castShadows = true, Func<bool>? wanted = null)
    {
        if (_library.Game is not { } game)
            return;
        _pending++;
        _library.RunAsync(() => _library.Weapon(game, model, part(), ExampleSeed(reference)), (weapon, error) =>
        {
            _pending--;
            if (_cancelled || wanted?.Invoke() == false)
                return;
            if (weapon == null)
            {
                Problems.Add($"{model}: {error ?? "ни одной детали в Components.rpk"}");
                Changed?.Invoke();
                return;
            }
            _world.Items.Add(new RenderItem(weapon, world) { Layer = layer, Tag = tag, CastShadows = castShadows });
            ForgedWeapons++;
            _world.Touch();
            Changed?.Invoke();
        });
    }

    /// <summary>The seed a weapon without its own is shown by: one for a template, never 0.</summary>
    public static uint ExampleSeed(uint reference) => unchecked(reference * 0x9E3779B1u) | 1;

    /// <summary>The level's own templates (chunk 0xDBDB): what its clothes lying about are made of may be there.</summary>
    public byte[]? LevelTemplates { get; set; }

    /// <summary>Clothes lying in the level painted in their own materials and dyes so far.</summary>
    public int DyedObjects { get; private set; }

    /// <summary>
    /// A garment lying in the level gets the colours of its item, as the game paints it (FUN_100207b50 — the same
    /// programs as on a body); without them it was a grey shade map.
    /// </summary>
    private void Dye(RenderItem item, LevelObject o)
    {
        if (_library.Game is not { } game || item.Model.Materials.FirstOrDefault(m => m.Name.StartsWith('&')) is not { } cloth)
            return;
        uint reference = o.Instance.Ref;
        var templates = LevelTemplates;
        _pending++;
        _library.RunAsync(() => Outfit.Of(game, [reference], templates).FirstOrDefault() is { } garment ? _library.Garment(game, garment, cloth.Name) : null, (material, _) =>
        {
            _pending--;
            if (_cancelled || material == null)
                return;
            item.MaterialOverride = material;
            DyedObjects++;
            _world.Touch();
            Changed?.Invoke();
        });
    }

    /// <summary>
    /// A library object (Objlib/Objects/…): the matrix places the model's object space, like a level does. With the
    /// <paramref name="poses"/> of the level its moving parts stand where the level keeps them — a door shut, a sack on its rope —
    /// each an item of its own. What the model shines with — a lamp's bulb, a brazier's fire — is lit with it (0.9.57).
    /// </summary>
    /// <param name="fire">For an item of the level: the fire it burns with by its own record (its size, how high), null in it — it does not burn.</param>
    /// <param name="glows">False — the caller lights it (the torch).</param>
    public void AddObject(AssetPath path, Matrix4x4 world, string layer, object? tag = null, Action<RenderItem>? added = null,
        bool castShadows = true, Func<bool>? wanted = null, IReadOnlyList<RfcRawChunk>? poses = null, Func<(float Size, float Up)?>? fire = null, bool glows = true)
    {
        _pending++;
        _library.Request(path, (model, error) =>
        {
            _pending--;
            if (_cancelled || wanted?.Invoke() == false)
                return;
            if (model == null)
            {
                Problems.Add($"{path}: {error}");
                Changed?.Invoke();
                return;
            }
            var shown = Posed(model, poses, world);
            bool lamp = glows && model.Glow.Lamps.Count > 0;
            // a lamp with a handle burns with it up or nowhere, and is out with it down, as nearly all of the game's sewers begin (seen in the game)
            bool lit = lamp && LeverHandle.IsUp(model.Switch, world, poses ?? []) != false;
            if (lamp)
                shown = LampParts(model, shown, lit);
            int first = _world.Items.Count;
            foreach (var (part, local) in shown)
            {
                // a bulb does not stand in its own light
                bool bulb = lamp && part >= 0 && model.Glow.Lamps.Any(l => l.On == model.Parts[part].Node);
                var item = new RenderItem(model, local * world, part) { Layer = layer, Tag = tag, CastShadows = castShadows && !bulb, Local = local };
                _world.Items.Add(item);
                added?.Invoke(item);
            }
            if (glows && _world.Items.Count > first)
                Shine(model, world, poses, _world.Items.GetRange(first, _world.Items.Count - first), lit, fire?.Invoke(), fire != null);
            _world.Touch();
            Changed?.Invoke();
        });
    }

    /// <summary>The parts of a lamp: all but the glass of the other state («Light ON…», «Light OFF…»).</summary>
    private static List<(int Part, Matrix4x4 Local)> LampParts(CpuModel model, List<(int Part, Matrix4x4 Local)> shown, bool lit)
    {
        var all = shown is [(-1, var whole)] ? model.Parts.Select((_, k) => (k, whole)).ToList() : shown;
        return all.Where(p => !model.Parts[p.Item1].Name.StartsWith(lit ? "Light OFF" : "Light ON", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The lights of a model that shines by itself, each kept by the part it hangs on: they move and go with it.</summary>
    /// <param name="ofLevel">The model is an item of the level (its object base), not furniture of the walls.</param>
    private void Shine(CpuModel model, Matrix4x4 world, IReadOnlyList<RfcRawChunk>? poses, List<RenderItem> items, bool lit, (float Size, float Up)? own, bool ofLevel)
    {
        var glow = model.Glow;
        if (!glow.Any && own == null)
            return;
        var moves = poses is { Count: > 0 } ? NodePose.Moves(model.Nodes, NodePose.Read(poses), world) : null;
        Vector3 At(Vector3 p, int node) => Vector3.Transform(p, (moves != null && node < moves.Length ? moves[node] : Matrix4x4.Identity) * world);
        // the part a node belongs to: its own, or that of the nearest node above it that has one
        RenderItem Keeper(int node)
        {
            for (int guard = 0; node >= 0 && guard < 64; node = node < model.Nodes.Count ? model.Nodes[node].Parent : -1, guard++)
                if (model.PartOfNode(node) is >= 0 and var part && items.FirstOrDefault(i => i.Part == part) is { } item)
                    return item;
            return items[0];
        }
        // an item of the level stands in its own light without a shadow (seen in the game: lamps, campfires); furniture of the walls throws one
        var clear = ofLevel ? items.ToHashSet() : null;
        if (lit)
            foreach (var (l, node, _) in glow.Lamps)
                _world.Lights.Add(new RenderLight
                {
                    Clear = clear,
                    Position = At(l.Position, node), Color = l.Color, Intensity = l.Intensity, Range = l.HasRange ? l.Range : Math.Max(l.Range, 6000f), Softness = l.Softness,
                    GiFactor = l.InGi ? l.GiFactor : 0f, Shape = l.Shape, CastShadows = l.CastsShadows, Tag = Keeper(node),
                });
        foreach (var f in glow.Burning(own))
        {
            var at = At(f.At, f.Node);
            foreach (var i in items)
                i.Glow = FireGlow;
            _world.Lights.Add(new RenderLight
            {
                Clear = clear,
                Position = at + new Vector3(0, f.Lift, 0), Color = f.Color, Intensity = f.Intensity, Range = f.Range, Softness = TorchSoftness, CastShadows = true,
                Flame = true, FlameAt = at, FlameSize = f.Size, Tag = Keeper(f.Node),
            });
            _world.FlameTexture ??= _library.TextureByName(FlameTextureName);
        }
    }

    /// <summary>
    /// How a model is shown with the poses of its parts: the whole of it (part −1), or part by part when they stand apart from
    /// one another; the matrix is of the model's space.
    /// </summary>
    private static List<(int Part, Matrix4x4 Local)> Posed(CpuModel model, IReadOnlyList<RfcRawChunk>? poses, Matrix4x4 world)
    {
        if (poses is not { Count: > 0 } || NodePose.Moves(model.Nodes, NodePose.Read(poses), world) is not { } moves)
            return [(-1, Matrix4x4.Identity)];
        var parts = model.Parts.Select((p, k) => (k, p.Node >= 0 && p.Node < moves.Length ? moves[p.Node] : Matrix4x4.Identity)).ToList();
        // all as in the model, or the one part there is
        if (parts.Count == 0 || parts.All(p => NodePose.Same(p.Item2, Matrix4x4.Identity)))
            return [(-1, Matrix4x4.Identity)];
        return parts.All(p => NodePose.Same(p.Item2, parts[0].Item2)) ? [(-1, parts[0].Item2)] : parts;
    }

    /// <summary>A furniture record of a level: a model of the game's library or an own one of the project (0.9.48).</summary>
    public void AddFurniture(RfcPlacement p, string layer = "objects") =>
        AddObject(_library.Game?.FurniturePath(p.Name.Text) ?? new AssetPath(LevelScene.Library, p.Name.Text), p.LocalMatrix, layer, tag: p, poses: p.SubChunks);

    /// <summary>A model standing on <paramref name="feet"/> (its bottom centre there), turned by <paramref name="yaw"/> radians.</summary>
    public void AddStanding(AssetPath path, Vector3 feet, float yaw, string layer, object? tag = null, Action<RenderItem>? added = null)
    {
        _pending++;
        _library.Request(path, (model, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (model == null)
            {
                Problems.Add($"{path}: {error}");
                Changed?.Invoke();
                return;
            }
            var world = Matrix4x4.CreateTranslation(-model.Pivot) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(feet);
            var item = new RenderItem(model, world) { Layer = layer, Tag = tag };
            _world.Items.Add(item);
            _world.Touch();
            added?.Invoke(item);
            Changed?.Invoke();
        });
    }

    /// <summary>A lit torch: the model and a warm light with a flame glow at its "_Fire" point.</summary>
    public void AddTorch(AssetPath path, Matrix4x4 world, float intensity = TorchIntensity, float range = TorchRange, object? tag = null,
        string layer = "objects", Func<bool>? wanted = null)
    {
        AddObject(path, world, layer, tag, wanted: wanted, glows: false, added: item =>
        {
            // a torch does not shade its own flame (the game keeps the torch out of its own light's shadow)
            item.CastShadows = false;
            item.Glow = FireGlow;
            var fire = item.Model.Markers.TryGetValue("_Fire", out var f)
                ? f
                : new Vector3(item.Model.Center.X, item.Model.BoundsMax.Y, item.Model.Center.Z);
            var at = Vector3.Transform(fire, world);
            _world.Lights.Add(new RenderLight
            {
                Position = at + new Vector3(0, TorchLift, 0),
                Color = TorchColor,
                Intensity = intensity,
                Range = range,
                Softness = TorchSoftness,
                CastShadows = true,
                Flame = true,
                FlameAt = at,
                FlameSize = TorchFireSize,
                Tag = item,
            });
            // the game's flame particles (material _FirePrt02 of the exe, texture FirePrt02.rfi; r4 §7.3)
            _world.FlameTexture ??= _library.TextureByName(FlameTextureName);
            _world.Touch();
        });
    }

    /// <summary>
    /// Work on the game's files off the UI thread (reading a level, say), then <paramref name="done"/> on the UI thread
    /// with its result — unless the builder was cancelled meanwhile. Counts in <see cref="Pending"/>.
    /// </summary>
    public void Load<T>(string what, Func<GameData, T> work, Action<T> done) where T : class
    {
        if (_library.Game is not { } game)
        {
            Problems.Add($"{what}: игра не открыта");
            return;
        }
        _pending++;
        _library.RunAsync(() => work(game), (result, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (result == null)
            {
                Problems.Add($"{what}: {error}");
                Changed?.Invoke();
                return;
            }
            done(result);
            Changed?.Invoke();
        });
    }

    private int _gridGeneration;

    private LevelGridBuilder? _gridBuild;


    /// <summary>The set node a piece of the walls and floor comes from ("+WLF00."), as last built; "" when not known.</summary>

    public string NodeName(GridMesh m) => _gridBuild?.NodeName(m) ?? "";

    /// <summary>
    /// Walls and floors of a level grid (chunk 0x3DED), built the way the game does (see docs/RESEARCH.md §4.9).
    /// Ceilings are left out (the engine setting that turns them on is unknown), service nodes too.
    /// </summary>
    public void AddGrid(RfcGridChunk grid, string layer = "walls") => BuildGrid(grid, layer, replace: false);

    /// <summary>
    /// The grid built again after an edit (the walls and floor brush): the new pieces take the place of the old ones
    /// of the layer when they are ready, so the view has no gap meanwhile; a build still running for an older state
    /// is dropped.
    /// </summary>
    public void ReplaceGrid(RfcGridChunk grid, string layer = "walls") => BuildGrid(grid, layer, replace: true);

    private void BuildGrid(RfcGridChunk source, string layer, bool replace)
    {
        var game = _library.Game;
        if (game == null)
            return;
        // the builder runs off the UI thread: it reads a copy, the level's grid may change meanwhile
        var grid = new RfcGridChunk
        {
            Width = source.Width, Height = source.Height, Reserved = source.Reserved, Marker = source.Marker,
            Walls = (uint[])source.Walls.Clone(), Variants = (uint[])source.Variants.Clone(), Sets = (uint[])source.Sets.Clone(),
        };
        grid.WallSets.AddRange(source.WallSets);
        grid.FloorSets.AddRange(source.FloorSets);
        int generation = ++_gridGeneration;
        bool Stale() => _cancelled || generation != _gridGeneration;
        _pending++;
        _library.RunAsync(() =>
        {
            var cache = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
            RfcFile? Load(string name)
            {
                if (!cache.TryGetValue(name, out var f))
                {
                    try { f = game.ReadModel(new AssetPath("Resource.rpk", name + ".rfc")); }
                    catch (Exception ex)
                    {
                        Log.Warn("level", $"Набор {name}: {ex.Message}");
                        f = null;
                    }
                    cache[name] = f;
                }
                return f;
            }
            return new LevelGridBuilder(grid, Load).Build();
        }, (builder, error) =>
        {
            _pending--;
            if (Stale())
                return;
            if (builder == null)
            {
                Problems.Add("Стены и пол: " + error);
                Changed?.Invoke();
                return;
            }
            _gridBuild = builder;
            var pieces = builder.Meshes.Where(m => m.Kind != GridPieceKind.Ceiling && !m.Helper).ToList();
            var sets = pieces.Select(p => p.Set).Concat(pieces.Where(p => p.FloorSet != null).Select(p => p.FloorSet!))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var loaded = new Dictionary<string, CpuModel?>(StringComparer.OrdinalIgnoreCase);
            if (sets.Count == 0)
            {
                // nothing to load (every cell erased): the old pieces go; still tell the window, its loading count went down
                if (replace)
                    RemoveGridPieces(layer);
                Changed?.Invoke();
                return;
            }
            foreach (var set in sets)
            {
                _pending++;
                _library.Request(new AssetPath("Resource.rpk", set + ".rfc"), (model, err) =>
                {
                    _pending--;
                    if (Stale())
                        return;
                    loaded[set] = model;
                    if (model == null)
                        Problems.Add($"Набор {set}: {err}");
                    if (loaded.Count == sets.Count)
                    {
                        if (replace)
                            RemoveGridPieces(layer);
                        PlacePieces(pieces, loaded, layer);
                        GridBuilt?.Invoke();
                    }
                    Changed?.Invoke();
                }, fileSpace: true);
            }
        });
    }

    /// <summary>The pieces of the grid are in the view (after <see cref="AddGrid"/> or <see cref="ReplaceGrid"/>).</summary>
    public event Action? GridBuilt;

    /// <summary>The grid's pieces of a layer leave the view (they are replaced).</summary>
    private void RemoveGridPieces(string layer)
    {
        int removed = _world.Items.RemoveAll(i => i.Layer == layer && i.Tag is GridMesh);
        WallPieces = Math.Max(0, WallPieces - removed);
        _world.Touch();
    }

    /// <summary>The ground of the level in the view (0.9.70); null — it has none, or it is still being made.</summary>
    public GroundView? Ground { get; private set; }
    public int TerrainTiles => Ground?.TileCount ?? 0;
    public int TerrainTriangles => Ground?.Triangles ?? 0;

    /// <summary>
    /// The ground of a level: <paramref name="ground"/>, as the document has it, else the game's own file "&lt;level&gt;.rft". One item for each cell that shows it, so the view culls what the camera
    /// does not see. Not pickable. Nothing happens for a level without any.
    /// </summary>
    /// <param name="things">The furniture of the level as it stands when it is asked: round what stands in the water there is foam.</param>
    public void AddGround(AssetPath level, RfcGridChunk grid, Ground? ground, Func<List<(string Name, Matrix4x4 At)>> things)
    {
        var game = _library.Game;
        if (game == null)
            return;
        var caps = _library.Caps;
        _pending++;
        _library.RunAsync(() =>
        {
            ground ??= LevelGrounds.GameFile(game, level) is { } file ? Core.Levels.Ground.Of(file) : null;
            return ground == null ? null : GroundView.Build(game, _world, ground, grid, level, caps);
        }, (built, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (error != null)
                Problems.Add("Земля (.rft): " + error);
            if (built != null)
            {
                built.Things = things;
                built.Gone = () => _cancelled;
                built.Changed = () =>
                {
                    if (!_cancelled)
                        Changed?.Invoke();
                };
                built.Show();
                // (a cell may have become ground, or a floor, while it was being made)
                built.GridChanged();
            }
            Ground = built;
            _world.Land = built == null ? default : new Vector2(built.Ground.Width, built.Ground.Height) * (RftFile.BlockSize / 2);
            Changed?.Invoke();
        });
    }

    /// <summary>The layer of the meshes a level has of its own (its file's nodes, not placed models).</summary>
    public const string OwnMeshes = "meshes";

    /// <summary>
    /// The meshes a level has of its own (0.9.75): walls and scaffolds some levels of the game have in their file, the roofs of the kit's island. Those the game melts away over the player
    /// (0x60000000 in the flags of the node) go into the layer of the roofs. Not pickable by themselves: nothing in the document can be done to them.
    /// </summary>
    public void AddOwnMeshes(AssetPath level, RfcFile file)
    {
        var nodes = file.Nodes.ToList();
        if (_library.Game is not { } game || !nodes.Any(n => n.Mesh != null))
            return;
        var caps = _library.Caps;
        _pending++;
        _library.RunAsync(() => _library.OfFile(game, $"own meshes {level}", level, file, file, true, caps), (model, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (model == null)
                Problems.Add("Свои сетки уровня: " + error);
            else
                for (int i = 0; i < model.Parts.Count; i++)
                    if (model.Parts[i].Surfaces.Count > 0)
                    {
                        int node = model.Parts[i].Node;
                        bool roof = node >= 0 && node < nodes.Count && ((nodes[node].Flags2 & 0x70000000) == 0x60000000 || nodes[node].Name.Text.StartsWith("Roof", StringComparison.Ordinal));
                        _world.Items.Add(new RenderItem(model, Matrix4x4.Identity, i) { Layer = roof ? RenderWorld.Roofs : OwnMeshes });
                    }
            _world.Touch();
            Changed?.Invoke();
        });
    }

    /// <summary>The ground in the view takes another set of grass, stones and earth: its pictures are read first.</summary>
    public void RepaintGround(string palette)
    {
        if (_library.Game is not { } game || Ground is not { } ground)
            return;
        var caps = _library.Caps;
        _pending++;
        _library.RunAsync(() => LevelTerrain.LoadPalette(game, StoryStart.Level, palette) is { } read ? (Palette: read, Set: GroundSet.Of(game, read, caps)) : default, (made, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (made.Set == null)
                Problems.Add($"Набор земли {palette}: {error ?? "не прочитан"}");
            else if (palette.Equals(ground.Ground.File.Palette, StringComparison.OrdinalIgnoreCase))
                ground.Repaint(made.Palette, made.Set);
            _world.Touch();
            Changed?.Invoke();
        });
    }

    private void PlacePieces(List<GridMesh> pieces, Dictionary<string, CpuModel?> sets, string layer)
    {
        var floorMaterials = new Dictionary<string, CpuMaterial?>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in pieces)
        {
            if (sets.GetValueOrDefault(m.Set) is not { } model)
                continue;
            int part = model.PartOfNode(m.Node);
            if (part < 0)
                continue;
            CpuMaterial? floor = null;
            if (m.FloorMaterial != null && m.FloorSet != null)
            {
                var key = m.FloorSet + "|" + m.FloorMaterial;
                if (!floorMaterials.TryGetValue(key, out floor))
                {
                    floor = sets.GetValueOrDefault(m.FloorSet)?.Materials
                        .FirstOrDefault(x => x.Name.Equals(m.FloorMaterial, StringComparison.OrdinalIgnoreCase));
                    floorMaterials[key] = floor;
                }
            }
            // the shader applies the part's own transform first: undo it, then place the node's mesh where the grid says
            Matrix4x4.Invert(model.Parts[part].Transform, out var inv);
            _world.Items.Add(new RenderItem(model, inv * m.World, part) { Layer = layer, Tag = m, FloorOverride = floor });
            WallPieces++;
        }
        _world.Touch();
    }

    /// <summary>Clothing pieces put on the character so far.</summary>
    public int ClothingPieces { get; private set; }

    /// <summary>The human body: its parts are the bones (humanbase.rfc), its skin the continuous humanmorph.rfc.</summary>
    public static readonly AssetPath HumanBody = new("Resource.rpk", "humanbase.rfc");

    /// <summary>What a body is made of, read on a worker before its models are asked for.</summary>
    private sealed record BodyPlan(CharacterLook Look, RaceInfo? Race, AssetPath Body, AssetPath? Skin, BodySkeleton Skeleton,
        Dictionary<int, Matrix4x4>? Lying, AssetPath? Hair, IReadOnlyList<(Apparel Item, RfcFile Model)> Worn, DressedBody Dressed,
        IReadOnlyList<HeldItem> Held);

    private int _lyingBodies;

    /// <summary>
    /// A creature (or the player) as the game draws it (0.9.12):
    /// <list type="bullet">
    /// <item>the body of its race (races.rdb: humanbase, skelbase, ogrebase …): its 18 parts are the bones; humans and
    /// ancients draw the continuous skin <c>&lt;race&gt;morph.rfc</c> over them, other races their parts;</item>
    /// <item>standing — the game's own stance (humanoid.rsq: the race's motion set and those of the way it holds its
    /// things, slot Idle, key 0); lying — the bones the level record keeps (sub-chunks EB00 / E100);</item>
    /// <item>a human's skin painted as the game paints it (colour from the record's tone and shade, rot by its
    /// decomposition — <see cref="ModelLibrary.RequestSkin"/>).</item>
    /// </list>
    /// <paramref name="look"/> is called on a worker (it may read a level); null — the kit's plain human.
    /// Without the game's motions the body keeps the file's A-pose. <paramref name="worn"/> — what it wears, in the order
    /// of the record, called on a worker (0.9.46): put together as the game does (<see cref="Wardrobe"/>) — inner things
    /// cut by the outer, the body under them not drawn, hair short or none under a hat.
    /// <paramref name="held"/> — what is in its hands, at the game's grips (<see cref="HeldItem"/>).
    /// <paramref name="wanted"/> is asked when the body is ready: false — it is not put (a newer one was asked for).
    /// </summary>
    public void AddCharacter(Vector3 feet, float yaw, object? tag, Func<GameData, IReadOnlyList<Apparel>>? worn = null,
        Action<RenderItem>? added = null, string layer = "character", Func<GameData, CharacterLook?>? look = null,
        RfcCreature? lying = null, Func<bool>? wanted = null, Func<GameData, IReadOnlyList<HeldItem>>? held = null)
    {
        var game = _library.Game;
        if (game == null)
        {
            Problems.Add("Персонаж: игра не открыта");
            return;
        }
        _pending++;
        _library.RunAsync(() =>
        {
            var races = RaceTable.Load(game);
            var l = look?.Invoke(game) ?? CharacterLook.Plain;
            var race = races.GetValueOrDefault(l.RaceId);
            var body = race != null && game.FindEntry(race.BodyPath) != null ? race.BodyPath : HumanBody;
            if (body == HumanBody)
                race ??= races.GetValueOrDefault(1);
            var morph = body with { Entry = body.Entry.Replace("base.rfc", "morph.rfc", StringComparison.OrdinalIgnoreCase) };
            AssetPath? skin = morph != body && game.FindEntry(morph) != null ? morph : null;
            var skeleton = Bodies.Skeleton(game, body);
            var bones = lying?.PoseBones(skeleton.Order);
            // a pose needs every bone of the body (a part without its bone would stay where the file has it)
            if (bones != null && !skeleton.Rest.Keys.All(bones.ContainsKey))
                bones = null;
            var things = new List<(Apparel, RfcFile)>();
            if (race?.WearsThings == true)
                foreach (var item in worn?.Invoke(game) ?? [])
                    if (Bodies.GarmentFile(game, item) is { } file)
                        things.Add((item, file));
            return new BodyPlan(l, race, body, skin, skeleton, bones, race?.HasHair == true ? l.Hair.Model(game) : null, things, Wardrobe.Dress(things),
                race?.HoldsThings == false ? [] : held?.Invoke(game) ?? []);
        }, (plan, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (plan == null)
            {
                Problems.Add($"Персонаж: {error}");
                Changed?.Invoke();
                return;
            }
            _pending++;
            _library.Request(plan.Body, (bodyModel, bodyError) =>
            {
                _pending--;
                if (_cancelled)
                    return;
                if (bodyModel == null)
                {
                    Problems.Add($"Тело {plan.Body.Entry}: {bodyError}");
                    Changed?.Invoke();
                    return;
                }
                if (plan.Skin is not { } skinPath)
                {
                    PoseCharacter(game, plan, bodyModel, null, feet, yaw, tag, added, layer, wanted);
                    return;
                }
                _pending++;
                _library.Request(skinPath, (skinModel, skinError) =>
                {
                    _pending--;
                    if (_cancelled)
                        return;
                    if (skinModel == null)
                    {
                        Problems.Add($"Кожа {skinPath.Entry}: {skinError}");
                        Changed?.Invoke();
                        return;
                    }
                    PoseCharacter(game, plan, bodyModel, skinModel, feet, yaw, tag, added, layer, wanted);
                }, fileSpace: true, materialsFrom: plan.Body);
            }, fileSpace: true);
        });
    }

    /// <summary>A body ready for the view: posed, less what its clothes cover, and the clothes bent with it.</summary>
    private sealed record ReadyBody(PosedBody Posed, CpuModel Shown, CpuModel? Clothes);

    private int _dressed;

    private void PoseCharacter(GameData game, BodyPlan plan, CpuModel bodyModel, CpuModel? skinModel, Vector3 feet, float yaw,
        object? tag, Action<RenderItem>? added, string layer, Func<bool>? wanted)
    {
        var shown = skinModel ?? bodyModel;
        int lyingNumber = plan.Lying != null ? ++_lyingBodies : 0;
        int number = plan.Worn.Count > 0 ? ++_dressed : 0;
        _pending++;
        _library.RunAsync(() =>
        {
            var bound = Bodies.Binding(game, shown, plan.Skeleton, plan.Body);
            var skeleton = plan.Skeleton;
            MorphField? shift = null;
            PosedBody posed;
            // a human's own build: fat, muscles, height, age, a woman's body — the skin's morphs by the record (0.9.45)
            if (skinModel != null && plan.Skin is { } skinPath && plan.Look.Build != BodyBuild.Plain && Bodies.Morphs(game, skinPath) is { } morphs)
            {
                var weights = plan.Look.Build.Weights();
                skeleton = plan.Skeleton.With(morphs, weights);
                var own = Bodies.Shaped(game, skinModel, morphs, weights, plan.Look.Build.Key);
                ShapedBodies++;
                if (plan.Worn.Count > 0)
                    shift = new MorphField(morphs, weights);
                posed = plan.Lying is { } lying
                    ? Bodies.Pose(own, "lying" + lyingNumber, skeleton, lying, bound.Binding)
                    : Bodies.StandingOwn(game, own, skeleton, Bodies.MotionSet(plan.Race), HeldItem.StyleOf(plan.Held), bound.Binding);
            }
            else if (plan.Lying is { } bones)
            {
                posed = Bodies.Pose(shown, "lying" + lyingNumber, plan.Skeleton, bones, bound.Binding);
            }
            else
            {
                posed = Bodies.Standing(game, shown, plan.Skeleton, Bodies.MotionSet(plan.Race), HeldItem.StyleOf(plan.Held), bound.Binding)
                        ?? new PosedBody(shown, plan.Skeleton.Rest);
            }
            if (plan.Worn.Count == 0)
                return new ReadyBody(posed, posed.Model, null);
            var clothes = Bodies.Clothes(_library, game, plan.Worn, plan.Dressed, plan.Skeleton, skeleton, posed.Bones, Bodies.Weights(game, plan.Body), shift, number.ToString());
            return new ReadyBody(posed, Bodies.Without(posed.Model, bound.TriangleParts, plan.Dressed.HiddenParts, number.ToString()), clothes);
        }, (ready, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (ready == null)
            {
                Problems.Add($"Поза тела {plan.Body.Entry}: {error}");
                Changed?.Invoke();
                return;
            }
            // the character was changed again while this body was being made: a newer one is on its way
            if (wanted?.Invoke() == false)
            {
                Changed?.Invoke();
                return;
            }
            var (posed, model, clothes) = ready;
            // a lying body's bones are in the level's space already; a standing one stands on its lowest point
            var place = plan.Lying != null
                ? Matrix4x4.Identity
                : Matrix4x4.CreateTranslation(-posed.Model.Pivot) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(feet);
            var items = new List<RenderItem>();
            for (int i = 0; i < model.Parts.Count; i++)
            {
                if (model.Parts[i].Surfaces.Count == 0)
                    continue;
                // posed parts carry no transform of their own: the place in the room is all
                var item = new RenderItem(model, place, i) { Layer = layer, Tag = tag };
                _world.Items.Add(item);
                items.Add(item);
            }
            _world.Touch();
            var boneWorld = posed.Bones.ToDictionary(kv => kv.Key, kv => kv.Value * place);
            if (clothes != null)
            {
                _world.Items.Add(new RenderItem(clothes, place) { Layer = layer, Tag = tag });
                ClothingPieces += plan.Dressed.Pieces.Count;
                DressedBodies++;
                foreach (var m in clothes.Materials.Where(m => m.Name.StartsWith('&') && m.Albedo?.Paint == null))
                    Problems.Add($"Одежда: материал {m.Name} не собран, показан серым");
                _world.Touch();
            }
            PutHair(plan, boneWorld, tag, layer, wanted);
            PutInHands(plan, boneWorld, tag, layer, wanted);
            if (skinModel != null && plan.Race?.HasPaintedSkin == true && SkinMaterial(model) is { } skin)
                PaintSkin(skin, plan, items);
            if (items.Count > 0)
                added?.Invoke(items[0]);
            Changed?.Invoke();
        });
    }

    /// <summary>Bodies shown in what they wear so far.</summary>
    public int DressedBodies { get; private set; }

    /// <summary>Bodies drawn with a build of their own so far.</summary>
    public int ShapedBodies { get; private set; }

    /// <summary>Skins painted for the characters so far (materials put over the file's).</summary>
    public int PaintedSkins { get; private set; }

    /// <summary>The human skin's material: the one with the game's skin texture (humandifm), else the largest drawn one.</summary>
    public static CpuMaterial? SkinMaterial(CpuModel model) =>
        model.Materials.FirstOrDefault(m => !m.Hidden && m.TextureName?.Contains("humandif", StringComparison.OrdinalIgnoreCase) == true)
        ?? model.Parts.SelectMany(p => p.Surfaces).Where(s => !s.Material.Hidden).OrderByDescending(s => s.IndexCount).FirstOrDefault()?.Material;

    private void PaintSkin(CpuMaterial skin, BodyPlan plan, List<RenderItem> items)
    {
        var look = plan.Look;
        _pending++;
        var beard = look.BeardFor(plan.Race) is > 0 and var number ? (number, look.Hair.BeardColour) : ((int, Vector3)?)null;
        _library.RequestSkin(skin, look.SkinColour, look.DecompFor(plan.Race), look.UvOffset, look.FemaleFor(plan.Race), (painted, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (painted == null)
            {
                Problems.Add($"Кожа персонажа не раскрашена: {error}");
                Changed?.Invoke();
                return;
            }
            foreach (var item in items)
                item.MaterialOverride = painted;
            PaintedSkins++;
            _world.Touch();
            Changed?.Invoke();
        }, beard, plan.Race?.Body ?? "human");
    }

    /// <summary>Things put into hands so far.</summary>
    public int HeldThings { get; private set; }

    /// <summary>Weapons, shields and burning torches in the character's hands, held as the game holds them.</summary>
    private void PutInHands(BodyPlan plan, IReadOnlyDictionary<int, Matrix4x4> bones, object? tag, string layer, Func<bool>? wanted)
    {
        foreach (var item in plan.Held)
        {
            var (bone, grip) = item.On(plan.Skeleton, plan.Look.RaceId, HeldItem.SizeOf(plan.Look.Build, plan.Race?.Size ?? 1f));
            if (!bones.TryGetValue(bone, out var hand))
                continue;
            var model = new AssetPath(LevelObjects.Library, item.Model);
            if (item.BuiltFromParts)
                AddWeapon(item.Model, () => item.Weapon, item.Reference, grip * hand, layer, tag, wanted: wanted);
            else if (item.Kind == HeldKind.Torch)
                AddTorch(model, grip * hand, tag: tag, layer: layer, wanted: wanted);
            else
                AddObject(model, grip * hand, layer, tag, wanted: wanted, glows: false);
            HeldThings++;
        }
    }

    /// <summary>Heads of hair put on so far.</summary>
    public int Haircuts { get; private set; }

    /// <summary>
    /// The character's hair as the game puts it on (FUN_1000ebae0): the model of its style in the head's own frame, in
    /// its colours. The model's second mesh («?…») is for wearing a hat; some hats leave none at all.
    /// </summary>
    private void PutHair(BodyPlan plan, IReadOnlyDictionary<int, Matrix4x4> bones, object? tag, string layer, Func<bool>? wanted)
    {
        if (plan.Hair is not { } path || plan.Dressed.Hair == HairUnderHat.None || !bones.TryGetValue(HairLook.HeadBone, out var head))
            return;
        _pending++;
        _library.Request(path, (model, error) =>
        {
            _pending--;
            if (_cancelled)
                return;
            if (model?.Materials.FirstOrDefault(m => m.Hair) is not { } own)
            {
                Problems.Add($"Причёска {path.Entry}: {error ?? "в модели нет волос"}");
                Changed?.Invoke();
                return;
            }
            _pending++;
            _library.RequestHair(own, plan.Look.Hair, plan.Look.DecompFor(plan.Race), (material, colourError) =>
            {
                _pending--;
                if (_cancelled || wanted?.Invoke() == false)
                    return;
                if (material == null)
                    Problems.Add($"Цвет волос: {colourError}");
                for (int i = 0; i < model.Parts.Count; i++)
                {
                    var part = model.Parts[i];
                    if (part.Surfaces.Count == 0 || HairLook.UnderHelmet(part.Name) != (plan.Dressed.Hair == HairUnderHat.Short) || !Matrix4x4.Invert(part.Transform, out var inv))
                        continue;
                    _world.Items.Add(new RenderItem(model, inv * head, i) { Layer = layer, Tag = tag, CastShadows = false, MaterialOverride = material });
                }
                Haircuts++;
                _world.Touch();
                Changed?.Invoke();
            });
        }, fileSpace: true);
    }

    /// <summary>The level's light environment (chunk 0xEC00DC00) for the indirect light; null — exanima01's.</summary>
    public void SetEnvironment(RfcFile? level)
    {
        _world.SetEnvironment(level == null ? null : LevelEnvironment.Read(level));
        _world.Touch();
    }

    /// <summary>The game's own lights of a level file ("Omni Light" nodes, 0x3D06).</summary>
    public int AddLevelLights(RfcFile level)
    {
        int n = 0;
        var nodes = level.Nodes.ToList();
        foreach (var node in nodes)
        {
            if (AddLevelLight(node, nodes) != null)
                n++;
        }
        _world.Touch();
        return n;
    }

    /// <summary>The light of one node of a level (tagged with the node); null when it is not a light.</summary>
    public RenderLight? AddLevelLight(RfcNode node, IReadOnlyList<RfcNode> nodes)
    {
        if (node.ChunkType != RfcChunkTypes.NodeLight)
            return null;
        var light = new RenderLight { Tag = node };
        if (!SyncLevelLight(light, node, nodes))
            return null;
        _world.Lights.Add(light);
        _world.Touch();
        return light;
    }

    /// <summary>A light of the view takes what its node says now (place, colour, intensity, range); false — not a light.</summary>
    public static bool SyncLevelLight(RenderLight to, RfcNode node, IReadOnlyList<RfcNode> nodes)
    {
        if (LevelLight.TryRead(node, nodes) is not { } light)
            return false;
        to.Position = light.Position;
        to.Color = light.Color;
        to.Intensity = light.Intensity;
        // a light without the range flag has no falloff in the game: far enough to light a room evenly
        to.Range = light.HasRange ? light.Range : Math.Max(light.Range, 6000f);
        to.Softness = light.Softness;
        to.GiFactor = light.InGi ? light.GiFactor : 0f;
        to.Shape = light.Shape;
        to.CastShadows = light.CastsShadows;
        return true;
    }

    /// <summary>Scene transform of the kit's scene format (position, Euler degrees, scale) as a matrix.</summary>
    public static Matrix4x4 Pose(Vector3 position, Vector3 rotationDegrees, Vector3? scale = null) =>
        SceneTransform.Compose(position, rotationDegrees, scale ?? Vector3.One);
}
