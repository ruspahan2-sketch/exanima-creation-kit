using System.Globalization;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Editor.Render;

namespace Eck.Editor.App;

/// <summary>
/// Pictures of levels by a list, for whoever makes levels and compares them with the game's (<c>ECK_SELFTEST_ONLY=shots</c>, <c>ECK_SHOTS</c> — the list): <c>level exanima67</c> | <c>room</c> | <c>island</c> |
/// <c>project &lt;folder&gt;</c>; <c>top NAME x z size</c> — from above, parallel, so many centimetres high; <c>look NAME ex ey ez tx ty tz [fov]</c> — from a place to a place;
/// <c>game NAME x z yaw [height]</c> — as the game's camera sees who stands there.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ShotList(string file)
    {
        var view = _window.View;
        float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        async Task Ready()
        {
            await Until(() => (_window.Builder?.Pending ?? 1) == 0 && view.Renderer!.PendingUploads == 0, 240);
            await Frames(3);
        }
        foreach (var line in await File.ReadAllLinesAsync(file))
        {
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0 || w[0].StartsWith('#'))
                continue;
            switch (w[0])
            {
                case "project":
                    _window.UseProject(Eck.Core.Projects.EckProject.Load(line[8..].Trim()));
                    break;
                case "room":
                    _window.NewStartRoom();
                    await WaitLevel(240);
                    await Ready();
                    break;
                case "level":
                    _window.OpenLevel(new AssetPath("Resource.rpk", w[1] + ".rfc"));
                    await WaitLevel(400);
                    await Ready();
                    _window.Select(null);
                    break;
                case "light":
                    _window.SetWorkLight(w[1] == "on");
                    await Frames(2);
                    break;
                case "top":
                    view.SetFreeCamera(new Camera { Position = new Vector3(F(w[2]), 4000, F(w[3])), Yaw = 0, Pitch = -Camera.MaxPitch, Orthographic = true, FovDegrees = 40, Distance = F(w[4]) / (2 * MathF.Tan(40 * MathF.PI / 360)) }, animate: false);
                    await Ready();
                    await Shot(w[1] + ".png");
                    break;
                case "look":
                {
                    var (from, to) = (new Vector3(F(w[2]), F(w[3]), F(w[4])), new Vector3(F(w[5]), F(w[6]), F(w[7])));
                    var d = Vector3.Normalize(to - from);
                    view.SetFreeCamera(new Camera { Position = from, Yaw = MathF.Atan2(d.X, -d.Z), Pitch = MathF.Asin(d.Y), FovDegrees = w.Length > 8 ? F(w[8]) : 50, Distance = Vector3.Distance(from, to) }, animate: false);
                    await Ready();
                    await Shot(w[1] + ".png");
                    break;
                }
                case "game":
                {
                    float x = F(w[2]), z = F(w[3]), y = w.Length > 5 ? F(w[5]) : _window.GroundShown?.HeightAt(x, z) ?? 0;
                    view.SetFreeCamera(view.CharacterView.For(new Vector3(x, y, z), F(w[4]) * MathF.PI / 180), animate: false);
                    await Ready();
                    await Shot(w[1] + ".png");
                    break;
                }
            }
        }
        Check("картинки по списку", true, file);
    }
}
