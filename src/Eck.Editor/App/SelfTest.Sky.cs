using System.Globalization;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The sky and the weather over a level (0.9.69, point 53): the window «Небо и погода», what the view shows of it — light, shadows, night, rain, fog, the sky itself for the free camera —
/// and what the project keeps.
/// </summary>
public sealed partial class SelfTest
{
    private async Task SkyChecks()
    {
        var before = _window.Project;
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Небо"), "Небо", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
        var view = _window.View;
        var world = _window.World;
        view.ToCharacterCamera(animate: false);
        _window.Select(null);
        await Frames(6);
        var dark = await Shot("sky_none.png");
        double Bright((int W, int H, byte[] Rgba)? s) => s is { } p ? Mean(p.Rgba, p.W, p.W / 4, p.H / 4, p.W / 2, p.H / 2) : -1;

        var w = _window.ShowSky();
        await Frames(2);
        Check("окно «Небо и погода»: девять готовых, у стартовой комнаты неба нет, ползунков не видно",
            w.Tiles.Count() == 9 && w.Sky == null && world.Sky == null && w.GetLogicalDescendants().OfType<Slider>().All(s => !s.IsEffectivelyVisible), $"{w.LevelText}: {w.Says}; {w.NoteText}");
        PlainShot(w, "sky_window_none.png");

        var times = new List<double>();
        async Task<double> Choose(string name, string file)
        {
            w.Tiles.First(t => Equals(t.Tag, "sky-tile:" + name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Frames(6);
            times.Add(view.Renderer!.LastFrameMs);
            return Bright(await Shot(file));
        }
        double none = Bright(dark), noon = await Choose("Ясный день", "sky_day.png");
        PlainShot(w, "sky_window_day.png");
        double dusk = await Choose("Закат", "sky_dusk.png"), night = await Choose("Ночь", "sky_night.png"), grey = await Choose("Пасмурно", "sky_grey.png"),
            rain = await Choose("Дождь", "sky_rain.png"), storm = await Choose("Гроза", "sky_storm.png"), fog = await Choose("Туман", "sky_fog.png"), morning = await Choose("Утро", "sky_morning.png");
        Check("в виде: днём светлее всего, ночью почти как в подземелье, на закате и в пасмурный день — между ними",
            noon > dusk * 1.15 && dusk > night * 1.2 && noon > grey * 1.3 && grey > night && night < none * 2.5 && noon > none * 2.5,
            FormattableString.Invariant($"яркость: без неба {none:0.0}, день {noon:0.0}, утро {morning:0.0}, закат {dusk:0.0}, ночь {night:0.0}, пасмурно {grey:0.0}, дождь {rain:0.0}, гроза {storm:0.0}, туман {fog:0.0}"));

        Note("кадр вида под небом, мс", string.Join(", ", times.Select(t => t.ToString("0.0", CultureInfo.InvariantCulture))));

        // the free camera sees the sky itself; the character's never does
        var room = view.Character?.Invoke()?.Feet ?? default;
        view.SetFreeCamera(new Camera { Position = room + new Vector3(520, 190, 520), Yaw = -MathF.PI / 4, Pitch = 0.05f, FovDegrees = 65, Distance = 600 }, animate: false);
        await Frames(4);
        var free = new List<string>();
        bool seen = true;
        foreach (var (name, file) in new[] { ("Без неба", "sky_free_none.png"), ("Ясный день", "sky_free_day.png"), ("Закат", "sky_free_dusk.png"), ("Ночь", "sky_free_night.png"), ("Гроза", "sky_free_storm.png"), ("Туман", "sky_free_fog.png") })
        {
            await Choose(name, file);
            var p = (await Shot(file))!.Value;
            double top = Mean(p.Item3, p.Item1, p.Item1 / 3, p.Item2 / 40, p.Item1 / 3, p.Item2 / 10);
            seen &= name == "Без неба" ? top < 2 : top > 8;
            free.Add($"{name} {top:0}");
        }
        Check("свободная камера видит само небо; без него над стенами черно", seen, "яркость над стенами: " + string.Join(", ", free));
        // seen from the side in parallel there is no eye to count the fog from
        view.SetFreeCamera(new Camera { Position = room + new Vector3(0, 200, 0), Yaw = 0, Pitch = 0, FovDegrees = 50, Distance = 1200, Orthographic = true }, animate: false);
        await Frames(4);
        await Shot("sky_ortho_fog.png");
        view.ToCharacterCamera(animate: false);
        await Frames(2);

        // kept in the project by itself, a step back
        w.Tiles.First(t => Equals(t.Tag, "sky-tile:Гроза")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.KeepNow();
        var project = _window.Project!;
        var kept = LevelSkies.Find(project, StartRoomLevel.ProjectSource);
        var hour = w.GetLogicalDescendants().OfType<Slider>().First(s => Equals(s.Tag, "sky-hour"));
        hour.Value = 21;
        w.KeepNow();
        var later = LevelSkies.Find(project, StartRoomLevel.ProjectSource);
        await Frames(3);
        PlainShot(w, "sky_window_storm.png");
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control, Source = w });
        await Frames(2);
        var back = LevelSkies.Find(project, StartRoomLevel.ProjectSource);
        Check("выбранное хранится в проекте само (levels/sky.json); ползунок меняет час; Ctrl+Z возвращает", kept is { Rain: 1, Hour: 16 } && later is { Hour: 21 } && back is { Hour: 16 } && w.Sky?.Hour == 16,
            $"{kept?.Describe()} → {later?.Describe()} → {back?.Describe()}");

        // what a slider costs: the shadows of the lamps are not drawn anew
        var redraws = new List<int>();
        for (int k = 0; k < 6; k++)
        {
            hour.Value = 8 + k;
            await Frames(1);
            redraws.Add(view.Renderer!.LastShadowRedraws);
        }
        w.KeepNow();
        await Frames(4);
        Check("пока ползунок едет, заново рисуется только тень солнца", redraws.All(r => r <= 2) && redraws.Any(r => r > 0), string.Join(", ", redraws));

        // another level has its own: none; back again — the kept one
        var sky = w.Sky;
        w.Tiles.First(t => Equals(t.Tag, "sky-tile:Без неба")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.KeepNow();
        await Frames(6);
        var again = await Shot("sky_none_again.png");
        Check("«Без неба»: вид снова такой же, как был", world.Sky == null && LevelSkies.Find(project, StartRoomLevel.ProjectSource) == null && Math.Abs(Bright(again) - none) < 1.5,
            FormattableString.Invariant($"яркость {none:0.00} → {Bright(again):0.00}"));
        w.Step(forward: false);
        w.Close();
        _window.OpenLevel(StoryStart.Level);
        await WaitLevel(240);
        bool noneThere = world.Sky == null;
        // a large level: what the sky costs while the camera goes round
        async Task<(double Mean, double Worst)> Round()
        {
            var ms = new List<double>();
            var from = view.Character?.Invoke()?.Feet ?? default;
            for (int k = 0; k < 40; k++)
            {
                view.SetFreeCamera(new Camera { Position = from + new Vector3(-k * 90, 900, 900), Yaw = 0, Pitch = -0.7f, FovDegrees = 50, Distance = 1300 }, animate: false);
                await Frames(1);
                if (k > 3)
                    ms.Add(view.Renderer!.LastFrameMs);
            }
            return (ms.Average(), ms.Max());
        }
        var plain = await Round();
        var day = LevelSkyLight.Read(File.ReadAllBytes(Path.Combine(_window.Game!.Install.Directory, "Exanima.exe")))!;
        world.SetSky(LevelSky.Presets[0].Sky, day.At(LevelSky.Presets[0].Sky));
        await Frames(3);
        var sunny = await Round();
        await Shot("sky_exanima01.png");
        world.SetSky(null, null);
        Check("большой уровень под небом: кадр с летящей камерой не дольше 16 мс", sunny.Mean < 16, FormattableString.Invariant($"exanima01 без неба {plain.Mean:0.0} мс (худший {plain.Worst:0.0}), под небом {sunny.Mean:0.0} мс (худший {sunny.Worst:0.0})"));
        _window.NewStartRoom();
        await WaitLevel(120);
        Check("небо — у своего уровня: у exanima01 его нет, у стартовой комнаты оно снова то же", noneThere && world.Sky != null && _window.OpenSky() == sky, $"{_window.OpenSky()?.Describe()}");
        await Until(() => _window.Builder?.Pending == 0, 60);
        await WindowShot("sky_window.png");
        _window.UseProject(before);
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
    }

    /// <summary>
    /// ECK_SELFTEST_ONLY=skyfit: the game's arena under skies of known numbers, by the camera the game has there, to be laid beside its pictures
    /// (ECK_SKY="hour,turn,clouds,fog,rain,wind;…", ECK_SKY_SHARE, ECK_SKY_BASE, ECK_SKY_AT="x,y,z,yaw").
    /// </summary>
    private async Task SkyFit()
    {
        var at = Values("ECK_SKY_AT", 0, 20, 500, 180);
        var level = Environment.GetEnvironmentVariable("ECK_SKY_LEVEL") is { Length: > 0 } l ? l : "Resource.rpk/arena.rfc";
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_PROJECT") is { Length: > 0 } theirs)
        {
            _window.UseProject(EckProject.Load(theirs));
            if (level == "startroom")
                _window.NewStartRoom();
        }
        if (level != "startroom")
            _window.OpenLevel(AssetPath.Parse(level));
        await WaitLevel(240);
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(4);
        var view = _window.View;
        var camera = new CharacterCamera { Aspect = 16f / 9f, Zoom = Values("ECK_LOOK_ZOOM", CharacterCamera.StartZoom)[0] };
        var cam = camera.For(level == "startroom" ? view.Character!.Invoke()!.Value.Feet : new Vector3(at[0], at[1], at[2]), at[3] * MathF.PI / 180f);
        var light = LevelSkyLight.Read(File.ReadAllBytes(Path.Combine(_window.Game!.Install.Directory, "Exanima.exe")))!;
        // ECK_SKY_TRY="share,base,back,gain,outdoors,sun,least,more,up;…" with ECK_SKY_PATCH="x,y,w,h;…": the mean colours of those places for each, without pictures
        var tries = (Environment.GetEnvironmentVariable("ECK_SKY_TRY") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToList();
        var patches = (Environment.GetEnvironmentVariable("ECK_SKY_PATCH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split(',').Select(int.Parse).ToArray()).ToList();
        if (tries.Count > 0)
        {
            var skies = (Environment.GetEnvironmentVariable("ECK_SKY") ?? "").Split(';').Select(t => t.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray())
                .Select(v => v[0] < 0 ? null : new LevelSky { Hour = v[0], Turn = v[1], Clouds = v[2], Fog = v[3], Rain = v[4], Wind = v[5] }).ToList();
            var lines = new List<string>();
            foreach (var t in tries)
            {
                (Renderer.SkyShare, Renderer.SkyBase, Renderer.SunBack, Renderer.FogGain, Renderer.OutdoorGi, Renderer.SunGain, Renderer.WideLeast, Renderer.WideMore, Renderer.SkyUp) = (t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8]);
                _window.World.Touch();
                for (int s = 0; s < skies.Count; s++)
                {
                    var got = new TaskCompletionSource<(int W, int H, byte[] Rgba)>();
                    // (the plan of the ground is made anew no oftener than so)
                    if (s == 0)
                        await Task.Delay(450);
                    view.RunOnGl(_ =>
                    {
                        _window.World.SetSky(skies[s], skies[s] == null ? null : light.At(skies[s]!));
                        (_window.World.FogAtLeast, _window.World.OpenView) = (0, false);
                        for (int i = 0; i < 2; i++)
                            view.Renderer!.Render(_window.World, cam, -1, 1280, 720);
                        got.TrySetResult(view.Renderer!.Capture());
                    });
                    var p = await got.Task;
                    lines.Add(string.Join(' ', t.Select(v => v.ToString(CultureInfo.InvariantCulture))) + $" | {s} | " + string.Join(" | ", patches.Select(b =>
                    {
                        var sum = new double[3];
                        for (int y = b[1]; y < b[1] + b[3]; y++)
                            for (int x = b[0]; x < b[0] + b[2]; x++)
                                for (int c = 0; c < 3; c++)
                                    sum[c] += p.Rgba[(y * p.W + x) * 4 + c];
                        return string.Join(' ', sum.Select(v => (v / (b[2] * b[3])).ToString("0.0", CultureInfo.InvariantCulture)));
                    })));
                }
            }
            File.WriteAllLines(Path.Combine(_dir, "tries.txt"), lines);
            return;
        }
        int n = 0;
        foreach (var text in (Environment.GetEnvironmentVariable("ECK_SKY") ?? "12,56,0.3,400,0,0.4").Split(';'))
        {
            var v = text.Split(',').Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            var sky = v[0] < 0 ? null : new LevelSky { Hour = v[0], Turn = v[1], Clouds = v[2], Fog = v[3], Rain = v[4], Wind = v[5] };
            var done = new TaskCompletionSource<(int, int, byte[])>();
            view.RunOnGl(_ =>
            {
                _window.World.SetSky(sky, sky == null ? null : light.At(sky));
                (_window.World.FogAtLeast, _window.World.OpenView) = (0, false);
                for (int i = 0; i < 3; i++)
                    view.Renderer!.Render(_window.World, cam, -1, 1280, 720);
                done.TrySetResult(view.Renderer!.Capture());
            });
            var (w, h, rgba) = await done.Task;
            SavePng(Path.Combine(_dir, $"fit{n}.png"), w, h, rgba);
            // ECK_SKY_PICK="x,y;…": what is seen at those pixels
            foreach (var at2 in n > 0 ? [] : (Environment.GetEnvironmentVariable("ECK_SKY_PICK") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split(',').Select(float.Parse).ToArray()))
            {
                var (from, to) = cam.Ray(at2[0] + 0.5f, at2[1] + 0.5f, 1280, 720);
                if (_window.World.PickTriangle(from, to) is not { } hit)
                    continue;
                var m = hit.Item.Model.MaterialOfTriangle(hit.Triangle);
                Note($"pick {at2[0]},{at2[1]}", $"{hit.Item.Layer} {hit.Item.Model.Path.Entry}/{(hit.Item.Part >= 0 ? hit.Item.Model.Parts[hit.Item.Part].Name : "-")} материал «{m?.Name}» текстура {m?.TextureName} цвет {m?.Color} альбедо {(m?.Albedo != null ? "есть" : "нет")} unlit {m?.Unlit} hidden {m?.Hidden} transparent {m?.Transparent} F0 {m?.F0} глянец {m?.Gloss} источник {m?.Source}; часть {hit.Item.Part}; пол {hit.Item.FloorOverride?.Name}; в {hit.Point}");
            }
            Note($"fit{n}", text + (sky == null ? "" : " " + light.At(sky)));
            n++;
        }
    }
}
