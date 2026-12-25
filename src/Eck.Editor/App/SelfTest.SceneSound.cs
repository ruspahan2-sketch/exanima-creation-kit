using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Editor.App;

/// <summary>
/// The scene heard (0.9.61, the user's points 43 and 44): torches burn, work on the scene is silent, what is on the right sounds on the right, the tick in «Вид» silences it. The
/// sound is made in memory — nothing goes to the speakers; <c>scene.wav</c> of the result is what would have been heard.
/// </summary>
public sealed partial class SelfTest
{
    private static (float Left, float Right) Loud(float[] sound)
    {
        double l = 0, r = 0;
        for (int i = 0; i + 1 < sound.Length; i += 2)
            (l, r) = (l + sound[i] * (double)sound[i], r + sound[i + 1] * (double)sound[i + 1]);
        int n = Math.Max(1, sound.Length / 2);
        return ((float)Math.Sqrt(l / n), (float)Math.Sqrt(r / n));
    }

    private static void WriteWav(string path, IEnumerable<float> sound, int rate = 44100)
    {
        var data = sound.SelectMany(s => BitConverter.GetBytes((short)Math.Clamp(s * 32767, short.MinValue, short.MaxValue))).ToArray();
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + data.Length);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(data.Length);
        w.Write(data);
    }

    private async Task SceneSoundChecks()
    {
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Звуки сцены"), "Звуки сцены", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(90);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        await Until(() => _window.FiresHeard > 0, 15);
        await Task.Delay(700);
        if (_window.SceneSound is not { } device || _window.Document is not { } doc)
        {
            Check("звуки сцены: OpenAL игры открыта", false, "звука нет");
            return;
        }
        var heard = new List<float>();
        float[] Take(float seconds)
        {
            var part = device.Render(seconds);
            heard.AddRange(part);
            return part;
        }
        Take(0.2f);
        var fire = Loud(Take(1.5f));
        Check("факелы стартовой комнаты слышны: горят и трещат, каждый со своего места", _window.FiresHeard is > 0 and <= 6 && Math.Max(fire.Left, fire.Right) > 0.002f && Math.Max(fire.Left, fire.Right) < 0.25f,
            $"огней {_window.FiresHeard}, голосов {device.Voices}, громкость {fire.Left:0.0000} / {fire.Right:0.0000}");

        // a sword taken away and brought back, moved aside: nothing but the fires is heard
        var sword = _window.OpenedLevel!.Objects.First(o => o.Label.Contains("Greatsword", StringComparison.OrdinalIgnoreCase));
        int voices = device.Voices, sounds = _window.SoundsPlayed;
        doc.Remove(sword.Instance);
        await Frames(2);
        doc.Undo();
        await Frames(4);
        doc.Move(sword.Instance, LevelDocument.MatrixOf(sword.Instance) * Matrix4x4.CreateTranslation(60, 0, 40));
        await Frames(4);
        await Task.Delay(400);
        int now = device.Voices;
        doc.Undo();
        await Frames(2);
        Check("вещь убирают, ставят и двигают в сцене молча: слышен только огонь", now == voices && _window.SoundsPlayed == sounds, $"голосов {voices} → {now}, звуков {_window.SoundsPlayed - sounds}");

        // left is left: from the right of what is seen, then from the left
        device.StopAll();
        var c = _window.View.Camera;
        var clang = new AssetPath(GameSounds.Package, "stncol01");
        _window.SoundFrom(clang, c.Pivot + c.Right * 700);
        var right = Loud(Take(0.3f));
        device.StopAll();
        _window.SoundFrom(clang, c.Pivot - c.Right * 700);
        var left = Loud(Take(0.3f));
        Check("звук справа — в правом ухе, слева — в левом", right.Right > right.Left * 1.5f && left.Left > left.Right * 1.5f, $"справа {right.Left:0.000} / {right.Right:0.000}, слева {left.Left:0.000} / {left.Right:0.000}");
        // far away it is softer: as the game has it
        device.StopAll();
        _window.SoundFrom(clang, c.Pivot + c.Right * 2800);
        var far = Loud(Take(0.3f));
        Check("дальше — тише, как в игре", far.Right < right.Right * 0.5f && far.Right > 0.0005f, $"с 7 м {right.Right:0.0000}, с 28 м {far.Right:0.0000}");

        _window.SetSounds(false);
        await Task.Delay(300);
        Take(0.05f);
        var off = Loud(Take(0.3f));
        _window.SetSounds(true);
        await Until(() => _window.FiresHeard > 0, 10);
        Check("«Вид → Звуки сцены» выключает и включает", off is { Left: 0, Right: 0 } && _window.FiresHeard > 0, $"выключено: {off.Left:0.0000}; снова огней {_window.FiresHeard}");
        WriteWav(Path.Combine(_dir, "scene.wav"), heard);
    }
}
