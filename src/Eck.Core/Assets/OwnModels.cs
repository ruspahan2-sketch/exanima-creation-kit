using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;

namespace Eck.Core.Assets;

/// <summary>What a surface of an own model is made of: a material of the game or an own picture.</summary>
public sealed class OwnMaterial
{
    /// <summary>The material's name in the model file (a shape: «Бока», «Верх»).</summary>
    public string Slot { get; set; } = "";
    /// <summary>A material of the game (<see cref="GameMaterials"/>); null — own picture or plain colour.</summary>
    public string? Game { get; set; }
    /// <summary>Own pictures, relative to the project: colour, normals, roughness and metal (green and blue, as glTF).</summary>
    public string? Picture { get; set; }
    public string? Normal { get; set; }
    public string? Rough { get; set; }
    /// <summary>The colour the picture is multiplied by, «#rrggbb».</summary>
    public string Colour { get; set; } = "#ffffff";
    public float Roughness { get; set; } = 0.8f;
    public float Metal { get; set; }
    /// <summary>Holes where the picture's alpha is under a half.</summary>
    public bool Cutout { get; set; }
    public bool TwoSided { get; set; }
    /// <summary>The sound of a blow (<see cref="Physics.PhysicsMaterials"/>) of an own picture; a game material has its own.</summary>
    public string Physics { get; set; } = "stn";
    /// <summary>Centimetres one repeat of the picture takes when it is laid by size; 0 — the material's usual size.</summary>
    public float Size { get; set; }
    /// <summary>A game material laid by the file's own texture coordinates instead of by size.</summary>
    public bool KeepUv { get; set; }

    public OwnMaterial Clone() => (OwnMaterial)MemberwiseClone();
}

/// <summary>A model of the project's own: from a file or a simple shape.</summary>
public sealed class OwnModel
{
    /// <summary>The name in the game: up to 15 Latin letters, digits, spaces, «_», «-».</summary>
    public string Name { get; set; } = "";
    /// <summary>What the user calls it.</summary>
    public string Title { get; set; } = "";
    /// <summary>The model file, relative to the project; null — a shape.</summary>
    public string? File { get; set; }
    public ShapeSizes? Shape { get; set; }
    /// <summary>Centimetres in a unit of the file.</summary>
    public float Scale { get; set; } = 100;
    /// <summary>The file's axis up: x, y or z.</summary>
    public string Up { get; set; } = "y";
    /// <summary>The turn round the vertical, degrees.</summary>
    public float Turn { get; set; }
    /// <summary>People and things stop at it.</summary>
    public bool Solid { get; set; } = true;
    /// <summary>Kilograms of a thing that can be pushed over; null — it stands where it is put.</summary>
    public float? Mass { get; set; }
    public List<OwnMaterial> Materials { get; set; } = new();

    public OwnModel Clone()
    {
        var copy = (OwnModel)MemberwiseClone();
        copy.Materials = Materials.ConvertAll(m => m.Clone());
        return copy;
    }
}

public sealed class OwnModelSet
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<OwnModel> Models { get; set; } = new();

    public OwnModel? Find(string name) => Models.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The files the game gets for the project's own models: entries of the kit's two packages.</summary>
public sealed record OwnFiles(IReadOnlyList<(OwnModel Model, byte[] Data)> Models, IReadOnlyList<(string Name, byte[] Data)> Textures, IReadOnlyList<string> Problems)
{
    public static readonly OwnFiles None = new([], [], []);
}

/// <summary>
/// Own models of a project (spec §5.2 «Импорт пользовательских моделей», «Создание простых примитивов», 0.9.48). The model file
/// and its pictures are kept in <c>models/&lt;name&gt;/</c>, how it stands and what it is made of — in <c>models/models.json</c>. For the
/// game they become entries of two packages of the kit's own (<see cref="GameData.OwnModels"/>,
/// <see cref="GameData.OwnTextures"/>), which the copy's Exanima.rfp lists after the game's libraries; a level places such a model
/// as any furniture, by its name.
/// </summary>
public static class OwnModels
{
    public const string File = "models/models.json", Folder = "models";
    public const int NameMax = 15;
    /// <summary>Own names begin with it: a future version of the game will hardly have such.</summary>
    public const string Prefix = "my ";
    /// <summary>Bumped when the models or textures of the kit begin to be written differently.</summary>
    private const int Version = 1;

    // ---------------------------------------------------------------- the project's list

    public static OwnModelSet Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new OwnModelSet();
        var set = EckJson.Load<OwnModelSet>(path);
        if (set.Format > OwnModelSet.CurrentFormat)
            throw new InvalidDataException($"{File}: формат {set.Format} новее, чем знает комплект ({OwnModelSet.CurrentFormat})");
        return set;
    }

    public static void Save(EckProject project, OwnModelSet set)
    {
        var path = project.ScenePath(File);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        set.Models.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        if (set.Models.Count == 0 && !System.IO.File.Exists(path))
            return;
        EckJson.Save(path, set, project.BackupDirectory);
        if (set.Models.Count == 0)
            System.IO.File.Delete(path);
    }

    /// <summary>A free name for the game out of the user's title: «Каменный стол» → «my kamennyj st».</summary>
    public static string NameFor(string title, Func<string, bool> taken)
    {
        var stem = new StringBuilder();
        foreach (char c in title.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                stem.Append(c);
            else if (Latin.TryGetValue(c, out var letters))
                stem.Append(letters);
            else if (stem.Length > 0 && stem[^1] != ' ')
                stem.Append(' ');
        }
        var name = stem.ToString().Trim();
        if (name.StartsWith(Prefix, StringComparison.Ordinal))
            name = name[Prefix.Length..];
        if (name.Length == 0)
            name = "model";
        string Cut(string s, int most) => s.Length > most ? s[..most].TrimEnd() : s;
        var first = Prefix + Cut(name, NameMax - Prefix.Length);
        if (!taken(first))
            return first;
        for (int i = 2; ; i++)
        {
            var tail = i.ToString(CultureInfo.InvariantCulture);
            var next = Prefix + Cut(name, NameMax - Prefix.Length - tail.Length) + tail;
            if (!taken(next))
                return next;
        }
    }

    private static readonly Dictionary<char, string> Latin = "а a|б b|в v|г g|д d|е e|ё e|ж zh|з z|и i|й j|к k|л l|м m|н n|о o|п p|р r|с s|т t|у u|ф f|х h|ц c|ч ch|ш sh|щ sch|ъ |ы y|ь |э e|ю yu|я ya"
        .Split('|').ToDictionary(p => p[0], p => p[2..]);

    private static Func<string, bool> Taken(GameData game, OwnModelSet set) =>
        name => set.Find(name) != null || game.FindEntry(new AssetPath("Objlib.rpk", name)) != null;

    // ---------------------------------------------------------------- adding and changing

    /// <summary>
    /// Takes a model file into the project: the file (a .gltf with its parts — as one .glb) and the pictures of its materials go
    /// to <c>models/&lt;name&gt;/</c>. Nothing is saved when the file does not read. <paramref name="notes"/> — what to tell the user.
    /// </summary>
    public static OwnModel Import(GameData game, EckProject project, string file, List<string>? notes = null, string? title = null)
    {
        using var ready = new Export.BlenderApp.Ready(file);
        file = ready.File;
        var source = ModelFiles.Read(file);
        notes?.AddRange(source.Notes);
        if (source.Triangles.Count > ModelFiles.MaxTriangles)
            throw new InvalidDataException($"В модели {source.Triangles.Count:N0} треугольников, а игра берёт до {ModelFiles.MaxTriangles:N0}: упростите её (в Blender — модификатор Decimate)");
        if (source.Triangles.Count > 30_000)
            notes?.Add($"Модель тяжёлая: {source.Triangles.Count:N0} треугольников (обстановка игры — обычно до 3 000)");
        var set = Load(project);
        title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(file) : title.Trim();
        var model = new OwnModel { Name = NameFor(title, Taken(game, set)), Title = title, Scale = source.GuessCentimetres(), Up = (source.Up ?? 'y').ToString() };
        Store(project, model, file, source, notes);
        set.Models.Add(model);
        Save(project, set);
        Log.Info("models", $"Своя модель «{model.Title}» ({model.Name}) из {file}: {source.Triangles.Count:N0} треугольников, материалов {source.Materials.Count}");
        project.Note($"Своя модель «{model.Title}» из {Path.GetFileName(file)}");
        return model;
    }

    /// <summary>The model's file read anew (the author changed it): materials with the same names keep their settings.</summary>
    public static OwnModel Refresh(GameData game, EckProject project, string name, string file, List<string>? notes = null)
    {
        var set = Load(project);
        var model = set.Find(name) ?? throw new InvalidOperationException($"Своей модели «{name}» в проекте нет");
        using var ready = new Export.BlenderApp.Ready(file);
        file = ready.File;
        var source = ModelFiles.Read(file);
        notes?.AddRange(source.Notes);
        var before = model.Materials;
        model.Shape = null;
        Store(project, model, file, source, notes);
        model.Materials = model.Materials.ConvertAll(m => before.Find(b => b.Slot == m.Slot) is { } old && (old.Game != null || m.Picture == null) ? old : m);
        Save(project, set);
        project.Note($"Своя модель «{model.Title}»: файл обновлён из {Path.GetFileName(file)}");
        return model;
    }

    private static void Store(EckProject project, OwnModel model, string file, SourceModel source, List<string>? notes)
    {
        var folder = $"{Folder}/{SafeFiles.SafeFileName(model.Name)}";
        var dir = project.ScenePath(folder);
        Directory.CreateDirectory(dir);
        var ext = Path.GetExtension(file).ToLowerInvariant();
        var target = Path.Combine(dir, "model" + (ext == ".gltf" ? ".glb" : ext));
        Retire(project, model.File);
        if (ext == ".gltf")
        {
            using var whole = new MemoryStream();
            SharpGLTF.Schema2.ModelRoot.Load(file, new SharpGLTF.Schema2.ReadSettings { Validation = SharpGLTF.Validation.ValidationMode.TryFix }).WriteGLB(whole);
            SafeFiles.WriteAllBytes(target, whole.ToArray());
        }
        else
        {
            SafeFiles.WriteAllBytes(target, System.IO.File.ReadAllBytes(file));
        }
        model.File = project.RelativePath(target);
        var kept = new Dictionary<SourcePicture, string?>(ReferenceEqualityComparer.Instance);
        string? Keep(SourcePicture? picture)
        {
            if (picture == null)
                return null;
            if (kept.TryGetValue(picture, out var ready))
                return ready;
            try
            {
                ImageOps.Load(picture.Data);
            }
            catch (InvalidDataException)
            {
                notes?.Add($"Картинка «{picture.Name}» не читается (нужны PNG, JPG, BMP, TGA) — выберите другую в материалах");
                return kept[picture] = null;
            }
            var name = SafeFiles.SafeFileName(Path.GetFileNameWithoutExtension(picture.Name));
            var own = Path.GetExtension(picture.Name).ToLowerInvariant();
            if (!TextureEdits.PictureExtensions.Contains(own))
                own = picture.Data.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8 }) ? ".jpg" : ".png";
            var path = Path.Combine(dir, name + own);
            for (int i = 2; kept.Values.Contains(project.RelativePath(path)); i++)
                path = Path.Combine(dir, $"{name} {i}{own}");
            SafeFiles.WriteAllBytes(path, picture.Data);
            return kept[picture] = project.RelativePath(path);
        }
        model.Materials = source.Materials.ConvertAll(m => new OwnMaterial
        {
            Slot = m.Name, Picture = Keep(m.Picture), Normal = Keep(m.Normal), Rough = Keep(m.Rough), Roughness = m.Roughness, Metal = m.Metal,
            Colour = Hex(new Vector3(m.Colour.X, m.Colour.Y, m.Colour.Z)), Cutout = m.Cutout && m.Picture != null, TwoSided = m.TwoSided, Physics = GuessPhysics(m.Name, m.Metal),
        });
    }

    private static string GuessPhysics(string name, float metal)
    {
        var n = name.ToLowerInvariant();
        return metal > 0.5f || Has("metal", "iron", "steel", "brass", "copper", "металл", "желез", "сталь") ? "mtl"
            : Has("wood", "plank", "bark", "tree", "дерев", "доск") ? "wod"
            : Has("cloth", "fabric", "leather", "ткань", "кожа") ? "clt"
            : Has("glass", "стекло") ? "gls" : "stn";
        bool Has(params string[] words) => words.Any(n.Contains);
    }

    /// <summary>A new simple shape made of the game's materials.</summary>
    public static OwnModel AddShape(GameData game, EckProject project, ShapeSizes shape, string? sides = null, string? top = null, string? title = null)
    {
        if (shape.Problem() is { } bad)
            throw new ArgumentException(bad);
        var set = Load(project);
        title ??= ShapeKind.Title(shape.Kind);
        var model = Shaped(NameFor(title, Taken(game, set)), Unique(title, set), shape, sides ?? GameMaterials.Default, top);
        set.Models.Add(model);
        Save(project, set);
        Log.Info("models", $"Своя форма «{model.Title}» ({model.Name}): {shape.Describe()}");
        project.Note($"Своя форма «{model.Title}»: {shape.Describe()}");
        return model;
    }

    private static OwnModel Shaped(string name, string title, ShapeSizes shape, string sides, string? top) => new()
    {
        Name = name, Title = title, Shape = shape, Scale = 1,
        Materials = [new OwnMaterial { Slot = Shapes.Slots[Shapes.Sides], Game = sides }, new OwnMaterial { Slot = Shapes.Slots[Shapes.Top], Game = top ?? sides }],
    };

    /// <summary>The file a shape becomes, without adding it to a project: for its picture in the library.</summary>
    public static RfcFile ShapeFile(GameData game, ShapeSizes shape, string sides, string? top = null) =>
        Build(game, null, Shaped("eckshape_" + shape.Kind, shape.Kind, shape, sides, top)).File;

    private static string Unique(string title, OwnModelSet set)
    {
        if (set.Models.All(m => m.Title != title))
            return title;
        int i = 2;
        while (set.Models.Any(m => m.Title == $"{title} {i}"))
            i++;
        return $"{title} {i}";
    }

    /// <summary>Kilograms a thing like this weighs in the game (<see cref="GameBody.UsualMass"/>): by its size and what its sides are made of.</summary>
    public static float UsualMass(OwnModel model, Vector3? size = null)
    {
        var box = size ?? (model.Shape is { } s ? new Vector3(s.Width, s.Height, s.Depth) : new Vector3(50));
        var first = model.Materials.FirstOrDefault();
        return GameBody.UsualMass(box, (first?.Game is { } g ? GameMaterials.Of(g)?.Physics : first?.Physics) ?? "stn");
    }

    /// <summary>Saves the changed settings of a model (found by its name).</summary>
    public static void Update(EckProject project, OwnModel model)
    {
        if (model.Shape?.Problem() is { } bad)
            throw new ArgumentException(bad);
        if (!float.IsFinite(model.Scale) || model.Scale is <= 0 or > 100_000)
            throw new ArgumentException("Масштаб — больше нуля");
        if (model.Mass is { } mass && (!float.IsFinite(mass) || mass is < 0.01f or > 10_000))
            throw new ArgumentException("Масса — от 0,01 до 10 000 кг");
        var set = Load(project);
        int at = set.Models.FindIndex(m => m.Name.Equals(model.Name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            throw new InvalidOperationException($"Своей модели «{model.Name}» в проекте нет");
        set.Models[at] = model;
        Save(project, set);
    }

    /// <summary>A picture of the user's for a surface: copied beside the model. Returns its path in the project.</summary>
    public static string TakePicture(EckProject project, OwnModel model, string file)
    {
        var data = System.IO.File.ReadAllBytes(file);
        ImageOps.Load(data);
        var dir = project.ScenePath($"{Folder}/{SafeFiles.SafeFileName(model.Name)}");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, SafeFiles.SafeFileName(Path.GetFileNameWithoutExtension(file)) + Path.GetExtension(file).ToLowerInvariant());
        if (!Path.GetFullPath(file).Equals(target, StringComparison.OrdinalIgnoreCase))
            SafeFiles.WriteAllBytes(target, data);
        return project.RelativePath(target);
    }

    /// <summary>Takes a model out of the project; its files go to <c>backups/</c>. False — there was none.</summary>
    public static bool Remove(EckProject project, string name)
    {
        var set = Load(project);
        if (set.Find(name) is not { } model)
            return false;
        set.Models.Remove(model);
        Save(project, set);
        var dir = project.ScenePath($"{Folder}/{SafeFiles.SafeFileName(model.Name)}");
        if (Directory.Exists(dir))
        {
            Directory.CreateDirectory(project.BackupDirectory);
            var to = Path.Combine(project.BackupDirectory, $"{Path.GetFileName(dir)}.{DateTime.Now:yyyyMMdd-HHmmss}");
            if (!Directory.Exists(to))
                Directory.Move(dir, to);
        }
        Log.Info("models", $"Своя модель «{model.Title}» ({model.Name}) убрана из проекта");
        project.Note($"Своя модель «{model.Title}» убрана");
        return true;
    }

    private static void Retire(EckProject project, string? relative)
    {
        if (relative == null || project.ScenePath(relative) is var file && !System.IO.File.Exists(file))
            return;
        Directory.CreateDirectory(project.BackupDirectory);
        System.IO.File.Copy(file, Path.Combine(project.BackupDirectory,
            $"{Path.GetFileName(Path.GetDirectoryName(file))}.{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(file)}"), overwrite: true);
    }

    // ---------------------------------------------------------------- the model as the game stands it

    /// <summary>The model in the game's space: centimetres, Y up, the middle of its bottom at the origin.</summary>
    public static SourceModel Source(EckProject? project, OwnModel model)
    {
        if (model.Shape is { } shape)
            return Shapes.Build(shape);
        if (model.File == null || project == null)
            throw new InvalidDataException($"У модели «{model.Title}» нет ни файла, ни формы");
        var file = project.ScenePath(model.File);
        if (!System.IO.File.Exists(file))
            throw new FileNotFoundException($"Файла {model.File} в проекте нет", file);
        var source = ModelFiles.Read(file);
        var turn = model.Up switch
        {
            // the axis up of the file becomes Y (a turn, not a mirror)
            "z" => Matrix4x4.CreateRotationX(-MathF.PI / 2),
            "x" => Matrix4x4.CreateRotationZ(MathF.PI / 2),
            _ => Matrix4x4.Identity,
        };
        source = source.Transformed(Matrix4x4.CreateScale(model.Scale) * turn * Matrix4x4.CreateRotationY(model.Turn * MathF.PI / 180f));
        var (min, max) = source.Bounds();
        return source.Transformed(Matrix4x4.CreateTranslation(-(min.X + max.X) / 2, -min.Y, -(min.Z + max.Z) / 2));
    }

    /// <summary>One model for the game with the textures its own pictures need.</summary>
    public static (RfcFile File, List<(string Name, byte[] Data)> Textures) Build(GameData game, EckProject? project, OwnModel model, List<string>? problems = null)
    {
        var source = Source(project, model);
        var textures = new List<(string, byte[])>();
        var made = new List<(string Name, RfcMaterial? Record)>();
        var materialOf = new int[source.Materials.Count];
        for (int i = 0; i < source.Materials.Count; i++)
        {
            var slot = source.Materials[i].Name;
            var own = model.Materials.Find(m => m.Slot == slot) ?? (i < model.Materials.Count ? model.Materials[i] : new OwnMaterial { Slot = slot, Game = GameMaterials.Default });
            var (name, record) = Material(game, project, model, own, textures, problems);
            int at = made.FindIndex(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = made.Count;
                made.Add((name, record));
            }
            materialOf[i] = at;
            LayPicture(source, i, model, own);
        }
        for (int i = 0; i < source.Triangles.Count; i++)
            source.Triangles[i] = source.Triangles[i] with { Material = materialOf[source.Triangles[i].Material] };
        return (GameModel.Build(source, model.Name, made, new GameModelOptions(model.Solid, Mass: model.Mass)), textures);
    }

    /// <summary>
    /// The picture of a game material (a stone, planks) repeats over any size: it is laid by centimetres, on the side of
    /// the box each face looks to. An own picture stays as the file's coordinates put it when the file has them.
    /// </summary>
    private static void LayPicture(SourceModel source, int material, OwnModel model, OwnMaterial own)
    {
        float size = own.Size > 0 ? own.Size : own.Game != null ? GameMaterials.Of(own.Game)?.Size ?? GameMaterials.DefaultSize : GameMaterials.DefaultSize;
        bool shape = model.Shape != null;
        bool has = source.Triangles.Any(t => t.Material == material && t.A.Uv >= 0);
        if (!shape && has && (own.Game == null || own.KeepUv))
            return;
        for (int i = 0; i < source.Triangles.Count; i++)
        {
            var t = source.Triangles[i];
            if (t.Material != material)
                continue;
            var (a, b, c) = (source.Positions[t.A.Position], source.Positions[t.B.Position], source.Positions[t.C.Position]);
            var normal = Vector3.Cross(b - a, c - a);
            var along = Vector3.Abs(normal);
            SourceCorner Lay(SourceCorner corner)
            {
                var p = source.Positions[corner.Position];
                // a shape has its coordinates in centimetres already
                var uv = shape && corner.Uv >= 0 ? source.Uvs[corner.Uv]
                    : along.Y >= along.X && along.Y >= along.Z ? new Vector2(p.X, normal.Y >= 0 ? -p.Z : p.Z)
                    : along.X >= along.Z ? new Vector2(normal.X >= 0 ? -p.Z : p.Z, p.Y)
                    : new Vector2(normal.Z >= 0 ? p.X : -p.X, p.Y);
                source.Uvs.Add(uv / size);
                return corner with { Uv = source.Uvs.Count - 1 };
            }
            source.Triangles[i] = new SourceTriangle(Lay(t.A), Lay(t.B), Lay(t.C), t.Material);
        }
    }

    private static (string Name, RfcMaterial? Record) Material(GameData game, EckProject? project, OwnModel model, OwnMaterial own, List<(string, byte[])> textures, List<string>? problems)
    {
        if (own.Game is { } wanted)
        {
            if (GameMaterials.Find(game, wanted) is { } record)
                return (record.Name.Text, game.LibraryMaterials.ContainsKey(wanted) ? null : record);
            problems?.Add($"«{model.Title}»: материала «{wanted}» в этой версии игры нет");
            return ("_dark", null);
        }
        byte[]? Bytes(string? relative)
        {
            if (relative == null)
                return null;
            if (project?.ScenePath(relative) is { } file && System.IO.File.Exists(file))
                return System.IO.File.ReadAllBytes(file);
            problems?.Add($"«{model.Title}»: картинки {relative} в проекте нет");
            return null;
        }
        string? Texture(byte[]? picture, RfiWriter.NewKind kind, char letter, Func<byte[], int, int, byte[]>? change = null, string settings = "")
        {
            if (picture == null)
                return null;
            var key = Hash([.. picture, .. Encoding.UTF8.GetBytes($"{Version}|{kind}|{settings}")]);
            // fifteen letters: «eck», eleven of the hash, the kind as in the game's names (d, n, s)
            var name = "eck" + key[..11] + letter;
            if (textures.All(t => t.Item1 != name))
                textures.Add((name, Cached(project!, name + ".rfi", () =>
                {
                    var (rgba, w, h) = ImageOps.Load(picture);
                    return RfiWriter.New(kind, change?.Invoke(rgba, w, h) ?? rgba, w, h);
                })));
            return name;
        }
        var colour = Texture(Bytes(own.Picture), own.Cutout ? RfiWriter.NewKind.ColourAlpha : RfiWriter.NewKind.Colour, 'd');
        var normal = Texture(Bytes(own.Normal), RfiWriter.NewKind.Normal, 'n');
        var rough = Bytes(own.Rough);
        float roughness = Math.Clamp(own.Roughness, 0f, 1f), metal = Math.Clamp(own.Metal, 0f, 1f);
        string? specular = null;
        if (rough != null || metal > 0.01f)
        {
            // the game's picture of a surface: red — the strength of its highlight, green — gloss, blue — metal
            string settings = FormattableString.Invariant($"{roughness:0.###}|{metal:0.###}");
            byte[] Surface(byte[] rgba, int w, int h)
            {
                var s = new byte[rgba.Length];
                for (int i = 0; i < s.Length; i += 4)
                {
                    s[i] = 255;
                    s[i + 1] = (byte)MathF.Round(255 * (1 - (rough != null ? rgba[i + 1] / 255f : 1) * roughness));
                    s[i + 2] = (byte)MathF.Round((rough != null ? rgba[i + 2] : 255) * metal);
                    s[i + 3] = 255;
                }
                return s;
            }
            specular = Texture(rough ?? Plain, RfiWriter.NewKind.Specular, 's', Surface, settings);
        }
        float gloss = specular != null ? 1f : 1 - roughness;
        var tint = Colour(own.Colour);
        var id = Hash(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{colour}|{normal}|{specular}|{own.Colour}|{gloss:0.###}|{own.Physics}|{own.Cutout}|{own.TwoSided}")));
        var made = GameMaterials.Make("eck" + id[..12], tint, new GameMaterials.Pictures(colour, normal, specular), gloss, own.Physics, own.Cutout && colour != null, own.TwoSided);
        return (made.Name.Text, made);
    }

    /// <summary>A white picture of 4 × 4 (PNG): the ground of a surface that is the same all over.</summary>
    private static readonly byte[] Plain = Export.TextureExport.EncodePng(Enumerable.Repeat((byte)255, 64).ToArray(), 4, 4);

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>Encoding a picture takes seconds: a ready one is kept in <c>builds/textures</c> under its name (the name is its contents).</summary>
    private static byte[] Cached(EckProject project, string name, Func<byte[]> make)
    {
        var dir = Path.Combine(project.BuildDirectory, "textures");
        var file = Path.Combine(dir, name);
        if (System.IO.File.Exists(file) && System.IO.File.ReadAllBytes(file) is { Length: > RfiHeader.Size } ready && RfiHeader.LooksLikeRfi(ready))
            return ready;
        var data = make();
        try
        {
            Directory.CreateDirectory(dir);
            SafeFiles.WriteAllBytes(file, data);
        }
        catch (IOException ex)
        {
            Log.Warn("models", $"Готовая текстура не сохранена в {dir}: {ex.Message}");
        }
        return data;
    }

    /// <summary>«#rrggbb» → 0…1.</summary>
    public static Vector3 Colour(string hex)
    {
        var t = hex.TrimStart('#');
        return t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)
            ? new Vector3((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f) : Vector3.One;
    }

    public static string Hex(Vector3 c)
    {
        static int B(float x) => (int)MathF.Round(Math.Clamp(x, 0f, 1f) * 255);
        return $"#{B(c.X):x2}{B(c.Y):x2}{B(c.Z):x2}";
    }

    // ---------------------------------------------------------------- everything at once

    /// <summary>All the project's own models and their textures; what does not build is told in <see cref="OwnFiles.Problems"/>.</summary>
    public static OwnFiles BuildAll(GameData game, EckProject project)
    {
        var set = Load(project);
        if (set.Models.Count == 0)
            return OwnFiles.None;
        var models = new List<(OwnModel, byte[])>();
        var textures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        foreach (var model in set.Models)
        {
            try
            {
                var (file, own) = Build(game, project, model, problems);
                models.Add((model, RfcWriter.Write(file)));
                foreach (var (name, data) in own)
                    textures[name] = data;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or EckFormatException or JsonException)
            {
                problems.Add($"«{model.Title}»: {ex.Message}");
            }
        }
        return new OwnFiles(models, textures.Select(t => (t.Key, t.Value)).ToList(), problems);
    }

    /// <summary>Shows the project's models to the editor: as packages of the game, in memory (null project — none).</summary>
    public static OwnFiles Show(GameData game, EckProject? project)
    {
        var files = project == null ? OwnFiles.None : BuildAll(game, project);
        Put(game, files);
        return files;
    }

    /// <summary>Puts built files beside the game's; returns the names of the models that changed.</summary>
    public static IReadOnlyList<string> Put(GameData game, OwnFiles files)
    {
        foreach (var p in files.Problems)
            Log.Warn("models", p);
        return game.SetOwn(files.Models.Select(m => (m.Model.Name, m.Data)).ToList(), files.Textures.ToList());
    }

    /// <summary>The project's models as package changes for a test copy or a mod.</summary>
    public static List<BuiltLevel> BuildModels(GameData game, EckProject project, List<string>? problems = null)
    {
        var files = BuildAll(game, project);
        problems?.AddRange(files.Problems);
        var list = files.Models.Select(m => new BuiltLevel(File, new AssetPath(GameData.OwnModels, m.Model.Name), m.Data, 1) { Title = $"Своя модель «{m.Model.Title}»" }).ToList();
        list.AddRange(files.Textures.Select(t => new BuiltLevel(File, new AssetPath(GameData.OwnTextures, t.Name), t.Data, 1) { Title = "Картинка своей модели" }));
        return list;
    }
}
