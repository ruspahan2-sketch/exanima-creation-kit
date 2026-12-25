using System.Numerics;
using Avalonia.Controls;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The interface of a project (user's point 29, 0.9.58): two projects left with different windows, ticks, tabs, levels and cameras open again each as it was;
/// nobody presses anything to save it.
/// </summary>
public sealed partial class SelfTest
{
    private async Task WorkspaceChecks()
    {
        string Dir(string name) => Path.Combine(_dir, "projects", name);
        async Task Ready()
        {
            await WaitLevel(120);
            await Until(() => _window.Builder?.Pending == 0, 60);
            await Frames(3);
        }
        MenuItem? Tick(string start) => Menus(_window).FirstOrDefault(m => (m.Header as string)?.StartsWith(start, StringComparison.Ordinal) == true);
        static IEnumerable<MenuItem> Menus(MainWindow w) => w.TopMenus.SelectMany(All);
        static IEnumerable<MenuItem> All(MenuItem m) => m.Items.OfType<MenuItem>().SelectMany(All).Prepend(m);
        void Click(string start)
        {
            if (Tick(start) is { } m)
                m.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        }

        var first = EckProject.Create(Dir("Первый"), "Первый", _window.Game!.Install);
        var second = EckProject.Create(Dir("Второй"), "Второй", _window.Game!.Install);
        _window.KeepsWorkspace = true;
        try
        {
            // the first: the log closed, the work light on, no walls' ticks, the library, a wide angle, the free camera over the arena
            _window.OpenProject(first.Directory);
            await Ready();
            _window.ShowGameWindow(MainWindow.LogWindow, false);
            _window.SetWorkLight(true);
            Click("Рамки триггеров");
            Click("Сетка на полу");
            _window.ShowLibrary("Существа");
            _window.FovSlider!.Value = 72;
            _window.View.SetFreeCamera(new Camera { Position = new Vector3(8000, 900, 4600), Yaw = 0.4f, Pitch = -0.7f, Distance = 1000 }, animate: false);
            await Frames(3);
            // (the camera takes the angle of view and steps nearer for it)
            var eye1 = _window.View.Camera.Position;
            _window.KeepWorkspace();
            var file = Path.Combine(first.Directory, Workspace.FileName);
            Check("интерфейс проекта записан сам в папку проекта", File.Exists(file) && File.ReadAllText(file).Contains("\"workLight\": true"),
                File.Exists(file) ? $"{new FileInfo(file).Length} байт" : "файла нет");

            // the second: another level, the character's camera, everything the other way round
            _window.OpenProject(second.Directory);
            await Ready();
            _window.OpenLevel(new Eck.Core.Assets.AssetPath("Resource.rpk", "arena1.rfc"));
            await Ready();
            _window.ShowGameWindow(MainWindow.LogWindow, true);
            _window.SetWorkLight(false);
            Click("Рамки триггеров");
            Click("Сетка на полу");
            _window.ShowAssets(false);
            _window.FovSlider!.Value = 45;
            _window.View.SetFreeCamera(new Camera { Position = new Vector3(100, 700, 300), Yaw = 2, Pitch = -0.9f, Distance = 800 }, animate: false);
            var eye2 = _window.View.Camera.Position;
            var rules = _window.ShowRules();
            await Frames(3);
            if (rules != null)
                (rules.Width, rules.Height) = (1180, 640);
            await Frames(3);
            rules?.Close();
            await Frames(2);

            (string? Level, bool Log, bool Light, bool Triggers, bool Grid, string Section, double Fov, Vector3 Eye, bool Free) Now() =>
                (_window.OpenedLevel?.IsStartRoom == true ? "room" : _window.OpenedLevel?.Path.Entry, _window.GameWindows.TryGetValue(MainWindow.LogWindow, out var l) && l.IsVisible,
                    _window.WorkLight, Tick("Рамки триггеров")?.IsChecked == true, Tick("Сетка на полу")?.IsChecked == true, _window.Palette.Section.Title,
                    _window.FovSlider!.Value, _window.View.Camera.Position, _window.View.FreeCamera);
            static string Say((string? Level, bool Log, bool Light, bool Triggers, bool Grid, string Section, double Fov, Vector3 Eye, bool Free) n) =>
                $"{n.Level}, журнал {(n.Log ? "открыт" : "закрыт")}, свет {n.Light}, триггеры {n.Triggers}, сетка {n.Grid}, «{n.Section}», {n.Fov:0}°, камера {(n.Free ? n.Eye.ToString("0") : "персонажа")}";

            _window.OpenProject(first.Directory);
            await Ready();
            var a = Now();
            Check("первый проект открылся, как его оставили: уровень, камера, окна, галочки, угол",
                a is { Level: "room", Light: true, Triggers: false, Grid: true, Section: "Существа", Fov: 72, Free: true } && (!GameLook.On || !a.Log) && Vector3.Distance(a.Eye, eye1) < 1 && _window.LeftTab == "library", $"{Say(a)}; слева {_window.LeftTab}");
            await WindowShot("window_workspace.png");
            _window.OpenProject(second.Directory);
            await Ready();
            var b = Now();
            Check("второй — тоже: свой уровень и своя камера",
                b is { Level: "arena1.rfc", Light: false, Triggers: true, Grid: false, Fov: 45, Free: true } && (!GameLook.On || b.Log) && Vector3.Distance(b.Eye, eye2) < 1 && _window.LeftTab == "scene", $"{Say(b)}; слева {_window.LeftTab}");
            rules = _window.ShowRules();
            await Frames(3);
            Check("окно событий — того же размера, что было в этом проекте", rules != null && Math.Abs(rules.ClientSize.Width - 1180) < 2 && Math.Abs(rules.ClientSize.Height - 640) < 2,
                rules == null ? "не открылось" : $"{rules.ClientSize.Width:0} × {rules.ClientSize.Height:0}");
            rules?.Close();
        }
        finally
        {
            _window.KeepsWorkspace = false;
        }
    }
}
