using System.Security.Cryptography;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The island ready-made: it is put together once for a copy of the game and a build of the kit (some seconds) and kept beside the settings as a project of its own; a project that begins with it gets a copy of
/// that: the level, its ground, its sky, where the player begins, who trades there. From then on it is a level of that project like any other.
/// </summary>
public static class IslandStore
{
    /// <summary>Where the ready-made island is kept; the tests have a place of their own.</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Exanima Creation Kit", "island");

    private static readonly object Making = new();

    /// <summary>Another copy of the game or another build of the kit makes another island.</summary>
    private static string StampOf(GameData game)
    {
        var text = new StringBuilder(typeof(IslandLevel).Assembly.ManifestModule.ModuleVersionId.ToString());
        foreach (var package in new[] { "Resource.rpk", "Objlib.rpk", "Objects.rpk" })
            if (Path.Combine(game.Install.Directory, package) is var file && System.IO.File.Exists(file))
                text.Append('|').Append(new FileInfo(file).Length).Append('|').Append(System.IO.File.GetLastWriteTimeUtc(file).Ticks);
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString())))[..16].ToLowerInvariant();
    }

    // ---------------------------------------------------------------- which islands are the kit's own

    /// <summary>Those of released builds of the kit, as they come out of the game's build 25803178: the level, its ground.</summary>
    private static readonly string[] Released =
    [
        // 0.9.75
        "335c1880e405fda0acb38131d769fea4c3185e8c86ccda9a5fb8b3a0c3b15c09 aac23a90a9fd14f8ae0212155d202296470edb5777175757f25b93fb39cf8950",
    ];

    /// <summary>What the kit has made on this computer, a line for each.</summary>
    private static string MadeFile => Path.Combine(Folder, "made.txt");

    private static string? HashOf(EckProject project)
    {
        if (!In(project))
            return null;
        static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        return $"{Hash(System.IO.File.ReadAllBytes(project.LevelPath(project.FindLevel(StartLevels.Island)!)))} {(LevelGrounds.Find(project, StartLevels.Island) is { } ground ? Hash(ground) : "-")}";
    }

    private static void Remember(EckProject project)
    {
        if (HashOf(project) is not { } hash || System.IO.File.Exists(MadeFile) && System.IO.File.ReadAllLines(MadeFile).Contains(hash))
            return;
        Directory.CreateDirectory(Folder);
        System.IO.File.AppendAllText(MadeFile, hash + "\n");
    }

    /// <summary>The island of a project is one the kit has made, to the last byte: nobody has worked on it, and a better one may take its place.</summary>
    public static bool Untouched(EckProject project)
    {
        try
        {
            return HashOf(project) is { } hash && (Released.Contains(hash) || System.IO.File.Exists(MadeFile) && System.IO.File.ReadAllLines(MadeFile).Contains(hash));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>An island nobody has touched, of an earlier build of the kit, makes room for that of this one; true — it did. The file goes to the project's backups.</summary>
    private static bool Renew(GameData game, LevelObjects.Globals globals, EckProject project, Action<string>? tell)
    {
        if (!Untouched(project))
            return false;
        var ready = Ready(game, globals, tell);
        if (HashOf(ready) == HashOf(project))
            return false;
        var entry = project.SaveLevel(StartLevels.Island, System.IO.File.ReadAllBytes(ready.LevelPath(ready.FindLevel(StartLevels.Island)!)), 0);
        if (LevelGrounds.Find(ready, StartLevels.Island) is { } ground)
            LevelGrounds.Keep(project, entry, ground);
        project.Save();
        Log.Info("island", $"Остров в проекте «{project.Name}» обновлён: вы его не меняли, а комплект собирает его теперь лучше. Прежний файл — в backups");
        return true;
    }

    /// <summary>The kit's own project with nothing but the island in it; made when it is not there. <paramref name="tell"/> hears how far the work is.</summary>
    public static EckProject Ready(GameData game, LevelObjects.Globals globals, Action<string>? tell = null)
    {
        lock (Making)
        {
            var place = Path.Combine(Folder, StampOf(game));
            if (System.IO.File.Exists(Path.Combine(place, "ready")))
                try
                {
                    return EckProject.Load(place);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                {
                    Log.Warn("island", $"Готовый остров не читается и собирается заново: {ex.Message}");
                }
            var started = System.Diagnostics.Stopwatch.StartNew();
            var isle = IslandLevel.Make(game, globals, tell: tell);
            // the islands of earlier builds are of no use to anybody
            if (Directory.Exists(Folder))
                foreach (var old in Directory.GetDirectories(Folder))
                    try
                    {
                        // (but a project may still have one of them)
                        if (System.IO.File.Exists(Path.Combine(old, "ready")))
                            Remember(EckProject.Load(old));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                    {
                        Log.Warn("island", $"Прежний остров не прочитан: {ex.Message}");
                    }
                    finally
                    {
                        Drop(old);
                    }
            Directory.CreateDirectory(place);
            var project = EckProject.Create(place, "Остров", game.Install);
            Put(project, isle);
            Remember(project);
            System.IO.File.WriteAllText(Path.Combine(place, "ready"), string.Join("\n", isle.Notes));
            Log.Info("island", $"Остров собран за {started.Elapsed.TotalSeconds:0.0} с: {isle.Notes[^1]}");
            return project;
        }
    }

    private static void Drop(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("island", $"Прежний остров не убран: {ex.Message}");
        }
    }

    /// <summary>The level itself as the kit makes it.</summary>
    public static byte[] File(GameData game, LevelObjects.Globals globals)
    {
        var ready = Ready(game, globals);
        return System.IO.File.ReadAllBytes(ready.LevelPath(ready.FindLevel(StartLevels.Island)!));
    }

    private static readonly Dictionary<string, IReadOnlyDictionary<string, byte[]>> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a copy of the game that begins on the island has more or otherwise, while nobody has changed the island: the level with its water, its ground, the set it is painted with, by «package/entry». A mod
    /// tells only how its author's differ from these (<see cref="Mods.ModChange.Made"/>); the player's installer makes them out of his own game. <paramref name="keep"/> — the ready-made island of the kit is
    /// used, made when there is none; else nothing is written anywhere.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> Made(GameData game, LevelObjects.Globals globals, bool keep)
    {
        lock (Making)
        {
            string of = $"{game.Install.Directory}|{StampOf(game)}";
            if (Files.TryGetValue(of, out var files))
                return files;
            byte[] level, changes;
            if (keep)
            {
                var ready = Ready(game, globals);
                (level, changes) = (System.IO.File.ReadAllBytes(ready.LevelPath(ready.FindLevel(StartLevels.Island)!)), LevelGrounds.Find(ready, StartLevels.Island)!);
            }
            else
            {
                var isle = IslandLevel.Make(game, globals);
                (level, changes) = (isle.Level, isle.Ground);
            }
            var ground = Ground.Apply(null, changes);
            var first = StoryStart.Level;
            files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                [$"{first.Package}/{first.Entry}".ToLowerInvariant()] = GroundWater.Pour(level, ground),
                [$"{first.Package}/{Path.ChangeExtension(first.Entry, ".rft")}".ToLowerInvariant()] = ground.Write(),
                [$"{IslandPalette.Target.Package}/{IslandPalette.Target.Entry}".ToLowerInvariant()] = IslandPalette.File(game),
            };
            Files.Clear();
            return Files[of] = files;
        }
    }

    /// <summary>Everything an island is goes into a project.</summary>
    public static void Put(EckProject project, IslandLevel isle)
    {
        var entry = project.SaveLevel(StartLevels.Island, isle.Level, 0);
        LevelGrounds.Keep(project, entry, isle.Ground);
        LevelStarts.Keep(project, StartLevels.Island, isle.Start);
        LevelSkies.Keep(project, StartLevels.Island, isle.Sky);
        TradeEdits.Keep(project, StartLevels.Island, isle.TraderNumber, isle.Trader);
        TradeEdits.KeepStart(project, IslandLevel.Money);
        TalkEdits.Save(project, IslandLevel.Words());
        Hero.Keep(project, IslandLevel.Castaway(), null);
        project.Save();
    }

    public static bool In(EckProject? project) => project?.FindLevel(StartLevels.Island) is { } entry && System.IO.File.Exists(project.LevelPath(entry));

    /// <summary>
    /// Lays the island into a project that has none, or has one of an earlier build that nobody has touched. What the project already says of it — a sky, a place of the player, a character of its own — stays.
    /// <paramref name="anew"/> — the project's island goes (its file to the backups) and the kit's comes. True — the island of the project is another one now.
    /// </summary>
    public static bool Lay(GameData game, LevelObjects.Globals globals, EckProject project, Action<string>? tell = null, bool anew = false)
    {
        if (In(project) && !anew)
            return Renew(game, globals, project, tell);
        // (the money of the beginning is the project's own word when it has said anything of trade)
        bool trades = System.IO.File.Exists(project.ScenePath(TradeEdits.RelativePath));
        var ready = Ready(game, globals, tell);
        var from = ready.FindLevel(StartLevels.Island) ?? throw new InvalidDataException("В готовом острове нет уровня");
        var entry = project.SaveLevel(StartLevels.Island, System.IO.File.ReadAllBytes(ready.LevelPath(from)), 0);
        if (LevelGrounds.Find(ready, StartLevels.Island) is { } ground)
            LevelGrounds.Keep(project, entry, ground);
        if (anew || LevelStarts.Find(project, StartLevels.Island) == null)
            LevelStarts.Keep(project, StartLevels.Island, LevelStarts.Find(ready, StartLevels.Island));
        if (anew || LevelSkies.Find(project, StartLevels.Island) == null)
            LevelSkies.Keep(project, StartLevels.Island, LevelSkies.Find(ready, StartLevels.Island));
        if (anew || TradeEdits.Of(project, StartLevels.Island).Count == 0)
            foreach (var t in TradeEdits.Of(ready, StartLevels.Island))
                TradeEdits.Keep(project, StartLevels.Island, Convert.ToUInt32(t.Creature, 16), t);
        if (anew || TalkEdits.Load(project).All(t => t.Id != IslandLevel.TalkId))
            TalkEdits.Save(project, IslandLevel.Words());
        if (anew || !trades)
            TradeEdits.KeepStart(project, IslandLevel.Money);
        // a project whose character is the game's own plain one: the man from the wreck
        if (Hero.IsPlain(Hero.Load(project)))
            Hero.Keep(project, IslandLevel.Castaway(), null);
        project.Save();
        Log.Info("island", $"Остров лёг в проект «{project.Name}»");
        return true;
    }

    /// <summary>A project with the island in it: that one, when there is one (it gets the island), else the kit's own.</summary>
    public static EckProject With(GameData game, LevelObjects.Globals globals, EckProject? project, Action<string>? tell = null)
    {
        if (project == null)
            return Ready(game, globals, tell);
        Lay(game, globals, project, tell);
        return project;
    }
}
