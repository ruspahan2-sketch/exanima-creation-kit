using System.Text;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>«Играть вместе» (0.9.66): the window; for the kit's developers — two games for real, side by side on the hidden desktop.</summary>
public sealed partial class SelfTest
{
    private async Task TogetherWindowChecks()
    {
        var (name, address, onArena) = (_window.Settings.TogetherName, _window.Settings.TogetherAddress, _window.Settings.TogetherArena);
        _window.Settings.TogetherArena = false;
        var w = _window.ShowTogether();
        await Frames(3);
        var texts = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        var mine = TogetherFile.Addresses();
        w.AddressBox.Text = "300.1.2.3";
        await w.Begin(TogetherWay.Guest);
        var wrong = w.StateText;
        w.NameBox.Text = "中文";
        await w.Begin(TogetherWay.Host);
        var strange = w.StateText;
        w.NameBox.Text = "Саша";
        w.AddressBox.Text = "";
        await w.Begin(TogetherWay.Guest);
        var (scene, arena) = (Place(w, "together-scene"), Place(w, "together-arena"));
        bool usual = scene is { IsChecked: true } && arena is { IsChecked: false };
        if (arena != null)
            arena.IsChecked = true;
        bool kept = _window.Settings.TogetherArena && scene?.IsChecked == false;
        Check("«Играть вместе»: где начнётся — как по F5 или на арене; адреса этого компьютера; неверный адрес и имя, которого нет в шрифте игры, названы словами, игра не запускается",
            scene?.Content is string where && where.StartsWith("Там же, где по F5: ", StringComparison.Ordinal) && usual && kept && mine.All(a => texts.Contains(a.Address) || mine.IndexOf(a) >= 4) && wrong.Contains("не адрес") && strange.StartsWith("Имя: ") &&
            w.StateText.StartsWith("Впишите адрес хозяина") && _window.Settings.TogetherName == "Саша",
            $"{scene?.Content}; сперва как по F5 {usual}, арена запомнена {kept}; адресов {mine.Count}; «{wrong}»; «{strange}»; «{w.StateText}»");
        PlainShot(w, "window_together.png");
        w.Close();
        (_window.Settings.TogetherName, _window.Settings.TogetherAddress, _window.Settings.TogetherArena) = (name, address, onArena);
    }

    private static RadioButton? Place(Window w, string tag) => w.GetLogicalDescendants().OfType<RadioButton>().FirstOrDefault(r => Equals(r.Tag, tag));

    /// <summary><c>ECK_SELFTEST_ONLY=together</c>: «Две игры на этом компьютере» — both start, find each other, each has the other's body and the creatures of the host; «Закрыть игру» closes both.</summary>
    private async Task TogetherChecks()
    {
        await TogetherWindowChecks();
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Вместе"), "Вместе", _window.Game!.Install));
        _window.NewStartRoom();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        var copy = Path.Combine(Path.GetPathRoot(_dir)!, "Exanima Mod", "work", "pt_play");
        foreach (var folder in new[] { copy, MainWindow.GuestFolder(copy) })
        {
            Directory.CreateDirectory(Path.Combine(folder, "Userdata"));
            File.WriteAllText(Path.Combine(folder, PlaytestBuilder.MarkerFile), "self-test");
            File.Delete(Path.Combine(folder, "Userdata", "eck_runtime.log"));
        }
        _window.Settings.PlaytestFolder = copy;
        _window.Settings.TogetherName = "Саша";
        _window.Settings.TogetherArena = false;
        var w = _window.ShowTogether();
        await Frames(2);
        await w.Begin(TogetherWay.Both);
        var state = w.StateText;
        string Read(string folder)
        {
            try
            {
                using var s = new FileStream(Path.Combine(folder, "Userdata", "eck_runtime.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s, Encoding.Latin1);
                return r.ReadToEnd();
            }
            catch (IOException)
            {
                return "";
            }
        }
        bool There(string log, string body) => log.Contains($"net body {body} is here");
        await Until(() => There(Read(copy), "2") && There(Read(MainWindow.GuestFolder(copy)), "1") && Read(MainWindow.GuestFolder(copy)).Contains("creatures are the host's"), 60);
        await Frames(2);
        var (host, guest) = (Read(copy), Read(MainWindow.GuestFolder(copy)));
        string Told(string log) => string.Join(" | ", log.Split('\n').Where(l => l.Contains(" net ") || l.Contains(" wire ")).Select(l => l.Trim()).Take(12));
        Check("«Две игры на этом компьютере»: обе запущены, нашли друг друга, у каждой — тело другого игрока",
            There(host, "2") && There(guest, "1") && host.Contains("game=host") && guest.Contains("game=guest") && state.StartsWith("Обе игры идут"), $"{state}; хозяин: {Told(host)}; гость: {Told(guest)}");
        Check("гость встал рядом, существа уровня у него — хозяина", guest.Contains("net steps aside: 1") && guest.Contains("creatures are the host's"), Told(guest));
        Check("в игре вместе никто не вселяется, а время — одно на всех: его клавиши есть у обоих", File.ReadAllText(Path.Combine(copy, PlayFile.FileName), Encoding.Latin1) is var play && play.Contains("body 0\n") && play.Contains("\ntime 78 77"),
            play.Split('\n').Take(4).Aggregate("", (a, b) => a + b + "; "));
        bool closed = await _window.CloseGame();
        Check("«Закрыть игру» закрывает обе", closed && !(await _window.CloseGame()), $"закрыты: {closed}");

        // on the arena (0.9.68, point 57): both begin there, on the sand, and see one another
        if (Place(w, "together-arena") is { } arena)
            arena.IsChecked = true;
        foreach (var folder in new[] { copy, MainWindow.GuestFolder(copy) })
            File.Delete(Path.Combine(folder, "Userdata", "eck_runtime.log"));
        await w.Begin(TogetherWay.Both);
        await Until(() => There(Read(copy), "2") && There(Read(MainWindow.GuestFolder(copy)), "1"), 60);
        await Task.Delay(1500);
        (host, guest) = (Read(copy), Read(MainWindow.GuestFolder(copy)));
        var at = host.Split('\n').LastOrDefault(l => l.Contains(" pos "))?.Trim().Split(' ') ?? [];
        bool sand = at.Length >= 5 && float.TryParse(at[2], System.Globalization.CultureInfo.InvariantCulture, out float x) && float.TryParse(at[4], System.Globalization.CultureInfo.InvariantCulture, out float z) &&
                    MathF.Abs(x) < 200 && MathF.Abs(z - 500) < 200;
        Check("«На арене игры»: обе игры начались на ней, игроки видят друг друга", There(host, "2") && There(guest, "1") && sand && _window.Settings.TogetherArena,
            $"{w.StateText}; хозяин стоит {string.Join(" ", at.Skip(2))}; гость: {Told(guest)}");
        await _window.CloseGame();
        _window.Settings.TogetherArena = false;
        w.Close();
    }
}
