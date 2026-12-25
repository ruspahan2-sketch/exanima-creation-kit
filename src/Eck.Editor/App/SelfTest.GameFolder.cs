using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Game;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// «Игра → Папка игры…» (0.9.26, ТЗ §14): a folder that is not the game is refused and the setting stays; the folder
/// above the game finds it; another game folder is kept in the settings (on disk) with the restart offered; the
/// window shows the open folder and what happened. The self-test never restarts the editor; the setting is put back.
/// </summary>
public sealed partial class SelfTest
{
    private async Task GameFolderChecks()
    {
        if (_window.GameFolder is not { } open)
        {
            Check("папка игры в окне", false, "игра не открыта");
            return;
        }
        string saved = _window.SavedGameFolder ?? "";
        var w = _window.ShowGameFolder();
        try
        {
            await Frames(2);
            var texts = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            bool shows = texts.Any(t => t.Contains("Сейчас открыта: " + open)) && w.PathBox.Text == saved && !w.Restart.IsVisible &&
                         OffScreen.IsOff(w);
            PlainShot(w, "game_folder.png");

            // 1. not the game: refused, said why, the setting stays
            var empty = Directory.CreateDirectory(Path.Combine(_dir, "not_a_game")).FullName;
            w.PathBox.Text = empty;
            bool changed = w.Choose();
            bool refused = !changed && w.State.Text?.StartsWith("Это не папка игры") == true && w.State.Text.Contains("Exanima.exe") &&
                           _window.SavedGameFolder == saved && !w.Restart.IsVisible;
            Check("«Игра → Папка игры…»: окно показывает открытую папку; папка без игры не принимается, настройка та же",
                shows && refused, $"окно: {shows} ({texts.FirstOrDefault(t => t.StartsWith("Сейчас"))}; вне экранов: {OffScreen.IsOff(w)} {OffScreen.Where(w)}); «{w.State.Text}»; в настройках {_window.SavedGameFolder}");

            // 2. the folder above the game: the game is found in it — the same folder, nothing to restart
            var above = Path.GetDirectoryName(open)!;
            bool same = !_window.ChooseGameFolder(above, out var aboveText) && aboveText.StartsWith("Эта папка уже открыта (найдена внутри выбранной папки)") &&
                        _window.SavedGameFolder == saved && !_window.RestartPending;
            Check("папка выше игры: игра найдена в ней, это та же папка — без перезапуска", same, $"{above}: «{aboveText}»");

            // 3. another game folder: kept in the settings on disk, the restart offered (the self-test does not restart)
            var other = Path.Combine(_dir, "other_game");
            Directory.CreateDirectory(other);
            foreach (var f in GameInstall.RequiredFiles)
                File.WriteAllBytes(Path.Combine(other, f), [0x4D, 0x5A, 0, 0]);
            w.PathBox.Text = other;
            changed = w.Choose();
            await Frames(1);
            string onDisk = File.Exists(AppPaths.SettingsFile) ? File.ReadAllText(AppPaths.SettingsFile) : "";
            bool kept = changed && _window.SavedGameFolder == Path.GetFullPath(other) && onDisk.Contains(Path.GetFullPath(other).Replace("\\", "\\\\")) &&
                        _window.RestartPending && w.Restart.IsVisible && w.State.Text?.Contains("сборка не проверена комплектом") == true &&
                        w.State.Text.Contains("после перезапуска") && _window.GameFolder == open;
            PlainShot(w, "game_folder_changed.png");
            w.Restart.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Frames(1);
            bool notRestarted = _window.StatusText.Contains("Перезапуск редактора пропущен");
            Check("другая папка игры: сохранена в настройках, предложен перезапуск; игра до него та же",
                kept && notRestarted, $"«{w.State.Text}»; в настройках {_window.SavedGameFolder}; на диске: {onDisk.Contains("other_game")}; " +
                                      $"кнопка перезапуска: {w.Restart.IsVisible}; открыта {_window.GameFolder}; «{_window.StatusText}»");

            // back to the game the editor reads
            bool back = _window.ChooseGameFolder(open, out var backText) && _window.SavedGameFolder == open && !_window.RestartPending;
            Check("папка игры возвращена: настройка снова та, что открыта; перезапуск не нужен", back, $"«{backText}»");
        }
        finally
        {
            if (_window.SavedGameFolder != saved && saved.Length > 0)
                _window.ChooseGameFolder(saved, out _);
            w.Close();
        }
    }
}
