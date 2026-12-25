using System.Text;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>How the game is started (0.9.68, the user's points 45, 47, 48, 49): the whole screen, a save, the whole game with its menu, the two bodies. The window alone; the game itself is in <c>play</c>.</summary>
public sealed partial class SelfTest
{
    /// <summary>A save as the game lays it out, as much of it as the kit reads.</summary>
    private static byte[] MadeSave(string level, int seconds)
    {
        var d = new byte[0x5000];
        using var w = new BinaryWriter(new MemoryStream(d));
        w.Write(0xDA7AEA02u);
        w.Write(2);
        w.BaseStream.Position = 32;
        w.Write(0x4000);
        w.Write(0x400);
        w.Write(Encoding.ASCII.GetBytes("#playerdata"));
        w.BaseStream.Position = 0x4000;
        w.Write(0x6F5AEA14u);
        w.Write(Encoding.ASCII.GetBytes(level));
        w.BaseStream.Position = 0x402C;
        w.Write(seconds);
        return d;
    }

    /// <summary>The places of the launch window to begin in, as they stand there; a save among them only when the copy has some.</summary>
    private static List<RadioButton> LaunchPlaces(Window launch) =>
        launch.GetLogicalDescendants().OfType<RadioButton>().Where(r => r.Tag is MainWindow.LaunchPlace p && p != MainWindow.LaunchPlace.Save).ToList();

    private async Task LaunchChecks()
    {
        var before = _window.Settings.PlaytestFolder;
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Запуск"), "Запуск", _window.Game!.Install));
        _window.NewStartRoom();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        // a copy with saves: a try of the room, an older one of a level, one of the whole game
        var copy = Path.Combine(_dir, "copy_saves");
        if (Directory.Exists(copy))
            Directory.Delete(copy, true);
        void Put(SavesOf of, string level, int seconds, int hoursAgo)
        {
            CopySaves.Arrange(copy, of);
            var file = Path.Combine(copy, CopySaves.Userdata, "Exanima001.rsg");
            File.WriteAllBytes(file, MadeSave(level, seconds));
            File.SetLastWriteTime(file, DateTime.Now.AddHours(-hoursAgo));
        }
        Put(new SavesOf(false, "Here", "Resource.rpk/exanima05.rfc"), "exanima01", 200, 30);
        Put(new SavesOf(true), "exanima03", 4000, 20);
        Put(new SavesOf(false, "Room"), "exanima01", 40, 1);
        // a place of the menu «СОХРАНИТЬ» of the room, the oldest of all
        var places = Path.Combine(copy, CopySaves.Userdata, SlotsFile.Folder, SlotsFile.FolderOf(new SavesOf(false, "Room")));
        Directory.CreateDirectory(places);
        File.WriteAllBytes(Path.Combine(places, "slot03.rsg"), MadeSave("exanima01", 130));
        File.WriteAllText(Path.Combine(places, "slot03.json"), System.Text.Json.JsonSerializer.Serialize(new SavesOf(false, "Room")));
        File.SetLastWriteTime(Path.Combine(places, "slot03.rsg"), DateTime.Now.AddHours(-40));
        File.WriteAllText(Path.Combine(copy, PlaytestBuilder.MarkerFile), "self-test");
        _window.Settings.PlaytestFolder = copy;
        if (_window.RunTestCopy() is not { } launch)
        {
            Check("окно запуска открылось", false, _window.StatusText);
            return;
        }
        await Task.Delay(300);
        T? Tagged<T>(string tag) where T : Control => launch.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag?.ToString(), tag));
        var (room, save, whole) = (Tagged<RadioButton>("Room"), Tagged<RadioButton>("Save"), Tagged<RadioButton>("Whole"));
        var list = Tagged<ComboBox>("saves");
        var items = (list?.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
        Check("окно запуска: сохранения копии — новые сверху, у каждого где играли и сколько; слот из меню игры — со своим номером", room?.IsChecked == true && save is { IsChecked: false } && items.Count == 4 &&
                items[0].EndsWith("стартовая комната · сыграно 40 с") && items[1].EndsWith("вся игра, exanima03 · сыграно 1 ч 6 мин") && items[2].EndsWith("exanima05 · сыграно 3 мин") &&
                items[3].EndsWith("стартовая комната · сыграно 2 мин · слот 3"),
            string.Join(" | ", items));
        var full = Tagged<CheckBox>("full");
        var (vanilla, ours) = (Tagged<RadioButton>("body-vanilla"), Tagged<RadioButton>("body-ours"));
        var bars = Tagged<CheckBox>("bars");
        Check("окно запуска: во весь экран — по умолчанию; полоски здоровья — отдельной галочкой, по умолчанию убраны; тело персонажа — выбор, по умолчанию как в игре", full?.IsChecked == true && bars?.IsChecked == false &&
                vanilla?.IsChecked == true && ours is { IsChecked: false, IsEnabled: true } && !_window.ProjectBody().Grows,
            $"экран {full?.IsChecked}; полоски {bars?.IsChecked}; как в игре {vanilla?.IsChecked}, наше {ours?.IsChecked}; {_window.ProjectBody().Describe()}");
        var (views, first) = (Tagged<CheckBox>("view"), Tagged<ComboBox>("view-first"));
        Check("окно запуска: виды от первого и третьего лица — своей галочкой, по умолчанию есть; начало — с вида игры, можно выбрать другой", views is { IsChecked: true, IsEnabled: true } && first is { SelectedIndex: 0, IsEnabled: true } &&
                (first.ItemsSource as IEnumerable<string>)?.Count() == 3, $"галочка {views?.IsChecked}; начало {first?.SelectedIndex} из {(first?.ItemsSource as IEnumerable<string>)?.Count()}");
        PlainShot(launch, "launch.png");
        list!.SelectedIndex = 1;
        await Frames(2);
        bool chosen = save?.IsChecked == true && room?.IsChecked == false;
        whole!.IsChecked = true;
        await Frames(2);
        var words = launch.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Check("окно запуска: выбрали сохранение — запустится оно; вся игра — с главного меню", chosen && save!.IsChecked == false && words.Any(t => t.StartsWith("Игра откроется с главного меню", StringComparison.Ordinal)),
            $"сохранение отмечено {chosen}; {words.FirstOrDefault(t => t.StartsWith("Игра откроется", StringComparison.Ordinal))}");
        PlainShot(launch, "launch_whole.png");
        launch.Close();
        // the other body is chosen in its own window too, and kept in the project
        var body = _window.ShowBody()!;
        await Frames(3);
        var bodies = body.GetLogicalDescendants().OfType<RadioButton>().ToList();
        bodies.First(r => Equals(r.Tag, "body-ours")).IsChecked = true;
        await Frames(2);
        bool kept = BodyRules.Load(_window.Project).Grows;
        PlainShot(body, "launch_body.png");
        bodies.First(r => Equals(r.Tag, "body-vanilla")).IsChecked = true;
        await Frames(2);
        Check("«Тело героя и еда»: как в игре или наше — выбор остаётся в проекте", kept && !BodyRules.Load(_window.Project).Grows && bodies.Count == 2, $"наше записано {kept}, снова как в игре {!BodyRules.Load(_window.Project).Grows}");
        body.Close();
        _window.Settings.PlaytestFolder = before;
    }
}
