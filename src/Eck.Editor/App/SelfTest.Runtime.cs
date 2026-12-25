using System.Globalization;
using Eck.Core.Playtest;

namespace Eck.Editor.App;

/// <summary>
/// The runtime module's side in the editor (0.9.22): the player's mark from the module's log (a log written here as
/// the module writes it — the module itself runs only in the game, checked there by <c>eck playtest … --runtime</c>).
/// </summary>
public sealed partial class SelfTest
{
    private async Task RuntimeChecks()
    {
        var copy = Path.Combine(_dir, "runtime_copy");
        Directory.CreateDirectory(Path.Combine(copy, "Userdata"));
        var log = RuntimeLog.PathOf(copy);
        var view = _window.View;
        // the camera as it was: «Камера к персонажу» moves it, the checks after this one start from the same view as before
        bool wasFree = view.FreeCamera;
        var saved = view.Camera.Clone();
        var (start, level, point) = _window.RuntimeHere();
        var at = point + new System.Numerics.Vector3(0, 96, 0);
        string P(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        File.WriteAllText(log, "100.000 eck-runtime 2\r\n100.000 on sites=4\r\n100.200 player none\r\n");
        _window.WatchRuntime(copy, start, level);
        _window.RuntimeTick();
        bool noneYet = !_window.LivePlayerShown && _window.RuntimeState?.On == true;
        File.AppendAllText(log, $"104.000 pos {P(at.X)} {P(at.Y)} {P(at.Z)}\r\n");
        _window.RuntimeTick();
        bool shown = _window.LivePlayerShown && _window.World.LiveLines.Count > 20;
        bool framed = _window.FrameLivePlayer();
        await Task.Delay(700);
        await Shot("runtime_mark.png");
        // the character goes (a loading screen): the mark goes too; a half-written line waits for its end
        File.AppendAllText(log, "106.000 player none\r\n107.000 pos 1 2");
        _window.RuntimeTick();
        bool gone = !_window.LivePlayerShown && _window.LivePlayer == null;
        File.AppendAllText(log, " 3\r\n");
        _window.RuntimeTick();
        bool back = _window.LivePlayer is { } p && p == new System.Numerics.Vector3(1, 2, 3);
        var summary = _window.FinishRuntime() ?? "";
        if (wasFree)
            view.SetFreeCamera(saved, animate: false);
        else
            view.ToCharacterCamera(animate: false);
        await Task.Delay(100);
        Check("модуль игры: метка персонажа в 3D-виде по журналу модуля", noneYet && shown && framed && gone && back && !_window.LivePlayerShown &&
                                                                     summary.Contains("сверен в 4 местах") && summary.Contains("2 раза"),
            $"сцена {start} {level}; до персонажа {(noneYet ? "без метки" : "МЕТКА")}; с позицией линий {_window.World.LiveLines.Count}" +
            $"{(shown ? "" : " НЕТ")}; камера {(framed ? "к персонажу" : "НЕ сдвинулась")}; без персонажа {(gone ? "метки нет" : "МЕТКА")}; " +
            $"дописанная строка {(back ? "прочитана" : "НЕ прочитана")}; итог: {summary}");

        // another build: the module tells where the code differs, the mark never shows
        File.WriteAllText(log, "1.000 eck-runtime 2\r\n1.000 off site=Pos rva=90C7A reason=bytes-differ\r\n1.000 off other-build\r\n");
        _window.WatchRuntime(copy, start, level);
        _window.RuntimeTick();
        var off = _window.FinishRuntime() ?? "";
        Check("модуль игры: другая версия игры — выключился сам, метки нет", _window.RuntimeState?.On == false && !_window.LivePlayerShown &&
                                                                         off.Contains("выключился сам") && off.Contains("Pos"), off);
    }
}
