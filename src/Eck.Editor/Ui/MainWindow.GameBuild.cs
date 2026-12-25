using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>«Игра → Сборка игры…» (0.9.78, the user's point 84): the project becomes a game that is started without the editor (<see cref="GameBuildWindow"/>, <see cref="GameBuild"/>).</summary>
public sealed partial class MainWindow
{
    /// <summary>The open window (the self-test fills it in).</summary>
    public GameBuildWindow? BuildWindow { get; private set; }

    public GameBuildWindow? ShowGameBuild()
    {
        if (BuildWindow is { } open)
        {
            open.Activate();
            return open;
        }
        if (_game is not { } game)
        {
            Info("Игра не найдена", "Готовая игра собирается из файлов вашей: укажите её папку в «Игра → Папка игры…».");
            return null;
        }
        if ((_project ?? EnsureProject()) is not { } project)
            return null;
        var w = new GameBuildWindow(new GameBuildLinks(project, game.Install.Directory, BuildWishes(project), start => BuildContents(project, start), name => BuiltGameFolder(game.Install, name), folder =>
        {
            var why = GameBuild.Problem(new GameInstallPlace(folder, game.Install.Directory), out var there);
            return (why, there);
        }, BuildGame, text => _status.Text = text));
        BuildWindow = w;
        w.Closed += (_, _) => BuildWindow = null;
        Ui.Quiet(w).Show(this);
        return w;
    }

    /// <summary>Beside the game, on its drive; a self-test writes nowhere but into its own folder.</summary>
    private static string BuiltGameFolder(Core.Game.GameInstall game, string name) => App.Program.SelfTestDir is { } mine ? Path.Combine(mine, "Exanima Mods", Core.IO.SafeFiles.SafeFileName(name.Trim())) : ModInstaller.DefaultFolder(game, name);

    /// <summary>What the author may want of the game besides what he has made: the same wishes as of the mod for players.</summary>
    private static IReadOnlyList<BuildWish> BuildWishes(EckProject p)
    {
        bool growing = BodyRules.Load(p).Grows;
        return
        [
            new("words", "Игра на русском", "Меню, предметы, силы, записки и разговоры. В настройках игры появляется выбор «Русский / English»", () => p.ModWords != false, v => Keep(() => p.ModWords = v)),
            new("moves", "Приёмы ближнего боя: удары, блок, перекат", "Изучаются в окне навыков, клавиша K. Какие из них есть — «Редакторы → Свои способности…»", () => p.ModMoves != false, v => Keep(() => p.ModMoves = v)),
            new("bars", "Полоски здоровья над всеми", "В игре H — показать и убрать", () => p.ModBars, v => Keep(() => p.ModBars = v)),
            new("body", "Тело героя растёт, новая сумка, еда", "Как настроено в «Редакторы → Тело героя и еда…»", () => growing ? p.ModBody != false : null, v => Keep(() => p.ModBody = v)),
            new("hero", "Герой начинает с вещами и способностями вашего персонажа", "Блок «Персонаж» у «Персонаж (вы)» в сцене. Тело и имя игрок выбирает сам", () => Hero.IsPlain(Hero.Load(p)) ? null : p.ModHero != false, v => Keep(() => p.ModHero = v)),
        ];

        void Keep(Action set)
        {
            set();
            try
            {
                p.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("project", "Пожелание сборки не записано: " + ex.Message);
            }
        }
    }

    private IReadOnlyList<string> BuildContents(EckProject project, bool start)
    {
        var lines = ModContentLines(project, start, opponent: false);
        if (_doc is { Dirty: true } doc)
            lines.Add($"• Несохранённые правки: {LevelSubject(doc)} — перед сборкой они сохранятся");
        return lines;
    }

    /// <summary>The unsaved edits, the check of the project (ТЗ §13.3), the build.</summary>
    private async Task<(GameBuildResult? Result, string? Problem)> BuildGame(GameBuildWish wish, IProgress<string> progress)
    {
        if (_game is not { } game || _project is not { } project)
            return (null, "нет игры или проекта");
        if (_doc is { Dirty: true } && !SaveLevel())
            return (null, "правки открытого уровня не сохранились. " + _status.Text);
        var run = BuildStarted($"игра «{wish.Name}»");
        try
        {
            progress.Report("Проверяю проект…");
            var check = await CheckProject("перед сборкой игры");
            if (check is { Errors: > 0 })
            {
                BuildFinished(run, false, "проверка проекта нашла ошибки", ProblemsView?.CheckLines);
                ShowProblems();
                return (null, $"проверка проекта нашла {check.Errors} {ModBuilder.Plural(check.Errors, "ошибку", "ошибки", "ошибок")}. Они — во вкладке «Ошибки» внизу.");
            }
            project.GameBuild = wish;
            // what nobody has been asked about is as the window showed it
            project.ModWords ??= true;
            project.ModMoves ??= true;
            if (BodyRules.Load(project).Grows)
                project.ModBody ??= true;
            project.Save();
            var options = new GameBuildOptions(new ModInfo(wish.Name, _settings.ModAuthor ?? "", BuildVersion(project), "", project.ModRequires), wish.Folder)
            {
                StartLevel = wish.StartLevel, Opponent = wish.StartLevel && _settings.StartRoomOpponent, Others = wish.Mods, Kit = wish.Kit, Helper = InstallerExe() is { } exe && new FileInfo(exe).Length > 8 << 20 ? exe : null,
                Words = project.ModWords == true,
            };
            var result = await Task.Run(() => GameBuild.Make(game, project, options, progress));
            LastMod = result.Mod ?? LastMod;
            project.Note($"Игра собрана: {result.Game.Directory}, модов {result.Game.Info.Mods.Count}");
            _status.Text = $"Игра «{wish.Name}» {(result.Anew ? "обновлена" : "собрана")}: {result.Game.Directory}";
            BuildFinished(run, true, $"{result.Game.Directory}, {result.Took.TotalSeconds:0} с",
                new[] { "проверка проекта: " + (check?.Summary ?? "проекта нет") }.Concat(result.Game.Info.Mods.SelectMany(m => m.Changes.Select(c => m.Id == KitMods.ViewsId ? c : $"{m.Name}: {c}"))).Concat(result.Notes.Select(n => "замечание: " + n)), result.Game.Directory);
            return (result, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("mod", "Игра не собрана", ex);
            BuildFinished(run, false, ex.Message);
            return (null, ex.Message);
        }
        finally
        {
            BuildFinished(run, false, "прервано"); // no-op when the build already ended
        }
    }

    /// <summary>The version of the project's mod: the window does not ask. It is told from what the last built mod was (the window «Собрать мод для игроков»), so that the two are one mod.</summary>
    private static string BuildVersion(EckProject project)
    {
        try
        {
            var last = Directory.Exists(project.BuildDirectory)
                ? new DirectoryInfo(project.BuildDirectory).EnumerateFiles("*" + ModManifest.Extension).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
            if (last != null && ModPackage.Open(last.FullName).Manifest is { } m && m.Id == project.Id && !string.IsNullOrWhiteSpace(m.Version))
                return m.Version;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Debug("mod", "Версия прежнего мода не прочитана: " + ex.Message);
        }
        return "1.0";
    }
}
