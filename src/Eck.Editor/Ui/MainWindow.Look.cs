using Avalonia.Platform.Storage;
using Eck.Core.Diagnostics;

namespace Eck.Editor.Ui;

public sealed partial class MainWindow
{
    /// <summary>
    /// «Вид → Шрифт игры из русификатора…»: a game folder where the community Russian translation is installed (its
    /// Exanima.exe carries the Russian letters). The font made from it is kept in the editor's userdata, so the folder may
    /// go later; it is used from the next start.
    /// </summary>
    private async Task PickGameFont()
    {
        if (StorageProvider is not { } storage)
            return;
        IStorageFolder? start = null;
        if (_settings.GameFontFolder is { } last && Directory.Exists(last))
            start = await storage.TryGetFolderFromPathAsync(last);
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Tongue.T("Папка игры с русификатором (там Exanima.exe с русским шрифтом)"),
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        var dir = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (dir == null)
            return;
        var problem = GameLook.TryKeepFont(dir);
        if (problem != null)
        {
            _status.Text = problem;
            _status.Foreground = Ui.Bad;
            Log.Warn("look", $"{dir}: {problem}");
            return;
        }
        _settings.GameFontFolder = dir;
        _settings.GameLook = true;
        _settings.SmoothFont = false;
        SaveSettings();
        _status.Text = "Шрифт игры с русскими буквами сохранён — он появится при следующем запуске редактора.";
        _status.Foreground = Ui.Good;
        Log.Info("look", $"Шрифт игры взят из «{dir}», сохранён в {GameLook.FontCacheFile}");
    }
}
