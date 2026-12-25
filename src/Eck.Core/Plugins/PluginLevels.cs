using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Plugins;

/// <summary>
/// A level for a plugin outside the editor (<c>eck plugins run … --level</c>, API 2): the project's edit of it when
/// the project has one, else the game's; records named «object:12», «placement:3», «creature:0», «light:1» (the number
/// in its list, as the editor's groups and the CLI count them).
/// </summary>
public static class PluginLevels
{
    /// <summary>The level's name as given: «Resource.rpk/exanima02.rfc», «exanima02.rfc» or «exanima02».</summary>
    public static AssetPath SourceOf(string name) =>
        AssetPath.TryParse(name, out var p) ? p
            : new AssetPath("Resource.rpk", name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? name : name + ".rfc");

    /// <summary>Opens the level for editing; <paramref name="from"/> — where it was read from (for the user).</summary>
    public static LevelDocument Open(GameData game, EckProject? project, string name, out string from)
    {
        var source = SourceOf(name);
        if (project?.FindLevel(source) is { } edited)
        {
            from = $"правка проекта «{project.Name}», {edited.File}";
            return new LevelDocument(source, File.ReadAllBytes(project.LevelPath(edited)));
        }
        if (game.FindEntry(source) == null)
            throw new ArgumentException($"Уровня {source} в игре нет");
        from = "игра";
        return new LevelDocument(source, game.Read(source));
    }

    /// <summary>The records of «object:12,placement:3» (spaces and «;» allowed); unknown ones — an error naming them.</summary>
    public static List<object> Records(LevelDocument doc, string? spec)
    {
        var list = new List<object>();
        if (string.IsNullOrWhiteSpace(spec))
            return list;
        foreach (var part in spec.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':');
            if (bits.Length != 2 || !int.TryParse(bits[1], out int n) || n < 0)
                throw new ArgumentException($"«{part}»: нужно вид:номер — object:12, placement:3, creature:0, light:1");
            IReadOnlyList<object> of = bits[0].ToLowerInvariant() switch
            {
                "object" => doc.Instances.Cast<object>().ToList(),
                "placement" => doc.Placements.Cast<object>().ToList(),
                "creature" => doc.Creatures.Cast<object>().ToList(),
                "light" => doc.Lights.Cast<object>().ToList(),
                _ => throw new ArgumentException($"«{part}»: вид «{bits[0]}» — нужен object, placement, creature или light"),
            };
            if (n >= of.Count)
                throw new ArgumentException($"«{part}»: в уровне {of.Count} записей вида {bits[0]} (номера 0–{of.Count - 1})");
            list.Add(of[n]);
        }
        return list;
    }

    /// <summary>
    /// After the plugin: a changed level goes into the project (levels/, as Ctrl+S in the editor). Returns the text for
    /// the user; <paramref name="saved"/> — it was written.
    /// </summary>
    public static string Finish(LevelDocument doc, EckProject? project, out bool saved)
    {
        saved = false;
        if (!doc.Dirty)
            return $"Уровень {doc.Source} плагин не изменил.";
        if (project == null)
            return $"Уровень {doc.Source} изменён плагином (правок {doc.Edits}), но не сохранён: укажите --project <папка проекта>.";
        var entry = project.SaveLevel(doc.Source, doc.Write(), doc.Edits);
        doc.MarkSaved();
        saved = true;
        return $"Уровень {doc.Source} изменён плагином (правок {doc.Edits}) и сохранён в проект «{project.Name}»: {entry.File}. Игра не изменена.";
    }
}
