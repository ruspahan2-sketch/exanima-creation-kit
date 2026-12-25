using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>
/// The ground of a project's levels (0.9.70): beside a level's file (<c>levels/exanima01.rfc</c>) lies what of its ground differs from the game's (<c>levels/exanima01.ground</c>, <see cref="Ground.Changes"/>);
/// a copy of the game gets the whole file, made of the game's own and of that.
/// </summary>
public static class LevelGrounds
{
    public const string Extension = ".ground";

    private static string PathOf(EckProject project, ProjectLevel level) => Path.ChangeExtension(project.LevelPath(level), Extension);

    /// <summary>What the project keeps of a level's ground; null — nothing.</summary>
    public static byte[]? Find(EckProject? project, AssetPath level) =>
        project?.FindLevel(level) is { } entry && PathOf(project, entry) is var path && File.Exists(path) ? File.ReadAllBytes(path) : null;

    /// <summary>Keeps the ground of a level already saved into the project; empty — there is nothing of the project's in it.</summary>
    public static void Keep(EckProject project, ProjectLevel level, byte[] changes) => project.SaveBeside(PathOf(project, level), changes);

    /// <summary>The game's own file of a level's ground; null — it has none.</summary>
    public static byte[]? GameFile(GameData game, AssetPath level) =>
        !StartRoomLevel.IsProjectSource(level) && level with { Entry = Path.ChangeExtension(level.Entry, ".rft") } is var path && game.FindEntry(path) != null ? game.Read(path) : null;

    /// <summary>
    /// The ground of a level as the project has it, to be shown and edited: null — neither the game nor the project has any. A file of the project that does not fit this game is told of in
    /// <paramref name="problem"/> and left out.
    /// </summary>
    public static Ground? Load(GameData game, AssetPath level, byte[]? changes, out byte[]? file, out string? problem)
    {
        file = GameFile(game, level);
        problem = null;
        if (changes is { Length: > 0 })
            try
            {
                return Ground.Apply(file, changes);
            }
            catch (InvalidDataException ex)
            {
                problem = ex.Message;
            }
        return file == null ? null : Ground.Of(file);
    }

    /// <summary>
    /// The grounds of the levels that go into a copy of the game, as its files: a level put in the place of another brings its ground there too. What did not go is told in <paramref name="problems"/>.
    /// With <paramref name="goOn"/> a level he has already been in gets the ground it had then: all else of such a level stands in the save as it was, and whoever was saved where a hill has been
    /// raised since would be inside of it. Those that are another in the project by now are named in <paramref name="old"/>. Returns what every level got, for <see cref="SavesOf.Grounds"/>.
    /// </summary>
    public static Dictionary<string, byte[]> AddTo(GameData game, EckProject? project, List<BuiltLevel> built, List<string> problems, SavedGame? goOn = null, List<string>? old = null)
    {
        var used = new Dictionary<string, byte[]>();
        var then = goOn?.Of?.Grounds;
        bool Been(string level) => then != null && goOn!.Been.Contains(level, StringComparer.OrdinalIgnoreCase);
        // a level that had a ground of its own then, and of which the project has nothing any more
        foreach (var level in then?.Keys.Where(Been) ?? [])
            if (new AssetPath("Resource.rpk", level + ".rfc") is var path && game.FindEntry(path) != null &&
                !built.Any(b => b.IsLevel && Path.GetFileNameWithoutExtension(b.Target.Entry).Equals(level, StringComparison.OrdinalIgnoreCase)))
                built.Add(new BuiltLevel("сохранение", path, game.Read(path), 0));
        foreach (var level in built.Where(b => b.IsLevel).ToList())
        {
            var source = level.From ?? level.Target;
            string name = StartRoomLevel.IsProjectSource(source) ? StartLevels.TitleOf(source) : Path.GetFileNameWithoutExtension(source.Entry), target = Path.GetFileNameWithoutExtension(level.Target.Entry).ToLowerInvariant();
            var changes = level.Ground ?? Find(project, source);
            if (Been(target))
            {
                var was = then!.GetValueOrDefault(target);
                if (!(was ?? []).AsSpan().SequenceEqual(changes ?? []))
                {
                    old?.Add(name);
                    Log.Info("level", $"{name}: земля та, что была у сохранения, а не нынешняя");
                }
                changes = was;
            }
            if (changes is not { Length: > 0 })
                continue;
            try
            {
                var ground = Ground.Apply(GameFile(game, source), changes);
                var data = ground.Write();
                var to = level.Target with { Entry = Path.ChangeExtension(level.Target.Entry, ".rft") };
                built.RemoveAll(b => b.Target.Equals(to));
                built.Add(new BuiltLevel(level.SceneFile, to, data, 0) { Title = $"{name}: земля", Adds = game.FindEntry(to) == null });
                used[target] = changes;
                // the set it is painted with, when that is the kit's own
                if (Island.IslandPalette.Is(ground.File.Palette) && !built.Any(b => b.Target.Equals(Island.IslandPalette.Target)))
                    built.Add(new BuiltLevel(level.SceneFile, Island.IslandPalette.Target, Island.IslandPalette.File(game), 0) { Title = "Набор земли острова", Adds = true });
                Log.Info("level", $"{name}: своя земля в копию, {data.Length:N0} байт");
                // the sheets of its water: furniture of the level, of a model of the kit's own
                if (ground.Pools.Count > 0)
                {
                    int at = built.IndexOf(level);
                    built[at] = level with { Data = GroundWater.Pour(level.Data, ground) };
                    var sheets = GroundWater.ModelsOf(Formats.Rfc.RfcReader.Parse(built[at].Data));
                    foreach (var (entry, file, title) in sheets.Order(StringComparer.Ordinal).Select(m => (new AssetPath(GameData.OwnModels, m), GroundWater.ModelFile(m), "Вода"))
                                 .Concat(GroundWater.Pictures(sheets).Select(p => (new AssetPath(GameData.OwnTextures, p.Name), p.File, p.Title))))
                        if (!built.Any(b => b.Target.Equals(entry)))
                            built.Add(new BuiltLevel(level.SceneFile, entry, file, 0) { Title = title });
                }
            }
            catch (InvalidDataException ex)
            {
                problems.Add($"{name}: {ex.Message}");
            }
        }
        return used;
    }
}
