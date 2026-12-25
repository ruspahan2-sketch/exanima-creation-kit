using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rfp;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;

namespace Eck.Core.Assets;

/// <summary>Where a model's diffuse texture was found and how sure we are.</summary>
public sealed record TextureLookup(AssetPath Path, bool Guessed, string Rule);

/// <summary>
/// Read-only access to the resources of an installed game: packages (opened lazily and cached), nested
/// material libraries from Exanima.rfp, material and texture lookup for models.
/// Opening protects the game folder from any write by the kit.
/// </summary>
public sealed class GameData : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RpkArchive> _packages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RpkArchive> _nested = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RfiTexture> _textureCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _textureOrder = new();
    private long _textureCacheBytes;
    private Dictionary<string, (RfcMaterial Material, string Library)>? _libraryMaterials;

    private GameData(GameInstall install, RfpFile? rfp, IReadOnlyList<string> packageNames)
    {
        Install = install;
        Rfp = rfp;
        PackageNames = packageNames;
    }

    public GameInstall Install { get; }
    public RfpFile? Rfp { get; }
    /// <summary>File names of the top-level packages (*.rpk) in the game folder.</summary>
    public IReadOnlyList<string> PackageNames { get; }
    public long TextureCacheLimit { get; set; } = 256L * 1024 * 1024;

    public static GameData Open(GameInstall install)
    {
        SafeFiles.Protect(install.Directory);
        RfpFile? rfp = null;
        try
        {
            rfp = RfpFile.Parse(File.ReadAllBytes(install.RfpPath));
        }
        catch (Exception ex) when (ex is IOException or EckFormatException)
        {
            Log.Warn("game", $"Не удалось прочитать Exanima.rfp: {ex.Message}");
        }
        var names = install.PackagePaths.Select(Path.GetFileName).OfType<string>().ToList();
        Log.Info("game", $"Игра открыта: {install.Directory}, пакетов {names.Count}");
        return new GameData(install, rfp, names);
    }

    /// <summary>
    /// The packages of the kit (0.9.48): the project's own models and their pictures. The game finds them because its
    /// project file (Exanima.rfp of the copy) lists them after its own libraries; here they are kept in memory.
    /// </summary>
    public const string OwnModels = "EckModels.rpk", OwnTextures = "EckTextures.rpk";

    public static bool IsOwn(string package) =>
        package.Equals(OwnModels, StringComparison.OrdinalIgnoreCase) || package.Equals(OwnTextures, StringComparison.OrdinalIgnoreCase);

    private readonly Dictionary<string, (string Hash, int Stamp)> _own = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Puts the project's own models and pictures beside the game's (empty lists — none). Returns the names of the models
    /// that are new, changed or gone (<see cref="OwnStamp"/> tells the views that hold the old ones).
    /// </summary>
    public IReadOnlyList<string> SetOwn(IReadOnlyCollection<(string Name, byte[] Data)> models, IReadOnlyCollection<(string Name, byte[] Data)> textures)
    {
        var changed = new List<string>();
        foreach (var (package, items) in new[] { (OwnModels, models), (OwnTextures, textures) })
        {
            var archive = items.Count == 0 ? null : RpkArchive.FromMemory(RpkWriter.Build(items.Select(i => new RpkItem(i.Name, RpkSource.FromBytes(i.Data)))), package);
            lock (_gate)
            {
                _packages.Remove(package);
                if (archive != null)
                    _packages[package] = archive;
                if (package != OwnModels)
                    continue;
                foreach (var (name, data) in items)
                {
                    var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data));
                    var was = _own.GetValueOrDefault(name);
                    if (was.Hash == hash)
                        continue;
                    _own[name] = (hash, was.Stamp + 1);
                    changed.Add(name);
                }
                foreach (var gone in _own.Where(o => o.Value.Hash.Length > 0 && items.All(i => !i.Name.Equals(o.Key, StringComparison.OrdinalIgnoreCase))).ToList())
                {
                    _own[gone.Key] = ("", gone.Value.Stamp + 1);
                    changed.Add(gone.Key);
                }
            }
        }
        return changed;
    }

    /// <summary>Grows with every change of an own model; 0 — a resource of the game (it never changes).</summary>
    public int OwnStamp(AssetPath path)
    {
        if (!path.Package.Equals(OwnModels, StringComparison.OrdinalIgnoreCase))
            return 0;
        lock (_gate)
            return _own.GetValueOrDefault(path.Entry).Stamp;
    }

    /// <summary>The kit's packages that have something in them now.</summary>
    public IReadOnlyList<string> OwnPackages
    {
        get
        {
            lock (_gate)
                return new[] { OwnModels, OwnTextures }.Where(_packages.ContainsKey).ToList();
        }
    }

    /// <summary>
    /// The base of items and its texts with the project's own items in them (<see cref="Items.ItemEdits.Show(GameData, Items.ItemEdits)"/>,
    /// 0.9.49): what levels and lists are shown by; null — the game's alone. The files of the game stay what <see cref="Read"/> gives.
    /// </summary>
    public (byte[] Base, byte[] Texts)? OwnItems { get; set; }

    /// <summary>
    /// Where the model of a furniture record is: the libraries of objects are searched in their order (FUN_1000a1ca0) —
    /// the game's first, then the project's own. A name nobody has — in the game's library, where it is missing.
    /// </summary>
    public AssetPath FurniturePath(string name)
    {
        var game = new AssetPath("Objlib.rpk", name);
        var own = new AssetPath(OwnModels, name);
        return FindEntry(game) == null && FindEntry(own) != null ? own : game;
    }

    /// <summary>
    /// Where the model of an item is: the game looks in Objects.rpk only; an own item's own model gets there when the copy is
    /// built, in the editor it is in the project's package.
    /// </summary>
    public AssetPath ItemModelPath(string model)
    {
        var game = new AssetPath("Objects.rpk", model);
        var own = new AssetPath(OwnModels, model);
        return FindEntry(game) == null && FindEntry(own) != null ? own : game;
    }

    public RpkArchive Package(string name)
    {
        if (!name.EndsWith(".rpk", StringComparison.OrdinalIgnoreCase))
            name += ".rpk";
        lock (_gate)
        {
            if (_packages.TryGetValue(name, out var a))
                return a;
            var path = Path.Combine(Install.Directory, name);
            if (!File.Exists(path))
                throw new FileNotFoundException($"В папке игры нет пакета {name}", path);
            a = RpkArchive.Open(path);
            if (!a.IsSorted)
                Log.Warn("rpk", $"{name}: таблица не отсортирована — игра может не найти записи");
            _packages[name] = a;
            return a;
        }
    }

    /// <summary>The archive that directly holds <paramref name="path"/>'s data (nested package for Inner paths).</summary>
    public RpkArchive Container(AssetPath path) =>
        path.Inner == null ? Package(path.Package) : Nested(path.Package, path.Entry);

    /// <summary>An entry that is itself a package (e.g. Resource.rpk / common.rml), cached.</summary>
    public RpkArchive Nested(string package, string entry)
    {
        var pkg = Package(package);
        var key = pkg.DisplayName + "/" + entry;
        lock (_gate)
        {
            if (_nested.TryGetValue(key, out var nested))
                return nested;
            var e = pkg.Find(entry) ?? throw new FileNotFoundException($"Нет записи {key}");
            nested = pkg.OpenNested(e);
            _nested[key] = nested;
            return nested;
        }
    }

    public RpkEntry? FindEntry(AssetPath path)
    {
        try
        {
            return Container(path).Find(path.Name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public byte[] Read(AssetPath path)
    {
        var container = Container(path);
        var entry = container.Find(path.Name) ?? throw new FileNotFoundException($"Нет ресурса {path}");
        return container.Read(entry);
    }

    public AssetKind DetectKind(AssetPath path)
    {
        var guess = AssetKinds.Guess(path, IsMaterialLibrary(path.Package, path.Entry) && path.Inner != null);
        if (guess == AssetKind.Material)
            return guess;
        var container = Container(path);
        var entry = container.Find(path.Name);
        return entry == null ? guess : AssetKinds.Detect(container.ReadHead(entry, 16), guess);
    }

    public RfcFile ReadModel(AssetPath path) => RfcReader.Parse(Read(path));

    /// <summary>Parsed texture with a small size-limited cache (textures are shared by many models).</summary>
    public RfiTexture ReadTexture(AssetPath path)
    {
        var key = path.ToString();
        lock (_gate)
        {
            if (_textureCache.TryGetValue(key, out var cached))
                return cached;
        }
        var tex = RfiTexture.Parse(Read(path));
        lock (_gate)
        {
            if (_textureCache.TryAdd(key, tex))
            {
                _textureOrder.AddLast(key);
                _textureCacheBytes += tex.Data.Length;
                while (_textureCacheBytes > TextureCacheLimit && _textureOrder.First != null)
                {
                    var old = _textureOrder.First.Value;
                    _textureOrder.RemoveFirst();
                    if (_textureCache.Remove(old, out var t))
                        _textureCacheBytes -= t.Data.Length;
                }
            }
        }
        return tex;
    }

    /// <summary>Material libraries listed in Exanima.rfp ("Resource\Common.rml" → Resource.rpk / common.rml).</summary>
    public IEnumerable<AssetPath> MaterialLibraries
    {
        get
        {
            var libs = Rfp?.MaterialLibraries ?? ["Resource\\Common.rml", "Resource\\Underworld0.rml", "Resource\\UnderworldB.rml"];
            foreach (var lib in libs)
            {
                if (lib.Contains(':'))
                    continue; // absolute paths: not used by the game itself
                var parts = lib.Replace('/', '\\').Split('\\', 2);
                if (parts.Length == 2)
                    yield return new AssetPath(parts[0] + ".rpk", parts[1].ToLowerInvariant());
            }
        }
    }

    public bool IsMaterialLibrary(string package, string entry) =>
        entry.EndsWith(".rml", StringComparison.OrdinalIgnoreCase) && package.StartsWith("Resource", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, (RfcMaterial Material, string Library)> LibraryMaterials
    {
        get
        {
            lock (_gate)
            {
                if (_libraryMaterials != null)
                    return _libraryMaterials;
            }
            var dict = new Dictionary<string, (RfcMaterial, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (var lib in MaterialLibraries)
            {
                try
                {
                    var archive = Nested(lib.Package, lib.Entry);
                    foreach (var e in archive.Entries)
                    {
                        try
                        {
                            dict.TryAdd(e.Name, (new RfcMaterial(Name16.From(e.Name), archive.Read(e)), lib.ToString()));
                        }
                        catch (Exception ex) when (ex is EckFormatException or ArgumentException)
                        {
                            Log.Warn("material", $"{lib}/{e.Name}: {ex.Message}");
                        }
                    }
                }
                catch (Exception ex) when (ex is FileNotFoundException or EckFormatException)
                {
                    Log.Warn("material", $"Библиотека материалов {lib} недоступна: {ex.Message}");
                }
            }
            lock (_gate)
                _libraryMaterials = dict;
            Log.Debug("material", $"Материалов в библиотеках: {dict.Count}");
            return dict;
        }
    }

    /// <summary>Material by name: first the model's own (0xBA00), then the libraries from Exanima.rfp.</summary>
    public (RfcMaterial? Material, string Source) FindMaterial(string name, RfcFile? owner)
    {
        var own = owner?.FindMaterial(name);
        if (own != null)
            return (own, "в самой модели");
        if (LibraryMaterials.TryGetValue(name, out var lib))
            return (lib.Material, lib.Library);
        return (null, "не найден");
    }

    /// <summary>
    /// Diffuse texture of a material used by <paramref name="model"/>. Exact rules (checked on all game
    /// materials): texture name lowercased without extension in the texture libraries of Exanima.rfp
    /// (Textures.rpk), then "&lt;name&gt;.rfi" in Resource.rpk. Preview-only guesses (marked Guessed):
    /// "&amp;armour" materials → Apparel "&lt;name without digits&gt;d", weapon parts with "_component" →
    /// ComponentTex "&lt;entry&gt;d".
    /// </summary>
    public TextureLookup? FindDiffuseTexture(string material, RfcFile? owner, AssetPath? model)
    {
        if (material.StartsWith('&'))
        {
            var stem = material.TrimStart('&').TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            var guess = new AssetPath("Apparel.rpk", stem + "d");
            if (FindEntry(guess) != null)
                return new TextureLookup(guess, true, "доспех: Apparel/<имя>d (догадка для просмотра)");
        }
        if (model is { } m && material.Equals("_component", StringComparison.OrdinalIgnoreCase)
            && m.PackageStem.Equals("Components", StringComparison.OrdinalIgnoreCase))
        {
            var guess = new AssetPath("ComponentTex.rpk", m.Name + "d");
            if (FindEntry(guess) != null)
                return new TextureLookup(guess, true, "деталь оружия: ComponentTex/<имя>d (догадка для просмотра)");
        }
        var (mat, _) = FindMaterial(material, owner);
        var file = mat?.DiffuseTexture;
        return file == null ? null : FindTextureFile(file);
    }

    /// <summary>Opacity mask of a material that has no colour texture (e.g. cobweb01 → Textures.rpk/cobwb01o, A8).</summary>
    public TextureLookup? FindOpacityTexture(string material, RfcFile? owner)
    {
        var (mat, _) = FindMaterial(material, owner);
        var file = mat?.OpacityTexture;
        return file == null ? null : FindTextureFile(file);
    }

    public TextureLookup? FindTextureFile(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        foreach (var lib in Rfp?.TextureLibraries ?? ["Textures"])
        {
            var p = new AssetPath(lib + ".rpk", stem);
            if (!lib.Contains(':') && FindEntry(p) != null)
                return new TextureLookup(p, false, $"{lib}.rpk/<имя>");
        }
        var own = new AssetPath(OwnTextures, stem);
        if (FindEntry(own) != null)
            return new TextureLookup(own, false, "своя картинка проекта");
        var res = new AssetPath("Resource.rpk", stem + ".rfi");
        if (FindEntry(res) != null)
            return new TextureLookup(res, false, "Resource.rpk/<имя>.rfi");
        return null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var a in _packages.Values)
                a.Dispose();
            _packages.Clear();
            _nested.Clear();
            _textureCache.Clear();
        }
    }
}
