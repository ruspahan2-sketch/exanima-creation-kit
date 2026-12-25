using System.Numerics;
using Eck.Editor.Render;

namespace Eck.Editor.App;

/// <summary>
/// A tool for fitting the editor's picture to the game's (not a check): with the environment variable ECK_LOOK=1 the
/// self-test opens the test level, puts the game's camera at the start point (16:9, the game's zoom) and saves
/// 1280 × 720 pictures for several yaws and indirect-light settings ("look_*.png"), then stops. Compare them with
/// game screenshots by research/scripts/png_stats.py. ECK_LOOK_GI / ECK_LOOK_BASE: lists of values to try
/// ("0.02,0.04"); ECK_LOOK_YAW: yaws in degrees.
/// </summary>
public sealed partial class SelfTest
{
    public static bool LookMode => Environment.GetEnvironmentVariable("ECK_LOOK") == "1";

    private static float[] Values(string name, params float[] fallback)
    {
        var text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(text))
            return fallback;
        return text.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.Parse(t.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    private async Task LookSweep()
    {
        var view = _window.View;
        var world = _window.World;
        _window.OpenFacility();
        bool loaded = await WaitLevel(120);
        Check("подбор света: тестовый уровень открыт", loaded && _window.OpenedLevel?.Facility != null, "");
        if (!loaded || view.Character?.Invoke() is not { } who || view.Renderer is not { } renderer)
            return;
        // what the main surfaces of the view get from their materials
        var seen = world.Items.Select(i => i.FloorOverride).Where(m => m != null)
            .Concat(world.Items.Where(i => i.Layer == "walls").SelectMany(i => i.Model.Materials))
            .Distinct().Take(12).ToList();
        foreach (var m in seen)
            Note("подбор света: материал", FormattableString.Invariant(
                $"{m!.Name}: цвет {m.Color} → линейный {m.LinearColor}, F0 {m.F0}, глянец {m.Gloss}, текстура {m.TextureName}, карта блеска {(m.Specular != null ? (m.GlossMap ? "глянец" : "RGM") : "нет")}"));
        var yaws = Values("ECK_LOOK_YAW", who.Yaw * 180f / MathF.PI);
        var shares = Values("ECK_LOOK_GI", Renderer.GiShare);
        var bases = Values("ECK_LOOK_BASE", world.IndirectBase.X);
        var reaches = Values("ECK_LOOK_REACH", Renderer.GiReach);
        var tails = Values("ECK_LOOK_TAIL", Renderer.GiTail);
        float keepReach = Renderer.GiReach, keepTail = Renderer.GiTail;
        float zoom = Values("ECK_LOOK_ZOOM", CharacterCamera.StartZoom)[0];
        var keepBase = world.IndirectBase;
        float keepShare = Renderer.GiShare;
        foreach (var yaw in yaws)
        {
            var cc = new CharacterCamera { Aspect = 16f / 9f, Zoom = zoom };
            var cam = cc.For(who.Feet, yaw * MathF.PI / 180f);
            foreach (var reach in reaches)
            foreach (var tail in tails)
            foreach (var share in shares)
            {
                foreach (var b in bases)
                {
                    Renderer.GiShare = share;
                    Renderer.GiReach = reach;
                    Renderer.GiTail = tail;
                    world.IndirectBase = new Vector3(b);
                    world.Touch();
                    var done = new TaskCompletionSource<(int, int, byte[])>();
                    view.RunOnGl(_ =>
                    {
                        // a few frames: shadows of every light are drawn by then
                        for (int i = 0; i < 3; i++)
                            renderer.Render(world, cam, -1, 1280, 720);
                        done.TrySetResult(renderer.Capture());
                    });
                    var finished = await Task.WhenAny(done.Task, Task.Delay(10000));
                    if (finished != done.Task)
                        continue;
                    var (w, h, rgba) = done.Task.Result;
                    string name = FormattableString.Invariant($"look_y{yaw:F0}_r{reach:0.##}_t{tail:0.###}_gi{share:0.####}_b{b:0.####}.png");
                    SavePng(Path.Combine(_dir, name), w, h, rgba);
                    Note("подбор света", name);
                }
            }
        }
        Renderer.GiShare = keepShare;
        Renderer.GiReach = keepReach;
        Renderer.GiTail = keepTail;
        world.IndirectBase = keepBase;
        world.Touch();
    }
}
