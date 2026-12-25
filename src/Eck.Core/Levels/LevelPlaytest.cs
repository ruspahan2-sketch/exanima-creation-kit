using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rpk;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>A level scene exported for a playtest or a mod: the game file it replaces and its new bytes.</summary>
public sealed record BuiltLevel(string SceneFile, AssetPath Target, byte[] Data, int Objects)
{
    /// <summary>Entries of the same package to leave out of the copy (e.g. the original level's ".rft").</summary>
    public IReadOnlyList<string> RemoveEntries { get; init; } = [];
    /// <summary>What the change is, for the mod's list (null: «Уровень …»).</summary>
    public string? Title { get; init; }
    /// <summary>A new entry: of a package of the kit's own (<see cref="GameData.OwnModels"/>), or one more in a package of the game (<see cref="Adds"/>).</summary>
    public bool IsNew => Adds || GameData.IsOwn(Target.Package);
    /// <summary>One more entry in a package of the game: the model of an own item — the game looks for those in Objects.rpk only (FUN_1000e66d0).</summary>
    public bool Adds { get; init; }
    /// <summary>The level this one is an edit of when it is not <see cref="Target"/> (put in place of the first one); null — the same.</summary>
    public AssetPath? From { get; init; }
    /// <summary>What of the level's ground is the project's, as it is in the editor now (<see cref="Levels.Ground.Changes"/>); null — as the project keeps it.</summary>
    public byte[]? Ground { get; init; }
    /// <summary>A level file of the game (not a model, a sound, the item base).</summary>
    public bool IsLevel => !IsNew && Target.Package.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase) && Target.Inner == null &&
        Target.Entry.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Exports a project's level scenes and turns them into package changes of a playtest copy.</summary>
public static class LevelPlaytest
{
    /// <summary>Exports the given scenes (project-relative files) that are levels; free scenes are skipped.</summary>
    public static List<BuiltLevel> Build(GameData game, EckProject project, IEnumerable<string> sceneFiles)
    {
        var built = new List<BuiltLevel>();
        foreach (var rel in sceneFiles)
        {
            var scene = SceneDocument.Load(project.ScenePath(rel));
            if (scene.Level?.SourceRef is not { } source)
                continue;
            if (source.Inner != null)
                throw new InvalidDataException($"Сцена «{scene.Name}»: уровень во вложенном пакете не поддерживается ({source})");
            var other = built.FirstOrDefault(b => b.Target.Equals(source));
            if (other != null)
                throw new InvalidDataException($"Сцены «{other.SceneFile}» и «{rel}» обе заменяют {source} — оставьте одну.");
            var data = LevelScene.Export(scene, game.Read(source));
            built.Add(new BuiltLevel(rel, source, data, scene.Objects.Count));
            Log.Info("level", $"Сцена «{scene.Name}» собрана как {source}: {scene.Objects.Count} объектов, {data.Length:N0} байт");
        }
        return built;
    }

    /// <summary>
    /// The project's edited levels (whole files from <c>levels/</c>), added to <paramref name="built"/>; a level that is
    /// already there (from a scene) is an error — one version per level. The edited start room is not among them: it
    /// goes in place of exanima01 only when the playtest starts in it (<see cref="StartRoomFrom"/>).
    /// </summary>
    public static List<BuiltLevel> AddProjectLevels(EckProject project, List<BuiltLevel> built)
    {
        foreach (var entry in project.Levels)
        {
            if (entry.SourceRef is not { } source || source.Inner != null)
                throw new InvalidDataException($"Правка уровня {entry.Source}: путь уровня не понят");
            if (StartRoomLevel.IsProjectSource(source))
                continue;
            var path = project.LevelPath(entry);
            if (!File.Exists(path))
            {
                Log.Warn("level", $"Правка уровня {source}: файла {entry.File} нет — уровень остаётся как в игре");
                continue;
            }
            if (built.FirstOrDefault(b => b.Target.Equals(source)) is { } other)
                throw new InvalidDataException($"Уровень {source} заменяют и «{other.SceneFile}», и правка {entry.File} — оставьте одно.");
            built.Add(FromFile(entry.File, source, File.ReadAllBytes(path)));
        }
        return built;
    }

    /// <summary>
    /// The start room for a playtest: the project's edited room when it has one (<c>levels/startroom.rfc</c>), else the
    /// room as the kit builds it. <paramref name="edited"/> — the room's bytes as they are in the editor now (unsaved
    /// edits), taken first. <paramref name="opponent"/> — for the kit's own room and for one saved before 0.9.50; an edited
    /// room has the creatures it has.
    /// </summary>
    /// <param name="source">Which of the kit's levels: the room when nothing is said; the island has to be in the project (<see cref="Island.IslandStore.With"/>).</param>
    public static StartRoomLevel StartRoomFrom(GameData game, LevelObjects.Globals globals, EckProject? project, bool opponent,
        byte[]? edited = null, AssetPath? source = null)
    {
        var from = source ?? StartRoomLevel.ProjectSource;
        if (edited == null && project?.FindLevel(from) is { } entry)
            edited = File.ReadAllBytes(project.LevelPath(entry));
        if (edited == null && StartLevels.IsIsland(from))
            throw new InvalidDataException("Острова нет в проекте");
        return edited != null
            ? StartRoomLevel.FromFile(game, globals, CreatureRecords.Separate(from, edited), opponent, from)
            : StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: opponent));
    }

    /// <summary>A level file to put in place of <paramref name="source"/> (checked to read as a level).</summary>
    public static BuiltLevel FromFile(string from, AssetPath source, byte[] data)
    {
        var doc = new LevelDocument(source, data);
        if (doc.Separated > 0)
            data = doc.Write();
        int objects = doc.Placements.Count() + doc.Instances.Count;
        Log.Info("level", $"Уровень {source} из {from}: обстановки {doc.Placements.Count()}, объектов базы {doc.Instances.Count}, {data.Length:N0} байт");
        return new BuiltLevel(from, source, data, objects);
    }

    /// <summary>Package overrides that put the built levels into the playtest copy (one rebuilt package each).</summary>
    public static List<PackageOverride> Overrides(IEnumerable<BuiltLevel> levels) =>
        levels.GroupBy(l => l.Target.Package, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var replace = g.ToDictionary(l => l.Target.Entry, l => l.Data, StringComparer.OrdinalIgnoreCase);
                var adds = g.Where(l => l.Adds).Select(l => l.Target.Entry).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (GameData.IsOwn(g.Key))
                    return PackageOverride.New(g.Key, replace);
                var remove = g.SelectMany(l => l.RemoveEntries).Where(r => !replace.ContainsKey(r))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return new PackageOverride(g.Key, archive =>
                {
                    foreach (var name in replace.Keys)
                    {
                        if (archive.Entries.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) == adds.Contains(name))
                            throw new InvalidDataException(adds.Contains(name) ? $"В пакете {g.Key} уже есть запись {name}" : $"В пакете {g.Key} нет записи {name}");
                    }
                    foreach (var name in remove.Where(r => archive.Entries.Any(e => string.Equals(e.Name, r, StringComparison.OrdinalIgnoreCase))))
                        Log.Info("level", $"Из копии убрана запись {g.Key}/{name}");
                    return RpkWriter.Rebuild(archive, replace, remove);
                });
            })
            .ToList();
}
