using System.Collections.Concurrent;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Formats.Flb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;

namespace Eck.Editor.Render;

/// <summary>What the GPU can take as is; textures in other formats are decoded to RGBA on the CPU.</summary>
public sealed record GpuCaps(bool S3tc, bool Rgtc)
{
    public static readonly GpuCaps None = new(false, false);
}

/// <summary>A texture ready for upload: compressed levels (GL compressed format) or RGBA8 levels.</summary>
public sealed class CpuTexture
{
    public const uint GlDxt1 = 0x83F1, GlDxt5 = 0x83F3, GlRgtc1 = 0x8DBB, GlRgtc2 = 0x8DBD;

    public required string Key { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>0 — RGBA8, otherwise a GL compressed internal format.</summary>
    public required uint CompressedFormat { get; init; }
    public required List<(int Width, int Height, byte[] Data)> Levels { get; init; }
    public required bool HasAlpha { get; init; }
    /// <summary>Only level 0 is stored: the GPU builds the mipmaps.</summary>
    public bool GenerateMipmaps { get; init; }
    public RfiPixelFormat SourceFormat { get; init; }
    /// <summary>One channel on the GPU (RGTC1): sampled through a red→grey swizzle.</summary>
    public bool Grey { get; init; }
    /// <summary>One of the pictures of a garment or a weapon the renderer paints itself (0.9.46): no pixels here.</summary>
    public GarmentPaint? Paint { get; init; }

    /// <summary>
    /// Rows bottom-up as stored (the meshes' UVs expect that). <paramref name="maxSize"/> &gt; 0 starts at the first
    /// stored mip level that fits in it (thumbnails need no more).
    /// </summary>
    public static CpuTexture From(string key, RfiTexture t, GpuCaps caps, int maxSize = 0)
    {
        bool alpha = RfiFormats.HasAlpha(t.Format);
        int first = 0;
        if (maxSize > 0)
        {
            while (first + 1 < t.MipCount && Math.Max(t.Width >> first, t.Height >> first) > maxSize)
                first++;
        }
        var (_, _, baseW, baseH) = t.Level(first);
        uint fmt = t.Format switch
        {
            RfiPixelFormat.Bc1 when caps.S3tc => GlDxt1,
            RfiPixelFormat.Bc3 when caps.S3tc => GlDxt5,
            RfiPixelFormat.Bc4 when caps.Rgtc => GlRgtc1,
            RfiPixelFormat.Bc5 when caps.Rgtc => GlRgtc2,
            _ => 0,
        };
        // a compressed picture starting at a smaller level must still be whole 4×4 blocks (Direct3D under ANGLE)
        if (fmt != 0 && first > 0 && (baseW % 4 != 0 || baseH % 4 != 0))
            fmt = 0;
        var levels = new List<(int, int, byte[])>();
        if (fmt != 0)
        {
            for (int i = first; i < t.MipCount; i++)
            {
                var (off, size, w, h) = t.Level(i);
                levels.Add((w, h, t.Data.AsSpan(off, size).ToArray()));
            }
            return new CpuTexture { Key = key, Width = baseW, Height = baseH, CompressedFormat = fmt, Levels = levels, HasAlpha = alpha, SourceFormat = t.Format, Grey = fmt == GlRgtc1 };
        }
        levels.Add((baseW, baseH, t.DecodeRgba(first)));
        return new CpuTexture { Key = key, Width = baseW, Height = baseH, CompressedFormat = 0, Levels = levels, HasAlpha = alpha, GenerateMipmaps = true, SourceFormat = t.Format };
    }

    public long Bytes => Levels.Sum(l => (long)l.Data.Length);
}

/// <summary>How a material is drawn. Textures are null when the material has none or they failed to load.</summary>
public sealed class CpuMaterial
{
    public required string Name { get; init; }
    public CpuTexture? Albedo { get; init; }
    public CpuTexture? Normal { get; init; }
    public CpuTexture? Specular { get; init; }
    /// <summary>The material's diffuse colour (sRGB, header +0x10): the game multiplies the colour texture by it.</summary>
    public Vector4 Color { get; init; } = Vector4.One;
    /// <summary>× on the linear diffuse colour (type 0 materials: 1.5, as the game's loader does).</summary>
    public float DiffuseScale { get; init; } = 1f;
    /// <summary>F0 of the GGX specular: linear(specular colour) × level (dungeon stone ≈ 0.047).</summary>
    public Vector3 F0 { get; init; } = new(0.04f);
    /// <summary>Gloss: roughness = 1 − gloss × (map or 1). Gloss 1 without a map — no direct highlight, as in the game.</summary>
    public float Gloss { get; init; } = 0.3f;
    /// <summary><see cref="Specular"/> is a gloss map (r) rather than the type-1 specular map (r mask, g gloss, b metal).</summary>
    public bool GlossMap { get; init; }
    /// <summary>The height map (layer H, one channel): parallax and the relief's self-shadow, as the game's q6 walls.</summary>
    public CpuTexture? Height { get; init; }
    /// <summary>The game's MatDsp: round(50 × the height layer's scale) × 3e-5.</summary>
    public float HeightScale { get; init; }
    /// <summary>Material option 0x100000: every light is shaded by the relief (4 height samples towards it).</summary>
    public bool ReliefShadow { get; init; }
    /// <summary>The game's DspSdw.x (step towards the light, texture units) and DspSdw.z (lift of the own height).</summary>
    public float ReliefStep { get; init; }
    public float ReliefLift { get; init; }

    /// <summary>The diffuse colour as the shader takes it: linear, scaled; alpha as stored.</summary>
    public Vector4 LinearColor => new(Srgb.ToLinear(new Vector3(Color.X, Color.Y, Color.Z)) * DiffuseScale, Color.W);
    /// <summary>
    /// The albedo texture is only an opacity mask: dark masks (diffuse colour 0) darken as in the game
    /// (alpha = mask²), others (cobwebs) are drawn as see-through grey [the editor's stand-in].
    /// </summary>
    public bool OpacityOnly { get; init; }
    /// <summary>Cut-out by alpha (leaves, bars with holes): the material's blend word has 0x4000.</summary>
    public bool AlphaTest { get; init; }
    /// <summary>Grass and bushes of the ground (0.9.70): lit as the ground they stand on, their gloss comes of their colour (the game's shadegrs_f).</summary>
    public bool Plant { get; init; }
    /// <summary>The game blends this material with these glBlendFunc factors (null — opaque or cut out).</summary>
    public (int Src, int Dst)? Blend { get; init; }
    /// <summary>Drawn after the opaque surfaces, blended, without writing depth.</summary>
    public bool Transparent => OpacityOnly || Blend != null;
    /// <summary>Service geometry ("_null", shadow helpers): not drawn.</summary>
    public bool Hidden { get; init; }
    /// <summary>Floor surfaces "+…" of grid pieces: UVs come from the world position (u = x/600, v = −z/600).</summary>
    public bool WorldUv { get; init; }
    /// <summary>
    /// Clothing material "&amp;…": its colour texture (Apparel …d, BC4) is a grey shade map that the game colours
    /// with the item's dye (from the item database, not read yet). Drawn as shade × 2 × the item's tint.
    /// </summary>
    public bool Dyed { get; init; }
    /// <summary>
    /// The share of the diffuse colour that light goes through (linear; 0.9.50): skin, wax, marble — the game's skin model
    /// (shadesss_f). Zero — an ordinary surface.
    /// </summary>
    public Vector3 Subsurface { get; init; }
    /// <summary>The level of the normal map that light sees (the game's MatEmi.w).</summary>
    public float SubsurfaceLevel { get; init; } = 1f;
    /// <summary>What the surface shines with by itself (linear; 0.9.57), multiplied by <see cref="Emissive"/>: bulbs, embers, crystals.</summary>
    public Vector3 EmissiveColor { get; init; }
    public CpuTexture? Emissive { get; init; }
    /// <summary>No light falls on it: all it shows is its own glow (the glass of lamps, crystals).</summary>
    public bool Unlit { get; init; }
    /// <summary>Hair (shading type 3, 0.9.45): the game's own light for it — highlights across the strands and a rim.</summary>
    public bool Hair { get; init; }
    /// <summary>Hair: alpha = (texture − 1 + this) / this, see <see cref="HairLook.Thickness"/>.</summary>
    public float Thickness { get; init; } = 1f;
    /// <summary>All its pictures.</summary>
    public IEnumerable<CpuTexture> Maps => new[] { Albedo, Normal, Specular, Height, Emissive }.OfType<CpuTexture>();
    /// <summary>What it has pictures of, for the panels: «цвет, рельеф, блеск, свечение»; empty — none.</summary>
    public string MapNames => string.Join(", ", new[] { Albedo != null ? "цвет" : null, Normal != null ? "рельеф" : null, Specular != null ? "блеск" : null,
        Emissive != null ? "свечение" : null }.OfType<string>());
    /// <summary>Text for the inspector: where the texture came from.</summary>
    public string Source { get; init; } = "";
    public string? TextureName { get; init; }
    public bool Guessed { get; init; }

    /// <summary>The same material with other colour (and optionally normal and gloss) textures.</summary>
    public CpuMaterial WithTextures(CpuTexture albedo, CpuTexture? normal, CpuTexture? specular, string source) => new()
    {
        Name = Name, Albedo = albedo, Normal = normal ?? Normal, Specular = specular ?? Specular, Color = Color,
        DiffuseScale = DiffuseScale, F0 = F0, Gloss = Gloss, GlossMap = GlossMap, Height = Height, HeightScale = HeightScale,
        ReliefShadow = ReliefShadow, ReliefStep = ReliefStep, ReliefLift = ReliefLift, OpacityOnly = OpacityOnly,
        AlphaTest = AlphaTest, Blend = Blend, Hidden = Hidden, WorldUv = WorldUv, Dyed = Dyed, Hair = Hair, Thickness = Thickness,
        Subsurface = Subsurface, SubsurfaceLevel = SubsurfaceLevel, EmissiveColor = EmissiveColor, Emissive = Emissive, Unlit = Unlit,
        Source = source, TextureName = albedo.Key, Guessed = Guessed,
    };

    /// <summary>The hair material of a model in one character's colours, as the game makes its «_HumanHair» (FUN_1000eaba0).</summary>
    public CpuMaterial Coloured(HairLook hair, float decay, CpuTexture? albedo, CpuTexture? normal, CpuTexture? gloss)
    {
        var (diffuse, specular) = hair.Colours(decay);
        return new CpuMaterial
        {
            Name = Name, Albedo = albedo ?? Albedo, Normal = normal ?? Normal, Specular = gloss ?? Specular, GlossMap = gloss != null || GlossMap,
            Color = new Vector4(diffuse, 1f), F0 = Vector3.Clamp(Srgb.ToLinear(Vector3.Min(specular, new Vector3(1.3f))), Vector3.Zero, new Vector3(2f)),
            Gloss = HairLook.Gloss(decay), Blend = Blend ?? RfcMaterial.BlendFactorsOf(0x203), Hair = true, Thickness = HairLook.Thickness(decay),
            Source = FormattableString.Invariant($"волосы как в игре: цвет {diffuse.X:F2}/{diffuse.Y:F2}/{diffuse.Z:F2}") + (hair.Curly ? ", вьющиеся" : ""),
            TextureName = (albedo ?? Albedo)?.Key,
        };
    }
}

/// <summary>One drawable surface of a part: a range of the model's index buffer with one material.</summary>
public sealed class CpuSurface
{
    public required CpuMaterial Material { get; init; }
    public required int FirstIndex { get; init; }
    public required int IndexCount { get; init; }
}

/// <summary>A node of the file with a mesh: its transform inside the model and its surfaces.</summary>
public sealed class CpuPart
{
    public required string Name { get; init; }
    public required int Node { get; init; }
    /// <summary>Parent node (file order, 0-based), −1 for a root.</summary>
    public int ParentNode { get; init; } = -1;
    /// <summary>The top node of this part's branch (file order, 0-based): clothing files keep one cut per branch.</summary>
    public int RootNode { get; init; } = -1;
    public required Matrix4x4 Transform { get; init; }
    public required List<CpuSurface> Surfaces { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
}

/// <summary>
/// A model prepared on the CPU (vertices interleaved: position, normal, uv = 8 floats). Shared by every view and
/// every object that uses it; each view uploads it to its own GPU context once.
/// </summary>
public sealed class CpuModel
{
    public const int Stride = 8;

    public required string Key { get; init; }
    public required AssetPath Path { get; init; }
    public ModelData? Data { get; init; }
    public required bool ObjectSpace { get; init; }
    public required float[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    /// <summary>A tile of the ground (0.9.70): the materials of its palette, and the shares of four of them in every vertex.</summary>
    public GroundSet? Ground { get; init; }
    public Vector4[]? Shares { get; init; }
    public uint[]? Kinds { get; init; }
    /// <summary>A sheet of water (0.9.72): what is seen on it is told by <see cref="RenderWorld.Water"/>.</summary>
    public bool IsWater { get; init; }
    /// <summary>Made for the open level and of no use after it (the ground, its grass): the renderer does not keep it.</summary>
    public bool Passing { get; init; }
    /// <summary>The grass and the bushes of a cell of the ground: they thin out with the distance.</summary>
    public bool Plants { get; init; }
    public required List<CpuPart> Parts { get; init; }
    public required List<CpuMaterial> Materials { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    /// <summary>Model-space triangles, 3 points each, for picking (parts already transformed).</summary>
    public required Vector3[] Triangles { get => _triangles ??= MakeTriangles?.Invoke() ?? []; init => _triangles = value; }
    /// <summary>For <see cref="Triangles"/>: which part each triangle belongs to.</summary>
    public required int[] TrianglePart { get => _trianglePart ??= new int[Triangles.Length / 3]; init => _trianglePart = value; }
    /// <summary>Of a tile of the ground: its triangles are made when something is put on it or falls there (a large level has millions of them).</summary>
    public Func<Vector3[]>? MakeTriangles { get; init; }
    private Vector3[]? _triangles;
    private int[]? _trianglePart;
    private Dictionary<int, Coarse.Slot>? _coarse;

    /// <summary>Its simpler copies, of the whole (−1) or of a part (<see cref="Coarse.Of"/>).</summary>
    public Coarse.Slot CoarseSlot(int part)
    {
        lock (this)
        {
            _coarse ??= [];
            if (!_coarse.TryGetValue(part, out var slot))
                _coarse[part] = slot = new Coarse.Slot();
            return slot;
        }
    }
    /// <summary>Named empty nodes in model space (the torch's "_Fire").</summary>
    public required Dictionary<string, Vector3> Markers { get; init; }
    /// <summary>All nodes of the file, with and without meshes: a level's poses go by their names (<see cref="NodePose"/>).</summary>
    public IReadOnlyList<ModelNode> Nodes { get; init; } = [];
    /// <summary>The lamps and the fires the model has in it (0.9.57).</summary>
    public ModelGlow Glow { get; init; } = ModelGlow.None;
    /// <summary>The handle of a lamp with a switch: up — it is off.</summary>
    public (DoorLeaf Handle, float Up, float Down)? Switch { get; init; }

    public Vector3 Size => BoundsMax - BoundsMin;
    public Vector3 Center => (BoundsMin + BoundsMax) * 0.5f;
    /// <summary>Bottom centre: where a model stands.</summary>
    public Vector3 Pivot => new(Center.X, BoundsMin.Y, Center.Z);

    public int PartOfNode(int node) => Parts.FindIndex(p => p.Node == node);

    /// <summary>Material of a picking triangle (<see cref="Triangles"/> ÷ 3): they follow the visible surfaces in order.</summary>
    public CpuMaterial? MaterialOfTriangle(int triangle)
    {
        int seen = 0;
        foreach (var part in Parts)
        {
            foreach (var s in part.Surfaces)
            {
                if (s.Material.Hidden)
                    continue;
                int n = s.IndexCount / 3;
                if (triangle < seen + n)
                    return s.Material;
                seen += n;
            }
        }
        return null;
    }
}

/// <summary>
/// Loads models and textures from the game on worker threads (two at a time, so a hard disk is not thrashed)
/// and hands them to the UI thread. Textures are shared between models.
/// </summary>
public sealed class ModelLibrary
{
    private readonly Dictionary<string, CpuModel> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Action<CpuModel?, string?>>> _waiters = new(StringComparer.OrdinalIgnoreCase);
    // Lazy: two models loading at once that share a texture decode it once and share one copy (one GPU upload)
    private readonly ConcurrentDictionary<string, Lazy<CpuTexture?>> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _io = new(2);
    // painted skins by look (key → material); waiting requests per key; oldest first for the limit
    private readonly Dictionary<string, CpuMaterial> _skins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Action<CpuMaterial?, string?>>> _skinWaiters = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _skinOrder = new();
    /// <summary>How many painted skins are kept (each 512 × 512 RGBA, 1 MB).</summary>
    public const int MaxSkins = 96;
    /// <summary>Side of a painted skin texture.</summary>
    public const int SkinSize = 512;
    public int CachedSkins => _skins.Count;
    /// <summary>Keys of the ready models, the one used last at the end (see <see cref="Trim"/>).</summary>
    private readonly LinkedList<string> _order = new();
    private int _generation;

    public GameData? Game { get; private set; }
    public GpuCaps Caps { get; set; } = new(true, true);
    public int Pending => _waiters.Count;
    /// <summary>Largest side of the textures it prepares, 0 — as stored (thumbnails take a small mip level).</summary>
    public int MaxTextureSize { get; init; }
    public int CachedModels => _models.Count;
    public int CachedTextures => _textures.Count;
    /// <summary>Where finished work is handed over (the UI thread).</summary>
    public Action<Action> Post { get; set; } = a => a();

    public event Action? GameChanged;

    public void SetGame(GameData? game)
    {
        Game = game;
        _generation++;
        _models.Clear();
        _order.Clear();
        _failed.Clear();
        _textures.Clear();
        _skins.Clear();
        _skinOrder.Clear();
        _garments.Clear();
        _weapons.Clear();
        _components.Clear();
        _clothPrograms = null;
        foreach (var list in _skinWaiters.Values)
            foreach (var w in list)
                w(null, "Игра сменилась");
        _skinWaiters.Clear();
        foreach (var list in _waiters.Values)
            foreach (var w in list)
                w(null, "Игра сменилась");
        _waiters.Clear();
        GameChanged?.Invoke();
    }

    public CpuModel? TryGet(AssetPath path, bool fileSpace = false, AssetPath? materialsFrom = null) =>
        _models.GetValueOrDefault(Key(path, fileSpace, materialsFrom));

    /// <summary>An own model of the project that changed is another model: its key has the number of the change.</summary>
    private string Key(AssetPath path, bool fileSpace, AssetPath? materialsFrom = null) =>
        (fileSpace ? path + "|file" : path.ToString()) + (Game?.OwnStamp(path) is > 0 and var stamp ? "|" + stamp : "") + (materialsFrom is { } m ? "|mat:" + m : "");

    /// <summary>
    /// Calls <paramref name="done"/> on the UI thread with the model or an error text. Library objects come in
    /// their object space; <paramref name="fileSpace"/> keeps the file's own coordinates (wall sets, levels).
    /// <paramref name="materialsFrom"/> — another model whose materials of the same names are used (the body's
    /// skin names only the engine's stand-in "missing.dds": the game paints it at run time from humanbase's skin).
    /// </summary>
    public void Request(AssetPath path, Action<CpuModel?, string?> done, bool fileSpace = false, AssetPath? materialsFrom = null)
    {
        if (path.Inner == null && path.Package.Equals(LevelObjects.Library, StringComparison.OrdinalIgnoreCase) && Game is { } data)
            path = data.ItemModelPath(path.Entry);
        var key = Key(path, fileSpace, materialsFrom);
        if (_models.TryGetValue(key, out var m))
        {
            Touch(key);
            done(m, null);
            return;
        }
        if (_failed.TryGetValue(key, out var err))
        {
            done(null, err);
            return;
        }
        if (_waiters.TryGetValue(key, out var list))
        {
            list.Add(done);
            return;
        }
        _waiters[key] = new List<Action<CpuModel?, string?>> { done };
        var game = Game;
        int gen = _generation;
        if (game == null)
        {
            Finish(key, null, "Игра не открыта");
            return;
        }
        var caps = Caps;
        Task.Run(async () =>
        {
            CpuModel? model = null;
            string? error = null;
            await _io.WaitAsync();
            try
            {
                model = Prepare(game, path, fileSpace, key, caps, materialsFrom);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("view", $"Модель {path} не загружена: {ex.Message}");
            }
            finally
            {
                _io.Release();
            }
            Post(() =>
            {
                if (gen == _generation)
                    Finish(key, model, error ?? (model == null ? "Неизвестная ошибка" : null));
            });
        });
    }

    /// <summary>Runs work on a worker thread and delivers the result on the UI thread.</summary>
    public void RunAsync<T>(Func<T> work, Action<T?, string?> done)
    {
        int gen = _generation;
        Task.Run(async () =>
        {
            T? result = default;
            string? error = null;
            await _io.WaitAsync();
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Warn("view", ex.Message);
            }
            finally
            {
                _io.Release();
            }
            Post(() =>
            {
                if (gen == _generation)
                    done(result, error);
            });
        });
    }

    /// <summary>
    /// The skin material <paramref name="skin"/> repainted for one character as the game paints it (colour SknCol,
    /// decomposition Decomp and its offset, male or female textures — <see cref="SkinPainter"/>); calls
    /// <paramref name="done"/> on the UI thread. Same looks share one material.
    /// </summary>
    /// <param name="beard">The beard's number (1…6) and colour (<see cref="HairLook.BeardColour"/>); null — none.</param>
    /// <param name="body">Whose skin (<see cref="RaceInfo.Body"/>): humans' or ancients' pictures.</param>
    public void RequestSkin(CpuMaterial skin, Vector3 colour, float decomp, Vector2 uvOffset, bool female, Action<CpuMaterial?, string?> done,
        (int Number, Vector3 Colour)? beard = null, string body = "human")
    {
        body = body.ToLowerInvariant();
        var key = FormattableString.Invariant($"skin|{body}|{skin.Name}|{(female ? "f" : "m")}|{colour.X:F4},{colour.Y:F4},{colour.Z:F4}|{decomp:F3}|{uvOffset.X:F4},{uvOffset.Y:F4}");
        if (beard is { } wears)
            key += FormattableString.Invariant($"|{wears.Number}:{wears.Colour.X:F3},{wears.Colour.Y:F3},{wears.Colour.Z:F3}");
        if (_skins.TryGetValue(key, out var ready))
        {
            _skinOrder.Remove(key);
            _skinOrder.AddLast(key);
            done(ready, null);
            return;
        }
        if (_skinWaiters.TryGetValue(key, out var waiting))
        {
            waiting.Add(done);
            return;
        }
        _skinWaiters[key] = [done];
        var game = Game;
        var caps = Caps;
        RunAsync(() =>
        {
            if (game == null)
                throw new InvalidOperationException("Игра не открыта");
            var src = SkinSources.Load(game, female, SkinSize, rot: decomp > 0, body);
            var rgba = SkinPainter.Paint(src, colour, decomp, uvOffset, SkinSize, SkinSize);
            if (beard is { } b)
                SkinPainter.Beard(rgba, SkinSize, SkinSize, BeardPaint.Load(game, b.Number, b.Colour));
            var albedo = new CpuTexture
            {
                Key = key, Width = SkinSize, Height = SkinSize, CompressedFormat = 0,
                Levels = [(SkinSize, SkinSize, rgba)], HasAlpha = false, GenerateMipmaps = true,
            };
            // the female and the ancients' relief and gloss (the game's race keeps its own set, FUN_1000ec3e0)
            CpuTexture? normal = null, spec = null;
            if (female || body != "human")
            {
                normal = Texture(game, new AssetPath("Resource.rpk", body + (female ? "nrmf0.rfi" : "nrmm0.rfi")), caps);
                spec = Texture(game, new AssetPath("Resource.rpk", body + (female ? "spcf.rfi" : "spcm.rfi")), caps);
            }
            return skin.WithTextures(albedo, normal, spec,
                FormattableString.Invariant($"кожа, раскрашенная как в игре: цвет {colour.X:F2}/{colour.Y:F2}/{colour.Z:F2}") +
                (decomp > 0 ? FormattableString.Invariant($", разложение {decomp:F2}") : "") + (female ? ", женская" : "") +
                (beard is { } w ? $", борода {w.Number}" : ""));
        }, (material, error) =>
        {
            if (material != null)
            {
                _skins[key] = material;
                _skinOrder.AddLast(key);
                while (_skinOrder.Count > MaxSkins && _skinOrder.First is { } oldest)
                {
                    _skinOrder.RemoveFirst();
                    _skins.Remove(oldest.Value);
                }
            }
            if (_skinWaiters.Remove(key, out var list))
            {
                foreach (var w in list)
                {
                    try { w(material, error); }
                    catch (Exception ex) { Log.Error("view", "Ошибка обработчика кожи", ex); }
                }
            }
        });
    }

    /// <summary>
    /// The hair material <paramref name="own"/> of a hair model in one character's colours (<see cref="CpuMaterial.Coloured"/>),
    /// straight or curly; its pictures are read on a worker. Calls <paramref name="done"/> on the UI thread.
    /// </summary>
    public void RequestHair(CpuMaterial own, HairLook hair, float decay, Action<CpuMaterial?, string?> done)
    {
        var (colour, normal, gloss) = HairLook.Textures(hair.Curly);
        RunAsync(() => own.Coloured(hair, decay, TextureByName(colour), TextureByName(normal), TextureByName(gloss)), done);
    }

    private readonly ConcurrentDictionary<string, Lazy<CpuMaterial?>> _garments = new(StringComparer.Ordinal);
    private Lazy<ShaderLibrary?>? _clothPrograms;

    /// <summary>
    /// The material of a garment's surface as the game makes it (0.9.46): the garment's masks, dyes, wear and dirt with
    /// the game's programs — painted by the renderer (<see cref="GarmentPaint"/>). <paramref name="material"/> is the
    /// name in the model («&amp;shirt___ba1»: its first ten letters name the pictures of Apparel.rpk). Garments that look the
    /// same share one material. Null — a picture or a program is missing. Call it on a worker.
    /// </summary>
    public CpuMaterial? Garment(GameData game, Apparel item, string material)
    {
        if (!material.StartsWith('&') || material.Length < 11)
            return null;
        var stem = material.Substring(1, 10);
        var key = $"{stem}|{item.Quality},{item.Wear},{item.Dirt},{item.Seed}|{string.Join(";", item.Layers.Select(l => $"{l.Mask},{l.Material},{l.Colour},{l.Weight}"))}";
        return _garments.GetOrAdd(key, _ => new Lazy<CpuMaterial?>(() => MakeGarment(game, item, stem, material, key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private CpuMaterial? MakeGarment(GameData game, Apparel item, string stem, string material, string key)
    {
        CpuTexture? Own(string what) => PictureOf(game, Apparel.Pictures, stem + what);
        if (Programs(game) is not { } programs || Own("d") is not { } shade)
            return null;
        var layers = new List<PaintLayer>();
        foreach (var l in item.Layers)
        {
            // the game stops at the first layer it has no mask or material for
            if (Own("m" + l.Mask) is not { } mask || Layer(programs, l.Material, mask, new Vector4(Dyes.Colour(l.Colour), l.Weight)) is not { } layer)
                break;
            layers.Add(layer);
        }
        if (layers.Count == 0)
            return null;
        var (at, wearAt) = item.Offsets;
        return new GarmentPaint
        {
            Key = key, Sheets = [new PaintSheet(shade, Own("n"), layers)], Damage = item.Damage, Dirt = item.DirtAmount, Quality = item.QualityAmount,
            MaterialOffset = at, DamageOffset = wearAt,
        }.WithPictures().Material(material,
            "материал вещи, как в игре: " + string.Join(", ", item.Layers.Take(layers.Count).Select(l => $"{ProcMaterials.All[l.Material].Name} (краска {l.Colour})")),
            $"{Apparel.Pictures}/{stem}d");
    }

    /// <summary>The game's programs of materials (textures.flb), read once; null — they do not read.</summary>
    private ShaderLibrary? Programs(GameData game) => LazyInitializer.EnsureInitialized(ref _clothPrograms, () => new Lazy<ShaderLibrary?>(() =>
    {
        try
        {
            return ShaderLibrary.Load(game, ShaderLibrary.Textures);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or EckFormatException)
        {
            Log.Warn("view", $"Программы материалов (textures.flb) не прочитаны: {ex.Message}");
            return null;
        }
    })).Value;

    private CpuTexture? PictureOf(GameData game, string package, string entry) =>
        game.FindEntry(new AssetPath(package, entry)) is null ? null : Texture(game, new AssetPath(package, entry), Caps);

    /// <summary>A layer of one of the game's materials through a mask; null — there is no such material or a picture of it is missing.</summary>
    private PaintLayer? Layer(ShaderLibrary programs, int material, CpuTexture mask, Vector4 dye)
    {
        PaintPass? Pass(string program, string[] pictures, int from)
        {
            if (programs[program] is not { } template || ShaderLibrary.Expand(template, _ => false) is not { } source)
                return null;
            var bound = new List<(int, CpuTexture)>();
            for (int i = 0; i < pictures.Length; i++)
            {
                if (TextureByName(pictures[i] + ".rfi") is not { } picture)
                    return null;
                bound.Add((from + i, picture));
            }
            return new PaintPass(program, source, bound);
        }
        if (!ProcMaterials.All.TryGetValue(material, out var m) || Pass(m.ColourProgram, m.ColourPictures, 2) is not { } colour ||
            Pass(m.NormalProgram, m.NormalPictures, 3) is not { } normals || Pass(m.GlossProgram, m.GlossPictures, 2) is not { } gloss)
            return null;
        var tile = colour.Pictures[0].Picture;
        return new PaintLayer(mask, dye, new Vector2(tile.Width, tile.Height), colour, normals, gloss);
    }

    private readonly ConcurrentDictionary<string, Lazy<CpuModel?>> _weapons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<RfcFile?>> _components = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A weapon the game assembles ("@…") as the game makes it (0.9.46): its pieces put together in one model, painted in
    /// its own steel, wood and leather with its wear and dirt (<see cref="Forge"/>). <paramref name="part"/> — the item's
    /// part 0x4000, <paramref name="example"/> — the seed for a weapon the game picks at random. Weapons that look the same
    /// share one model. Null — no recipe or none of its pieces. Call it on a worker.
    /// </summary>
    public CpuModel? Weapon(GameData game, string model, byte[]? part, uint example)
    {
        if (FactoryRecipe.Load(game, model) is not { } recipe)
            return null;
        var look = Forge.Look(recipe, part, example);
        var key = $"{model}|{look.Key}";
        return _weapons.GetOrAdd(key, _ => new Lazy<CpuModel?>(() => MakeWeapon(game, model, recipe, look, key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private CpuModel? MakeWeapon(GameData game, string model, FactoryRecipe recipe, ForgedWeapon look, string key)
    {
        RfcFile? Component(string name) => _components.GetOrAdd(name, n => new Lazy<RfcFile?>(() =>
        {
            var path = new AssetPath(FactoryRecipe.PartsPackage, n);
            try
            {
                return game.FindEntry(path) == null ? null : game.ReadModel(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException)
            {
                Log.Warn("view", $"Деталь оружия {path}: {ex.Message}");
                return null;
            }
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        var mesh = Forge.Mesh(recipe, look, Component);
        if (mesh.Indices.Length == 0)
            return null;
        var path = FactoryRecipe.EntryOf(model)!.Value;
        const string surface = "оружие";
        var material = WeaponMaterial(game, recipe, look, key, surface) ?? new CpuMaterial { Name = surface, Color = new Vector4(0.45f, 0.44f, 0.42f, 1f), Source = "материалы оружия не собраны" };
        var whole = new ModelPart { Name = model, World = Matrix4x4.Identity };
        whole.Surfaces.Add(new ModelSurface { Material = surface, Positions = mesh.Positions, Normals = mesh.Normals, Uvs = mesh.Uvs, Indices = mesh.Indices });
        var data = new ModelData { VertexCount = mesh.Positions.Length, TriangleCount = mesh.Indices.Length / 3, NodeCount = mesh.Pieces.Count };
        data.Parts.Add(whole);
        return FromData(key, path, data, new Dictionary<string, CpuMaterial> { [surface] = material });
    }

    private CpuMaterial? WeaponMaterial(GameData game, FactoryRecipe recipe, ForgedWeapon look, string key, string name)
    {
        if (Programs(game) is not { } programs || programs["shademapa"] is not { } shades)
            return null;
        var sheets = new List<PaintSheet>();
        foreach (var s in Forge.Sheets(recipe, look))
        {
            CpuTexture? Own(string what) => PictureOf(game, FactoryRecipe.PicturesPackage, s.Model + what);
            if (Own("d") is not { } shade)
                continue;
            var layers = new List<PaintLayer>();
            foreach (var l in s.Layers)
            {
                // a material without a number is steel (FUN_10020fb80)
                int number = l.Material.Material == 0 ? 12 : l.Material.Material;
                if (Own("m" + l.Mask) is not { } mask || Layer(programs, number, mask, new Vector4(Dyes.Colour(l.Material.Colour), l.Material.Gloss)) is not { } layer)
                    break;
                layers.Add(layer);
            }
            if (layers.Count == 0)
                continue;
            sheets.Add(new PaintSheet(shade, Own("n"), layers)
            {
                Offset = s.Offset, Scale = s.Scale, Width = s.Width, Stretch = s.Stretch,
                Use = s.Masked ? ShadeUse.Covers : s.Cut ? ShadeUse.Replaces : ShadeUse.Darkens,
            });
        }
        if (sheets.Count == 0)
            return null;
        var (at, wearAt) = Forge.Offsets(look.PatternSeed);
        return new GarmentPaint
        {
            Key = key, Sheets = sheets, Width = recipe.Width, Height = recipe.Height, ShadeProgram = shades,
            Damage = 2f / (2f - look.Wear) - 1f, Dirt = look.Dirt, Quality = look.Quality, MaterialOffset = at, DamageOffset = wearAt,
        }.WithPictures().Material(name,
            "материалы оружия, как в игре: " + string.Join(", ", look.Materials.Select(m => ProcMaterials.All.TryGetValue(m.Material, out var p) ? p.Name : "сталь").Distinct()) +
            (look.Example ? " (игра выбирает их при каждом создании предмета, показан один из вариантов)" : ""),
            $"{FactoryRecipe.PicturesPackage}/{sheets[0].Shade.Key}");
    }

    private void Touch(string key)
    {
        _order.Remove(key);
        _order.AddLast(key);
    }

    /// <summary>
    /// Keeps only the <paramref name="keep"/> models used last and the textures they use: a browser goes through
    /// thousands of models one after another, the memory must not keep them all.
    /// </summary>
    public void Trim(int keep)
    {
        while (_order.Count > Math.Max(0, keep) && _order.First is { } oldest)
        {
            _order.RemoveFirst();
            _models.Remove(oldest.Value);
        }
        var used = new HashSet<CpuTexture>();
        foreach (var texture in _models.Values.SelectMany(m => m.Materials).SelectMany(m => m.Maps))
            used.Add(texture);
        // textures still being read for a model in flight stay: that model takes them in a moment
        foreach (var (key, lazy) in _textures)
        {
            if (lazy.IsValueCreated && (lazy.Value == null || !used.Contains(lazy.Value)))
                _textures.TryRemove(key, out _);
        }
    }

    private void Finish(string key, CpuModel? model, string? error)
    {
        if (model != null)
        {
            _models[key] = model;
            Touch(key);
        }
        else if (error != null)
        {
            _failed[key] = error;
        }
        if (_waiters.Remove(key, out var list))
        {
            foreach (var w in list)
            {
                try { w(model, error); }
                catch (Exception ex) { Log.Error("view", "Ошибка обработчика загрузки модели", ex); }
            }
        }
    }

    private CpuTexture? Texture(GameData game, AssetPath path, GpuCaps caps)
    {
        var key = path.ToString();
        return _textures.GetOrAdd(key, _ => new Lazy<CpuTexture?>(() =>
        {
            try
            {
                if (game.DetectKind(path) != AssetKind.Texture)
                    return null;
                return CpuTexture.From(key, TextureOverride?.Invoke(path) ?? game.ReadTexture(path), caps, MaxTextureSize);
            }
            catch (Exception ex)
            {
                Log.Warn("view", $"Текстура {path}: {ex.Message}");
                return null;
            }
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <summary>The project's own pictures in place of game textures; null (or a null result) — the game's texture. Called on workers.</summary>
    public Func<AssetPath, RfiTexture?>? TextureOverride { get; set; }

    /// <summary>
    /// A texture changed (the project gave it an own picture or took it away): a loaded copy gets the new pixels in place,
    /// so the models that use it keep their materials. Returns that copy (the renderer must upload it again), null when it
    /// is not loaded or changed its shape (then the next model that needs it loads it anew).
    /// </summary>
    public CpuTexture? Reload(AssetPath path)
    {
        var key = path.ToString();
        if (Game is not { } game || !_textures.TryGetValue(key, out var lazy) || !lazy.IsValueCreated || lazy.Value is not { } old)
            return null;
        CpuTexture fresh;
        try
        {
            fresh = CpuTexture.From(key, TextureOverride?.Invoke(path) ?? game.ReadTexture(path), Caps, MaxTextureSize);
        }
        catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or InvalidOperationException)
        {
            Log.Warn("view", $"Текстура {path} не перечитана: {ex.Message}");
            return null;
        }
        if (fresh.Width != old.Width || fresh.Height != old.Height || fresh.CompressedFormat != old.CompressedFormat || fresh.Levels.Count != old.Levels.Count)
        {
            _textures.TryRemove(key, out _);
            return null;
        }
        for (int i = 0; i < fresh.Levels.Count; i++)
            old.Levels[i] = fresh.Levels[i];
        return old;
    }

    private CpuTexture? LayerTexture(GameData game, RfcMaterial? mat, uint kind, GpuCaps caps)
    {
        var name = mat?.Layers.FirstOrDefault(l => l.Kind == kind && l.Texture.Length > 0).Texture;
        if (string.IsNullOrEmpty(name))
            return null;
        var found = game.FindTextureFile(name);
        return found == null ? null : Texture(game, found.Path, caps);
    }

    /// <summary>A material of a model by its name, as <see cref="Prepare"/> makes them. Call it on a worker.</summary>
    public CpuMaterial MaterialOf(GameData game, string name, RfcFile rfc, AssetPath path) => Material(game, name, rfc, path, Caps);

    private CpuMaterial Material(GameData game, string name, RfcFile rfc, AssetPath path, GpuCaps caps)
    {
        bool hidden = name.StartsWith("_null", StringComparison.OrdinalIgnoreCase);
        var (mat, source) = game.FindMaterial(name, rfc);
        var lookup = game.FindDiffuseTexture(name, rfc, path);
        bool opacityOnly = false;
        if (lookup == null && game.FindOpacityTexture(name, rfc) is { } mask)
        {
            lookup = mask;
            opacityOnly = true;
        }
        var albedo = lookup != null ? Texture(game, lookup.Path, caps) : null;
        // clothing: grey shade map + its own normal map next to it (Apparel <stem>d / <stem>n); the material's own
        // layers only name the engine's stand-ins (_component, missing.dds)
        bool dyed = name.StartsWith('&') && albedo != null && RfiFormats.IsSingleChannel(albedo.SourceFormat);
        CpuTexture? dyedNormal = null;
        if (dyed && lookup!.Path.Entry.EndsWith('d'))
        {
            var n = lookup.Path with { Entry = lookup.Path.Entry[..^1] + "n" };
            if (game.FindEntry(n) != null)
                dyedNormal = Texture(game, n, caps);
        }
        // service materials without a texture ("_Default" on the tops of wall pieces …) stay dark: the game hides
        // those faces under ceilings, a bright stand-in colour only flickers where pieces overlap
        var fallback = name.StartsWith('_') ? new Vector4(0.03f, 0.028f, 0.026f, 1f) : ModelExport.ColorFor(name);
        // the game multiplies the colour texture by the material's diffuse colour (r4 §8.1); a record that leaves
        // it at zero is taken as unset; dyed clothing gets its colour from the dye; what light goes through (skin, wax) is
        // split in the shader into a lit and a subsurface share (0.9.50)
        var color = mat?.DiffuseColor ?? (albedo == null ? fallback : Vector4.One);
        if (albedo != null && (dyed || opacityOnly || mat == null || color.X + color.Y + color.Z <= 0))
            color = Vector4.One with { W = mat?.DiffuseColor.W is > 0 and var a ? a : 1f };
        if (color.W <= 0)
            color = color with { W = 1f };
        // an opacity mask with the diffuse colour 0 darkens what lies behind (the game: colour 0, alpha = mask², blended
        // with one, one − alpha — shadeopt_f); other masks (cobwebs) keep the editor's see-through grey
        bool darkMask = opacityOnly && mat != null && mat.DiffuseColor.X + mat.DiffuseColor.Y + mat.DiffuseColor.Z <= 0;
        if (opacityOnly)
            color = darkMask ? new Vector4(0f, 0f, 0f, 1f) : new Vector4(0.72f, 0.72f, 0.7f, 1f);
        // the game's queues (r4 §2): blend word 0x4000 → alpha-tested (the shader drops colour texels with alpha < 0.5);
        // else the blend factors decide between opaque and blended
        bool alphaTest = albedo is { HasAlpha: true } && !opacityOnly && mat is { AlphaTested: true };
        var blend = alphaTest || opacityOnly ? null : mat?.BlendFactors;
        var specular = opacityOnly ? null : LayerTexture(game, mat, RfcMaterialLayer.KindSpecular, caps);
        var gloss = specular == null && !opacityOnly ? LayerTexture(game, mat, RfcMaterialLayer.KindGloss, caps) : null;
        int type = mat?.ShadingType ?? 1;
        var f0 = mat == null ? new Vector3(0.04f) : Srgb.ToLinear(mat.SpecularColor) * mat.SpecularLevel * (specular != null && type == 1 ? 3f : 1f);
        float glossValue = mat == null ? 0.3f : Math.Clamp(mat.Gloss, type == 0 ? 0.01f : 0f, 1f);
        var normal = opacityOnly ? null : dyedNormal ?? (dyed ? null : LayerTexture(game, mat, RfcMaterialLayer.KindNormal, caps));
        // the game doubles the glow of a lit material that has a picture of it (r4 §8.1)
        var shine = mat is not { Shines: true } || hidden ? Vector3.Zero : Srgb.ToLinear(mat.EmissiveColor);
        var emissive = shine == Vector3.Zero ? null : LayerTexture(game, mat, RfcMaterialLayer.KindEmissive, caps);
        bool unlit = mat is { Lit: false } && !hidden && !opacityOnly;
        // the game uses a height map only together with a normal map (r4 §4.3)
        var height = normal == null || dyed ? null : LayerTexture(game, mat, RfcMaterialLayer.KindDisplacement, caps);
        float heightScale = mat?.DisplacementScale ?? 0f;
        return new CpuMaterial
        {
            Name = name,
            Albedo = albedo,
            Normal = normal,
            Height = height,
            HeightScale = height != null && heightScale > 0 ? MathF.Round(50f * heightScale) * 3e-5f : 0f,
            ReliefShadow = height != null && ((mat?.Options ?? 0) & RfcMaterial.OptionReliefShadow) != 0,
            ReliefStep = (mat?.ReliefShadow.X ?? 0f) * 0.004f,
            ReliefLift = (mat?.ReliefShadow.Y ?? 0f) * 0.05f,
            Specular = specular ?? gloss,
            GlossMap = specular == null && gloss != null,
            F0 = Vector3.Clamp(f0, Vector3.Zero, Vector3.One),
            Gloss = glossValue,
            DiffuseScale = type == 0 && !opacityOnly ? 1.5f : 1f,
            EmissiveColor = shine * (emissive != null && !unlit ? 2f : 1f),
            Emissive = emissive,
            Unlit = unlit,
            Color = color,
            OpacityOnly = opacityOnly,
            // the alpha of colour textures is not always transparency (the walls uw01walla00d–02d keep other data
            // there): the game cuts out only materials with the blend word's 0x4000
            AlphaTest = alphaTest,
            Blend = blend,
            Hidden = hidden,
            WorldUv = name.StartsWith('+'),
            Dyed = dyed,
            Hair = type == 3 && albedo != null && !opacityOnly,
            Subsurface = mat == null || opacityOnly || dyed || type == 3 ? Vector3.Zero : Srgb.ToLinear(Vector3.Clamp(mat.SssColor, Vector3.Zero, Vector3.One)),
            SubsurfaceLevel = Math.Clamp((mat?.SssBlur ?? 0) + 1, 0, 8),
            Source = mat != null ? source : (lookup != null ? lookup.Rule : "материал не найден"),
            TextureName = lookup?.Path.ToString() ?? mat?.DiffuseTexture,
            Guessed = lookup?.Guessed ?? false,
        };
    }

    private CpuModel Prepare(GameData game, AssetPath path, bool fileSpace, string key, GpuCaps caps, AssetPath? materialsFrom = null)
    {
        var rfc = game.ReadModel(path);
        return OfFile(game, key, path, rfc, materialsFrom is { } from ? game.ReadModel(from) : rfc, fileSpace, caps);
    }

    /// <summary>The meshes of a file that is at hand — a level as the project has it — as a model of the view: call it on a worker thread. Not kept in the library.</summary>
    public CpuModel OfFile(GameData game, string key, AssetPath path, RfcFile rfc, RfcFile owner, bool fileSpace, GpuCaps caps)
    {
        // Levels keep their coordinates: their first root is just one of many level nodes (a light, a mesh).
        bool objectSpace = !fileSpace && !LevelScene.IsLevel(rfc);
        var data = ModelBuilder.Build(rfc, objectSpace);
        if (data.IsEmpty)
            throw new InvalidOperationException("В файле нет встроенных сеток (уровень или набор ссылок) — просмотр пока недоступен");
        var nodes = rfc.Nodes.ToList();
        int ParentOf(int node) => node >= 0 && node < nodes.Count ? (int)nodes[node].Parent - 1 : -1;
        int RootOf(int node)
        {
            for (int depth = 0; depth < 64 && ParentOf(node) is var p && p >= 0 && p < nodes.Count; depth++)
                node = p;
            return node;
        }
        var materials = new Dictionary<string, CpuMaterial>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in data.MaterialNames)
            materials[name] = Material(game, name, owner, path, caps);
        var placed = ModelNode.Of(rfc, objectSpace);
        // (a level is no model: its lights are records of its own)
        var glow = LevelScene.IsLevel(rfc) ? ModelGlow.None : ModelGlow.Of(rfc, placed);
        return Pack(key, path, data, objectSpace, materials, ParentOf, RootOf, Markers(rfc, data, objectSpace), nodes: placed, glow: glow,
                    handle: glow.Lamps.Count > 0 ? LeverHandle.Of(rfc) : null);
    }

    /// <summary>
    /// A model built by the kit itself (the ground of a level) as a <see cref="CpuModel"/>: call it on a worker
    /// thread. <paramref name="materials"/> must name every surface's material. Not kept in the library (the view
    /// that made it owns it). <paramref name="pickable"/> off — no picking triangles (a million of them for a
    /// level's ground would only cost memory).
    /// </summary>
    public static CpuModel FromData(string key, AssetPath path, ModelData data, IReadOnlyDictionary<string, CpuMaterial> materials,
        bool pickable = true) =>
        Pack(key, path, data, false, materials, _ => -1, n => n, new Dictionary<string, Vector3>(), pickable);

    /// <summary>A texture of the game by its file name (Textures.rpk …), shared like the models' ones; null — none.</summary>
    public CpuTexture? TextureByName(string fileName)
    {
        if (Game is not { } game || string.IsNullOrWhiteSpace(fileName))
            return null;
        var found = game.FindTextureFile(fileName);
        return found == null ? null : Texture(game, found.Path, Caps);
    }

    private static CpuModel Pack(string key, AssetPath path, ModelData data, bool objectSpace,
        IReadOnlyDictionary<string, CpuMaterial> materials, Func<int, int> ParentOf, Func<int, int> RootOf,
        Dictionary<string, Vector3> markers, bool pickable = true, IReadOnlyList<ModelNode>? nodes = null, ModelGlow? glow = null,
        (DoorLeaf Handle, float Up, float Down)? handle = null)
    {
        var vertices = new List<float>(data.VertexCount * CpuModel.Stride);
        var indices = new List<uint>(data.TriangleCount * 3);
        var parts = new List<CpuPart>();
        var tris = new List<Vector3>();
        var triPart = new List<int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in data.Parts)
        {
            var surfaces = new List<CpuSurface>();
            var pmin = new Vector3(float.MaxValue);
            var pmax = new Vector3(float.MinValue);
            foreach (var s in part.Surfaces)
            {
                uint baseVertex = (uint)(vertices.Count / CpuModel.Stride);
                for (int v = 0; v < s.Positions.Length; v++)
                {
                    var p = s.Positions[v];
                    var n = v < s.Normals.Length ? s.Normals[v] : Vector3.UnitY;
                    var uv = s.Uvs != null && v < s.Uvs.Length ? s.Uvs[v] : Vector2.Zero;
                    vertices.Add(p.X); vertices.Add(p.Y); vertices.Add(p.Z);
                    vertices.Add(n.X); vertices.Add(n.Y); vertices.Add(n.Z);
                    vertices.Add(uv.X); vertices.Add(uv.Y);
                    pmin = Vector3.Min(pmin, p);
                    pmax = Vector3.Max(pmax, p);
                }
                int first = indices.Count;
                foreach (var i in s.Indices)
                    indices.Add(baseVertex + (uint)i);
                var material = materials[s.Material];
                surfaces.Add(new CpuSurface { Material = material, FirstIndex = first, IndexCount = s.Indices.Length });
                if (!material.Hidden && !pickable)
                {
                    var (bmin, bmax) = RenderItem.Transform(pmin, pmax, part.World);
                    min = Vector3.Min(min, bmin);
                    max = Vector3.Max(max, bmax);
                }
                else if (!material.Hidden)
                {
                    for (int t = 0; t + 2 < s.Indices.Length; t += 3)
                    {
                        for (int k = 0; k < 3; k++)
                        {
                            var w = Vector3.Transform(s.Positions[s.Indices[t + k]], part.World);
                            tris.Add(w);
                            min = Vector3.Min(min, w);
                            max = Vector3.Max(max, w);
                        }
                        triPart.Add(parts.Count);
                    }
                }
            }
            parts.Add(new CpuPart
            {
                Name = part.Name,
                Node = part.Node,
                ParentNode = ParentOf(part.Node),
                RootNode = RootOf(part.Node),
                Transform = part.World,
                Surfaces = surfaces,
                BoundsMin = pmin.X <= pmax.X ? pmin : Vector3.Zero,
                BoundsMax = pmin.X <= pmax.X ? pmax : Vector3.Zero,
            });
        }
        if (min.X > max.X)
        {
            min = data.BoundsMin;
            max = data.BoundsMax;
        }
        return new CpuModel
        {
            Key = key,
            Path = path,
            Data = data,
            ObjectSpace = objectSpace,
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Parts = parts,
            Materials = materials.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            BoundsMin = min,
            BoundsMax = max,
            Triangles = tris.ToArray(),
            TrianglePart = triPart.ToArray(),
            Markers = markers,
            Nodes = nodes ?? [],
            Glow = glow ?? ModelGlow.None,
            Switch = handle,
        };
    }

    /// <summary>Empty nodes whose name starts with "_" (the torch's "_Fire"): their position in model space.</summary>
    private static Dictionary<string, Vector3> Markers(RfcFile rfc, ModelData data, bool objectSpace)
    {
        var result = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
        var nodes = rfc.Nodes.ToList();
        Matrix4x4 World(int i, int depth = 0)
        {
            var n = nodes[i];
            var m = n.LocalMatrix;
            int parent = (int)n.Parent - 1;
            return parent >= 0 && parent < nodes.Count && depth < 64 ? m * World(parent, depth + 1) : m;
        }
        // the same root ModelBuilder uses for object space: the first node without a parent
        Matrix4x4 root = Matrix4x4.Identity;
        int first = nodes.FindIndex(n => n.Parent == 0);
        if (objectSpace && first >= 0 && Matrix4x4.Invert(World(first), out var inv))
            root = inv;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Mesh != null || !n.Name.Text.StartsWith('_'))
                continue;
            var w = World(i) * root;
            result.TryAdd(n.Name.Text, new Vector3(w.M41, w.M42, w.M43));
        }
        return result;
    }
}
