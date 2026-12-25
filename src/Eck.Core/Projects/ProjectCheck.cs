using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Net;
using Eck.Core.Physics;
using Eck.Core.Powers;
using Eck.Core.Rules;
using Eck.Core.Talk;

namespace Eck.Core.Projects;

public enum CheckSeverity { Error, Warning, Info }

/// <summary>One line of a project check: how bad, where (a level, «Предметы», …) and what.</summary>
public sealed record ProjectIssue(CheckSeverity Severity, string Where, string Text)
{
    public string Mark => Severity switch { CheckSeverity.Error => "Ошибка", CheckSeverity.Warning => "Внимание", _ => "Проверено" };
    public override string ToString() => $"{Mark}: {Where} — {Text}";
}

public sealed class ProjectCheckResult
{
    public List<ProjectIssue> Issues { get; } = new();
    public int Errors => Issues.Count(i => i.Severity == CheckSeverity.Error);
    public int Warnings => Issues.Count(i => i.Severity == CheckSeverity.Warning);
    public bool Ok => Errors == 0;

    public string Summary => Errors == 0 && Warnings == 0
        ? "Проект в порядке: ошибок и предупреждений нет."
        : $"Ошибок: {Errors}, предупреждений: {Warnings}.";

    /// <summary>Errors first, then warnings, then what was checked.</summary>
    public IEnumerable<ProjectIssue> Ordered => Issues.OrderBy(i => i.Severity);

    internal void Add(CheckSeverity s, string where, string text) => Issues.Add(new ProjectIssue(s, where, text));
}

/// <summary>
/// Checks a project before a playtest or a mod build (ТЗ §13.2 «проверка зависимостей», «проверка ошибок»): its edited
/// levels (templates and models the objects need, Objlib models of the placements, passages of the exits and arrivals,
/// memory bits, trigger names and scripts, door openers), its scenes, item, power, physics, AI and network files, and the
/// game version it was made for. A level is compared with the game's own: only problems the project brought are shown
/// (the game's levels have a few of their own, e.g. the door L131 of exanima01 with the missing opener L132).
/// Reads only; changes nothing.
/// </summary>
public static class ProjectCheck
{
    public static ProjectCheckResult Run(GameData game, EckProject project)
    {
        var r = new ProjectCheckResult();
        ItemEdits.Show(game, project);
        var globals = LevelObjects.Globals.Load(game);
        // what another editor saved meanwhile is checked too; who else has the project open (0.9.41)
        project.Refresh();
        if (ProjectLock.Other(project.Directory) is { } other)
            r.Add(CheckSeverity.Warning, "Проект", $"проект открыт и в другом редакторе: {ProjectLock.Describe(other)} — правьте разные уровни; " +
                                                   "уровень, изменённый другим после открытия, комплект без второго Ctrl+S не перезапишет");
        GameVersion(game, project, r);
        Levels(game, project, globals, r);
        Content(game, project, r);
        Scripts(project, r);
        return r;
    }

    /// <summary>The project's script library (0.9.37): each script checked as a trigger's script is; where it stands.</summary>
    private static void Scripts(EckProject project, ProjectCheckResult r)
    {
        var scripts = ProjectScripts.List(project);
        if (scripts.Count == 0)
            return;
        int used = 0;
        foreach (var s in scripts)
        {
            string where = $"Скрипт «{s.Name}»";
            if (!TriggerTemplates.IsValidScript(s.Text))
            {
                r.Add(CheckSeverity.Error, where, "в тексте есть знаки, которых игра в скриптах триггеров не читает (нужна латиница)");
                continue;
            }
            foreach (var p in ScriptCheck.Check(s.Text))
                r.Add(p.Level == ScriptProblemLevel.Error ? CheckSeverity.Error : CheckSeverity.Warning, where, p.Text);
            if (ProjectScripts.Uses(project, s.Text).Count > 0)
                used++;
        }
        r.Add(CheckSeverity.Info, "Скрипты проекта",
              $"{scripts.Count} {ModBuilder.Plural(scripts.Count, "скрипт", "скрипта", "скриптов")} в папке scripts, в триггерах уровней проекта стоят {used}");
    }

    private static void GameVersion(GameData game, EckProject project, ProjectCheckResult r)
    {
        const string where = "Проект";
        var have = game.Install.Version;
        if (project.Game?.Sha256 is { Length: > 0 } sha && !string.Equals(sha, have.Sha256, StringComparison.OrdinalIgnoreCase))
            r.Add(CheckSeverity.Warning, where, $"проект сделан для другой версии игры ({project.Game.Version ?? "неизвестной"}), сейчас — {have.Label}: " +
                                                "уровни и предметы могли поменяться, проверьте их в игре (F5)");
        else
            r.Add(CheckSeverity.Info, where, $"версия игры {have.Label}");
        if (Version.TryParse(project.KitVersion, out var made) && Version.TryParse(KitInfo.Version, out var kit) && made > kit)
            r.Add(CheckSeverity.Warning, where, $"проект сохранён более новым редактором ({project.KitVersion}, этот — {KitInfo.Version}): часть данных может не читаться");
    }

    private static void Levels(GameData game, EckProject project, LevelObjects.Globals globals, ProjectCheckResult r)
    {
        // the levels as the project has them: its own edited files, else the game's
        var edited = new Dictionary<string, RfcFile>(StringComparer.OrdinalIgnoreCase);
        var checkedLevels = new List<(ProjectLevel Entry, AssetPath Source, RfcFile Level)>();
        foreach (var entry in project.Levels)
        {
            string where = $"Уровень {entry.Source}";
            if (entry.SourceRef is not { } source)
            {
                r.Add(CheckSeverity.Error, where, "путь уровня не понят");
                continue;
            }
            where = $"Уровень {LevelName(source)}";
            var path = project.LevelPath(entry);
            if (!File.Exists(path))
            {
                r.Add(CheckSeverity.Error, where, $"файла {entry.File} нет — в игре уровень останется прежним");
                continue;
            }
            bool room = StartRoomLevel.IsProjectSource(source);
            if (!room && game.FindEntry(source) == null)
            {
                r.Add(CheckSeverity.Error, where, $"в игре нет уровня {source}: правку некуда поставить");
                continue;
            }
            try
            {
                var level = RfcReader.Parse(File.ReadAllBytes(path));
                edited[LevelName(source)] = level;
                checkedLevels.Add((entry, source, level));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or ArgumentException)
            {
                r.Add(CheckSeverity.Error, where, $"файл {entry.File} не читается: {ex.Message}");
            }
            // the ground of the level that lies beside it (0.9.70)
            if (LevelGrounds.Find(project, source) is { } land)
                try
                {
                    var ground = Ground.Apply(LevelGrounds.GameFile(game, source), land);
                    if (LevelTerrain.LoadPalette(game, StoryStart.Level, ground.File.Palette) == null)
                        r.Add(CheckSeverity.Error, where, $"набора земли «{ground.File.Palette}» в игре нет: её не раскрасить");
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    r.Add(CheckSeverity.Error, where, $"своя земля не подходит: {ex.Message}. В игре останется прежняя");
                }
        }
        var gameLevels = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        RfcFile? LevelOf(string name)
        {
            if (edited.TryGetValue(name, out var e))
                return e;
            if (gameLevels.TryGetValue(name, out var g))
                return g;
            try
            {
                var p = new AssetPath("Resource.rpk", name + ".rfc");
                g = game.FindEntry(p) == null ? null : RfcReader.Parse(game.Read(p));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException)
            {
                g = null;
            }
            return gameLevels[name] = g;
        }

        // furniture may be a model of the project's own (0.9.48)
        var ownModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            ownModels.UnionWith(OwnModels.Load(project).Models.Select(m => m.Name));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Свои модели", $"{OwnModels.File} не читается: {ex.Message}");
        }
        // roles a creature may have: the game's and the project's talks (0.9.50)
        var roles = TalkEdits.Roles(game, project);
        foreach (var (entry, source, level) in checkedLevels)
        {
            bool room = StartRoomLevel.IsProjectSource(source);
            string name = LevelName(source);
            string where = room ? "Стартовая комната" : $"Уровень {name}";
            var here = TriggerTemplates.LocaleOfLevel(room ? LevelName(StoryStart.Level) : name);
            List<LevelObject> objects;
            try
            {
                objects = LevelObjects.Read(level, globals);
            }
            catch (Exception ex) when (ex is EckFormatException or InvalidDataException or ArgumentException)
            {
                r.Add(CheckSeverity.Error, where, $"объекты уровня не читаются: {ex.Message}");
                continue;
            }
            var found = LevelProblems(game, level, objects, globals, here, LevelOf, ownModels, roles);
            // the game's own level: its problems are not the project's
            RfcFile? original = null;
            try
            {
                original = room
                    ? RfcReader.Parse(StartLevels.IsIsland(source) ? Eck.Core.Levels.Island.IslandStore.File(game, globals) : StartRoomLevel.EditableFile(game, globals))
                    : RfcReader.Parse(game.Read(source));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or ArgumentException)
            {
            }
            if (original != null)
            {
                var before = LevelProblems(game, original, LevelObjects.Read(original, globals), globals, here,
                        n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) ? original : LevelOf(n))
                    .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Count());
                found = found.GroupBy(p => p.Key)
                    .SelectMany(g => g.Skip(before.GetValueOrDefault(g.Key)))
                    .ToList();
            }
            foreach (var g in found.GroupBy(p => p.Key))
            {
                var first = g.First();
                r.Add(first.Severity, where, g.Count() > 1 ? $"{first.Text} (и ещё {g.Count() - 1} так же)" : first.Text);
            }
            int triggers = objects.Count(o => o.Trigger != null);
            r.Add(CheckSeverity.Info, where, $"{objects.Count} {ModBuilder.Plural(objects.Count, "объект", "объекта", "объектов")}, " +
                                             $"{triggers} {ModBuilder.Plural(triggers, "триггер", "триггера", "триггеров")}, правок {entry.Edits}");
        }

        // files in levels/ that the project does not list
        var levelsDir = Path.Combine(project.Directory, "levels");
        if (Directory.Exists(levelsDir))
        {
            var listed = project.Levels.Select(l => Path.GetFullPath(project.LevelPath(l))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(levelsDir, "*.rfc"))
                if (!listed.Contains(Path.GetFullPath(f)))
                    r.Add(CheckSeverity.Warning, "Проект", $"файл {project.RelativePath(f)} лежит в папке уровней, но в проекте не записан — в мод и игру он не войдёт");
        }
    }

    private sealed record Found(CheckSeverity Severity, string Key, string Text);

    /// <summary>
    /// The problems of one level. <see cref="Found.Key"/> leaves out what moves when objects are added (their numbers),
    /// so the same problem of the game's level and of the edited one compare equal.
    /// </summary>
    private static List<Found> LevelProblems(GameData game, RfcFile level, IReadOnlyList<LevelObject> objects, LevelObjects.Globals globals,
        TriggerLocale? hereLocale, Func<string, RfcFile?> levelOf, IReadOnlySet<string>? ownModels = null, CharacterRoles? roles = null)
    {
        var list = new List<Found>();
        var models = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Has(AssetPath p) => models.TryGetValue(p.ToString(), out var y) ? y : models[p.ToString()] = game.FindEntry(p) != null;

        foreach (var o in objects)
        {
            if (!o.TemplateFound)
            {
                string db = o.Instance.UsesLevelTemplate ? "уровня" : o.Instance.UsesOtherBase ? "другой базы" : "игры";
                list.Add(new Found(CheckSeverity.Error, $"template {db} {o.Instance.TemplateId}",
                    $"объект L{o.Index}: шаблона {db} #{o.Instance.TemplateId} нет — игра его не создаст"));
                continue;
            }
            if (o.Model is not { Length: > 0 } model)
                continue;
            var path = FactoryRecipe.EntryOf(model) ?? new AssetPath(LevelObjects.Library, model);
            // an own item's own model gets there with the copy
            if (!Has(path) && ownModels?.Contains(model) != true)
                list.Add(new Found(CheckSeverity.Error, $"model {path}",
                    $"объект L{o.Index} «{o.Title ?? o.Name}»: модели {path} в игре нет"));
        }
        foreach (var p in level.Chunks.OfType<RfcPlacementsChunk>().SelectMany(c => c.Items))
        {
            var path = new AssetPath(LevelScene.Library, p.Name.Text);
            if (!Has(path) && ownModels?.Contains(p.Name.Text) != true)
                list.Add(new Found(CheckSeverity.Error, $"placement {path}", p.Name.Text.StartsWith(OwnModels.Prefix, StringComparison.OrdinalIgnoreCase)
                    ? $"обстановка «{p.Name.Text}»: такой своей модели в проекте нет — в игре на её месте будет пусто"
                    : $"обстановка «{p.Name.Text}»: модели {path} в игре нет"));
        }

        if (roles != null && LevelCreatures.BaseChunk(level) is { } head && CreatureBase.Parse(head) is { } people)
        {
            foreach (var person in people.Entries)
                foreach (var role in people.Record(person.Id) is { } r ? CharacterRecord.Roles(r) ?? [] : [])
                    if (!roles.Has(role.Id))
                        list.Add(new Found(CheckSeverity.Error, $"role {role.Id}",
                            $"у существа «{CharacterRecord.Name(people.Record(person.Id)!)}» роль {role.Id}, а её нет" +
                            (role.Id is >= TalkEdits.FirstId and <= TalkEdits.LastId ? ": такого разговора в проекте нет" : "") + " — игра покажет «Invalid role ID»"));
        }

        foreach (var place in TriggerTemplates.Places(level))
        {
            var t = place.Trigger;
            string what = $"{TriggerTemplates.KindText(place.Kind, t.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase))} «{place.Name}»";
            if (!TriggerTemplates.IsValidName(place.Name))
                list.Add(new Found(CheckSeverity.Error, $"name {place.Name}", $"{what}: имя не из латиницы, цифр и знаков (до {TriggerTemplates.NameLength})"));
            if (!TriggerTemplates.IsValidScript(t.Script))
                list.Add(new Found(CheckSeverity.Error, $"script {place.Name} {t.Script}", $"{what}: в скрипте есть знаки, которых игра не читает"));
            else
                // brackets, the end, names of functions the game has (0.9.35)
                foreach (var p in ScriptCheck.Check(t.Script))
                    list.Add(new Found(p.Level == ScriptProblemLevel.Error ? CheckSeverity.Error : CheckSeverity.Warning,
                        $"script {place.Name} {p.Text}", $"{what}: скрипт «{t.Script}» — {p.Text}"));
            switch (place.Kind)
            {
                case TriggerKind.Exit when hereLocale != null:
                {
                    var to = TriggerTemplates.Locale(t.B);
                    if (to?.Level is not { } there)
                    {
                        list.Add(new Found(CheckSeverity.Warning, $"exit {place.Name} {t.B}",
                            $"{what}: локация {t.B} ({to?.Name ?? "неизвестная"}) без своего уровня — куда игра поведёт, не проверить"));
                        break;
                    }
                    var other = levelOf(there);
                    if (other == null)
                        list.Add(new Found(CheckSeverity.Warning, $"exit {place.Name} {there}", $"{what}: уровень {there} не прочитан — пара не проверена"));
                    else if (TriggerTemplates.ArrivalFor(TriggerTemplates.Places(other), hereLocale.Id, t.A) == null)
                        list.Add(new Found(CheckSeverity.Warning, $"exit {place.Name} {there} {t.A}",
                            $"{what} ведёт в {there}, но там нет прибытия из {hereLocale.Name} с проходом {t.A}: куда игра поставит персонажа, неизвестно"));
                    break;
                }
                case TriggerKind.Arrival when hereLocale != null:
                {
                    var from = TriggerTemplates.Locale(t.B);
                    if (from?.Level is not { } there || levelOf(there) is not { } other)
                        break;
                    if (TriggerTemplates.ExitTo(TriggerTemplates.Places(other), hereLocale.Id, t.A) == null)
                        list.Add(new Found(CheckSeverity.Warning, $"arrival {place.Name} {there} {t.A}",
                            $"{what}: в {there} нет выхода сюда ({hereLocale.Name}) с проходом {t.A} — сюда никто не придёт"));
                    break;
                }
                case TriggerKind.Memory:
                {
                    if (MemoryBit(t.Script) is not { } bit)
                        list.Add(new Found(CheckSeverity.Warning, $"memory {place.Name} {t.Script}",
                            $"{what}: в скрипте нет GameEvent(C0xxxx) — воспоминание не покажется"));
                    else if (TriggerTemplates.GameMemoryBits.Contains(bit))
                        list.Add(new Found(CheckSeverity.Warning, $"memory {place.Name} {bit}",
                            $"{what}: бит {bit:X} — это бит воспоминания самой игры; если он уже показан, этот не покажется (свои — от 80)"));
                    break;
                }
            }
        }

        foreach (var e in LevelEvents.Of(level, objects, globals).Where(e => e.Kind == LevelEventKind.Other))
            list.Add(new Found(CheckSeverity.Warning, $"event {e.Subject} {e.Then}", $"{e.Subject}: {e.Then}"));
        return list;
    }

    /// <summary>The memory bit of a script "GameEvent(C00080);" (hex), null when it is not such a script.</summary>
    public static uint? MemoryBit(string script)
    {
        var s = script.Trim();
        const string head = "GameEvent(C";
        if (!s.StartsWith(head, StringComparison.OrdinalIgnoreCase))
            return null;
        int close = s.IndexOf(')');
        if (close < 0 || !uint.TryParse(s.AsSpan(head.Length, close - head.Length), System.Globalization.NumberStyles.HexNumber, null, out var v))
            return null;
        return v & 0xFFFF;
    }

    /// <summary>The scenes, items, powers, physics, AI and network files: whether a mod and a playtest can be made of them.</summary>
    private static void Content(GameData game, EckProject project, ProjectCheckResult r)
    {
        foreach (var rel in project.Scenes)
        {
            string where = $"Сцена {rel}";
            try
            {
                var scene = SceneDocument.Load(project.ScenePath(rel));
                var missing = scene.Objects.Count(o => AssetPath.TryParse(o.Asset, out var a) && game.FindEntry(a) == null);
                if (missing > 0)
                    r.Add(CheckSeverity.Error, where, $"{missing} {ModBuilder.Plural(missing, "объект ссылается", "объекта ссылаются", "объектов ссылаются")} на модели, которых в игре нет");
                r.Add(CheckSeverity.Info, where, $"«{scene.Name}»: {scene.Objects.Count} {ModBuilder.Plural(scene.Objects.Count, "объект", "объекта", "объектов")}");
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or System.Text.Json.JsonException)
            {
                r.Add(CheckSeverity.Error, where, $"не читается: {ex.Message}");
            }
        }

        // everything that goes into a mod, put together as the build does it (scenes and levels replacing the same file, …)
        try
        {
            var content = ModBuilder.Collect(game, project);
            foreach (var n in content.Notes)
                r.Add(n.StartsWith("Физика:", StringComparison.Ordinal) || n.StartsWith("Текстуры:", StringComparison.Ordinal)
                    ? CheckSeverity.Warning : CheckSeverity.Info, "Мод", n);
            var first = StartLevels.Of(project);
            bool room = project.FindLevel(first) != null;
            if (!content.IsEmpty || !room)
                r.Add(CheckSeverity.Info, "Мод", content.IsEmpty
                    ? "правок для мода пока нет"
                    : $"в мод войдёт файлов игры: {content.Levels.Count}{(content.Items is { Count: > 0 } it ? $", {ModBuilder.ItemsTitle(it).ToLowerInvariant()}" : "")}");
            if (room)
                r.Add(CheckSeverity.Info, "Мод", $"{StartLevels.TitleOf(first)} проекта войдёт в мод с галочкой «Новая игра начинается в начальном уровне проекта»");
        }
        catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or InvalidOperationException or ArgumentException
                                       or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Мод", $"мод не собрать: {ex.Message}");
        }

        try
        {
            var textures = TextureEdits.Load(project);
            foreach (var t in textures.Textures)
            {
                var where = $"Текстура {t.Path}";
                if (TextureEdits.CannotReplace(game, t.Path) is { } why)
                    r.Add(CheckSeverity.Error, where, $"не войдёт в игру: {why}");
                else if (!File.Exists(project.ScenePath(t.Image)))
                    r.Add(CheckSeverity.Error, where, $"нет картинки {t.Image}");
                else
                {
                    try
                    {
                        var (_, w, h) = TextureEdits.Picture(project, t);
                        var tex = Formats.Rfi.RfiTexture.Parse(game.Read(t.Path));
                        if (tex.Width != t.Width || tex.Height != t.Height)
                            r.Add(CheckSeverity.Warning, where, $"в игре теперь {tex.Width} × {tex.Height}, при замене было {t.Width} × {t.Height}");
                        r.Add(CheckSeverity.Info, where, $"своя картинка {t.Image}: {TextureEdits.Describe(tex, w, h)}");
                    }
                    catch (InvalidDataException ex)
                    {
                        r.Add(CheckSeverity.Error, where, ex.Message);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Текстуры", $"{TextureEdits.File} не читается: {ex.Message}");
        }

        // own models (0.9.48): each is built as for the game
        try
        {
            var files = OwnModels.BuildAll(game, project);
            foreach (var p in files.Problems)
                r.Add(CheckSeverity.Error, "Свои модели", p);
            foreach (var (m, data) in files.Models)
            {
                var built = Models.ModelBuilder.Build(RfcReader.Parse(data));
                r.Add(CheckSeverity.Info, $"Своя модель «{m.Title}»", $"{m.Name}: {(m.Shape is { } s ? s.Describe() : m.File)}, {built.TriangleCount:N0} " +
                    $"{ModBuilder.Plural(built.TriangleCount, "треугольник", "треугольника", "треугольников")}, {built.Size.X:0} × {built.Size.Y:0} × {built.Size.Z:0} см");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Свои модели", ex.Message);
        }

        // own sounds in place of the game's (0.9.42)
        try
        {
            foreach (var e in SoundEdits.Load(project).Sounds)
            {
                var where = $"Звук {e.Path}";
                if (SoundEdits.CannotReplace(game, e.Path) is { } why)
                    r.Add(CheckSeverity.Error, where, $"не войдёт в игру: {why}");
                else if (!File.Exists(project.ScenePath(e.File)))
                    r.Add(CheckSeverity.Error, where, $"нет звука {e.File}");
                else
                {
                    try
                    {
                        var (channels, rate) = SoundEdits.GameFormat(game, e.Path);
                        r.Add(CheckSeverity.Info, where, $"свой звук {e.File}: {SoundEdits.Describe(SoundEdits.Own(project, e), channels, rate)}");
                    }
                    catch (InvalidDataException ex)
                    {
                        r.Add(CheckSeverity.Error, where, ex.Message);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Звуки", $"{SoundEdits.File} не читается: {ex.Message}");
        }

        // characteristics of races (0.9.44)
        var raceProblems = new List<string>();
        var races = RaceStats.Build(game, project, withExe: true, raceProblems);
        foreach (var s in raceProblems)
            r.Add(CheckSeverity.Error, "Расы", s);
        if (races.Count > 0)
        {
            r.Add(CheckSeverity.Info, "Расы", "характеристики: " + RaceStats.Describe(RaceStats.Load(project)));
        }

        // talks (0.9.50): files that do not read, what the game would choke on, Russian letters
        var talkFiles = new List<string>();
        var talks = TalkEdits.Load(project, talkFiles);
        foreach (var s in talkFiles)
            r.Add(CheckSeverity.Error, "Разговоры", s);
        var gameRoles = CharacterRoles.Load(game);
        foreach (var t in talks)
        {
            foreach (var p in TalkEdits.Problems(t, gameRoles))
                r.Add(p.Fatal ? CheckSeverity.Error : CheckSeverity.Warning, "Разговоры", $"«{t.Name}»: {p.Text}");
            r.Add(CheckSeverity.Info, "Разговоры", $"«{t.Name}» (роль {t.Id}): {TalkEdits.Describe(t)}");
        }

        // the player's character (0.9.62)
        // the body of the player's character and what he can eat (0.9.64)
        int eaten = 0;
        try
        {
            eaten = ItemEdits.Load(project).FoodCount;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            // (told among the items)
        }
        if (BodyRules.Load(project) is { Grows: false } && eaten > 0)
            r.Add(CheckSeverity.Warning, "Тело героя и еда", $"Еды и питья: {eaten}, а развитие тела выключено — съесть их в игре нельзя («Редакторы → Тело героя и еда…»)");
        else if (eaten > 0 || File.Exists(project.ScenePath(BodyRules.RelativePath)))
            r.Add(CheckSeverity.Info, "Тело героя и еда", $"{BodyRules.Load(project).Describe()}; еды и питья: {eaten}");
        if (File.Exists(project.ScenePath(Hero.RelativePath)))
        {
            if (Hero.Load(project) is not { } hero)
                r.Add(CheckSeverity.Error, "Персонаж игрока", $"{Hero.RelativePath} не читается: игра начнётся с обычным новым персонажем. Прежний файл — в backups");
            else
            {
                try
                {
                    var things = RdbDatabase.Parse(ItemEdits.Load(project) is { Count: > 0 } own ? own.Apply(game.Read(ItemEdits.Target)) : game.Read(ItemEdits.Target));
                    foreach (uint gone in Hero.Things(hero).Where(t => !things.Contains(t)).Distinct())
                        r.Add(CheckSeverity.Warning, "Персонаж игрока", $"вещи {CharacterRecord.Code(gone)} больше нет: в игре её у него не будет");
                    if (Hero.NeedsContinuity(hero))
                        r.Add(CheckSeverity.Warning, "Персонаж игрока", "есть длительная сила, а приёма «Непрерывность» нет: удержать её он не сможет");
                    r.Add(CheckSeverity.Info, "Персонаж игрока", Hero.Describe(hero, things));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                {
                    r.Add(CheckSeverity.Error, "Персонаж игрока", ex.Message);
                }
            }
        }

        // Russian texts: the game has no such letters, the kit draws them (0.9.52)
        try
        {
            if (Fonts.RussianLetters.Wanted(project))
                r.Add(Fonts.RussianLetters.Problem(game) == null ? CheckSeverity.Info : CheckSeverity.Warning, "Русские тексты",
                    Fonts.RussianLetters.Problem(game) ?? "буквы для них есть: в копиях игры (F5, мод) их рисует комплект шрифтом игры");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Warning, "Русские тексты", ex.Message);
        }

        // movements of the project's own (0.9.63): what plays them has them
        var motionFiles = new List<string>();
        var motions = Motions.MotionEdits.Load(project, motionFiles);
        foreach (var p in motionFiles)
            r.Add(CheckSeverity.Error, "Движения", $"движение не прочитано: {p}");
        foreach (var l in motions)
            if (Motions.MotionEdits.Problem(l) is { } bad)
                r.Add(CheckSeverity.Error, $"Движение «{l.Motion.Name}»", $"в игру не идёт: {bad}");
            else
                r.Add(CheckSeverity.Info, "Движения", $"«{l.Motion.Name}»: {Motions.MotionFacts.Say(l.Motion, l.Clip)}");
        foreach (var lost in Motions.MotionEdits.Missing(AbilityEdits.Load(project).Cast<BlockScript>().Concat(Rules.RuleEdits.LoadAll(project).SelectMany(s => s.Rules)), motions.Select(l => l.Motion.Id).ToHashSet()))
            r.Add(CheckSeverity.Error, "Движения", lost);

        // abilities of the project's own (0.9.52)
        var abilityFiles = new List<string>();
        var abilities = AbilityEdits.Load(project, abilityFiles);
        foreach (var s in abilityFiles)
            r.Add(CheckSeverity.Error, "Способности", s);
        foreach (var a in abilities)
        {
            foreach (var p in AbilityEdits.Problems(a).Concat(LevelSkies.Missing(project, null, a) is { } dark ? [dark] : []))
                r.Add(p.Fatal ? CheckSeverity.Error : CheckSeverity.Warning, "Способности", $"«{a.Name}»: {p.Text}");
            r.Add(CheckSeverity.Info, "Способности", $"«{a.Name}» ({PowerKey.DomainName(a.Domain)}, {a.Number}): {AbilityEdits.Describe(a)}");
        }

        // events of the levels of the project's own (0.9.53): what is wrong with their blocks, whom of the level they do not find any more
        var ruleFiles = new List<string>();
        var rules = RuleEdits.LoadAll(project, ruleFiles);
        foreach (var s in ruleFiles)
            r.Add(CheckSeverity.Error, "События", s);
        foreach (var set in rules)
        {
            var where = $"События: {RuleEdits.LevelName(set.Level)}";
            foreach (var rule in set.Rules.Where(x => !x.Off))
                foreach (var p in RuleEdits.Problems(rule, set).Concat(LevelSkies.Missing(project, set.Level, rule) is { } dark ? [dark] : []))
                    r.Add(p.Fatal ? CheckSeverity.Error : CheckSeverity.Warning, where, $"«{rule.Name}»: {p.Text}");
            try
            {
                if (RuleEdits.LevelOf(game, project, set.Level) is { } bytes)
                {
                    var level = RfcReader.Parse(bytes);
                    foreach (var gone in RuleEdits.Missing(set, level))
                        r.Add(CheckSeverity.Error, where, gone);
                    foreach (var idle in RuleEdits.Idle(set, LevelCreatures.Records(level).Select(RuleEdits.NumberOf).ToHashSet()).Where(x => !x.Off))
                        r.Add(CheckSeverity.Info, where, $"«{idle.Name}»: такого существа в сохранённом уровне нет, запись ни на что не действует");
                }
                else
                    r.Add(CheckSeverity.Error, where, "такого уровня нет ни в проекте, ни в игре");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException)
            {
                r.Add(CheckSeverity.Error, where, "уровень не читается: " + ex.Message);
            }
            if (AssetPath.TryParse(set.Level, out var path) && !StartRoomLevel.IsProjectSource(path) && TriggerTemplates.LocaleOfLevel(path.Entry) == null)
                r.Add(CheckSeverity.Warning, where, "у этого уровня в игре нет номера: его события работают только при запуске из редактора");
            r.Add(CheckSeverity.Info, where, $"{set.Rules.Count(x => !x.Off)}: {string.Join("; ", set.Rules.Where(x => !x.Off).Take(6).Select(x => $"«{x.Name}» — {RuleEvents.SayWhole(x)}"))}");
        }

        // who trades (0.9.72): whether he is there, and whether he would not rather fight
        CharacterRoles? traderRoles = null;
        foreach (var set in Trade.TradeEdits.Load(project).Levels)
        {
            var where = $"Торговцы: {RuleEdits.LevelName(set.Level)}";
            try
            {
                var people = RuleEdits.LevelOf(game, project, set.Level) is { } bytes ? new LevelDocument(new AssetPath("Resource.rpk", "level.rfc"), bytes) : null;
                foreach (var t in set.Traders)
                {
                    string who = $"«{(t.Name.Length > 0 ? t.Name : t.Creature)}»";
                    if (people?.Creatures.FirstOrDefault(c => RuleEdits.NumberOf(c) == t.Number) is not { } creature)
                        r.Add(people == null ? CheckSeverity.Error : CheckSeverity.Warning, where, people == null ? "такого уровня нет ни в проекте, ни в игре" : $"{who}: такого существа в сохранённом уровне нет, торговать некому");
                    else if (people.CharacterOf(creature) is { } record && Trade.TradeEdits.WhyNot(traderRoles ??= TalkEdits.Roles(game, project), record) is { } bad)
                        r.Add(CheckSeverity.Warning, where, $"{who}: {bad} — выберите ему в свойствах «Нейтральный» или «Друг»");
                    else if (t.Goods == Trade.Goods.None && t.Always == null)
                        r.Add(CheckSeverity.Warning, where, $"{who}: торговать нечем — отметьте, что он продаёт");
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EckFormatException)
            {
                r.Add(CheckSeverity.Error, where, "уровень не читается: " + ex.Message);
            }
            if (AssetPath.TryParse(set.Level, out var path) && !StartRoomLevel.IsProjectSource(path) && TriggerTemplates.LocaleOfLevel(path.Entry) == null)
                r.Add(CheckSeverity.Warning, where, "у этого уровня в игре нет номера: торговцы в нём работают только при запуске из редактора");
            r.Add(CheckSeverity.Info, where, $"{set.Traders.Count}: {string.Join("; ", set.Traders.Take(6).Select(t => $"«{(t.Name.Length > 0 ? t.Name : t.Creature)}» — {t.Describe()}"))}");
        }

        try
        {
            var items = ItemEdits.Load(project);
            if (items.Count > 0)
            {
                var skipped = new List<string>();
                items.ApplyAll(game.Read(ItemEdits.Target), game.Read(ItemEdits.StringsTarget), skipped);
                foreach (var s in skipped)
                    r.Add(CheckSeverity.Warning, "Предметы", $"правка не войдёт в игру: {s}");
                var known = Eck.Core.Formats.Rdb.RdbDatabase.Parse(game.Read(ItemEdits.Target));
                foreach (var i in items.Items)
                {
                    uint source = items.OwnOf(i.Id)?.From ?? i.Id;
                    if (Eck.Core.Formats.Rdb.GameText.RatingMark(i.Description) is { } mark && known.Contains(source) &&
                        known.Part(source, Eck.Core.Formats.Rdb.RdbPart.Weapon) == null && known.Part(source, Eck.Core.Formats.Rdb.RdbPart.Apparel) == null)
                        r.Add(CheckSeverity.Warning, "Предметы", $"{i.Id} ({i.Name}): качества у этой вещи нет — от метки « {mark}» в описании игра покажет обрывок «]»");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Предметы", $"правки предметов не читаются: {ex.Message}");
        }

        try
        {
            var skipped = new List<string>();
            var costs = PowerEdits.BuildCosts(project, skipped);
            foreach (var s in skipped)
                r.Add(CheckSeverity.Warning, "Силы", $"стоимость не войдёт в игру: {s}");
            if (costs.Count > 0)
                r.Add(CheckSeverity.Info, "Силы", $"стоимость сил: {costs.Count} {Mods.ModBuilder.Plural(costs.Count, "сила", "силы", "сил")} (в тестовой копии и в моде)");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            r.Add(CheckSeverity.Error, "Силы", $"стоимость сил не читается: {ex.Message}");
        }

        var ai = new List<string>();
        var aiPatches = AiEngineSettings.Build(project, ai);
        foreach (var s in ai)
            r.Add(CheckSeverity.Error, "ИИ", s);
        if (aiPatches.Count > 0)
            r.Add(CheckSeverity.Info, "ИИ", $"{AiEngineSettings.Describe(AiEngineSettings.Load(project))} (в тестовой копии и в моде)");
        var world = new List<string>();
        var worldPatches = Physics.WorldPhysics.Build(project, world);
        foreach (var s in world)
            r.Add(CheckSeverity.Error, "Физика мира", s);
        if (worldPatches.Count > 0)
            r.Add(CheckSeverity.Info, "Физика мира", $"{Physics.WorldPhysics.Describe(Physics.WorldPhysics.Load(project))} (в тестовой копии и в моде)");

        var netDir = Path.Combine(project.Directory, NetManifest.Folder);
        if (Directory.Exists(netDir))
        {
            foreach (var f in Directory.EnumerateFiles(netDir, "*.json"))
            {
                try
                {
                    NetManifest.Load(f);
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException)
                {
                    r.Add(CheckSeverity.Error, "Сеть", $"{project.RelativePath(f)} не читается: {ex.Message}");
                }
            }
        }
    }

    private static string LevelName(AssetPath source) => Path.GetFileNameWithoutExtension(source.Entry);
}
