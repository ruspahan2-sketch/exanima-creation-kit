using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Fonts;
using Eck.Core.Formats.Rfc;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Language;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Physics;
using Eck.Core.Powers;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>The «Игра» menu: co-op (the UEMM mod) and running the game in the kit's test copy.</summary>
public sealed partial class MainWindow
{
    private CoopWindow? _coop;

    public Core.Projects.KitSettings Settings => _settings;

    private void SaveSettings() => _settings.Save(AppPaths.SettingsFile);

    /// <summary>Opens (or brings forward) the co-op window.</summary>
    public CoopWindow ShowCoop()
    {
        if (_coop is { IsVisible: true })
        {
            _coop.Activate();
            _coop.Refresh();
            return _coop;
        }
        _coop = new CoopWindow(_game?.Install, _settings, SaveSettings);
        if (Program.SelfTestDir != null)
        {
            _coop.WindowStartupLocation = WindowStartupLocation.Manual;
            _coop.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_coop);
        }
        GameLook.Dress(_coop);
        _coop.Closed += (_, _) => _coop = null;
        _coop.Show(this);
        return _coop;
    }

    private string DefaultTestCopyFolder(GameInstall game)
    {
        if (_settings.PlaytestFolder is { Length: > 0 } f)
            return f;
        var root = Path.GetPathRoot(game.Directory) ?? "C:\\";
        return Path.Combine(root, "ECK Playtest");
    }

    /// <summary>Where the new game of the test copy begins.</summary>
    public enum LaunchPlace
    {
        /// <summary>The kit's start room in place of the first level.</summary>
        Room,
        /// <summary>The kit's test level in place of the first level.</summary>
        Facility,
        /// <summary>The game's first level (with the project's edits).</summary>
        Story,
        /// <summary>The level open in the editor, where the character stands in it.</summary>
        Here,
        /// <summary>The level open in the editor, under the middle of the 3D view.</summary>
        View,
        /// <summary>The whole game as a player starts it (0.9.68, point 48): the main menu, a new game or his saves, the first level with the project's edits.</summary>
        Whole,
        /// <summary>A save of the copy (0.9.68, point 47): straight into it.</summary>
        Save,
        /// <summary>The game's arena in place of the first level (0.9.68, point 57): for two games together, to try abilities on one another.</summary>
        Arena,
    }

    /// <summary>What the launch window asks; F5 takes the last answers.</summary>
    private sealed record LaunchChoice(LaunchPlace Place, bool Opponent, bool Quick, bool Sound, bool Music, bool Runtime, bool Bodies, string Folder)
    {
        /// <summary>The whole screen, not a window (0.9.68, point 45).</summary>
        public bool Full { get; init; }
        /// <summary>Bars of health at once, not at the key H (0.9.68, point 55).</summary>
        public bool Bars { get; init; }
        /// <summary>The key G: from behind the shoulder, out of the eyes; which view the game begins with (0.9.72, point 64).</summary>
        public bool View { get; init; }
        public PlayView First { get; init; }
        /// <summary>With <see cref="LaunchPlace.Save"/>: which one.</summary>
        public SavedGame? Save { get; init; }
    }

    /// <summary>What stood in the place of the first level when a save was played: that goes into the copy again. A copy older than 0.9.68 did not say — then the first level itself.</summary>
    private static LaunchPlace PlaceOf(SavesOf? of) => of is { Whole: false } && Enum.TryParse(of.Place, out LaunchPlace p) && p is not (LaunchPlace.Whole or LaunchPlace.Save) ? p : LaunchPlace.Story;

    /// <summary>What there is to play, read on the UI thread before a launch: the edits, the open level, the camera.</summary>
    private sealed class LaunchScene
    {
        public required GameInstall Game;
        public required GameData Data;
        public Core.Projects.EckProject? Project;
        public List<BuiltLevel> Edited = [];
        public string? EditedProblem;
        public bool StoryEdited, EditedStoryOpen, FacilityOpen, StartRoomOpen;
        /// <summary>The kit's level the game begins in: the island or the room.</summary>
        public AssetPath StartSource = StartLevels.Island;
        public byte[]? RoomUnsaved;
        public bool RoomEdited;
        /// <summary>The ground of the open level as it is in the editor now (what of it is the project's); null — nothing is open, or it is as saved.</summary>
        public (AssetPath Source, byte[] Changes)? Ground;
        /// <summary>A level of the game open in the view: it can go in place of exanima01.</summary>
        public LevelDocument? Here;
        public string HereName = "";
        /// <summary>The open level is not the first one itself: F5 begins in it.</summary>
        public bool HereFirst;
        /// <summary>Where the character stands in the open level (null — nobody arrives in it) and under the middle of the view, its back to the camera.</summary>
        public StandPlace? Character;
        public required StandPlace View;
        /// <summary>Where the user put the character in the start room and in the first level (null — where the game does).</summary>
        public StandPlace? RoomPlace, StoryPlace;
        public string? RuntimeFile;
        /// <summary>The project's character (<see cref="Core.Characters.Hero"/>), as he is in the editor now.</summary>
        public byte[]? Hero;
        /// <summary>«Играть за него»: the number of the creature of the open level whose body the player gets at once; 0 — his own.</summary>
        public uint As;
        /// <summary>«Играть вместе»: who this copy is in the game together; null — it plays alone.</summary>
        public TogetherOptions? Together;
        /// <summary>The window of the game; null — as big as it always is.</summary>
        public (int Width, int Height)? Size;

        /// <summary>A save begins in a level that is not the open one: that level, as the project or the game has it.</summary>
        public (AssetPath Source, byte[] Data)? Other;

        public LaunchScene WithTogether(TogetherOptions together)
        {
            var other = (LaunchScene)MemberwiseClone();
            other.Together = together;
            return other;
        }
    }

    private LaunchScene? ReadLaunchScene()
    {
        if (_game is not { } data || data.Install is not { } game)
            return null;
        // what still falls goes into the game where it is now
        _view.EndTool(true);
        LiveFlush();
        var look = _view.Camera.Forward;
        var s = new LaunchScene
        {
            Game = game, Data = data, Project = _project, FacilityOpen = FacilityOpen, StartRoomOpen = StartRoomOpen, RuntimeFile = RuntimeModule.KitFile(),
            View = new StandPlace(_doc != null ? DropPoint() : default, look.X * look.X + look.Z * look.Z > 0.01f ? StartRoom.YawFacing(look) : BodyYawOf(StartRoom.CameraYaw)),
        };
        // the levels edited in the editor: saved in the project, and the open one as it is now
        try
        {
            s.Edited = EditedLevels();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            s.EditedProblem = ex.Message;
        }
        s.StoryEdited = s.Edited.Any(b => LevelView.SamePath(b.Target, StoryStart.Level));
        s.StartSource = StartSource;
        (s.RoomUnsaved, s.RoomEdited) = RoomEdits();
        // the open room goes into the game as it is seen, whatever a new one would be like
        if (StartRoomOpen)
            s.RoomUnsaved ??= _doc?.Write();
        s.Ground = _doc is { Dirty: true, Ground: not null } landed ? (landed.Source, landed.GroundChanges()) : null;
        s.EditedStoryOpen = s.StoryEdited && _doc != null && LevelView.SamePath(_doc.Source, StoryStart.Level);
        // «start in the open level»: a level of the game open in the view goes in place of exanima01 and the new game
        // starts where its character stands (StartPoint: the copy's exe gets the point)
        s.Here = _doc is { } open && !StartRoomOpen && !FacilityOpen ? open : null;
        s.HereName = s.Here != null ? Path.GetFileNameWithoutExtension(s.Here.Source.Entry) : "";
        s.HereFirst = s.Here != null && !LevelView.SamePath(s.Here.Source, StoryStart.Level);
        s.Character = s.Here?.Start?.Now;
        s.Hero = _doc?.Hero?.Record ?? Core.Characters.Hero.Load(_project);
        s.RoomPlace = PlaceIn(s.StartSource);
        s.StoryPlace = PlaceIn(StoryStart.Level);
        return s;
    }

    /// <summary>Where the user put the character in a level: as it is in the editor now, else as the project keeps it; null — not moved.</summary>
    private StandPlace? PlaceIn(AssetPath level) =>
        _doc is { Start: { } start } doc && LevelView.SamePath(doc.Source, level) ? (start.Moved ? start.Now : null) : LevelStarts.Find(_project, level);

    /// <summary>Where the game begins without asking: the scene open in the view, else as chosen last time.</summary>
    private LaunchPlace DefaultPlace(LaunchScene s) =>
        s.HereFirst ? s.Character != null ? LaunchPlace.Here : LaunchPlace.View
        : s.StartRoomOpen ? LaunchPlace.Room
        : s.FacilityOpen ? LaunchPlace.Facility
        : s.EditedStoryOpen || !_settings.PlaytestStartRoom ? LaunchPlace.Story
        : LaunchPlace.Room;

    private LaunchChoice LastChoice(LaunchScene s) =>
        new(DefaultPlace(s), _settings.StartRoomOpponent, _settings.PlaytestQuickStart, _settings.PlaytestSound, _settings.PlaytestMusic,
            _settings.PlaytestRuntime && s.RuntimeFile != null, _settings.PlaytestBodies && s.RuntimeFile != null, DefaultTestCopyFolder(s.Game)) { Full = _settings.PlaytestFullscreen, Bars = _settings.PlaytestBars, View = _settings.PlaytestView && s.RuntimeFile != null, First = _settings.PlaytestViewFirst };

    /// <summary>«24 дек 0:39 · стартовая комната · сыграно 9 мин»: a save as the lists show it.</summary>
    private static string SaveText(SavedGame save) =>
        $"{save.Time.ToString("d MMM H:mm", System.Globalization.CultureInfo.GetCultureInfo(Tongue.English ? "en-US" : "ru-RU"))} · {SavePlace(save)} · {Tongue.T("сыграно")} {(save.Seconds < 60 ? $"{save.Seconds} {Tongue.T("с")}" : save.Seconds < 3600 ? $"{save.Seconds / 60} {Tongue.T("мин")}" : $"{save.Seconds / 3600} {Tongue.T("ч")} {save.Seconds / 60 % 60} {Tongue.T("мин")}")}" +
        (save.File.EndsWith(".rcp", StringComparison.OrdinalIgnoreCase) ? " · " + Tongue.T("персонаж погиб, осталась контрольная точка") : "") +
        (save.Slot is { } slot ? " · " + (slot == 0 ? Tongue.T("перед загрузкой") : $"{Tongue.T("слот")} {slot}") : "");

    private static string SavePlace(SavedGame save)
    {
        if (save.Of is { Whole: true })
            return $"{Tongue.T("вся игра")}, {save.Level}";
        // past the first level it is the game's own again, whatever stood in its place
        if (!save.Level.Equals(Path.GetFileNameWithoutExtension(StoryStart.Level.Entry), StringComparison.OrdinalIgnoreCase) || save.Of == null)
            return save.Level;
        return PlaceOf(save.Of) switch
        {
            LaunchPlace.Room => Tongue.T("стартовая комната"),
            LaunchPlace.Facility => Tongue.T("тестовый уровень"),
            LaunchPlace.Arena => Tongue.T("арена"),
            LaunchPlace.Here or LaunchPlace.View when save.Of.Level is { } level => Path.GetFileNameWithoutExtension(level),
            _ => save.Level,
        };
    }

    private static string PlaceText(LaunchScene s, LaunchPlace place) => place switch
    {
        LaunchPlace.Whole => "целиком, с главным меню",
        LaunchPlace.Save => "с сохранения",
        LaunchPlace.Here => $"в уровне «{s.HereName}», где стоит персонаж",
        LaunchPlace.View => $"в уровне «{s.HereName}», под центром 3D-вида",
        LaunchPlace.Facility => "в тестовом уровне (зона E)",
        LaunchPlace.Arena => "на арене",
        LaunchPlace.Room when StartLevels.IsIsland(s.StartSource) => s.RoomEdited ? "на острове с вашими правками" : "на острове",
        LaunchPlace.Room => s.RoomEdited ? "в стартовой комнате с вашими правками" : "в стартовой комнате",
        _ => s.StoryEdited ? "в первом уровне игры с вашими правками" : "в первом уровне игры",
    };

    private bool _launching;

    /// <summary>«Вся игра с главным меню» (Alt + F5): as a player starts it, with the project's changes; its saves are kept apart from those of the tries.</summary>
    public async void PlayWhole()
    {
        if (_launching || Ready("Вся игра") is not { } scene)
            return;
        await Start(scene, LastChoice(scene) with { Place = LaunchPlace.Whole, Quick = false });
    }

    /// <summary>«Продолжить с сохранения» (Ctrl + F5): the newest save of the copy at once.</summary>
    public async void PlaySaved()
    {
        if (_launching || Ready("Продолжить") is not { } scene)
            return;
        var choice = LastChoice(scene);
        if (CopySaves.List(choice.Folder, 1).FirstOrDefault() is not { } save)
        {
            Info("Продолжать нечего", "В тестовой копии ещё нет сохранений.\n\nВ игре (F5) клавиша F5 сохраняет её, F9 возвращает к сохранению. Игра сохраняется и сама: когда открываете её меню (Esc), выходите или переходите на другой уровень.");
            return;
        }
        await Start(scene, choice with { Place = LaunchPlace.Save, Save = save, Quick = true });
    }

    /// <summary>What there is to play, when the copy has been made once; else the launch window tells what it is and where it goes, and null.</summary>
    private LaunchScene? Ready(string what)
    {
        if (_settings.PlaytestFolder is { Length: > 0 } folder && File.Exists(Path.Combine(folder, PlaytestBuilder.MarkerFile)) && ReadLaunchScene() is { } scene)
            return scene;
        _status.Text = $"{what}: сначала выберите, как запускать игру.";
        RunTestCopy();
        return null;
    }

    private async Task Start(LaunchScene scene, LaunchChoice choice)
    {
        _status.Text = $"Запускаю игру {PlaceText(scene, choice.Place)}…";
        if (await Launch(scene, choice, t => _status.Text = t) is { } problem)
            Info("Игра не запущена", problem + "\n\nНастройки запуска — «Игра → Настройки запуска…» (Shift + F5).");
    }

    /// <summary>
    /// F5: the game at once, in the scene that is open, with the answers of the launch window as they were last time. The
    /// window itself comes the first time (it tells what the test copy is and where it goes) and by Shift+F5. A game started
    /// earlier from the same copy is closed first: F5 again is a restart.
    /// </summary>
    public void PlayNow() => PlayNow(0);

    /// <summary>The same in the body of a creature of the open level (<paramref name="body"/> — its number), 0 — in one's own.</summary>
    private async void PlayNow(uint body)
    {
        if (_launching)
            return;
        if (_settings.PlaytestFolder is not { Length: > 0 } folder || !File.Exists(Path.Combine(folder, PlaytestBuilder.MarkerFile)))
        {
            RunTestCopy(body);
            return;
        }
        if (ReadLaunchScene() is not { } scene)
        {
            RunTestCopy();
            return;
        }
        scene.As = body;
        var choice = LastChoice(scene);
        if (body != 0 && (scene.RuntimeFile == null || !scene.Game.Version.IsKnown))
        {
            Info("Вселиться нельзя", "Это делает модуль игры комплекта, а он знает только V 0.9.5.2g: у вас другая её сборка или в комплекте нет модуля.");
            return;
        }
        await Start(scene, choice);
    }

    /// <summary>Closes the game this editor started from the test copy (asks its window first), both when there are two; false when there is none.</summary>
    public async Task<bool> CloseGame()
    {
        bool guest = await CloseGame(_guestGame);
        _guestGame = null;
        return await CloseGame(_gameProcess) || guest;
    }

    private static async Task<bool> CloseGame(System.Diagnostics.Process? p)
    {
        if (p == null)
            return false;
        try
        {
            if (p.HasExited)
                return false;
            // asked to close, the game writes its save first; one that does not answer is ended
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool asked = WindowOf(p) is var window && window != 0 && PostMessage(window, 0x10, 0, 0);
            using var wait = new CancellationTokenSource(asked ? 8000 : 500);
            try
            {
                await p.WaitForExitAsync(wait.Token);
            }
            catch (OperationCanceledException)
            {
                p.Kill();
                await p.WaitForExitAsync();
                asked = false;
            }
            Log.Info("playtest", $"Игра {(asked ? "закрылась сама" : "остановлена")} за {clock.ElapsedMilliseconds} мс");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Builds the test copy and starts the game in it; null when it runs, else why it does not.</summary>
    private async Task<string?> Launch(LaunchScene s, LaunchChoice c, Action<string> tell)
    {
        if (_launching)
            return "Игра уже запускается.";
        _launching = true;
        var run = BuildStarted("тестовая копия (F5)");
        try
        {
            if (await CloseGame())
                Log.Info("playtest", "Прошлая игра закрыта перед новым запуском");
            tell("Собираю тестовую копию…");
            // the open level as it is now (unsaved edits too), taken on the UI thread
            byte[]? hereData = c.Place is LaunchPlace.Here or LaunchPlace.View ? s.Here!.Write() : null;
            if (c.Save is { Of: { Level: { } was } of } && PlaceOf(of) is LaunchPlace.Here or LaunchPlace.View && AssetPath.TryParse(was, out var source))
            {
                // the level the save was played in: the open one, or as the project has it, or as the game does
                if (s.Here != null && LevelView.SamePath(s.Here.Source, source))
                    hereData = s.Here.Write();
                else if (s.Edited.FirstOrDefault(e => LevelView.SamePath(e.Target, source))?.Data is { } edited)
                    s.Other = (source, edited);
                else
                    try
                    {
                        s.Other = (source, s.Data.Read(source));
                    }
                    catch (KeyNotFoundException)
                    {
                        return $"сохранение играли в уровне {was}, а его в игре и в проекте нет.";
                    }
            }
            List<string> heights = [];
            var result = await Task.Run(() => Build(s, c, hereData, out heights));
            BuildFinished(run, true, result.Directory,
                result.Rebuilt.Select(r => "пересобран: " + r)
                    .Append(result.GoesOn is { } on ? $"сразу в игру с сохранения {Path.GetFileName(on.File)}" : result.QuickStart ? "сразу в игру: персонаж уже стоит на месте"
                        : "обычное начало игры" + (result.QuickStartProblem != null ? $" ({result.QuickStartProblem})" : ""))
                    .Concat(result.ExePatched > 0 ? [$"правок exe копии: {result.ExePatched}"] : [])
                    .Concat(result.Fixed.Select(f => "исправлена ошибка игры: " + f.Title))
                    .Concat(result.ExePatchProblem != null ? [$"exe копии не изменён: {result.ExePatchProblem}"] : [])
                    .Concat(heights)
                    .Concat(result.SkippedMods.Count > 0 ? [$"моды не перенесены: {string.Join(", ", result.SkippedMods)}"] : []),
                result.Directory);
            _settings.PlaytestFolder = result.Directory;
            // the whole game and a save are asked for each time: F5 stays what it was
            if (c.Place is not (LaunchPlace.Whole or LaunchPlace.Save or LaunchPlace.Arena))
            {
                _settings.PlaytestStartRoom = c.Place == LaunchPlace.Room;
                _settings.PlaytestFacility = c.Place == LaunchPlace.Facility;
                _settings.PlaytestQuickStart = c.Quick;
            }
            _settings.PlaytestFullscreen = c.Full;
            _settings.PlaytestSound = c.Sound;
            _settings.PlaytestMusic = c.Music;
            if (s.RuntimeFile != null)
                (_settings.PlaytestRuntime, _settings.PlaytestBodies, _settings.PlaytestBars, _settings.PlaytestView, _settings.PlaytestViewFirst) = (c.Runtime, c.Bodies, c.Bars, c.View, c.First);
            if (!s.StartRoomOpen && !s.RoomEdited)
                _settings.StartRoomOpponent = c.Opponent;
            SaveSettings();
            var p = PlaytestBuilder.Launch(result.Directory, c.Runtime, out var runtimeProblem, s.RuntimeFile);
            StopRuntimeTimer();
            _runtimeTail = null;
            if (c.Runtime && runtimeProblem == null)
            {
                // where he is: a save past the first level is in the game's own one of that name
                bool further = c.Save != null && !c.Save.Level.Equals(Path.GetFileNameWithoutExtension(StoryStart.Level.Entry), StringComparison.OrdinalIgnoreCase);
                var place = further ? LaunchPlace.Story : c.Save != null ? PlaceOf(c.Save.Of) : c.Place;
                WatchRuntime(result.Directory, place switch { LaunchPlace.Room => "room", LaunchPlace.Facility => "facility", _ => "level" },
                    place switch
                    {
                        LaunchPlace.Here or LaunchPlace.View => s.Other?.Source ?? s.Here!.Source,
                        LaunchPlace.Arena => StartPoint.Arena,
                        LaunchPlace.Story or LaunchPlace.Whole => further ? new AssetPath(StoryStart.Level.Package, c.Save!.Level + ".rfc") : StoryStart.Level,
                        _ => default,
                    });
            }
            WatchGame(p, result.Directory);
            Log.Info("playtest", $"Игра запущена из тестовой копии {result.Directory}, PID {p.Id}" +
                                 (result.SkippedMods.Count > 0 ? $"; моды не перенесены: {string.Join(", ", result.SkippedMods)}" : ""));
            tell($"Игра запущена {PlaceText(s, c.Place)}" +
                 (result.GoesOn is { } from ? $" ({SaveText(from)}). В игре F5 — сохранить, F9 — вернуться к сохранению. "
                     : c.Place == LaunchPlace.Whole ? ": «Начать» — новая игра, «Продолжить» — ваши сохранения. Они отдельны от проб по F5 и останутся до следующего раза. "
                     : result.QuickStart ? ": персонаж уже стоит на месте. F5 в игре — сохранить, F9 — вернуться; выход — в её меню (Esc). F5 здесь — запустить заново. "
                     : (result.QuickStartProblem != null ? $" без быстрого начала ({result.QuickStartProblem})" : "") + ": начните новую игру из её меню. ") +
                 (result.ExePatchProblem != null ? $"Exe копии НЕ изменён (точка начала, стоимость сил, числа ИИ): {result.ExePatchProblem}. " : "") +
                 (runtimeProblem != null ? $"Модуль игры НЕ загружен: {runtimeProblem}{(ProjectAbilities().Count > 0 || RuleWords().Length > 0 ? " — свои способности и события не сработают" : "")}. "
                     : (ProjectAbilities().Count > 0 ? AbilityKeys() : "") + RuleWords() + (c.Runtime ? "Персонаж будет виден в 3D-виде." : "")) +
                 string.Concat(heights.Select(h => $" {h}.")));
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException
                                       or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Error("playtest", "Тестовая копия не собрана", ex);
            var why = SafeFiles.Explain(ex);
            BuildFinished(run, false, why);
            tell("Игра не запущена: " + why);
            return why;
        }
        finally
        {
            _launching = false;
        }
    }

    /// <summary>The copy with everything the project changes (on a worker thread).</summary>
    private static PlaytestResult Build(LaunchScene s, LaunchChoice c, byte[]? hereData, out List<string> heights)
    {
        var (gameData, project) = (s.Data, s.Project);
        var levels = new List<BuiltLevel>();
        List<ExePatch> startPatches = [];
        // which way the character looks where nobody turned it: as the editor shows it there
        var usual = new StandPlace(default, BodyYawOf(StartRoom.CameraYaw)).Front;
        var front = usual;
        // a save: what stood where the first level stands, stands there again (its other levels, its events)
        var place = c.Save != null ? PlaceOf(c.Save.Of) : c.Place;
        // the island is a level of a project: that of the user, or the kit's own when there is none
        if (place == LaunchPlace.Room && StartLevels.IsIsland(s.StartSource))
            project = Core.Levels.Island.IslandStore.With(gameData, LevelObjects.Globals.Load(gameData), project);
        switch (place)
        {
            case LaunchPlace.Room:
            {
                var stands = s.RoomPlace ?? (StartLevels.IsIsland(s.StartSource) ? LevelStarts.Find(project, s.StartSource) : null);
                // the room as it is in the editor now (unsaved edits), else the project's edited room, else the kit's
                var start = LevelPlaytest.StartRoomFrom(gameData, LevelObjects.Globals.Load(gameData), project, c.Opponent, s.RoomUnsaved, s.StartSource);
                levels.Add(start.ToBuiltLevel());
                startPatches = StartPoint.TestLevel(stands?.Feet);
                front = stands?.Front ?? usual;
                Log.Info("playtest", $"{(StartLevels.IsIsland(s.StartSource) ? "Остров" : "Стартовая комната")}{(s.RoomEdited ? " (правка)" : "")} вместо {StoryStart.Level}: объектов {start.Objects.Count}" +
                                     (start.Opponent != null ? ", с противником" : ", без противника"));
                break;
            }
            case LaunchPlace.Here or LaunchPlace.View when s.Other is { } other:
            {
                // (a new game begins there only when the save is lost: where the character stood)
                levels.AddRange(StartPoint.InPlaceOfFirst(gameData, other.Source, other.Data, "уровень сохранения"));
                startPatches = StartPoint.Patches(c.Save!.Position, torch: false);
                Log.Info("playtest", $"Сохранение играли в {other.Source}: он снова вместо {StoryStart.Level}");
                break;
            }
            case LaunchPlace.Here:
            case LaunchPlace.View:
            {
                var at = place == LaunchPlace.Here && s.Character is { } who ? who : s.View;
                bool torch = !StartPoint.HasStartTorchModel(LevelObjects.Read(RfcReader.Parse(hereData!), LevelObjects.Globals.Load(gameData)));
                levels.AddRange(StartPoint.InPlaceOfFirst(gameData, s.Here!.Source, hereData!, "открытый уровень"));
                startPatches = StartPoint.Patches(at.Feet, torch);
                front = at.Front;
                Log.Info("playtest", $"Начало новой игры: {s.Here.Source} вместо {StoryStart.Level}, точка ({at.Feet.X:0}, {at.Feet.Y:0}, {at.Feet.Z:0}); " +
                                     (torch ? "факел начала рядом" : "без факела начала (в уровне свои TorchA02)"));
                break;
            }
            case LaunchPlace.Story or LaunchPlace.Whole when s.StoryPlace is { } moved:
            {
                // the first level itself with the character moved: its torch goes along, the story's Derrin stays
                var story = s.Edited.FirstOrDefault(e => LevelView.SamePath(e.Target, StoryStart.Level))?.Data ?? gameData.Read(StoryStart.Level);
                bool torch = !StartPoint.HasStartTorchModel(LevelObjects.Read(RfcReader.Parse(story), LevelObjects.Globals.Load(gameData)));
                startPatches = StartPoint.Patches(moved.Feet, torch, derrin: true);
                front = moved.Front;
                break;
            }
            case LaunchPlace.Arena:
            {
                var arena = s.Edited.FirstOrDefault(e => LevelView.SamePath(e.Target, StartPoint.Arena))?.Data ?? gameData.Read(StartPoint.Arena);
                levels.AddRange(StartPoint.InPlaceOfFirst(gameData, StartPoint.Arena, arena, "арена игры"));
                startPatches = StartPoint.Patches(StartPoint.ArenaFeet, torch: !StartPoint.HasStartTorchModel(LevelObjects.Read(RfcReader.Parse(arena), LevelObjects.Globals.Load(gameData))));
                front = StartPoint.ArenaFront;
                Log.Info("playtest", $"Арена игры вместо {StoryStart.Level}");
                break;
            }
            case LaunchPlace.Facility:
            {
                var test = TestFacilityLevel.Build(gameData, LevelObjects.Globals.Load(gameData));
                levels.Add(test.ToBuiltLevel());
                startPatches = StartPoint.TestLevel();
                Log.Info("playtest", $"Тестовый уровень вместо {StoryStart.Level}: объектов {test.Objects.Count}, существ {test.Creatures.Count}" +
                                     (test.Notes.Count > 0 ? $"; замечания: {string.Join("; ", test.Notes)}" : ""));
                break;
            }
        }
        // the standing character of the quick start looks the way it does in the editor
        if (c.Quick)
            startPatches.AddRange(StartPoint.Facing(front));
        foreach (var e in s.Edited)
        {
            if (place is not (LaunchPlace.Story or LaunchPlace.Whole) && LevelView.SamePath(e.Target, StoryStart.Level))
            {
                Log.Info("playtest", $"Правка {e.Target} не взята: на месте первого уровня — " +
                                     (place == LaunchPlace.Room ? StartLevels.TitleOf(s.StartSource) : place == LaunchPlace.Facility ? "тестовый уровень" : place == LaunchPlace.Arena ? "арена" : $"открытый уровень {s.HereName}"));
                continue;
            }
            levels.Add(e);
            Log.Info("playtest", $"В копию: {e.Target} ← {e.SceneFile}");
        }
        // the grounds: as the project keeps them, that of the open level as it is now; the sheets of their water (0.9.70)
        if (s.Ground is { } now)
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].IsLevel && LevelView.SamePath(levels[i].From ?? levels[i].Target, now.Source))
                    levels[i] = levels[i] with { Ground = now.Changes };
        // (a level the save has been in keeps the ground it had then, as it keeps all else)
        List<string> noGround = [], oldGround = [];
        var grounds = LevelGrounds.AddTo(gameData, project, levels, noGround, c.Save, oldGround);
        foreach (var why in noGround)
            Log.Warn("playtest", $"Своя земля не взята: {why}");
        List<ExePatch> patches = [];
        List<OwnAbility> abilities = [];
        if (project != null)
        {
            void Put(BuiltLevel l)
            {
                levels.Add(l);
                Log.Info("playtest", $"В копию: {l.Target} ← {l.Title ?? l.SceneFile}");
            }
            var problems = new List<string>();
            void Told(string about)
            {
                foreach (var p in problems)
                    Log.Warn("playtest", $"{about}: {p}");
                problems.Clear();
            }
            // the project's changes to the game's items (items/items.json): a changed objdb.rdb, objstrings.rdb with own texts
            ItemEdits.Build(gameData, project).ForEach(Put);
            // the project's physics (physics/edits.json): changed copies of the game's model files
            foreach (var model in PhysicsEdits.BuildModels(gameData, project, problems))
                Put(model);
            Told("Физика");
            // the project's own pictures in place of game textures (textures/edits.json)
            foreach (var texture in TextureEdits.BuildTextures(gameData, project, problems))
                Put(texture);
            Told("Текстура не взята");
            // the project's own sounds in place of the game's (sounds/edits.json, 0.9.42)
            foreach (var sound in SoundEdits.BuildSounds(gameData, project, problems))
                Put(sound);
            Told("Звук не взят");
            // the project's own models and their pictures: the kit's two packages (models/models.json, 0.9.48)
            foreach (var model in OwnModels.BuildModels(gameData, project, problems))
                Put(model);
            Told("Своя модель");
            // the project's characteristics of races (characters/races.json, 0.9.44)
            foreach (var races in RaceStats.Build(gameData, project, withExe: true, problems))
                Put(races);
            Told("Расы");
            // the project's talks and who is a foe or a friend to the player: a changed charroles.rdb (talks/*.json, the levels)
            foreach (var talks in TalkEdits.Build(gameData, project, problems, levels))
                Put(talks);
            Told("Разговоры");
            // the project's power trees (powers/*.pwr) and its abilities (abilities/*.json, 0.9.52): the trees and the sheets of icons with them, after
            // the project's own pictures; the costs of the game's powers are written into the copy's own exe below
            var before = levels.ToHashSet();
            abilities = AbilityEdits.AddTo(gameData, project, levels, problems);
            foreach (var l in levels.Where(l => !before.Contains(l)))
                Log.Info("playtest", $"В копию: {l.Target} ← {l.Title ?? l.SceneFile}");
            if (abilities.Count > 0)
                Log.Info("playtest", $"Свои способности в копию: {string.Join(", ", abilities.Select(a => $"«{a.Name}» ({a.Identity:X})" + (a.OnBar ? $", ячейка {a.Slot}" : "")))}");
            Told("Способности");
            patches = PowerEdits.BuildCosts(project, problems);
            Told("Стоимость силы не взята");
            // the project's AI numbers (ai/engine.json): changes of the copy's exe too
            var ai = AiEngineSettings.Build(project, problems);
            patches.AddRange(ai);
            if (ai.Count > 0)
                Log.Info("playtest", $"Числа ИИ в копию: {AiEngineSettings.Describe(AiEngineSettings.Load(project))}");
            Told("Числа ИИ не взяты");
            // gravity, resistance and friction of the whole world (physics/world.json, 0.9.49)
            var world = WorldPhysics.Build(project, problems);
            patches.AddRange(world);
            if (world.Count > 0)
                Log.Info("playtest", $"Физика мира в копию: {WorldPhysics.Describe(WorldPhysics.Load(project))}");
            Told("Физика мира не взята");
            // races whose health or balance the code sets itself: that instruction is switched off in the copy
            patches.AddRange(RaceStats.BuildPatches(project));
        }
        patches.AddRange(startPatches);
        // another's body and the bars of health; what they say is Russian, so the letters are needed whatever the project has (0.9.55)
        // (together nobody takes another's body; the time is one for all: whoever slows it slows it for everybody)
        var play = s.RuntimeFile == null || !s.Game.Version.IsKnown ? null : s.Together != null ? new PlayOptions(Bodies: false, Bars: c.Bars, Time: c.Bodies, BarsKey: true) : new PlayOptions(c.Bodies, c.Bars, s.As, Time: c.Bodies, Save: true, BarsKey: true);
        // whence he is seen, everybody chooses for himself
        play = play == null ? null : play with { View = c.View, First = c.First };
        // the game speaks Russian, or English when the player chooses it in the game's settings; the choice stays with the copy (0.9.59)
        string? silent = null;
        var words = s.RuntimeFile != null && s.Game.Version.IsKnown ? GameWords.ForCopy(gameData, levels, Tongue.English ? GameLanguage.English : GameLanguage.Russian, out silent) : null;
        if (words != null)
            Log.Info("playtest", "Игра в копии на русском: язык меняется в её настройках");
        else if (silent != null)
            Log.Info("playtest", "Перевод комплекта в копию не положен: " + silent);
        // the project's character: his body and name too when the game goes straight in, else the player makes those in its own window
        var hero = s.RuntimeFile != null && s.Game.Version.IsKnown && !Core.Characters.Hero.IsPlain(s.Hero) ? s.Hero : null;
        if (hero != null)
            Log.Info("playtest", $"Персонаж в копию{(c.Quick ? "" : " (тело и имя — из окна игры)")}: {Core.Characters.Hero.Describe(hero, Core.Characters.Hero.ThingsOf(gameData, levels), c.Quick)}");
        // how the body of the player's character grows, and what can be eaten (characters/body.json, items/items.json; 0.9.64)
        var body = s.RuntimeFile != null && s.Game.Version.IsKnown ? Core.Characters.BodyRules.Load(project) : null;
        List<Core.Characters.FoodLine> foods = [];
        if (body is { Grows: true })
        {
            if (project != null && ItemEdits.Load(project) is { FoodCount: > 0 } eaten)
            {
                var globals = LevelObjects.Globals.Load(gameData);
                foods = Core.Characters.BodyRules.Foods(eaten, Core.Characters.Hero.ThingsOf(gameData, levels), id => ItemCatalog.Title(globals, id));
            }
            Log.Info("playtest", $"Развитие тела в копию: {body.Describe()}; еды и питья {foods.Count}");
        }
        // both must have the same level and the same things (0.9.66)
        // (a start that shows the game's first menu has «СЕТЕВАЯ ИГРА» there: whoever joins must have the same)
        bool menu = s.Together == null && !c.Quick && s.RuntimeFile != null && s.Game.Version.IsKnown;
        uint content = s.Together != null || menu ? TogetherFile.Content(levels) : 0;
        if (s.Together != null)
        {
            patches.Add(TogetherFile.AnotherGame);
            Log.Info("playtest", $"Игра вместе: {(s.Together.Host ? "хозяин" : "гость у " + s.Together.Address)}, порт {s.Together.Port}, уровень и мод {content:X8}");
        }
        // the letters: for those words, for what the author wrote (0.9.52), for what the module says (0.9.55)
        if (words != null || body is { Grows: true } || play is { Any: true } || project != null && RussianLetters.Wanted(project))
        {
            var letters = RussianLetters.AddTo(gameData, levels);
            if (letters.Count > 0)
                Log.Info("playtest", "Русские буквы в шрифт копии: в игре их нет");
            patches.AddRange(letters);
        }
        // floors of one's own higher than the level lets people walk: the level is made higher (0.9.48)
        heights = LevelHeights.Fit(gameData, levels);
        if (oldGround.Count > 0)
            heights.Add($"Земля прежняя, как у сохранения ({string.Join(", ", oldGround)}): новую покажет обычный F5");
        // a doorway cut in the start room's walls leads into the next cells, not into the black (0.9.57)
        DoorwayPieces.Open(gameData, levels);
        // events of the levels of the project's own (rules/*.json, 0.9.53): the open level stands in place of the first one, and so do its events
        string events = "";
        if (project != null)
        {
            var problems = new List<string>();
            events = RuleEdits.AddTo(gameData, project, levels, problems);
            foreach (var p in problems)
                Log.Warn("playtest", $"События: {p}");
            if (events.Length > 0)
                Log.Info("playtest", $"Свои события в копию: {events.Split('\n').Count(l => l.StartsWith("event ", StringComparison.Ordinal))}");
        }
        // the movements of the project's own that its abilities and events play (motions/*.emc, 0.9.63)
        var lost = new List<string>();
        var module = AbilityEdits.WithIcons(Core.Motions.MotionEdits.With(AbilityEdits.Files(abilities, events, test: true), gameData, project, lost), gameData, abilities, a => project == null ? null : AbilityEdits.Picture(project, a));
        foreach (var p in lost)
            Log.Warn("playtest", $"Движения: {p}");
        // the sky and the weather over the levels (levels/sky.json, 0.9.69)
        var skies = LevelSkies.ForGame(project, place is not (LaunchPlace.Story or LaunchPlace.Whole), place switch
        {
            LaunchPlace.Room => LevelSkies.Find(project, s.StartSource),
            LaunchPlace.Here or LaunchPlace.View => LevelSkies.Find(project, s.Other?.Source ?? s.Here!.Source),
            LaunchPlace.Arena => LevelSkies.Find(project, StartPoint.Arena),
            _ => null,
        });
        if (skies.Count > 0)
            Log.Info("playtest", $"Небо в копию: {string.Join("; ", skies.Select(e => $"{Path.GetFileNameWithoutExtension(e.Level)} — {e.Sky.Describe()}"))}");
        // who trades in them (trade/traders.json, 0.9.72)
        var tradeProblems = new List<string>();
        var traders = s.RuntimeFile != null && s.Game.Version.IsKnown ? Core.Trade.TradeEdits.ForCopy(gameData, project, levels, tradeProblems) : null;
        foreach (var p in tradeProblems)
            Log.Warn("playtest", $"Торговцы: {p}");
        if (traders != null)
            Log.Info("playtest", Core.Trade.TradeEdits.Title(Core.Trade.TradeEdits.Load(project).Levels));
        var window = s.Size ?? (1280, 720);
        // whose the saves of this start are: what a later «Продолжить» builds the copy by
        var saves = (c.Save != null ? c.Save.Of ?? new SavesOf(false, nameof(LaunchPlace.Story)) : new SavesOf(c.Place == LaunchPlace.Whole, c.Place.ToString(), place is LaunchPlace.Here or LaunchPlace.View ? s.Here!.Source.ToString() : null)) with { Grounds = grounds };
        saves = saves with { Project = saves.Project ?? project?.Id };
        // the places of the menus «СОХРАНИТЬ» and «ЗАГРУЗИТЬ»: this project's in this scene
        var slots = s.RuntimeFile != null && s.Game.Version.IsKnown ? saves : null;
        // (two games beside each other and the kit's own checks are in windows)
        return PlaytestBuilder.Prepare(s.Game, c.Folder, new PlaytestOptions(Width: window.Item1, Height: window.Item2, Full: c.Full && s.Size == null && Program.SelfTestDir == null,
                QuickStart: c.Quick, Saves: saves, GoOn: c.Save, Mute: !c.Sound, Music: c.Music, ExePatches: patches, Fixes: true,
                Files: SlotsFile.With(OpenLevels.With(TogetherFile.With(Core.Trade.TradeEdits.With(WaterMap.With(LevelSkies.With(Core.Characters.BodyRules.With(Core.Characters.Hero.With(GameWords.With(PlayFile.With(module, gameData, play), words), hero, c.Quick,
                    hero == null ? null : Core.Characters.Hero.ThingsOf(gameData, levels)), body, foods, trial: true), s.RuntimeFile != null && s.Game.Version.IsKnown ? LevelSkies.Text(skies) : null), s.RuntimeFile != null && s.Game.Version.IsKnown ? WaterMap.FileOf(gameData, levels) : null), traders), s.Together, content, menu, project == null ? null : (project.Id, project.Name)), s.RuntimeFile != null && s.Game.Version.IsKnown ? OpenLevels.Text(levels) : null), slots, play is { Save: true })),
            LevelPlaytest.Overrides(levels));
    }

    /// <summary>
    /// The launch window (Shift+F5, and F5 the first time): what goes into the test copy of the game (hard links, own
    /// saves) and where the new game begins; it starts after the user agrees. Returns the window (the self-test looks at
    /// it), null when there is no game.
    /// </summary>
    public Window? RunTestCopy() => RunTestCopy(0);

    private Window? RunTestCopy(uint body)
    {
        if (ReadLaunchScene() is not { } s)
        {
            Info("Игра не найдена", "Без игры запускать нечего: укажите папку игры (ECK_GAME_DIR) и перезапустите редактор.");
            return null;
        }
        s.As = body;
        var last = LastChoice(s);
        var folder = new TextBox { Text = last.Folder, Width = 380 };
        var state = Ui.Text("", 12, Ui.Dim);
        RadioButton Place(LaunchPlace place, string text, bool edited) => new()
        {
            GroupName = "playtest-level",
            Content = Ui.Text(text, 13, edited ? Ui.Good : null, edited ? FontWeight.SemiBold : FontWeight.Normal),
            IsChecked = last.Place == place,
            Tag = place,
        };
        var room = Place(LaunchPlace.Room, StartLevels.IsIsland(s.StartSource) ? s.RoomEdited ? "Остров с вашими правками" : "Остров — начальный уровень" : s.RoomEdited ? "Стартовая комната с вашими правками" : "Стартовая комната редактора", s.RoomEdited);
        // a room that is open or edited has the creatures it has; the question is only for one made anew
        var opponent = new CheckBox
        {
            Content = Ui.Text("С противником (зомби)", 13),
            IsChecked = last.Opponent,
            Margin = new Thickness(28, 0, 0, 0),
            IsVisible = !s.StartRoomOpen && !s.RoomEdited && StartLevels.IsRoom(s.StartSource),
        };
        var facility = Place(LaunchPlace.Facility, $"Тестовый уровень «{TestFacilityLevel.Title}»: зал, арена с зомби, решётка с рычагом, " +
                                                  "запертая дверь с ключом, испытательная комната", false);
        var original = Place(LaunchPlace.Story, s.StoryEdited ? "Первый уровень игры с вашими правками (exanima01)" : "Первый уровень игры как есть (exanima01)", s.StoryEdited);
        string unsaved = s.Here is { Dirty: true } ? ", с несохранёнными правками" : "";
        RadioButton? here = s.Here == null || s.Character == null ? null : Place(LaunchPlace.Here, $"Открытый уровень «{s.HereName}» — где стоит персонаж{unsaved}", true);
        RadioButton? view = s.Here == null ? null : Place(LaunchPlace.View, $"Открытый уровень «{s.HereName}» — под центром 3D-вида{unsaved}", true);
        // a save, and the whole game (0.9.68)
        var saves = CopySaves.List(last.Folder);
        var saved = Place(LaunchPlace.Save, "Продолжить с сохранения:", false);
        var which = new ComboBox { ItemsSource = saves.Select(SaveText).ToList(), SelectedIndex = saves.Count > 0 ? 0 : -1, MinWidth = 330, MaxDropDownHeight = 420, Tag = "saves" };
        which.SelectionChanged += (_, _) => saved.IsChecked = true;
        ToolTip.SetTip(which, "Сохранения тестовой копии, новые сверху: проб по F5, всей игры и слоты из меню «Сохранить». Уровни, где персонаж уже был, останутся такими, какими их помнит сохранение; " +
                              "способности, предметы, события и остальные уровни — из проекта, как он сейчас.");
        var savedRow = Ui.Row(saved, which);
        savedRow.IsVisible = saves.Count > 0;
        var whole = Place(LaunchPlace.Whole, "Вся игра целиком: главное меню, новая игра, свои сохранения", false);
        ToolTip.SetTip(whole, "Как запускает игрок, но с вашими правками: заставка, меню, создание персонажа, первый уровень и дальше. Сохранения всей игры отдельны от проб по F5: " +
                              "они ждут следующего раза («Продолжить» в главном меню).");
        foreach (var r in new[] { here, view }.OfType<RadioButton>())
            ToolTip.SetTip(r, "Уровень встанет в копии на место первого уровня игры (вместе со своим рельефом), а игра начнётся в этой точке. " +
                              "Факел начала кладётся рядом, если в уровне нет своих факелов TorchA02; NPC начала сюжета (Деррин) не появляется. " +
                              "Выходы уровня в другие уровни могут вести не туда: игра считает его первым уровнем.");
        var editedText = Ui.Text(s.EditedProblem != null ? "Правки уровней не попадут в копию: " + s.EditedProblem
            : "Ваши правки уровней попадут в копию: " + string.Join(", ", s.Edited.Select(b => Path.GetFileNameWithoutExtension(b.Target.Entry) +
                (b.SceneFile == UnsavedSource ? " (ещё не сохранено)" : ""))) +
              (s.Edited.Any(b => !LevelView.SamePath(b.Target, StoryStart.Level)) ? ". До уровней дальше первого нужно дойти в игре." : "."),
            12, s.EditedProblem != null ? Ui.Bad : Ui.Good);
        editedText.IsVisible = s.Edited.Count > 0 || s.EditedProblem != null;
        var quick = new CheckBox
        {
            Content = Ui.Text("Сразу в игру: персонаж уже стоит на месте (без заставок, меню, создания персонажа и пробуждения)", 13),
            IsChecked = last.Quick,
        };
        ToolTip.SetTip(quick, "Комплект меняет код начала в Exanima.exe тестовой копии (только для версии 0.9.5.2g; оригинал игры не трогается). " +
                              "Старые сохранения копии откладываются в её Userdata\\old_saves. EXIT в меню игры закрывает её, " +
                              "а после смерти кнопка RESTART начинает уровень заново.");
        var full = new CheckBox { Content = Ui.Text("Во весь экран", 13), IsChecked = last.Full, Tag = "full" };
        ToolTip.SetTip(full, "Alt + Enter в игре — окно 1280×720 и обратно; Alt + Tab — в редактор (игра свернётся и подождёт).");
        // the two bodies of the player's character (0.9.68, point 49)
        var growth = ProjectBody();
        RadioButton Body(string text, bool grows, string tip)
        {
            var r = new RadioButton { GroupName = "playtest-body", Content = Ui.Text(text, 13), IsChecked = growth.Grows == grows, IsEnabled = s.RuntimeFile != null, Tag = grows ? "body-ours" : "body-vanilla" };
            ToolTip.SetTip(r, tip);
            return r;
        }
        var vanilla = Body(Core.Characters.BodyRules.AsInGame, false, "Тело, сумка и силы персонажа — как в самой игре");
        var ours = Body(Core.Characters.BodyRules.Ours, true, "Новая сумка с квадратом телосложения; каким он начинает и как скоро меняется — «Редакторы → Тело героя и еда…»");
        ours.Margin = new Thickness(14, 0, 0, 0);
        var bodyWords = Ui.Text("Тело персонажа:", 13);
        bodyWords.VerticalAlignment = VerticalAlignment.Center;
        bodyWords.Margin = new Thickness(0, 0, 8, 0);
        var bodyRow = Ui.Row(bodyWords, vanilla, ours);
        var sound = new CheckBox
        {
            Content = Ui.Text("Со звуком", 13),
            IsChecked = last.Sound,
            Margin = new Thickness(24, 0, 0, 0),
        };
        ToolTip.SetTip(sound, "Громкость — как в ваших настройках игры (если там 0 — 100). Без галочки копия молчит.");
        var music = new CheckBox
        {
            Content = Ui.Text("С музыкой", 13),
            IsChecked = last.Music,
            Margin = new Thickness(24, 0, 0, 0),
        };
        ToolTip.SetTip(music, "Музыка игры (ключ Music в Exanima.ini копии). Ваши собственные настройки игры не меняются.");
        sound.IsCheckedChanged += (_, _) => music.IsEnabled = sound.IsChecked == true;
        music.IsEnabled = sound.IsChecked == true;
        // the runtime module (ТЗ §14): the game started from the copy loads it; it only reads the player's position
        var runtimeBox = new CheckBox
        {
            Content = Ui.Text("Персонаж игры в 3D-виде (модуль игры, только чтение)", 13),
            IsChecked = last.Runtime,
            IsEnabled = s.RuntimeFile != null,
        };
        ToolTip.SetTip(runtimeBox, s.RuntimeFile == null
            ? $"В комплекте нет модуля игры ({RuntimeModule.Folder}\\{RuntimeModule.FileName})."
            : "Комплект загрузит в игру тестовой копии свой модуль eck_runtime.dll. Он сверяет код игры в четырёх местах (версия 0.9.5.2g) " +
              "и на другой версии сам выключается; в память игры ничего не пишет, только читает позицию персонажа. Пока игра идёт, " +
              "персонаж виден в 3D-виде оранжевой меткой, если открыт уровень, где началась игра. Файлы игры и системы не подменяются.");
        var bodiesBox = new CheckBox
        {
            Content = Ui.Text("Для проверки: вселяться в существ (B), замедлять время (N, M)", 13),
            IsChecked = last.Bodies,
            IsEnabled = s.RuntimeFile != null,
        };
        ToolTip.SetTip(bodiesBox, "B — вселиться в существо под курсором: вы ходите, бьёте и применяете силы его телом; ещё раз B — вернуться в себя. " +
                                  "Ваше тело при этом никто не замечает и не убьёт. N — медленнее, ещё медленнее, стоп; M — как обычно.");
        // the views from behind the shoulder and out of the eyes (0.9.72, point 64)
        var eyesBox = new CheckBox
        {
            Content = Ui.Text("Вид от первого и третьего лица (G). Начать:", 13),
            IsChecked = last.View,
            IsEnabled = s.RuntimeFile != null,
            Tag = "view",
        };
        ToolTip.SetTip(eyesBox, "G в игре — по кругу: вид игры, из-за плеча, из глаз. Мышь поворачивает вид, колесо — ближе и дальше (из-за плеча). W, A, S, D — идти туда, куда смотрите; Shift — бегом, Alt — шагом. " +
                                "Удар, дверь, предмет — то, что посередине экрана. Щелчок средней кнопкой мыши — курсор: взять вещь, открыть, положить в сумку; ещё щелчок — убрать. Пока открыта сумка или меню, он есть и так.");
        var eyesFirst = new ComboBox
        {
            ItemsSource = new[] { "с вида игры", "из-за плеча", "из глаз" }.Select(Tongue.T).ToList(), SelectedIndex = (int)last.First, MinWidth = 130, IsEnabled = s.RuntimeFile != null && last.View, Tag = "view-first",
        };
        eyesBox.IsCheckedChanged += (_, _) => eyesFirst.IsEnabled = eyesBox.IsChecked == true;
        var barsBox = new CheckBox
        {
            Content = Ui.Text("Полоски здоровья (HP) видны сразу; без галочки — только по клавише H", 13),
            IsChecked = last.Bars,
            IsEnabled = s.RuntimeFile != null,
            Tag = "bars",
        };
        ToolTip.SetTip(barsBox, "H в игре показывает их и убирает. Длина — по здоровью, засечка — каждые 100 (столько у человека), цвет — враг, нейтральный, друг. " +
                                "Кого не ранят, у того полоска прозрачная. Убраны — их нет ни над кем, и ваша такая, как в самой игре.");
        var howTo = Ui.Text("", 12, Ui.Accent);
        var places = new[] { room, facility, original, here, view, saved, whole }.OfType<RadioButton>().ToList();
        LaunchPlace Chosen() => places.FirstOrDefault(r => r.IsChecked == true)?.Tag is LaunchPlace p ? p : LaunchPlace.Room;
        void Choice()
        {
            opponent.IsEnabled = room.IsChecked == true;
            var place = Chosen();
            quick.IsEnabled = place is not (LaunchPlace.Whole or LaunchPlace.Save);
            howTo.Text = (place == LaunchPlace.Whole ? "Игра откроется с главного меню: «Начать» — новая игра, «Продолжить» — ваши сохранения всей игры. "
                             : place == LaunchPlace.Save ? "Игра откроется сразу там, где была сохранена. "
                             : quick.IsChecked == true
                             ? $"Игра откроется сразу {PlaceText(s, place)}: персонаж уже стоит на своём месте. "
                             : "Игра откроется с главного меню. Начните новую игру (BEGIN), создайте персонажа как обычно — после " +
                               $"загрузки вы окажетесь {PlaceText(s, place)}. ") +
                         "В игре: правая кнопка мыши — идти, TAB — боевая стойка, " +
                         "левая кнопка — удар, I — инвентарь (предмет с пола перетащите на фигуру, чтобы взять в руки), F5 — сохранить, F9 — вернуться к сохранению." +
                         (s.StoryEdited && place is not (LaunchPlace.Story or LaunchPlace.Whole or LaunchPlace.Save) && !(place is LaunchPlace.Here or LaunchPlace.View && !s.HereFirst)
                             ? " Правка exanima01 в этот раз в копию не попадёт: на месте первого уровня будет " +
                               (place == LaunchPlace.Facility ? "тестовый уровень." : place is LaunchPlace.Here or LaunchPlace.View ? $"«{s.HereName}»." : "стартовая комната.")
                             : "");
        }
        foreach (var r in places.Cast<ToggleButton>().Append(quick))
            r.IsCheckedChanged += (_, _) => Choice();
        Choice();
        var w = new Window
        {
            Title = "Запуск игры",
            Width = 760,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        Button go = null!, cancel = null!;
        go = Ui.Button("Запустить", async () =>
        {
            var target = folder.Text?.Trim() ?? "";
            if (target.Length == 0)
                return;
            go.IsEnabled = cancel.IsEnabled = false;
            var place = Chosen();
            var choice = new LaunchChoice(place, opponent.IsChecked == true, place == LaunchPlace.Save || place != LaunchPlace.Whole && quick.IsChecked == true, sound.IsChecked == true, music.IsChecked == true,
                runtimeBox.IsChecked == true, bodiesBox.IsChecked == true, target)
            {
                Full = full.IsChecked == true, Bars = barsBox.IsChecked == true, View = eyesBox.IsChecked == true, First = (PlayView)Math.Max(0, eyesFirst.SelectedIndex), Save = place == LaunchPlace.Save ? saves.ElementAtOrDefault(which.SelectedIndex) : null,
            };
            if (growth.Grows != (ours.IsChecked == true))
            {
                growth.Grows = !growth.Grows;
                KeepBody(growth);
                s.Project = _project;
            }
            var problem = await Launch(s, choice, t =>
            {
                state.Text = t;
                _status.Text = t;
            });
            if (problem == null)
            {
                w.Close();
                return;
            }
            state.Text = problem;
            state.Foreground = Ui.Bad;
            go.IsEnabled = cancel.IsEnabled = true;
        });
        go.FontWeight = FontWeight.Bold;
        cancel = Ui.Button("Отмена", () => w.Close());
        var browse = Ui.Button("Обзор…", async () =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Tongue.T("Папка тестовой копии (на диске игры, вне папки игры)"),
                AllowMultiple = false,
            });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
                folder.Text = Path.Combine(path, "ECK Playtest");
        });
        // what the copy is, till there is one
        var about = Ui.Text("• Пакеты игры подключаются жёсткими ссылками: место на диске почти не тратится, оригиналы не меняются.\n" +
                            "• У копии свои сохранения и настройки (папка Userdata внутри копии), ваши сохранения не трогаются.\n" +
                            "• Моды из папки игры (например, мод совместной игры) в копию не попадают: копия — это чистая игра.", 12);
        about.IsVisible = !File.Exists(Path.Combine(last.Folder, PlaytestBuilder.MarkerFile));
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(10,
                Ui.Text("Запуск игры в тестовой копии", 16, Ui.Accent, FontWeight.SemiBold),
                Ui.Text("Набор соберёт отдельную копию игры и запустит её. Потом F5 запускает игру сразу, с этими же настройками; Ctrl + F5 — с последнего " +
                        "сохранения, Alt + F5 — всю игру с главным меню; это окно — Shift + F5.", 13),
                about,
                Ui.Text("Где начнётся новая игра:", 13, null, FontWeight.SemiBold),
                room,
                opponent,
                facility,
                original,
                (Control?)here ?? new Border(),
                (Control?)view ?? new Border(),
                Ui.Text("Или:", 13, null, FontWeight.SemiBold),
                savedRow,
                whole,
                editedText,
                quick,
                Ui.Row(full, sound, music),
                bodyRow,
                barsBox,
                bodiesBox,
                Ui.Row(eyesBox, eyesFirst),
                runtimeBox,
                howTo,
                Ui.Row(Ui.Text("Папка копии:", 13), folder, browse),
                Ui.Text($"Папка должна быть на том же диске, что и игра ({Path.GetPathRoot(s.Game.Directory)}), и вне папки игры.", 12, Ui.Dim),
                state,
                Ui.Row(go, cancel)),
        };
        Ui.Quiet(w).ShowDialog(this);
        return w;
    }

    private System.Diagnostics.Process? _gameProcess;

    /// <summary>When the game started from the test copy closes: its own log (Userdata\Exanima.log) into the journal (ТЗ §14).</summary>
    private void WatchGame(System.Diagnostics.Process p, string copy)
    {
        _gameProcess = p;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) =>
        {
            int? code = null;
            try
            {
                code = p.ExitCode;
            }
            catch (InvalidOperationException)
            {
            }
            var lines = GameLog.Read(copy);
            var summary = GameLog.Summary(lines, code);
            var problems = GameLog.Problems(lines);
            Dispatcher.UIThread.Post(() =>
            {
                if (problems.Count > 0)
                    Log.Warn("game", summary);
                else
                    Log.Info("game", summary);
                var runtime = ReferenceEquals(_gameProcess, p) ? FinishRuntime() : null;
                if (runtime != null)
                    Log.Info("runtime", runtime);
                _status.Text = summary + (runtime != null ? " " + runtime : "") + " «Игра → Журнал игры» — весь журнал.";
                if (ReferenceEquals(_gameProcess, p))
                    _gameProcess = null;
                p.Dispose();
            });
        };
    }

    /// <summary>«Игра → Журнал игры»: the game's own log of the test copy (returns its text; a window unless in the self-test).</summary>
    public string ShowGameLog(string? copy = null)
    {
        copy ??= _settings.PlaytestFolder;
        if (copy == null || !Directory.Exists(copy))
        {
            _status.Text = "Тестовая копия ещё не создавалась: «Игра → Запустить игру (тестовая копия)…».";
            return "";
        }
        var lines = GameLog.Read(copy);
        var problems = GameLog.Problems(lines);
        string text = lines.Count == 0
            ? "Журнала игры ещё нет: игра из этой копии не запускалась."
            : (problems.Count > 0 ? $"Строки с ошибками ({problems.Count}):\n{string.Join("\n", problems)}\n\n" : "Ошибок в журнале нет.\n\n") +
              "Весь журнал:\n" + string.Join("\n", lines);
        if (Program.SelfTestDir == null)
            Info("Журнал игры (тестовая копия)", text + $"\n\nФайл: {GameLog.PathOf(copy)}" +
                 (_gameProcess is { HasExited: false } ? "\nИгра ещё идёт: журнал допишется." : ""));
        return text;
    }

    private async void OpenTestCopyFolder()
    {
        var f = _settings.PlaytestFolder;
        if (f != null && Directory.Exists(f))
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(f));
        else
            _status.Text = "Тестовая копия ещё не создавалась: «Игра → Запустить игру (тестовая копия)…».";
    }
}
