using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;
using StbImageWriteSharp;

namespace Eck.Editor.App;

/// <summary>
/// "--eck-selftest &lt;folder&gt;": the editor opens off-screen, builds the start room, checks it, saves pictures of the
/// view and of the whole window and report.json into the folder, then exits (code 0 — all checks passed).
/// </summary>
public sealed partial class SelfTest
{
    private readonly MainWindow _window;
    private readonly string _dir;
    private readonly List<(string Name, bool Ok, string Details)> _checks = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public SelfTest(MainWindow window, string dir)
    {
        _window = window;
        _dir = dir;
        Directory.CreateDirectory(dir);
    }

    private void Check(string name, bool ok, string details)
    {
        _checks.Add((name, ok, details));
        Log.Write(ok ? LogLevel.Info : LogLevel.Error, "selftest", $"{(ok ? "OK  " : "FAIL")} {name}: {details}");
    }

    /// <summary>Diagnostic line of the report (not a check).</summary>
    private void Note(string name, string details)
    {
        _notes.Add((name, details));
        Log.Info("selftest", $"note {name}: {details}");
    }

    private readonly List<(string Name, string Details)> _notes = new();

    /// <summary>
    /// Isolated bright pixels of a shot (much brighter than their surroundings) and what lies under them: a hunt for
    /// sparkles on surfaces that no light reaches.
    /// </summary>
    private string BrightSpots((int W, int H, byte[] Rgba) shot, Camera camera)
    {
        var (w, h, rgba) = shot;
        float Lum(int x, int y)
        {
            int i = (y * w + x) * 4;
            return (rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3f;
        }
        var found = new List<(int X, int Y, float L)>();
        for (int y = 3; y < h - 3; y += 1)
        {
            for (int x = 3; x < w - 3; x += 1)
            {
                float l = Lum(x, y);
                if (l < 90)
                    continue;
                float around = (Lum(x - 3, y) + Lum(x + 3, y) + Lum(x, y - 3) + Lum(x, y + 3)) / 4f;
                if (l - around > 45 && found.All(f => Math.Abs(f.X - x) + Math.Abs(f.Y - y) > 24))
                    found.Add((x, y, l));
            }
        }
        var lines = new List<string> { $"найдено {found.Count}" };
        foreach (var (x, y, l) in found.Take(16))
        {
            var (ro, rd) = camera.Ray(x + 0.5f, y + 0.5f, w, h);
            var hit = _window.World.PickTriangle(ro, rd);
            if (hit == null)
            {
                lines.Add($"({x},{y}) {l:F0}: пусто");
                continue;
            }
            var (item, _, p, tri) = hit.Value;
            var part = item.Part >= 0 ? item.Model.Parts[item.Part].Name : "-";
            var mat = item.Model.MaterialOfTriangle(tri);
            var a = item.Model.Triangles[tri * 3];
            var b = item.Model.Triangles[tri * 3 + 1];
            var c = item.Model.Triangles[tri * 3 + 2];
            var n = Vector3.Normalize(Vector3.TransformNormal(Vector3.Cross(b - a, c - a), item.World));
            lines.Add($"({x},{y}) {l:F0}: {item.Layer} {item.Model.Path.Entry}/{part} материал {mat?.Name} " +
                      $"(текстура {mat?.TextureName}, нормали {(mat?.Normal != null ? "да" : "нет")}) в ({p.X:F0}, {p.Y:F0}, {p.Z:F0}), " +
                      $"нормаль ({n.X:F2}, {n.Y:F2}, {n.Z:F2})");
        }
        return string.Join("; ", lines);
    }

    public async Task RunAsync()
    {
        int code = 1;
        try
        {
            FilterForeignMoves();
            await Run();
            Note("посторонние движения мыши от Windows", ForeignMovesText());
            code = _checks.All(c => c.Ok) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Check("самопроверка без исключений", false, ex.ToString());
        }
        try
        {
            Write(code);
        }
        catch (Exception ex)
        {
            // the run must end even when the report cannot be written
            Log.Error("selftest", "Отчёт самопроверки не записан", ex);
            code = 3;
        }
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
            life.Shutdown(code);
    }

    private async Task Run()
    {
        // pictures are compared: nothing turns by itself
        Turntable.Still = true;
        var view = _window.View;
        Check("3D-вид запущен", view.Device != null && view.Renderer != null, view.Device?.Describe() ?? "нет контекста OpenGL");
        Check("игра открыта", _window.Game != null, _window.Game?.Install.Directory ?? "не найдена");
        Check("окно самопроверки — вне экранов пользователя (курсор над ним не мешает проверкам)", OffScreen.IsOff(_window),
            $"окно {OffScreen.Where(_window)?.ToString() ?? "?"}");
        if (_window.Game == null || view.Renderer == null)
            return;

        // wait for the room: models from the game, then their upload to the GPU
        var loadClock = Stopwatch.StartNew();
        while (loadClock.Elapsed.TotalSeconds < 90)
        {
            view.Redraw();
            await Task.Delay(200);
            if ((_window.Builder?.Pending ?? 1) == 0 && view.Renderer.PendingUploads == 0 && _window.World.Items.Count > 0)
                break;
        }
        await Frames(3);
        if (LookMode)
        {
            await LookSweep();
            return;
        }
        if (LookOnly)
        {
            GameLookChecks();
            await GameWindowChecks();
            await WindowShot("window.png");
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "thing")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
                await ThingLookChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "ownitems")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
                await OwnItemChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "blender")
        {
            await BlenderChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "workspace")
        {
            await WorkspaceChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "creatures")
        {
            _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Существа"), "Существа", _window.Game!.Install));
            _window.OpenLevel(StoryStart.Level);
            _hwnd = OperatingSystem.IsWindows() ? _window.TryGetPlatformHandle()?.Handle ?? 0 : 0;
            if (await WaitLevel(240))
                await CreatureEditChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "doors")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
                await DoorChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "talk")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
            {
                _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Разговоры"), "Разговоры", _window.Game!.Install));
                await TalkChecks();
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "abilities")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
            {
                _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Способности"), "Способности", _window.Game!.Install));
                await AbilityChecks();
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "powers")
        {
            _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Силы"), "Силы", _window.Game!.Install));
            await PowerChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "sky")
        {
            await SkyChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "trade")
        {
            await TradeChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "build")
        {
            _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Сборка"), "Сборка", _window.Game!.Install));
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240) && _window.Document is { } scene)
            {
                scene.AddPlacement("barrel wdo1 a01", System.Numerics.Matrix4x4.CreateTranslation(8100, 0, 4200));
                _window.SaveLevel();
                await GameBuildChecks();
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "island")
        {
            await IslandChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "ground")
        {
            await GroundChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "skyfit")
        {
            await SkyFit();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "rules")
        {
            _window.OpenLevel(StoryStart.Level);
            if (await WaitLevel(240))
            {
                _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "События"), "События", _window.Game!.Install));
                await RuleChecks();
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "hero")
        {
            await HeroChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "motions")
        {
            await MotionChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "growth")
        {
            await BodyGrowthChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "sound")
        {
            await SceneSoundChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "language")
        {
            await LanguageChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "launch")
        {
            await LaunchChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "together")
        {
            await TogetherChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "play")
        {
            await PlayChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "models")
        {
            await OwnModelChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "panel")
        {
            await PanelChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") is { } tex && tex.StartsWith("tex"))
        {
            if (tex.Contains("start")) await CharacterChecks();
            if (tex.Contains("panel")) await PanelChecks();
            if (tex.Contains("live")) await LivePhysicsChecks(game: false);
            _window.ShowAssets();
            await Until(() => _window.Assets.Catalog != null, 30);
            await TextureChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "place")
        {
            await PlacingChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "live")
        {
            await LivePhysicsChecks(game: true);
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "start")
        {
            await CharacterChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "room" && Environment.GetEnvironmentVariable("ECK_SELFTEST_PROJECT") is { Length: > 0 } theirs)
        {
            // the start room of a project made elsewhere: everybody in it
            _window.UseProject(Eck.Core.Projects.EckProject.Load(theirs));
            _window.NewStartRoom();
            await WaitLevel(120);
            await Until(() => _window.Builder?.Pending == 0, 60);
            _window.View.ToCharacterCamera(animate: false);
            _window.Select(null);
            await Frames(20);
            await GameView("room");
            await Shot("room_game.png");
            await PeopleSheet(everyone: true, file: "people_room.png");
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") is { } one && one.StartsWith("file:", StringComparison.Ordinal))
        {
            // files of the game as the panel on the right shows them: ECK_SELFTEST_ONLY=file:Resource.rpk/ogrebase.rfc,…
            foreach (var path in one["file:".Length..].Split(',').Select(Eck.Core.Assets.AssetPath.Parse))
                await FileShot(path);
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "lists")
        {
            await ListChecks();
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "shots" && Environment.GetEnvironmentVariable("ECK_SHOTS") is { Length: > 0 } shots)
        {
            await ShotList(shots);
            return;
        }
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "ties")
        {
            await TieChecks();
            return;
        }
        if (RacesOf is { Length: > 0 } races)
        {
            foreach (int race in races)
                await RaceSheet(race);
            return;
        }
        if (PeopleOf is { Length: > 0 } levels)
        {
            // the levels of a project made elsewhere (a scene that was in the game): the same people in the editor
            if (Environment.GetEnvironmentVariable("ECK_SELFTEST_PROJECT") is { Length: > 0 } made)
                _window.UseProject(Eck.Core.Projects.EckProject.Load(made));
            foreach (var name in levels)
            {
                _window.OpenLevel(new Eck.Core.Assets.AssetPath("Resource.rpk", name + ".rfc"));
                if (!await WaitLevel(240))
                    continue;
                await GameView(name);
                await PeopleSheet(everyone: true, file: $"people_{name}.png");
            }
            return;
        }
        if (BodyOnly)
        {
            _window.OpenLevel(StoryStart.Level);
            if (!await WaitLevel(240))
                return;
            await PeopleSheet();
            await HeldSheet();
            await WeaponSheet();
            await BodyChecks();
            await HairSheets();
            return;
        }
        var world = _window.World;
        int walls = world.Items.Count(i => i.Layer == "walls");
        int character = world.Items.Count(i => i.Layer == "character");
        int objects = world.Items.Count(i => i.Layer is "objects" or LevelView.Items);
        int opponent = world.Items.Count(i => i.Layer == StartRoom.OpponentLayer);
        // 4 holders + 4 wall torches + 5 things on the floor + the torch by the character (all of them the room's own: 0.9.50)
        Check("стартовая комната собрана", walls > 0 && character > 0 && objects == 14 && opponent > 0
                                           && (_window.Builder?.Problems.Count ?? 1) == 0,
            $"за {loadClock.Elapsed.TotalSeconds:F1} с: кусков стен и пола {walls}, частей персонажа {character}, предметов {objects}, " +
            $"частей противника {opponent}, не загрузилось {_window.Builder?.Problems.Count}: {string.Join("; ", _window.Builder?.Problems ?? new())}");
        Check("пять факелов светят (4 на стенах и факел новой игры), пламя из текстуры игры", world.Lights.Count(l => l.Flame) == 5 && world.FlameTexture != null,
            $"текстура пламени {(world.FlameTexture is { } ft ? $"{ft.Width}×{ft.Height}" : "не найдена")}; " +
            string.Join("; ", world.Lights.Select(l => $"({l.Position.X:F0}, {l.Position.Y:F0}, {l.Position.Z:F0}) радиус {l.Range:F0}")));
        var levelItems = world.Items.Where(i => i.Tag is LevelObject).Select(i => (LevelObject)i.Tag!).ToList();
        Check("предметы комнаты — объекты уровня игры, факелы с картинками (TorchA02)", levelItems.Count == 10 && levelItems.All(o => o.TemplateFound) &&
                                                                                        levelItems.Count(o => o.Model == StartRoomLevel.WallTorchModel) == 5 &&
                                                                                        levelItems.All(o => o.Model != StartRoomLevel.TorchWithoutTextures),
            string.Join(", ", levelItems.Select(o => $"{o.Title ?? o.Name} ({o.Model})")));
        // what F5 puts into the test copy: the same room as a level file, read back
        var built = StartRoomLevel.Build(_window.Game!, LevelObjects.Globals.Load(_window.Game!));
        var level = Eck.Core.Formats.Rfc.RfcReader.Parse(built.ToBuiltLevel().Data);
        Check("уровень для игры (F5) собирается", level.Grid != null && level.ObjectDb?.Instances.Count == 10,
            $"{built.ToBuiltLevel().Data.Length / 1024} КБ, объектов {level.ObjectDb?.Instances.Count}, противник {built.Opponent?.Name ?? "нет"}");
        var floor = world.Items.Where(i => i.Layer == "walls" && i.FloorOverride != null).ToList();
        Check("пол — с материалом набора пола", floor.Count > 0 && floor.All(i => i.FloorOverride!.Albedo != null),
            $"кусков пола с материалом набора: {floor.Count}, материал {floor.FirstOrDefault()?.FloorOverride?.Name}");
        var clothes = world.Items.Where(i => i.Layer == "character" && i.Model.Path.Package.StartsWith("Characters", StringComparison.OrdinalIgnoreCase)).ToList();
        var painted = clothes.SelectMany(i => i.Model.Materials).Distinct().Where(m => m.Albedo?.Paint != null).ToList();
        Check("персонаж одет, ткань раскрашена программами игры", clothes.Count > 0 && painted.Count > 0 && _window.View.Renderer?.ClothErrors.Count == 0,
            $"кусков одежды {clothes.Count} из {string.Join(", ", clothes.Select(i => i.Model.Path.Entry).Distinct())}; " +
            $"раскрашенных материалов {painted.Count}: {string.Join(", ", painted.Select(m => $"{m.Name} → {m.TextureName}: {m.Source}"))}");
        var noTexture = world.Items.SelectMany(i => i.Model.Materials).Distinct()
            .Where(m => !m.Hidden && m.Albedo == null && m.TextureName != null).ToList();
        // a material may name a file the game does not ship (TorchA01: trcha01d.dds): the game draws it without one too
        var notInGame = noTexture.Where(m => !m.TextureName!.Contains('/') && _window.Game!.FindTextureFile(m.TextureName) == null).ToList();
        var texturesMissing = noTexture.Except(notInGame).Select(m => $"{m.Name} → {m.TextureName}").ToList();
        Check("у материалов есть текстуры", texturesMissing.Count == 0, texturesMissing.Count == 0 ? "все найдены" : string.Join(", ", texturesMissing));
        if (notInGame.Count > 0)
            Note("текстур нет в самой игре", string.Join(", ", notInGame.Select(m => $"{m.Name} → {m.TextureName}")));

        // 1. the character camera (the default)
        view.ToCharacterCamera(animate: false);
        var shot = await Shot("view_character.png");
        if (shot != null)
        {
            var (w, h, rgba) = shot.Value;
            double mean = Mean(rgba, w, 0, 0, w, h);
            double centre = Mean(rgba, w, w * 2 / 5, h * 2 / 5, w / 5, h / 5);
            Check("вид персонажа не пустой", mean > 6 && mean < 200, $"средняя яркость кадра {mean:F1}, центра {centre:F1} ({w}×{h})");
            Check("персонаж в центре кадра освещён", centre > 12, $"средняя яркость центра {centre:F1}");
            Check("кадр быстрый", view.Renderer.LastFrameMs < 50, $"кадр {view.Renderer.LastFrameMs:F1} мс, вызовов {view.Renderer.LastDrawCalls}");
        }
        else
        {
            Check("снимок вида", false, "кадр не получен");
        }

        // 2. free camera: the whole room from above
        var all = world.Items.Where(i => i.Visible).Select(i => i.WorldBounds).ToList();
        var min = all.Aggregate(new Vector3(float.MaxValue), (a, b) => Vector3.Min(a, b.Min));
        var max = all.Aggregate(new Vector3(float.MinValue), (a, b) => Vector3.Max(a, b.Max));
        view.Frame(min, max);
        await Task.Delay(500);
        var overview = await Shot("view_overview.png");
        Check("свободная камера: вид сверху", overview != null && view.FreeCamera, view.FreeCamera ? "камера свободная" : "камера не переключилась");
        if (overview != null)
            Note("яркие точки общего вида", BrightSpots(overview.Value, view.Camera.Clone()));

        // 3. Num 1 brings the character camera back: the key goes to the view the way a real press does
        view.Focus();
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.NumPad1, Source = view });
        await Task.Delay(TimeSpan.FromSeconds(0.5));
        await Frames(2);
        Check("Num 1 — снова камера персонажа", !view.FreeCamera, "режим: " + (view.FreeCamera ? "свободная" : "персонажа"));

        // 3a. the view is steered the way Blender's is: mouse, numpad, walk, navigation buttons
        await NavigationChecks(view);

        // 3b. the characters stand in the A-pose, with close pictures
        await PoseChecks(view);

        // 4. picking: a click in the middle of the view hits the character
        var size = view.Bounds.Size;
        var hit = view.PickAt(new Point(size.Width / 2 + 6, size.Height / 2 + 4));
        var (ro, rd) = view.Camera.Ray((float)size.Width / 2 + 6, (float)size.Height / 2 + 4, (float)size.Width, (float)size.Height);
        var body = world.Items.Where(i => i.Layer == "character").Select(i => i.WorldBounds).ToList();
        var bmin = body.Aggregate(new Vector3(float.MaxValue), (a, b) => Vector3.Min(a, b.Min));
        var bmax = body.Aggregate(new Vector3(float.MinValue), (a, b) => Vector3.Max(a, b.Max));
        var onlyBody = world.Pick(ro, rd, i => i.Layer == "character");
        Check("щелчок по центру попадает в персонажа", hit?.Item.Layer == "character",
            (hit == null ? "ничего" : $"{hit.Value.Item.Layer} {hit.Value.Item.Model.Path} на {hit.Value.Distance:F0}") +
            $"; луч из ({ro.X:F0}, {ro.Y:F0}, {ro.Z:F0}) по ({rd.X:F2}, {rd.Y:F2}, {rd.Z:F2}); тело ({bmin.X:F0}, {bmin.Y:F0}, {bmin.Z:F0})–({bmax.X:F0}, {bmax.Y:F0}, {bmax.Z:F0}); " +
            $"только тело: {(onlyBody == null ? "нет" : $"{onlyBody.Value.Distance:F0} в ({onlyBody.Value.Point.X:F0}, {onlyBody.Value.Point.Y:F0}, {onlyBody.Value.Point.Z:F0})")}");

        // 4a. the start room is edited with the real mouse and keyboard: click, G, a drag, R, Num ., Delete, Ctrl+S
        await RoomEditChecks();
        await TransformGizmoChecks();
        await FovChecks();
        await CharacterChecks();
        await PanelChecks();
        await PlacingChecks();
        await ListChecks();
        await TieChecks();
        await LivePhysicsChecks(game: false);

        // 5. the co-op window opens and checks the game (off-screen, like the main window)
        var coop = _window.ShowCoop();
        await Task.WhenAny(coop.Checking, Task.Delay(TimeSpan.FromSeconds(20)));
        await Task.Delay(200);
        var cs = coop.Status;
        Check("окно совместной игры", cs != null && cs.GameSupported && cs.Checks.Count >= 3,
            cs == null ? "нет проверки" : $"мод: {cs.State}; " + string.Join("; ", cs.Checks.Select(c => $"{c.Level} {c.Title}")));
        PlainShot(coop, "coop.png");
        coop.Close();

        await TogetherWindowChecks();

        // 6. the F5 dialog: it offers the start room (and builds nothing until its button is pressed)
        if (_window.RunTestCopy() is { } playtest)
        {
            await Task.Delay(400);
            var radios = LaunchPlaces(playtest);
            var boxes = playtest.GetLogicalDescendants().OfType<Avalonia.Controls.CheckBox>().ToList();
            Check("F5: где начнётся новая игра — три варианта и вся игра с меню, выбран один", radios.Count == 4 && radios.Count(r => r.IsChecked == true) == 1 &&
                                                                     boxes.Count == 9,
                $"вариантов {radios.Count}: " + string.Join(", ", radios.Select(r => r.IsChecked == true ? "да" : "нет")) + $"; галочек {boxes.Count} (противник, быстрый старт, весь экран, звук, музыка, полоски, вселение, виды, модуль игры)");
            var runtimeBox = boxes.LastOrDefault();
            Check("F5: галочка модуля игры доступна (модуль есть в комплекте)", runtimeBox is { IsEnabled: true } && Core.Playtest.RuntimeModule.KitFile() is { } kit
                                                                         && Core.Playtest.RuntimeModule.Check(kit) == null,
                $"модуль: {Core.Playtest.RuntimeModule.KitFile() ?? "нет"}; галочка {(runtimeBox?.IsEnabled == true ? "доступна" : "недоступна")}");
            PlainShot(playtest, "playtest.png");
            playtest.Close();
        }
        await RuntimeChecks();

        // 7. the game's resources: list, search, preview of each kind, thumbnails, extraction
        await AssetChecks();

        // 7a. plugins: the example plugin's tool, window, importer, resource kind and exporter (0.9.13)
        await PluginChecks();

        // 8. levels of the game in the main view
        await LevelChecks();

        GameLookChecks();
        await GameWindowChecks();
        await WindowShot("window.png");

        // 9. the last, each with projects of its own: things for Blender; windows, levels and cameras a project remembers (0.9.58)
        await BlenderChecks();
        await WorkspaceChecks();
        await SceneSoundChecks();
        await HeroChecks();
        await MotionChecks();
        await BodyGrowthChecks();
        await SkyChecks();
        await GroundChecks();
        await TradeChecks();
        await IslandChecks();
        await LaunchChecks();
        await LanguageChecks();
    }

    /// <summary>Snapshot of a window without a 3D view.</summary>
    private void PlainShot(Avalonia.Controls.Control window, string name)
    {
        try
        {
            var size = window is Avalonia.Controls.Window w0 ? w0.ClientSize : window.Bounds.Size;
            int w = (int)size.Width, h = (int)size.Height;
            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Avalonia.Vector(96, 96));
            rtb.Render(window);
            var bgra = new byte[w * h * 4];
            unsafe
            {
                fixed (byte* p = bgra)
                    rtb.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, bgra.Length, w * 4);
            }
            var rgba = new byte[bgra.Length];
            for (int i = 0; i < bgra.Length; i += 4)
            {
                rgba[i] = bgra[i + 2];
                rgba[i + 1] = bgra[i + 1];
                rgba[i + 2] = bgra[i];
                rgba[i + 3] = 255;
            }
            SavePng(Path.Combine(_dir, name), w, h, rgba);
        }
        catch (Exception ex)
        {
            Note("снимок " + name, ex.Message);
        }
    }

    private async Task Frames(int n, SceneViewport? of = null)
    {
        var view = of ?? _window.View;
        for (int i = 0; i < n; i++)
        {
            var done = new TaskCompletionSource();
            void Handler() => done.TrySetResult();
            view.Rendered += Handler;
            view.Redraw();
            await Task.WhenAny(done.Task, Task.Delay(2000));
            view.Rendered -= Handler;
        }
    }

    private async Task<(int, int, byte[])?> Shot(string name, SceneViewport? of = null)
    {
        var view = of ?? _window.View;
        await Frames(2, view);
        var done = new TaskCompletionSource<(int, int, byte[])?>();
        view.CaptureNextFrame(r => done.TrySetResult(r));
        var finished = await Task.WhenAny(done.Task, Task.Delay(5000));
        if (finished != done.Task || done.Task.Result is not { } shot)
            return null;
        SavePng(Path.Combine(_dir, name), shot.Item1, shot.Item2, shot.Item3);
        return shot;
    }

    /// <summary>The whole window; the 3D view is pasted in from its own picture (the UI snapshot cannot see OpenGL).</summary>
    private async Task WindowShot(string name)
    {
        // every 3D view on screen (the scene, the resource preview) is pasted in from its own picture
        var views = new List<(SceneViewport View, (int, int, byte[])? Shot)>();
        foreach (var v in new[] { _window.View, _window.Preview.View, _window.Stage?.View }.OfType<SceneViewport>().Where(v => v.IsEffectivelyVisible && v.Bounds.Width > 0))
            views.Add((v, await Shot(v == _window.View ? "view_for_window.png" : v == _window.Preview.View ? "preview_for_window.png" : "stage_for_window.png", v)));
        try
        {
            var size = _window.ClientSize;
            int w = (int)size.Width, h = (int)size.Height;
            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Avalonia.Vector(96, 96));
            rtb.Render(_window);
            var bgra = new byte[w * h * 4];
            unsafe
            {
                fixed (byte* p = bgra)
                    rtb.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, bgra.Length, w * 4);
            }
            var rgba = new byte[bgra.Length];
            for (int i = 0; i < bgra.Length; i += 4)
            {
                rgba[i] = bgra[i + 2];
                rgba[i + 1] = bgra[i + 1];
                rgba[i + 2] = bgra[i];
                rgba[i + 3] = 255;
            }
            // the game's windows let a third of the scene through (their back over the black view is in the snapshot)
            var seeThrough = SeeThrough();
            double through = 1 - GameLook.WindowBack.A / 255.0;
            foreach (var (view, shot) in views)
            {
                if (shot is not { } s || view.TranslatePoint(new Point(0, 0), _window) is not { } at)
                    continue;
                var (vw, vh, vrgba) = s;
                double scale = (double)vw / Math.Max(1, view.Bounds.Width);
                int ox = (int)at.X, oy = (int)at.Y;
                int tw = (int)view.Bounds.Width, th = (int)view.Bounds.Height;
                for (int y = 0; y < th && oy + y < h; y++)
                {
                    for (int x = 0; x < tw && ox + x < w; x++)
                    {
                        int sx = Math.Min(vw - 1, (int)(x * scale)), sy = Math.Min(vh - 1, (int)(y * scale));
                        int src = (sy * vw + sx) * 4, dst = ((oy + y) * w + ox + x) * 4;
                        // the UI snapshot has the overlays (hints) over a black view: keep them where they are, add the 3D picture under them
                        bool overlay = bgra[dst] > 8 || bgra[dst + 1] > 8 || bgra[dst + 2] > 8;
                        var pixel = new Point(ox + x + 0.5, oy + y + 0.5);
                        // a small view inside a window is no scene behind it
                        bool window = view == _window.View && seeThrough.Count > 0 && seeThrough.Any(r => r.Contains(pixel));
                        for (int k = 0; k < 3; k++)
                            rgba[dst + k] = window ? (byte)Math.Min(255, rgba[dst + k] + vrgba[src + k] * through)
                                : overlay ? (byte)Math.Min(255, rgba[dst + k] + vrgba[src + k] * 0.35) : vrgba[src + k];
                    }
                }
            }
            SavePng(Path.Combine(_dir, name), w, h, rgba);
            Check("снимок окна " + name, true, $"{w}×{h}");
        }
        catch (Exception ex)
        {
            Check("снимок окна " + name, false, ex.Message);
        }
    }

    /// <summary>Mean brightness (0–255) of a box of an RGBA picture <paramref name="width"/> pixels wide.</summary>
    private static double Mean(byte[] rgba, int width, int x0, int y0, int w, int h)
    {
        double sum = 0;
        long n = 0;
        for (int y = y0; y < y0 + h; y++)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                int i = (y * width + x) * 4;
                if (i + 2 >= rgba.Length)
                    continue;
                sum += (rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3.0;
                n++;
            }
        }
        return n > 0 ? sum / n : 0;
    }

    private static void SavePng(string path, int w, int h, byte[] rgba)
    {
        using var stream = File.Create(path);
        new ImageWriter().WritePng(rgba, w, h, ColorComponents.RedGreenBlueAlpha, stream);
    }

    private void Write(int code)
    {
        var report = new
        {
            kit = KitInfo.Version,
            time = DateTime.Now.ToString("s"),
            seconds = Math.Round(_clock.Elapsed.TotalSeconds, 1),
            passed = _checks.Count(c => c.Ok),
            total = _checks.Count,
            code,
            checks = _checks.Select(c => new { name = c.Name, ok = c.Ok, details = c.Details }),
            notes = _notes.Select(n => new { name = n.Name, details = n.Details }),
        };
        File.WriteAllText(Path.Combine(_dir, "report.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
