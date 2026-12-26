using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Levels.Island;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Trade;
using Eck.Editor.Render;
using Avalonia.VisualTree;

namespace Eck.Editor.App;

/// <summary>
/// The island (0.9.75, the user's point 59): a new project begins with it, it is shown whole - land, houses under their roofs, the sea on to the horizon -, edited and saved like any level, comes back when it is
/// asked for anew, goes into the game with its ground, its water and its roofs; the small room is still there for who chooses it. <c>ECK_SELFTEST_ONLY=island</c> runs this part alone.
/// </summary>
public sealed partial class SelfTest
{
    private async Task IslandChecks()
    {
        if (_window.Game is not { } game)
        {
            Check("остров: новый проект начинается с него", false, "игра не открыта");
            return;
        }
        var view = _window.View;
        async Task Ready()
        {
            await Until(() => (_window.Builder?.Pending ?? 1) == 0 && view.Renderer!.PendingUploads == 0 && _window.World.Water != null, 240);
            await Frames(3);
            // (the simpler copies of what is small in this view)
            await Until(() => Coarse.Waiting == 0, 60);
            await Frames(6);
        }
        var clock = Stopwatch.StartNew();
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Остров"), "Остров", game.Install);
        _window.UseProject(project);
        _window.OpenStartLevel();
        bool came = await WaitLevel(240);
        double opened = clock.Elapsed.TotalSeconds;
        await Ready();
        double shown = clock.Elapsed.TotalSeconds;
        var doc = _window.Document;
        Check("новый проект начинается с острова: он собран из уровней игры и лежит в проекте", came && _window.StartRoomOpen && StartLevels.IsIsland(_window.StartSource) && IslandStore.In(project) && doc is { Dirty: false },
            $"открыт {came} за {opened:0.0} с, показан за {shown:0.0} с; источник {_window.StartSource}; в проекте {IslandStore.In(project)}");
        if (doc == null)
            return;

        var world = _window.World;
        int roofs = world.Items.Where(i => i.Layer == RenderWorld.Roofs).Select(i => (i.Model, i.Part)).Distinct().Count(), cells = _window.GroundShown?.TileCount ?? 0;
        var problems = _window.Builder?.Problems ?? [];
        Check("остров показан целиком: земля, дома под крышами, вода; все его модели нашлись", doc.Placements.Count() > 7000 && cells > 3000 && roofs >= 18 && world.Water != null && doc.Ground?.Pools.Count > 1700 && problems.Count == 0,
            $"обстановки {doc.Placements.Count()}, существ {doc.Creatures.Count()}, участков земли {cells}, крыш {roofs}, клеток воды {doc.Ground?.Pools.Count}; не показано: {(problems.Count == 0 ? "ничего" : string.Join("; ", problems.Take(5)))}");
        bool far = world.Items.Any(i => i.Model.Key == "ground|far sea" && i.Model.BoundsMax.X > 50_000);
        Check("море уходит за край уровня до горизонта", far, far ? "лист за краем есть" : "листа за краем нет");

        // pictures: from above, along the beach, the market, a house from its inside
        void Look(Vector3 from, Vector3 to, float fov = 60)
        {
            var d = Vector3.Normalize(to - from);
            view.SetFreeCamera(new Camera { Position = from, Yaw = MathF.Atan2(d.X, -d.Z), Pitch = MathF.Asin(d.Y), FovDegrees = fov, Distance = Vector3.Distance(from, to) }, animate: false);
        }
        // how long a picture takes, with the card's work: (the free camera is where one works, the eyes of who walks see the most); then how often pictures come while the camera goes
        var quick = new List<double>();
        async Task<string> Takes(string where)
        {
            var (ms, card) = (new List<double>(), new List<double>());
            view.Renderer!.WaitForCard = true;
            for (int k = 0; k < 14; k++)
            {
                await Frames(1);
                if (k > 3)
                    ms.Add(view.Renderer.LastFrameMs);
                if (k > 3)
                    card.Add(view.Renderer.LastCardMs);
            }
            view.Renderer.WaitForCard = false;
            string still = FormattableString.Invariant($"{where} {ms.Average():0.0} + карта {card.Average():0.0} мс (объектов {view.Renderer.LastVisibleItems}, вызовов {view.Renderer.LastDrawCalls}: {view.Renderer.LastParts.TrimEnd(',', ' ')}; {view.Renderer.LastTriangles} тыс. треугольников)");
            quick.Add(ms.Average() + card.Average());
            if (!view.FreeCamera)
                return still;
            var (from, own, whole) = (view.Camera!.Clone(), new List<double>(), new List<double>());
            var time = Stopwatch.StartNew();
            for (int k = 0; k < 60; k++)
            {
                var c = from.Clone();
                (c.Position, c.Yaw) = (from.Position + new Vector3(MathF.Cos(from.Yaw), 0, MathF.Sin(from.Yaw)) * 25 * k, from.Yaw + 0.01f * k);
                double began = time.Elapsed.TotalMilliseconds;
                view.SetFreeCamera(c, animate: false);
                await Frames(1);
                own.Add(view.Renderer.LastFrameMs);
                whole.Add(time.Elapsed.TotalMilliseconds - began);
            }
            view.SetFreeCamera(from, animate: false);
            return still + FormattableString.Invariant($", в движении кадр за {whole.Skip(5).Average():0.0} мс, дольше всего {whole.Skip(5).Max():0}, из них своя работа {own.Skip(5).Average():0.0} и {own.Skip(5).Max():0}");
        }
        var takes = new List<string>();
        // ECK_ISLAND_LOOK="x,y,z,x,y,z[,fov];…": pictures from there to there, x,y,z,degrees — of who stands there, by the game's own camera; «sea» — the checks of the sea alone; for the kit's developers, and nothing else
        if (Environment.GetEnvironmentVariable("ECK_ISLAND_LOOK") == "sea")
        {
            await SeaChecks((from, to, fov) => Look(from, to, fov), Ready);
            return;
        }
        var looks = (Environment.GetEnvironmentVariable("ECK_ISLAND_LOOK") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToList();
        for (int k = 0; k < looks.Count; k++)
        {
            var v = looks[k];
            if (v.Length == 4)
            {
                var own = new CharacterCamera { Aspect = 16f / 9f }.For(new Vector3(v[0], v[1], v[2]), v[3] * MathF.PI / 180);
                var done = new TaskCompletionSource<(int, int, byte[])>();
                view.RunOnGl(_ =>
                {
                    (_window.World.FogAtLeast, _window.World.OpenView) = (0, false);
                    for (int i = 0; i < 60; i++)
                        view.Renderer!.Render(_window.World, own, -1, 1280, 720);
                    done.TrySetResult(view.Renderer!.Capture());
                });
                var (w, h, rgba) = await done.Task;
                SavePng(Path.Combine(_dir, $"look{k}.png"), w, h, rgba);
                continue;
            }
            Look(new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]), v.Length > 6 ? v[6] : 60);
            await Ready();
            await Shot($"look{k}.png");
            Note($"look{k}", await Takes(string.Join(' ', v)));
        }
        if (looks.Count > 0)
            return;
        view.SetFreeCamera(new Camera { Position = new Vector3(0, 4000, 0), Yaw = 0, Pitch = -Camera.MaxPitch, Orthographic = true, FovDegrees = 40, Distance = 38_600 / (2 * MathF.Tan(40 * MathF.PI / 360)) }, animate: false);
        await Ready();
        await Shot("island_top.png");
        takes.Add(await Takes("сверху весь"));
        Look(new Vector3(-200, 500, 11_800), new Vector3(-2700, 80, 13_700), 65);
        await Ready();
        await Shot("island_beach.png");
        takes.Add(await Takes("пляж"));
        Look(new Vector3(-600, 1700, 8600), new Vector3(0, 0, 3400));
        await Ready();
        await Shot("island_gate.png");
        takes.Add(await Takes("ворота"));
        Look(new Vector3(-600, 170, -2040), new Vector3(9000, 100, -2040));
        await Ready();
        await Shot("island_market.png");
        takes.Add(await Takes("рынок с высоты глаз"));
        view.ToCharacterCamera(animate: false);
        await Ready();
        await WindowShot("window_island.png");
        takes.Add(await Takes("камера персонажа"));
        Note("кадр острова в редакторе", string.Join("; ", takes));
        // (0.9.75: 94-762 ms; the limit leaves room for a game that runs beside the check)
        Check("остров в редакторе поворачивается без рывков", quick.Max() < 150, FormattableString.Invariant($"кадр вместе с работой карты: {string.Join(", ", quick.Select(q => q.ToString("0")))} мс"));

        await SeaChecks((from, to, fov) => Look(from, to, fov), Ready);

        // the water moves by itself; behind another program the view draws it four times a second, and leaves the card to that one
        int beats = 0;
        void Count() => beats++;
        var rest = view.Rest;
        view.Rendered += Count;
        view.Rest = () => 250;
        await Task.Delay(600);
        beats = 0;
        await Task.Delay(2000);
        int resting = beats;
        view.Rest = () => 0;
        view.Redraw();
        await Task.Delay(300);
        beats = 0;
        await Task.Delay(2000);
        int awake = beats;
        view.Rest = rest;
        view.Rendered -= Count;
        Check("за другой программой вид отдыхает: вода и огни движутся четыре раза в секунду", resting is >= 3 and <= 10 && awake > 20, $"за 2 с кадров {resting}, впереди других — {awake}");

        // the roofs: a tick for all, by themselves over whoever is under one
        _window.World.SetLayer(RenderWorld.Roofs, false);
        bool hidden = !world.LayerVisible(RenderWorld.Roofs);
        _window.World.SetLayer(RenderWorld.Roofs, true);
        var tavern = new Vector3(2000, 0, -300);
        world.FadeRoofs(tavern);
        int melted = world.Items.Where(i => i.Faded).Select(i => i.Model.Key).Distinct().Count();
        Look(tavern + new Vector3(0, 1100, 800), tavern);
        await Ready();
        world.FadeRoofs(tavern);
        await Shot("island_tavern.png");
        world.FadeRoofs(new Vector3(0, 0, -2040));
        int over = world.Items.Count(i => i.Faded);
        world.FadeRoofs(null);
        Check("крыши: «Вид → Крыши домов» прячет все, над тем, кто в доме, тает одна", hidden && melted == 1 && over == 0, $"спрятаны {hidden}, над таверной растаяло {melted}, над рынком {over}");

        // the trader, his goods, the way of the player, the sky — all of it lies in the project beside the level
        var trader = TradeEdits.Of(project, StartLevels.Island).SingleOrDefault();
        var stands = trader == null ? null : doc.Creatures.FirstOrDefault(c => RuleEdits.NumberOf(c) == trader.Number);
        Check("торговец стоит в своём доме, у острова своё небо и своё место героя", stands != null && LevelSkies.Find(project, StartLevels.Island) != null && LevelStarts.Find(project, StartLevels.Island) != null,
            $"торговец {trader?.Name} {trader?.Creature} на {stands?.Position}; герой на {LevelStarts.Find(project, StartLevels.Island)?.Feet}");

        // edited like any level: a barrel on the beach, saved, opened again, asked for anew
        int was = doc.Placements.Count();
        doc.AddPlacement("barrel wdo1 a01", Matrix4x4.CreateTranslation(-300, -80, 12_400));
        bool saved = _window.SaveLevel();
        _window.OpenIsland();
        await WaitLevel(240);
        await Ready();
        int kept = _window.Document?.Placements.Count() ?? 0;
        IslandStore.Lay(game, LevelObjects.Globals.Load(game), project, anew: true);
        _window.OpenIsland();
        await WaitLevel(240);
        await Ready();
        int anew = _window.Document?.Placements.Count() ?? 0;
        Check("правка острова сохраняется в проект; «Вернуть остров как новый» кладёт его заново", saved && kept == was + 1 && anew == was, $"сохранено {saved}, обстановки было {was}, с бочкой {kept}, заново {anew}");

        // what the game gets
        var levels = new List<BuiltLevel> { LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, false, null, StartLevels.Island).ToBuiltLevel() };
        var told = new List<string>();
        clock.Restart();
        LevelGrounds.AddTo(game, project, levels, told);
        var level = levels.Find(l => l.IsLevel);
        int sheets = level == null ? 0 : new LevelDocument(StoryStart.Level, level.Data).Placements.Count(p => GroundWater.IsSea(p.Name.Text) != null);
        var open = OpenLevels.Text(levels);
        Check("в игру уходят уровень, земля, вода с далёким морем, крыши и свой набор красок", told.Count == 0 && sheets > 1900 && open != null && levels.Any(l => l.Target.Entry.EndsWith(".rft", StringComparison.OrdinalIgnoreCase)) &&
                                                                                         levels.Any(l => l.Target.Entry.Equals(IslandPalette.Target.Entry, StringComparison.OrdinalIgnoreCase)),
            $"{string.Join(", ", levels.Take(6).Select(l => $"{l.Target} {l.Data.Length / 1024:N0} КБ"))}; листов воды {sheets}; земля и вода за {clock.Elapsed.TotalSeconds:0.0} с; {string.Join("; ", told)}");

        // who had changed the room before there was an island is asked once
        var older = EckProject.Create(Path.Combine(_dir, "projects", "Своя комната"), "Своя комната", game.Install);
        bool fresh = StartLevels.NobodyAsked(older) == false && StartLevels.IsIsland(StartLevels.Of(older));
        older.SaveLevel(StartLevels.Room, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)), 1);
        bool asked = StartLevels.NobodyAsked(older) && StartLevels.IsRoom(StartLevels.Of(older));
        StartLevels.Choose(older, StartLevels.Island);
        bool answered = !StartLevels.NobodyAsked(older) && StartLevels.IsIsland(StartLevels.Of(older));
        bool went = false;
        var offer = Ui.MainWindow.IslandOffer("Своя комната", () => went = true);
        offer.Position = new Avalonia.PixelPoint(OffScreen.Far, OffScreen.Far);
        offer.WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual;
        Ui.Ui.Quiet(offer).Show();
        await Frames(4);
        PlainShot(offer, "window_island_offer.png");
        var yes = offer.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content?.ToString() == "Открыть остров");
        yes?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        await Frames(2);
        Check("проекту со своей комнатой остров предлагают один раз: новый проект не спрашивают, выбор запоминается", fresh && asked && answered && went && !offer.IsVisible,
            $"новый {fresh}, со своей комнатой {asked}, после выбора {answered}, кнопка {went}, окно закрыто {!offer.IsVisible}");

        // the small room is still there for who wants it
        StartLevels.Choose(project, StartLevels.Room);
        _window.OpenStartLevel();
        bool room = await WaitLevel(120) && StartLevels.IsRoom(_window.StartSource) && (_window.Document?.Placements.Count() ?? int.MaxValue) < 400;
        StartLevels.Choose(project, StartLevels.Island);
        Check("малая стартовая комната осталась: проект может начинаться и с неё", room && StartLevels.IsIsland(StartLevels.Of(project)), $"открыта {room}, обстановки в ней {_window.Document?.Placements.Count()}");

        // the quick way of drawing (0.9.76: all models in one set of buffers, simpler copies of what is small) gives the picture of the plain one: the room from forty metres, where every thing in it is small
        await Until(() => (_window.Builder?.Pending ?? 1) == 0 && view.Renderer is { PendingUploads: 0 }, 60);
        var boxes = world.Items.Where(i => i.Visible && world.LayerVisible(i.Layer)).Select(i => i.WorldBounds).ToList();
        var middle = boxes.Count == 0 ? Vector3.Zero : (boxes.Aggregate(new Vector3(float.MaxValue), (v, b) => Vector3.Min(v, b.Min)) + boxes.Aggregate(new Vector3(float.MinValue), (v, b) => Vector3.Max(v, b.Max))) / 2;
        Look(middle + new Vector3(-1500, 2600, 3200), middle, 40);
        await Frames(3);
        var compared = new TaskCompletionSource<(double Mean, double Far, int Calls, string Text)>();
        view.RunOnGl(device =>
        {
            try
            {
                var pictures = new List<(int Width, int Height, byte[] Rgba)>();
                string text = "";
                int calls = int.MaxValue;
                foreach (int plainer in new[] { 2, 0 })
                {
                    Renderer.Plainer = plainer;
                    using var renderer = new Renderer(device);
                    for (int k = 0; k < 400 && (k < 3 || renderer.PendingUploads > 0 || Coarse.Waiting > 0); k++)
                    {
                        renderer.Render(world, view.Camera!, -1, 1280, 720);
                        if (Coarse.Waiting > 0)
                            Thread.Sleep(5);
                    }
                    renderer.Render(world, view.Camera!, -1, 1280, 720);
                    renderer.Render(world, view.Camera!, -1, 1280, 720);
                    pictures.Add(renderer.Capture());
                    calls = Math.Min(calls, renderer.LastDrawCalls);
                    text += $"{(plainer == 2 ? "обычным путём" : ", быстрым")}: вызовов {renderer.LastDrawCalls}, треугольников {renderer.LastTriangles} тыс.";
                }
                var (a, b) = (pictures[0].Rgba, pictures[1].Rgba);
                long sum = 0;
                int far = 0;
                for (int k = 0; k < a.Length; k += 4)
                {
                    int d = Math.Max(Math.Abs(a[k] - b[k]), Math.Max(Math.Abs(a[k + 1] - b[k + 1]), Math.Abs(a[k + 2] - b[k + 2])));
                    sum += d;
                    if (d > 40)
                        far++;
                }
                SavePng(Path.Combine(_dir, "draw_plain.png"), pictures[0].Width, pictures[0].Height, a);
                SavePng(Path.Combine(_dir, "draw_quick.png"), pictures[1].Width, pictures[1].Height, b);
                compared.TrySetResult((sum / (a.Length / 4.0), far * 400.0 / a.Length, calls, text));
            }
            catch (Exception ex) { compared.TrySetResult((255, 100, 0, ex.Message)); }
            finally { Renderer.Plainer = 0; }
        });
        await Task.WhenAny(compared.Task, Task.Delay(60_000));
        var (mean, much, drawn, how) = compared.Task.IsCompletedSuccessfully ? compared.Task.Result : (255, 100, 0, "не дождались");
        Check("быстрое рисование даёт ту же картинку, что и обычное", mean < 1.5 && much < 0.5 && drawn > 30, FormattableString.Invariant($"разница в среднем {mean:0.00} из 255, заметно других точек {much:0.00} %; {how}"));
    }
}
