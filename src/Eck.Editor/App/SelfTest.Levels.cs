using System.Diagnostics;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>Levels of the game in the main view: opened from the browser and from the menu, their contents, the list, choosing.</summary>
public sealed partial class SelfTest
{
    private async Task<bool> WaitLevel(double seconds)
    {
        var view = _window.View;
        bool done = await Until(() =>
        {
            view.Redraw();
            return _window.LevelLoaded && view.Renderer is { PendingUploads: 0 };
        }, seconds);
        await Frames(3);
        return done;
    }

    /// <summary>
    /// The creatures of exanima01 as the game draws them (0.9.12): each with its record's look, the humans' skin painted
    /// (the zombies rotting), the lying ones on the floor in the pose the level keeps; a close picture of one of each.
    /// </summary>
    private async Task LevelCreatureLookChecks(LevelView.Level level)
    {
        var world = _window.World;
        var view = _window.View;
        await Until(() => (_window.Builder?.Pending ?? 0) == 0, 60);
        var markers = level.Markers;
        var parts = world.Items.Where(i => i.Tag is LevelView.CreatureMarker).ToList();
        int withLook = markers.Count(m => m.Look != null);
        int humans = markers.Count(m => m.Look is null or { RaceId: 1 });
        int painted = parts.Where(i => i.MaterialOverride != null).Select(i => i.Tag).Distinct().Count();
        int rotting = parts.Where(i => i.MaterialOverride?.Source.Contains("разложение", StringComparison.Ordinal) == true).Select(i => i.Tag).Distinct().Count();
        var lyingMarkers = markers.Where(m => (m.Record ?? m.PoseRecord)?.HasPose == true).ToList();
        int lyingShown = parts.Where(i => i.Model.Key.Contains("|pose:lying", StringComparison.Ordinal)).Select(i => i.Tag).Distinct().Count();
        int standing = parts.Where(i => i.Model.Key.Contains("|pose:idle", StringComparison.Ordinal)).Select(i => i.Tag).Distinct().Count();
        var races = markers.GroupBy(m => m.Look?.RaceId ?? 0).Select(g => $"раса {g.Key}: {g.Count()}");
        Check("существа уровня как в игре: кожа по записи (зомби гниют), стойка игры, лежащие лежат",
            withLook == markers.Count && painted == humans && rotting > 0 && lyingShown == lyingMarkers.Count &&
            standing + lyingShown == markers.Count,
            $"записей с видом {withLook} из {markers.Count} ({string.Join(", ", races)}); кожа раскрашена у {painted} из {humans} людей, " +
            $"гниющих {rotting}; в стойке {standing}, лежат {lyingShown} из {lyingMarkers.Count}; " +
            $"не загрузилось: {string.Join("; ", _window.Builder?.Problems.Where(p => p.Contains("Тело") || p.Contains("Кожа") || p.Contains("Поза")).Take(3) ?? [])}");

        // close pictures: a lying body (if the level has one) and a standing zombie
        float exposure = world.Exposure;
        var indirect = world.IndirectBase;
        world.Exposure = exposure * 1.6f;
        world.IndirectBase = indirect + new Vector3(0.25f);
        var shots = new List<(LevelView.CreatureMarker Marker, string File)>();
        if ((lyingMarkers.FirstOrDefault(m => m.Look?.RaceId == 1) ?? lyingMarkers.FirstOrDefault()) is { } lying)
            shots.Add((lying, "level_creature_lying.png"));
        if (markers.FirstOrDefault(m => !lyingMarkers.Contains(m) && m.Look?.F90 > 0) is { } zombie)
            shots.Add((zombie, "level_creature_zombie.png"));
        foreach (var (marker, file) in shots)
        {
            var boxes = world.Items.Where(i => ReferenceEquals(i.Tag, marker)).Select(i => i.WorldBounds).ToList();
            if (boxes.Count == 0)
                continue;
            var min = boxes.Aggregate(new Vector3(float.MaxValue), (a, b) => Vector3.Min(a, b.Min));
            var max = boxes.Aggregate(new Vector3(float.MinValue), (a, b) => Vector3.Max(a, b.Max));
            var centre = (min + max) / 2;
            var cam = new Camera { FovDegrees = 40 };
            // in front of a standing body (its model faces +Z); any side of a lying one
            var item = world.Items.First(i => ReferenceEquals(i.Tag, marker));
            var facing = Vector3.TransformNormal(Vector3.UnitZ, item.World) with { Y = 0 };
            facing = facing.LengthSquared() > 1e-6f ? Vector3.Normalize(facing) : Vector3.UnitZ;
            cam.Position = centre + facing * 260 + new Vector3(0, 140, 0);
            cam.LookAt(centre);
            cam.Distance = Vector3.Distance(cam.Position, centre);
            view.SetFreeCamera(cam, animate: false);
            await Shot(file);
            Note($"снимок {file}", $"{marker.Title}: ({min.X:F0}, {min.Y:F0}, {min.Z:F0})–({max.X:F0}, {max.Y:F0}, {max.Z:F0})" +
                                  (marker.Look is { } l ? $", раса {l.RaceId}, разложение {l.F90:0.##}" : ""));
        }
        world.Exposure = exposure;
        world.IndirectBase = indirect;
    }

    private async Task LevelChecks()
    {
        var view = _window.View;
        var world = _window.World;

        // 1. from the resource browser: the main menu's room, «Открыть в 3D-виде»
        var menu = await Preview("Resource.rpk", "Уровни", "menuscene");
        var button = _window.Preview.OpenLevelButton;
        Check("у уровня в браузере есть «Открыть в 3D-виде»", menu != null && button.IsVisible, menu?.Path.ToString() ?? "уровень не найден");
        var clock = Stopwatch.StartNew();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool loaded = await WaitLevel(90);
        var level = _window.OpenedLevel;
        int walls = world.Items.Count(i => i.Layer == "walls");
        Check("уровень открыт из браузера (menuscene)", loaded && level?.Name == "menuscene" && walls > 0 && world.Lights.Count > 0,
            $"за {clock.Elapsed.TotalSeconds:F1} с: кусков стен и пола {walls}, моделей в виде {world.Items.Count}, светильников {world.Lights.Count}, " +
            $"не загрузилось {_window.Builder?.Problems.Count}");
        var menuShot = await Shot("level_menuscene.png");
        if (menuShot is var (mw, mh, mrgba))
            Note("кадр уровня menuscene", $"средняя яркость {Mean(mrgba, mw, 0, 0, mw, mh):F1}; камера: {(view.FreeCamera ? "свободная" : "персонажа")}");

        // 2. the first level of the story, as the menu opens it; the work light, on before, stays on in it
        _window.SetWorkLight(true);
        clock.Restart();
        _window.OpenLevel(StoryStart.Level);
        loaded = await WaitLevel(240);
        level = _window.OpenedLevel;
        Check("первый уровень сюжета открыт (exanima01)", loaded && level?.Name == "exanima01",
            $"за {clock.Elapsed.TotalSeconds:F1} с, {(loaded ? "загрузка закончена" : "загрузка не закончилась")}");
        bool keptOn = _window.WorkLight && world.IndirectBase == MainWindow.WorkIndirect;
        _window.SetWorkLight(false);
        Check("рабочий свет переживает открытие другой сцены", keptOn && world.IndirectBase != MainWindow.WorkIndirect,
            $"после открытия: {(keptOn ? "включён и светит" : "сбился")}; после выключения рассеянный свет {world.IndirectBase.X:F4} (как в игре)");
        if (level == null)
            return;
        var builder = _window.Builder!;
        int problems = builder.Problems.Count;
        var placed = world.Items.Where(i => i.Tag is RfcPlacement).Select(i => i.Tag).Distinct().Count();
        var objects = world.Items.Where(i => i.Tag is LevelObject).Select(i => i.Tag).Distinct().Count();
        // shown: a model of its own or a weapon assembled from parts (0.9.11)
        int withModel = level.Objects.Count(LevelView.Shows);
        Check("стены и пол уровня", builder.WallPieces > 1000, $"кусков стен и пола {builder.WallPieces:N0} (сетка {level.Grid?.Width} × {level.Grid?.Height})");
        Check("обстановка уровня на месте", placed >= level.Placements.Count * 0.97,
            $"показано {placed:N0} из {level.Placements.Count:N0}; не загрузилось моделей {problems}" +
            (problems > 0 ? ": " + string.Join("; ", builder.Problems.Take(5)) : ""));
        Check("двери, сундуки, предметы уровня на месте", objects >= withModel * 0.97,
            $"показано {objects:N0} из {withModel:N0} объектов с моделью; без модели {level.WithoutModel.Count()}, триггеров {level.Triggers.Count()}; " +
            string.Join(", ", new[] { LevelView.Doors, LevelView.Containers, LevelView.Mechanisms, LevelView.Items }
                .Select(l => $"{l} {world.Items.Where(i => i.Layer == l).Select(i => i.Tag).Distinct().Count()}")));
        int creatures = world.Items.Where(i => i.Tag is LevelView.CreatureMarker).Select(i => i.Tag).Distinct().Count();
        Check("существа уровня стоят на своих местах", creatures == 39 && level.Creatures.Count == 39,
            $"тел {creatures} из {level.Creatures.Count} записей; первые: " +
            string.Join(", ", level.Creatures.Take(4).Select(c => $"{c.Title} ({c.Position.X:F0}, {c.Position.Y:F0}, {c.Position.Z:F0})")));
        int triggers = level.Triggers.Count(), marks = LevelView.LightsOf(level).Count;
        Check("рамки триггеров и значки света нарисованы", triggers > 0 && marks > 0 && world.Lines.Count == triggers * 12 + marks * 5,
            $"триггеров {triggers}, значков света {marks}, линий {world.Lines.Count}: " + string.Join(", ", level.Triggers.Select(o => o.Label)));
        Check("свет уровня", world.Lights.Count > 0, $"светильников уровня {world.Lights.Count}");
        // the ground of exanima01.rft: 682 tiles, one under the start point (work/research/r5/REPORT.md §1, §9)
        var underStart = world.Items.FirstOrDefault(i => i.Layer == LevelView.Terrain && i.WorldBounds is var (bmin, bmax)
            && bmin.X <= StoryStart.Player.X && StoryStart.Player.X <= bmax.X && bmin.Z <= StoryStart.Player.Z && StoryStart.Player.Z <= bmax.Z);
        Check("земля уровня (.rft) под точкой старта", builder.TerrainTiles == 682 && builder.TerrainTriangles == 1_219_869 && underStart != null,
            $"участков {builder.TerrainTiles}, треугольников {builder.TerrainTriangles:N0}; под стартом {(underStart != null ? $"высота {underStart.WorldBounds.Min.Y:F0}…{underStart.WorldBounds.Max.Y:F0}" : "ничего")}; " +
            $"набор {builder.Ground?.Palette?.Title}, картинок {builder.Ground?.Set?.Colours.Count}");
        int expectedRows = 1 + level.Markers.Count + withModel + triggers + level.WithoutModel.Count() + marks + level.Placements.Count + 1;
        Check("список уровня: все записи, быстро", _window.LevelRows.Count == expectedRows && _window.LastListMs < 1500,
            $"строк {_window.LevelRows.Count:N0} из {expectedRows:N0}, составлен за {_window.LastListMs:F0} мс");

        // the character camera at the story's start point
        Check("камера персонажа — в точке начала сюжета", !view.FreeCamera && view.Character?.Invoke() is { } who
                                                         && Vector3.Distance(who.Feet, StoryStart.Player) < 1,
            $"камера {(view.FreeCamera ? "свободная" : "персонажа")}, точка {view.Character?.Invoke()?.Feet}");
        var shot = await Shot("level_character.png");
        if (shot is var (w, h, rgba))
        {
            double mean = Mean(rgba, w, 0, 0, w, h);
            Check("кадр уровня с камеры персонажа не пустой", mean > 4, $"средняя яркость {mean:F1}");
            Check("кадр уровня не медленный", view.Renderer!.LastFrameMs < 120,
                $"кадр {view.Renderer.LastFrameMs:F1} мс, объектов в кадре {view.Renderer.LastVisibleItems}, вызовов {view.Renderer.LastDrawCalls}, " +
                $"светильников {view.Renderer.LastLights}");
        }
        await LevelCreatureLookChecks(level);
        view.FrameScene();
        await Task.Delay(600);
        var overview = await Shot("level_overview.png");
        double dark = 0;
        if (overview is var (ow, oh, orgba))
        {
            dark = Mean(orgba, ow, 0, 0, ow, oh);
            Note("весь уровень сверху", $"средняя яркость {dark:F1}; кадр {view.Renderer!.LastFrameMs:F1} мс, " +
                                       $"объектов в кадре {view.Renderer.LastVisibleItems}, вызовов {view.Renderer.LastDrawCalls}");
        }
        // the work light shows the dark parts of the level; off again — the game's light
        _window.SetWorkLight(true);
        var workShot = await Shot("level_overview_worklight.png");
        _window.SetWorkLight(false);
        double light = workShot is var (lw, lh, lrgba) ? Mean(lrgba, lw, 0, 0, lw, lh) : 0;
        Check("рабочий свет: уровень виден целиком", light > dark * 1.5 && world.IndirectBase != MainWindow.WorkIndirect,
            $"средняя яркость {dark:F1} → {light:F1}, после выключения свет как в игре");

        // a trigger has no model: chosen in the list, framed, white
        var exit = level.Triggers.FirstOrDefault(o => o.Trigger!.Kind == TriggerKind.Exit);
        if (exit != null && _window.LevelRows.TryGetValue(exit, out var exitRow))
        {
            _window.ObjectList.SelectedItem = exitRow;
            await Frames(2);
            int white = world.Lines.Count(l => l.Color == Vector4.One);
            Check("триггер выбирается в списке", _window.SelectedEntry == exit && white == 12 && _window.Selected == null,
                $"выбран: {(_window.SelectedEntry as LevelObject)?.Label ?? "ничего"}, белых линий {white}");
            view.FrameSelection();
            await Task.Delay(600);
            await Shot("level_trigger.png");
            var lines = _window.PropertyLines.OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            Check("свойства триггера", lines.Any(l => l.Contains("Выход")) && lines.Any(l => l.StartsWith("Триггер —")),
                string.Join(" | ", lines.Take(4)));
            // the picture for the guide: the trigger chosen, a wider view, the work light on
            view.ZoomSteps(-6);
            _window.SetWorkLight(true);
            await Task.Delay(400);
            await WindowShot("window_level.png");
            _window.SetWorkLight(false);
        }
        else
        {
            Check("триггер выбирается в списке", false, "в уровне нет выхода или его строки");
        }

        // «События уровня» (§11): the level's triggers, signals and keys; the filter; a row chooses its object
        var events = _window.ShowEvents();
        await Frames(2);
        int total = events.RowTexts.Count;
        bool checkpoint = events.RowTexts.Any(r => r.Contains("сохранение игры"));
        bool toNext = events.RowTexts.Any(r => r.Contains("переход в exanima02"));
        events.Show(LevelEventKind.Signal);
        await Frames(1);
        int signals = events.RowTexts.Count;
        string firstSignal = events.RowTexts.FirstOrDefault() ?? "";
        events.ChooseRow(0);
        await Frames(1);
        var chosenByRow = _window.SelectedEntry as LevelObject;
        events.Show(null);
        await Frames(2);
        PlainShot(events, "events_window.png");
        string tableState = events.StateText;

        // the same events as a graph (0.9.33, §11 Node Graph): boxes and arrows; a box chooses its object in the level
        events.ShowGraph(true);
        await Frames(3);
        var graphView = events.GraphView;
        var graph = graphView.Graph;
        var lever = graph.Nodes.FirstOrDefault(n => n.Object != null && graph.Edges.Any(e => e.From == n.Id && e.Kind == LevelEventKind.Signal));
        _window.Select(null);
        await Frames(1);
        if (lever != null)
            graphView.Choose(lever);
        await Frames(2);
        var chosenByBox = _window.SelectedEntry as LevelObject;
        PlainShot(events, "events_graph.png");
        Check("«События уровня → Граф»: те же события коробками и стрелками — выход в exanima02, сохранение, сигналы рычагов; коробка выбирает объект в уровне",
            events.GraphShown && graph.Edges.Count <= total && graph.Edges.Count >= total - 5 && graph.Nodes.Any(n => n.Title == "exanima02" && n.Object == null) &&
            graph.Nodes.Any(n => n.Title == "Сохранение игры") && graphView.DrawnNodes > 0 && graphView.DrawnEdges > 0 && lever != null &&
            ReferenceEquals(chosenByBox, lever.Object) && graphView.SelectedNode == lever,
            $"событий {total}; коробок {graph.Nodes.Count}, стрелок {graph.Edges.Count}, столбцов {graph.Columns}, строк {graph.Rows}; нарисовано " +
            $"{graphView.DrawnNodes} коробок и {graphView.DrawnEdges} стрелок, масштаб {graphView.Zoom:0.00}; коробка «{lever?.Title}» → выбран «{chosenByBox?.Label}»");
        events.ShowGraph(false);
        await Frames(1);
        events.Close();
        Check("«Редакторы → События уровня»: сохранение, выход в exanima02, сигналы рычагов; фильтр «Механизмы»; строка выбирает объект",
            total > 20 && checkpoint && toNext && signals > 0 && signals < total && chosenByRow != null && firstSignal.Contains(chosenByRow.Label),
            $"событий {total}, механизмов {signals}; первая: {firstSignal}; выбран {chosenByRow?.Label}; {tableState}");

        // a creature chosen in the list: its body is highlighted, its properties shown
        var creature = level.Markers.FirstOrDefault();
        if (creature != null && _window.LevelRows.TryGetValue(creature, out var creatureRow))
        {
            _window.ObjectList.SelectedItem = creatureRow;
            await Frames(2);
            int lit = world.Items.Count(i => Equals(i.Tag, creature) && i.Tint.W > 0);
            Check("существо выбирается в списке", _window.Selected?.Tag is LevelView.CreatureMarker m && m == creature && lit > 0,
                $"выбрано: {creature.Title}, подсвечено частей {lit}");
            view.FrameSelection();
            await Task.Delay(600);
            await Shot("level_creature.png");
        }

        // a pick in the view marks its row in the list
        var door = world.Items.FirstOrDefault(i => i.Layer == LevelView.Doors);
        if (door != null)
        {
            _window.Select(door);
            Check("выбор в виде отмечает строку списка", _window.ObjectList.SelectedItem is ListRow { Tag: var tag } && Equals(tag, door.Tag),
                $"дверь: {(door.Tag as LevelObject)?.Label}");
        }

        // editing the level: move, turn, delete, add, undo, save into a project, open again
        await EditChecks();
        await CreatureEditChecks();
        await ObjectTemplateChecks();
        await LinkChecks();
        await ItemChecks();
        // the console of the bottom window: commands of eck in the editor (0.9.24)
        await ConsoleChecks();
        // the game folder chosen in a window (0.9.26)
        await GameFolderChecks();
        // the game's resources read through for damage (0.9.26)
        await ResourceCheckChecks();
        // abilities: the power trees, their edits into the project and the test copy (0.9.14)
        await PowerChecks();
        // physics: the models' bodies, mass, centre of mass, physical material, marks in the view (0.9.15)
        await PhysicsChecks();
        // «Уронить по физике»: the kit's approximate drop onto the level, one edit, played in the view (0.9.31)
        await DropChecks();
        // AI: a creature's traits and fight powers, the AI window, the engine's AI numbers for the test copy (0.9.16)
        await AiChecks();
        await RaceChecks();
        await BodyChecks();
        await ThingLookChecks();
        // the project's own items: made of a game's one, named, changed, put, given a model (0.9.49)
        await OwnItemChecks();
        // 13. doors as they stand, opened and shut (0.9.50)
        await DoorChecks();
        // what creatures say: a talk made, given, changed, put into the game's file (0.9.50)
        await TalkChecks();
        // abilities of the project's own: blocks, icon, a creature that has it, the tree, F5 and the mod (0.9.52)
        await AbilityChecks();
        await RuleChecks();
        // network (§16): the prototype window, the level's network description (0.9.17)
        await NetChecks();
        await ModChecks();

        // 3. the kit's test level: five zones, doors and the lever, creatures, torches, two triggers; F5 offers to run it
        await FacilityChecks();

        // 4. back to the start room: nothing of the level is left
        _window.NewStartRoom();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0 && view.Renderer is { PendingUploads: 0 }, 60);
        await Frames(3);
        int roomObjects = world.Items.Count(i => i.Layer is "objects" or LevelView.Items);
        Check("обратно в стартовую комнату", _window.StartRoomOpen && world.Lines.Count == 0 && roomObjects == 14 && !view.FreeCamera,
            $"предметов {roomObjects}, линий {world.Lines.Count}, камера {(view.FreeCamera ? "свободная" : "персонажа")}");

        // 5. the walls and floor brush in the start room
        await BrushChecks();
        // 6. the level's own lights in the start room
        await LightChecks();
        await ScaleChecks();
        // 7. many chosen at once
        await MultiChecks();
        // versions of the project: a snapshot, what changed, back to it and forth again (0.9.27)
        await SnapshotChecks();
        // own groups in the scene list: Ctrl+G, nested, hidden, kept in the project (0.9.28)
        await GroupChecks();
        // a plugin changing the open level (API 2, 0.9.29)
        await PluginLevelChecks();
        // 8. the scene's list (search, groups), copy and paste, the grid and the snap, autosave; triggers and events (0.9.18)
        await SceneToolChecks();
        // stairs of the game from «Объекты → Лестницы и пандусы…» (0.9.38)
        await StairChecks();
        // own models: simple shapes and a model file (0.9.48)
        await OwnModelChecks();
        await TriggerChecks();
    }

    private async Task FacilityChecks()
    {
        var view = _window.View;
        var world = _window.World;
        var clock = Stopwatch.StartNew();
        _window.OpenFacility();
        bool loaded = await WaitLevel(120);
        var level = _window.OpenedLevel;
        var facility = level?.Facility;
        Check("тестовый уровень открыт из меню", loaded && facility != null && _window.FacilityOpen && level!.Name == TestFacilityLevel.Title,
            $"за {clock.Elapsed.TotalSeconds:F1} с; замечаний сборщика {facility?.Notes.Count}");
        if (level == null || facility == null)
            return;
        var builder = _window.Builder!;
        int holders = world.Items.Where(i => i.Tag is RfcPlacement p && p.Name.Text == StartRoomLevel.HolderName).Select(i => i.Tag).Distinct().Count();
        int doors = world.Items.Where(i => i.Layer == LevelView.Doors).Select(i => i.Tag).Distinct().Count();
        int bodies = world.Items.Where(i => i.Tag is LevelView.CreatureMarker).Select(i => i.Tag).Distinct().Count();
        int triggers = level.Triggers.Count(), marks = LevelView.LightsOf(level).Count;
        Check("тестовый уровень: стены, факелы, двери, существа, триггеры",
            builder.WallPieces > 100 && holders == 23 && doors == 3 && bodies == 4 && triggers == 2 && world.Lines.Count == 24 + marks * 5 && builder.Problems.Count == 0 &&
            world.Lights.Count == 29 && world.Lights.Any(l => l.Tag is RenderItem { Tag: LevelObject torch } && Vector3.Distance(torch.Position, StoryStart.Torch) < 1),
            $"кусков стен и пола {builder.WallPieces}, держателей {holders}, дверей {doors}, существ {bodies}, триггеров {triggers}, " +
            $"светильников {world.Lights.Count}, не загрузилось {builder.Problems.Count}" +
            (builder.Problems.Count > 0 ? ": " + string.Join("; ", builder.Problems.Take(5)) : ""));
        Check("тестовый уровень: камера персонажа в зоне E", !view.FreeCamera && view.Character?.Invoke() is { } who &&
                                                            TestFacilityLevel.ZoneAt(who.Feet)?.Code == "E",
            $"точка {view.Character?.Invoke()?.Feet}");
        var shot = await Shot("facility_character.png");
        if (shot is var (w, h, rgba))
        {
            double mean = Mean(rgba, w, 0, 0, w, h);
            Check("кадр тестового уровня не пустой и не медленный", mean > 4 && view.Renderer!.LastFrameMs < 120,
                $"средняя яркость {mean:F1}, кадр {view.Renderer!.LastFrameMs:F1} мс, светильников в кадре {view.Renderer.LastLights}");
        }
        // the picture of the plan: all zones from above with the work light
        view.FrameScene();
        _window.SetWorkLight(true);
        await Task.Delay(600);
        await Shot("facility_overview.png");
        await WindowShot("window_facility.png");
        _window.SetWorkLight(false);

        // F5 with the test level open offers to run it
        if (_window.RunTestCopy() is { } dialog)
        {
            await Task.Delay(300);
            var radios = LaunchPlaces(dialog);
            Check("F5 при открытом тестовом уровне предлагает его", radios.Count == 4 && radios[1].IsChecked == true,
                $"вариантов {radios.Count}: " + string.Join(", ", radios.Select(r => r.IsChecked == true ? "да" : "нет")));
            PlainShot(dialog, "playtest_facility.png");
            dialog.Close();
        }
    }
}
