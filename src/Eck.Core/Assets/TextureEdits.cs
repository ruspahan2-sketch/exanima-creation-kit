using System.Security.Cryptography;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Assets;

/// <summary>A game texture the project replaces with its own picture.</summary>
public sealed class TextureEdit
{
    public string Package { get; set; } = "";
    public string Entry { get; set; } = "";
    /// <summary>The picture, relative to the project folder (<c>textures/…</c>).</summary>
    public string Image { get; set; } = "";
    /// <summary>The game texture's size when it was replaced (the picture is scaled to it).</summary>
    public int Width { get; set; }
    public int Height { get; set; }

    public AssetPath Path => new(Package, Entry);
}

/// <summary>The project's replaced textures (<c>textures/edits.json</c>).</summary>
public sealed class TextureEditSet
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<TextureEdit> Textures { get; set; } = new();

    public TextureEdit? Find(AssetPath path) =>
        Textures.FirstOrDefault(t => string.Equals(t.Package, path.Package, StringComparison.OrdinalIgnoreCase) &&
                                     string.Equals(t.Entry, path.Entry, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Own pictures in place of game textures (spec §5.2, §12.1). The picture is kept in the project as given; for a test
/// copy or a mod it is turned into a texture file of the same size, format and mip chain as the game's (the game's
/// header is kept, <see cref="RfiWriter"/>), so the game reads it like its own. The texture changes everywhere the
/// game uses it. The game's files are never touched.
/// </summary>
public static class TextureEdits
{
    public const string File = "textures/edits.json";
    public const string Folder = "textures";
    public static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".tga", ".gif", ".psd"];

    public static TextureEditSet Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new TextureEditSet();
        var set = EckJson.Load<TextureEditSet>(path);
        if (set.Format > TextureEditSet.CurrentFormat)
            throw new InvalidDataException($"{File}: формат {set.Format} новее, чем знает комплект ({TextureEditSet.CurrentFormat})");
        return set;
    }

    public static void Save(EckProject project, TextureEditSet set)
    {
        var path = project.ScenePath(File);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        set.Textures.Sort((a, b) => string.Compare(a.Path.ToString(), b.Path.ToString(), StringComparison.OrdinalIgnoreCase));
        if (set.Textures.Count == 0)
        {
            if (System.IO.File.Exists(path))
            {
                EckJson.Save(path, set, project.BackupDirectory);
                System.IO.File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, set, project.BackupDirectory);
    }

    /// <summary>Why the game's texture cannot be replaced (null: it can).</summary>
    public static string? CannotReplace(GameData game, AssetPath path)
    {
        if (path.Inner != null)
            return "текстура внутри вложенного пакета — такие не заменяются";
        if (game.FindEntry(path) == null)
            return $"в игре нет {path}";
        if (game.DetectKind(path) != AssetKind.Texture)
            return $"{path} — не текстура RFI";
        try
        {
            return RfiWriter.CannotReplace(RfiTexture.Parse(game.Read(path)));
        }
        catch (EckFormatException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Replaces the game texture <paramref name="path"/> with the picture <paramref name="imageFile"/>: the picture is
    /// read (it must be a picture), copied into the project's <c>textures/</c> and remembered. The previous picture of
    /// this texture goes to <c>backups/</c>.
    /// </summary>
    public static TextureEdit Replace(GameData game, EckProject project, AssetPath path, string imageFile)
    {
        if (CannotReplace(game, path) is { } why)
            throw new InvalidOperationException($"Текстуру {path} заменить нельзя: {why}");
        var ext = System.IO.Path.GetExtension(imageFile).ToLowerInvariant();
        if (!PictureExtensions.Contains(ext))
            throw new InvalidDataException($"Нужна картинка {string.Join(", ", PictureExtensions)}, а не «{ext}»");
        var bytes = System.IO.File.ReadAllBytes(imageFile);
        var (_, pw, ph) = ImageOps.Load(bytes);
        var tex = RfiTexture.Parse(game.Read(path));
        var set = Load(project);
        var edit = set.Find(path);
        if (edit != null)
            Retire(project, edit);
        else
            set.Textures.Add(edit = new TextureEdit { Package = path.Package, Entry = path.Entry });
        var package = System.IO.Path.GetFileNameWithoutExtension(path.Package);
        var name = SafeFiles.SafeFileName(System.IO.Path.GetFileNameWithoutExtension(path.Entry).Length > 0
            ? System.IO.Path.GetFileNameWithoutExtension(path.Entry) : path.Entry);
        edit.Image = $"{Folder}/{SafeFiles.SafeFileName(package)}/{name}{ext}";
        edit.Width = tex.Width;
        edit.Height = tex.Height;
        var target = project.ScenePath(edit.Image);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        SafeFiles.WriteAllBytes(target, bytes);
        Save(project, set);
        var scaled = pw != tex.Width || ph != tex.Height ? $", картинка {pw} × {ph} будет приведена к {tex.Width} × {tex.Height}" : "";
        Log.Info("textures", $"Текстура {path} заменена картинкой {System.IO.Path.GetFileName(imageFile)}{scaled}");
        project.Note($"Текстура {path}: своя картинка {System.IO.Path.GetFileName(imageFile)}");
        return edit;
    }

    /// <summary>Puts the game's texture back (the picture goes to <c>backups/</c>). False when it was not replaced.</summary>
    public static bool Reset(EckProject project, AssetPath path)
    {
        var set = Load(project);
        if (set.Find(path) is not { } edit)
            return false;
        Retire(project, edit);
        set.Textures.Remove(edit);
        Save(project, set);
        Log.Info("textures", $"Текстура {path} — снова как в игре");
        project.Note($"Текстура {path}: как в игре");
        return true;
    }

    private static void Retire(EckProject project, TextureEdit edit)
    {
        if (string.IsNullOrEmpty(edit.Image))
            return;
        var file = project.ScenePath(edit.Image);
        if (!System.IO.File.Exists(file))
            return;
        Directory.CreateDirectory(project.BackupDirectory);
        var backup = System.IO.Path.Combine(project.BackupDirectory,
            $"{System.IO.Path.GetFileNameWithoutExtension(file)}.{DateTime.Now:yyyyMMdd-HHmmss}{System.IO.Path.GetExtension(file)}");
        System.IO.File.Move(file, backup, overwrite: true);
    }

    /// <summary>The project's picture of a replaced texture (RGBA, rows top-down).</summary>
    public static (byte[] Rgba, int Width, int Height) Picture(EckProject project, TextureEdit edit)
    {
        var file = project.ScenePath(edit.Image);
        if (!System.IO.File.Exists(file))
            throw new FileNotFoundException($"Нет картинки {edit.Image} для текстуры {edit.Path}");
        return ImageOps.Load(System.IO.File.ReadAllBytes(file));
    }

    /// <summary>The texture file the game gets: the game's header, the project's picture.</summary>
    public static byte[] Build(GameData game, EckProject project, TextureEdit edit)
    {
        var tex = RfiTexture.Parse(game.Read(edit.Path));
        var (rgba, w, h) = Picture(project, edit);
        return Cached(project, edit, tex, rgba, w, h);
    }

    /// <summary>
    /// Encoding a large texture takes seconds (block compression), so the result is kept in <c>builds/textures/</c> by
    /// the hash of the picture and of the game's texture header: F5 after F5 does not encode again.
    /// </summary>
    private static byte[] Cached(EckProject project, TextureEdit edit, RfiTexture tex, byte[] rgba, int w, int h)
    {
        var head = new byte[RfiHeader.Size];
        tex.Header.WriteTo(head);
        var image = System.IO.File.ReadAllBytes(project.ScenePath(edit.Image));
        var key = Convert.ToHexString(SHA256.HashData([.. head, .. image, .. BitConverter.GetBytes(Version)]))[..32].ToLowerInvariant();
        var dir = System.IO.Path.Combine(project.Directory, "builds", "textures");
        var file = System.IO.Path.Combine(dir, key + ".rfi");
        if (System.IO.File.Exists(file))
        {
            var data = System.IO.File.ReadAllBytes(file);
            if (data.Length > RfiHeader.Size && data.AsSpan(0, RfiHeader.Size - 4).SequenceEqual(head.AsSpan(0, RfiHeader.Size - 4)))
                return data;
        }
        var built = RfiWriter.Like(tex, rgba, w, h);
        try
        {
            Directory.CreateDirectory(dir);
            SafeFiles.WriteAllBytes(file, built);
        }
        catch (IOException ex)
        {
            Log.Warn("textures", $"Готовая текстура не сохранена в {dir}: {ex.Message}");
        }
        return built;
    }

    /// <summary>Bumped when <see cref="RfiWriter"/> starts writing differently: old cached files are not used.</summary>
    private const int Version = 1;

    /// <summary>The project's replaced textures as package changes for a test copy or a mod.</summary>
    public static List<BuiltLevel> BuildTextures(GameData game, EckProject project, List<string>? problems = null)
    {
        var list = new List<BuiltLevel>();
        foreach (var edit in Load(project).Textures)
        {
            try
            {
                if (CannotReplace(game, edit.Path) is { } why)
                {
                    problems?.Add($"{edit.Path}: {why}");
                    continue;
                }
                var data = Build(game, project, edit);
                var head = RfiHeader.Parse(data);
                if (head.Width != edit.Width || head.Height != edit.Height)
                    problems?.Add($"{edit.Path}: в игре теперь {head.Width} × {head.Height}, а при замене было {edit.Width} × {edit.Height}");
                list.Add(new BuiltLevel(File, edit.Path, data, 1)
                {
                    Title = $"Текстура «{edit.Entry}» ({System.IO.Path.GetFileName(edit.Image)}, {head.Width} × {head.Height})",
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or EckFormatException)
            {
                problems?.Add($"{edit.Path}: {ex.Message}");
            }
        }
        return list;
    }

    /// <summary>What the project's picture becomes: «картинка 300 × 200 → 512 × 512, DXT1 (BC1), с мипами».</summary>
    public static string Describe(RfiTexture game, int pictureWidth, int pictureHeight)
    {
        var size = pictureWidth == game.Width && pictureHeight == game.Height
            ? $"картинка {pictureWidth} × {pictureHeight}"
            : $"картинка {pictureWidth} × {pictureHeight} → {game.Width} × {game.Height}";
        return $"{size}, {RfiFormats.Describe(game.Format)}{(game.Header.HasMips ? ", с мип-уровнями" : "")}";
    }
}
