using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Eck.Core.Diagnostics;
using Eck.Core.Playtest;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>«Игра → Играть вместе…» (0.9.66, spec §16): the test copy as the host's or a guest's; for one alone — both, side by side.</summary>
public sealed partial class MainWindow
{
    private TogetherWindow? _together;
    /// <summary>The guest's game of «две игры на этом компьютере»: it goes with the first one.</summary>
    private Process? _guestGame;

    public TogetherWindow ShowTogether()
    {
        if (_together is { IsVisible: true })
        {
            _together.Activate();
            _together.Refresh();
            return _together;
        }
        _together = new TogetherWindow(new TogetherLinks(
            () => Tongue.T(_settings.TogetherName is { Length: > 0 } n ? n : TogetherFile.DefaultName), n => { _settings.TogetherName = n; SaveSettings(); },
            () => _settings.TogetherAddress ?? "", a => { _settings.TogetherAddress = a; SaveSettings(); },
            PlayTogether, () => ReadLaunchScene() is { } s ? PlaceText(s, LastChoice(s).Place) : null, () => _settings.TogetherArena, a => { _settings.TogetherArena = a; SaveSettings(); }));
        if (Program.SelfTestDir != null)
        {
            _together.WindowStartupLocation = WindowStartupLocation.Manual;
            _together.Position = new PixelPoint(-20000, -20000);
        }
        Ui.Quiet(_together);
        GameLook.Dress(_together);
        _together.Closed += (_, _) => _together = null;
        _together.Show(this);
        return _together;
    }

    /// <summary>The folder of the guest's copy when both games are on this computer.</summary>
    public static string GuestFolder(string folder) => folder.TrimEnd('\\', '/') + " 2";

    /// <summary>Builds what is needed and starts it; null when it runs, else why it does not.</summary>
    public async Task<string?> PlayTogether(TogetherWay way, Action<string> tell)
    {
        if (ReadLaunchScene() is not { } scene)
            return "Игра не найдена: укажите её папку («Игра → Папка игры…»).";
        if (scene.RuntimeFile == null || !scene.Game.Version.IsKnown)
            return "Своя сеть знает только игру V 0.9.5.2g: у вас другая её сборка или в комплекте нет модуля игры.";
        var name = _settings.TogetherName is { Length: > 0 } n ? n : TogetherFile.DefaultName;
        var to = way == TogetherWay.Guest ? TogetherFile.Parse(_settings.TogetherAddress ?? "") : null;
        if (way == TogetherWay.Guest && to == null)
            return "Нужен адрес хозяина.";
        var choice = LastChoice(scene) with { Runtime = true };
        if (_settings.TogetherArena)
            choice = choice with { Place = LaunchPlace.Arena };
        // two windows beside each other fill the screen; one is as F5 has it
        var (screen, scale) = Screens.ScreenFromWindow(this) is { } s ? (s.WorkingArea, s.Scaling) : (new PixelRect(0, 0, 1920, 1040), 1.0);
        int width = Math.Clamp(screen.Width / 2 - 8, 800, 1280), height = Math.Clamp(Math.Min(screen.Height - (int)(48 * scale), width * 3 / 4), 600, 960);
        scene.Together = way switch
        {
            TogetherWay.Both => new TogetherOptions(true, TogetherFile.ThisComputer, Name: name),
            TogetherWay.Host => new TogetherOptions(true, "", Name: name),
            _ => new TogetherOptions(false, to!.Value.Host, to.Value.Port, name),
        };
        if (way == TogetherWay.Both)
            scene.Size = (width, height);
        if (await Launch(scene, choice, tell) is { } problem)
            return problem;
        if (way != TogetherWay.Both)
        {
            tell(way == TogetherWay.Host ? "Игра началась: друзья могут входить. Вошёл кто-то — строка внизу экрана скажет кто."
                : $"Игра началась: вхожу к хозяину {_settings.TogetherAddress}. Вошли — строка внизу экрана скажет, кто с вами.");
            return null;
        }
        var first = _gameProcess;
        try
        {
            tell("Собираю вторую игру — гостя…");
            var guest = scene.WithTogether(new TogetherOptions(false, TogetherFile.ThisComputer, Name: Tongue.T("Гость")));
            var second = choice with { Folder = GuestFolder(choice.Folder), Sound = false, Music = false };
            byte[]? here = second.Place is LaunchPlace.Here or LaunchPlace.View ? scene.Here!.Write() : null;
            var built = await Task.Run(() => Build(guest, second, here, out _));
            var p = PlaytestBuilder.Launch(built.Directory, true, out var why, scene.RuntimeFile);
            if (why != null)
                return "второе окно открылось, но модуль игры в нём не загружен: " + why;
            _guestGame = p;
            Log.Info("playtest", $"Вторая игра (гость) запущена из {built.Directory}, PID {p.Id}");
            if (first != null)
                await Beside(first, p, screen, width);
            tell("Обе игры идут: слева хозяин, справа гость. Управляете тем окном, на которое нажали мышью. «Игра → Закрыть игру» закроет оба.");
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Error("playtest", "Вторая игра не запущена", ex);
            return "первое окно идёт, а второе — нет: " + ex.Message;
        }
    }

    /// <summary>Puts the windows of the two games side by side when they are there.</summary>
    private static async Task Beside(Process left, Process right, PixelRect screen, int width)
    {
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            try
            {
                if (left.HasExited || right.HasExited)
                    return;
                var (first, second) = (WindowOf(left), WindowOf(right));
                if (first != 0 && second != 0)
                {
                    int free = Math.Max(0, screen.Width - 2 * width) / 4;
                    // where they stand is changed, not how big they are nor which is before which
                    SetWindowPos(first, 0, screen.X + free, screen.Y + 4, 0, 0, NoSize | NoOrder | NoActivate);
                    SetWindowPos(second, 0, screen.X + screen.Width / 2 + free, screen.Y + 4, 0, 0, NoSize | NoOrder | NoActivate);
                    return;
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }
    }

    /// <summary>The game's own window (Windows and the graphics driver put helpers of theirs beside it), 0 — there is none yet.</summary>
    private static nint WindowOf(Process game)
    {
        nint found = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != game.Id)
                return true;
            var name = new char[32];
            int n = GetClassName(window, name, name.Length);
            if (new string(name, 0, n) is not ("Exanima" or "FLUXWndClass"))
                return true;
            found = window;
            return false;
        }, 0);
        return found;
    }

    private delegate bool WindowSeen(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowSeen seen, nint data);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(nint window, [Out] char[] name, int room);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    private const uint NoSize = 1, NoOrder = 4, NoActivate = 0x10;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
