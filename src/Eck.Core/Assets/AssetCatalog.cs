using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Levels;

namespace Eck.Core.Assets;

/// <summary>A resource of the game as the resource browser lists it.</summary>
public sealed record AssetInfo(AssetPath Path, AssetKind Kind, long Size)
{
    public string Name => Path.Name;
    /// <summary>What the user called an own model of the project; null — a resource of the game.</summary>
    public string? Title { get; init; }
    /// <summary>A level file of Resource.rpk (it has object placements or a level grid).</summary>
    public bool IsLevel { get; init; }
}

/// <summary>
/// Everything the game's packages hold: every entry of the 12 packages with its kind, the materials inside the
/// material libraries (Resource.rpk/*.rml) and which models are levels. Kinds come from the package and the
/// extension (uniform packages: Textures, Apparel… only hold textures), the first bytes are read only where that
/// says nothing — the list of 17 000+ entries is built without reading the 8 GB of data.
/// </summary>
public sealed class AssetCatalog
{
    private AssetCatalog(List<AssetInfo> items) => Items = items;

    public IReadOnlyList<AssetInfo> Items { get; }

    public static AssetCatalog Build(GameData game, CancellationToken cancel = default)
    {
        var levels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var level in LevelScene.FindLevels(game))
                levels.Add(level.Entry);
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException)
        {
            Log.Warn("assets", "Уровни не найдены: " + ex.Message);
        }
        var items = new List<AssetInfo>();
        foreach (var name in game.PackageNames)
        {
            cancel.ThrowIfCancellationRequested();
            Formats.Rpk.RpkArchive archive;
            try
            {
                archive = game.Package(name);
            }
            catch (Exception ex) when (ex is IOException or FileNotFoundException or EckFormatException)
            {
                Log.Warn("assets", $"{name}: {ex.Message}");
                continue;
            }
            bool resource = archive.DisplayName.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase);
            foreach (var e in archive.Entries)
            {
                var path = new AssetPath(archive.DisplayName, e.Name);
                var kind = AssetKinds.Guess(path);
                if (kind == AssetKind.Unknown)
                    kind = AssetKinds.Detect(archive.ReadHead(e, 16));
                items.Add(new AssetInfo(path, kind, e.Size) { IsLevel = resource && kind == AssetKind.Model && levels.Contains(e.Name) });
                if (!game.IsMaterialLibrary(archive.DisplayName, e.Name))
                    continue;
                try
                {
                    foreach (var m in game.Nested(archive.DisplayName, e.Name).Entries)
                        items.Add(new AssetInfo(new AssetPath(archive.DisplayName, e.Name, m.Name), AssetKind.Material, m.Size));
                }
                catch (Exception ex) when (ex is IOException or FileNotFoundException or EckFormatException)
                {
                    Log.Warn("assets", $"{path}: {ex.Message}");
                }
            }
        }
        return new AssetCatalog(items);
    }

    /// <summary>The same list with the project's own models as they are now (0.9.48); their pictures are not listed.</summary>
    public AssetCatalog WithOwn(GameData game, Func<string, string?>? title = null)
    {
        var items = Items.Where(a => !GameData.IsOwn(a.Path.Package)).ToList();
        if (game.OwnPackages.Contains(GameData.OwnModels))
            items.InsertRange(0, game.Package(GameData.OwnModels).Entries.Select(e => new AssetInfo(new AssetPath(GameData.OwnModels, e.Name), AssetKind.Model, e.Size) { Title = title?.Invoke(e.Name) }));
        return new AssetCatalog(items);
    }

    /// <summary>What a package holds, in the user's words.</summary>
    public static string PackageTitle(string package) => Path.GetFileNameWithoutExtension(package).ToLowerInvariant() switch
    {
        "objects" => "Предметы: оружие, щиты, факелы, сундуки, двери",
        "objlib" => "Обстановка: мебель, утварь, мусор",
        "characters" => "Одежда и доспехи (модели)",
        "charext" => "Причёски",
        "components" => "Детали оружия (модели)",
        "componenttex" => "Текстуры деталей оружия",
        "apparel" => "Текстуры одежды и доспехов",
        "emblems" => "Гербы и эмблемы",
        "factories" => "Рецепты сборки оружия",
        "resource" => "Уровни, тело, материалы, базы",
        "sound" => "Звуки и музыка",
        "textures" => "Текстуры",
        "eckmodels" => "Свои модели проекта",
        _ => package,
    };

    /// <summary>The browser's type filter: what a kind is called there.</summary>
    public static string KindGroup(AssetInfo a) => a.IsLevel ? "Уровни" : a.Kind switch
    {
        AssetKind.Model => "Модели",
        AssetKind.Texture or AssetKind.Dds => "Текстуры",
        AssetKind.Sound => "Звуки",
        AssetKind.Material => "Материалы",
        _ => "Прочее",
    };

    public static readonly string[] KindGroups = ["Модели", "Уровни", "Текстуры", "Звуки", "Материалы", "Прочее"];

    /// <summary>
    /// Whether an asset's path ("Objlib.rpk/stair stna a300") has every word of <paramref name="search"/> (words
    /// between spaces, any case); a word may name alternatives with «|»: "stair|ramp" takes either.
    /// </summary>
    public static bool Matches(AssetInfo a, string? search)
    {
        var path = a.Title == null ? a.Path.ToString() : $"{a.Path} {a.Title}";
        foreach (var word in (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var alternatives = word.Split('|', StringSplitOptions.RemoveEmptyEntries);
            if (alternatives.Length > 0 && !alternatives.Any(w => path.Contains(w, StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Stairs, ramps, ladders and steps of the game: models of Objlib.rpk the game's levels place as furniture
    /// (placements) — "stair stna a300" 11 times in exanima07, "ladder wdo1 a01" in 8 levels, "ramp01_a" in exanima01
    /// (<c>eck usage</c>). The browser's «Объекты → Лестницы и пандусы» shows them.
    /// </summary>
    public const string StairsSearch = "stair|ramp|ladder|step";
}
