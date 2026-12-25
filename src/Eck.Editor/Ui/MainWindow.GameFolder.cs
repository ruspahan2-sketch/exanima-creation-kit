using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// «Игра → Папка игры…» (ТЗ §14): the game folder chosen in a window. The folder is checked (Exanima.exe,
/// Exanima.rfp, Resource.rpk; one level too high — its Exanima folder is taken), its build is named (known to the kit
/// or not) and it is kept in the kit's settings (gamePath). The editor reads the game anew when it starts again: the
/// game's data are held by many parts of the editor (resources, items, textures, levels), so they are not swapped
/// under an open scene — the window offers to restart at once (unsaved edits are asked about first).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The game folder the editor reads now (null — the game was not found).</summary>
    public string? GameFolder => _game?.Install.Directory;

    /// <summary>The game folder kept in the kit's settings (what the next start reads first).</summary>
    public string? SavedGameFolder => _settings.GamePath;

    /// <summary>The restart a chosen folder asked for has not been made yet.</summary>
    public bool RestartPending { get; private set; }

    /// <summary>
    /// Checks a folder a person picked and, when it is the game and not the one open now, keeps it in the settings.
    /// Returns true when the setting changed; <paramref name="message"/> says what happened (in Russian).
    /// </summary>
    public bool ChooseGameFolder(string picked, out string message)
    {
        picked = picked.Trim().Trim('"');
        var install = GameInstall.Find(picked, out var problem);
        if (install == null)
        {
            message = $"Это не папка игры. {problem}. Нужна папка, где лежит Exanima.exe (у Steam — …\\steamapps\\common\\Exanima).";
            Log.Warn("game", "Папка игры не выбрана: " + message);
            return false;
        }
        var v = install.Version;
        string build = (v.Label is { Length: > 0 } label ? $"Exanima {label}" : "Exanima (версия не прочитана)") + (v.IsKnown ? " (сборка проверена комплектом)" : " — сборка не проверена комплектом: часть возможностей может не работать");
        string inside = PathsEqual(install.Directory, picked) ? "" : " (найдена внутри выбранной папки)";
        string current = GameFolder ?? "";
        if (PathsEqual(install.Directory, current) && PathsEqual(install.Directory, _settings.GamePath ?? ""))
        {
            message = $"Эта папка уже открыта{inside}: {install.Directory} — {build}.";
            RestartPending = false;
            return false;
        }
        _settings.GamePath = install.Directory;
        SaveSettings();
        RestartPending = !PathsEqual(install.Directory, current);
        message = RestartPending
            ? $"Папка игры{inside}: {install.Directory} — {build}. Сохранено в настройках; редактор прочитает игру заново после перезапуска."
            : $"Папка игры{inside}: {install.Directory} — {build}. Она и открыта сейчас; сохранено в настройках.";
        Log.Info("game", message);
        UpdateGameState();
        return true;
    }

    private static bool PathsEqual(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The game's state at the right of the toolbar: the version, the folder in its hint, a click opens «Папка игры».</summary>
    private void UpdateGameState()
    {
        string tip = _game is { } g
            ? $"Папка игры: {g.Install.Directory} (только чтение).\nЩёлкните, чтобы выбрать другую («Игра → Папка игры…»)."
            : "Игра не найдена. Щёлкните, чтобы указать папку игры («Игра → Папка игры…»).";
        if (RestartPending)
            tip += $"\nВыбрана новая папка: {_settings.GamePath} — заработает после перезапуска редактора.";
        ToolTip.SetTip(_gameState, tip);
    }

    /// <summary>«Игра → Папка игры…»: the window (returned for the self-test).</summary>
    public GameFolderWindow ShowGameFolder()
    {
        var w = new GameFolderWindow(GameFolder, _settings.GamePath, ChooseGameFolder, () => RestartPending, RestartEditor);
        Ui.Quiet(w).Show(this);
        return w;
    }

    /// <summary>Starts the editor again (asks about unsaved edits first); the self-test only says it would.</summary>
    private void RestartEditor()
    {
        if (Program.SelfTestDir != null)
        {
            _status.Text = "Перезапуск редактора пропущен: идёт самопроверка.";
            return;
        }
        LeaveLevel("перезапустить редактор", () =>
        {
            if (Environment.ProcessPath is not { } exe)
            {
                _status.Text = "Не удалось перезапустить редактор: не найден его файл. Закройте и откройте его сами.";
                return;
            }
            // the new editor starts once this one has closed and written its settings
            Closed += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Log.Error("game", $"Редактор не перезапустился: {ex.Message}");
                }
            };
            _closeConfirmed = true;
            Close();
        });
    }
}

/// <summary>«Папка игры»: the folder typed or picked, checked on «Выбрать»; after a change — «Перезапустить редактор».</summary>
public sealed class GameFolderWindow : Window
{
    public delegate bool Chooser(string picked, out string message);

    private readonly Chooser _choose;
    private readonly Func<bool> _restartPending;

    public GameFolderWindow(string? open, string? saved, Chooser choose, Func<bool> restartPending, Action restart)
    {
        _choose = choose;
        _restartPending = restartPending;
        Title = "Папка игры";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.PanelBack;

        PathBox = new TextBox { Text = saved ?? open ?? "", Width = 520, PlaceholderText = @"…\steamapps\common\Exanima" };
        State = Ui.Text("", 12, Ui.Dim);
        State.TextWrapping = TextWrapping.Wrap;
        Restart = Ui.Button("Перезапустить редактор", restart,
            "Редактор закроется и откроется снова с новой папкой игры; о несохранённых правках он спросит");
        Restart.FontWeight = FontWeight.Bold;
        Restart.IsVisible = restartPending();
        var take = Ui.Button("Выбрать", () => Choose(), "Проверить папку и запомнить её в настройках комплекта");
        var browse = Ui.Button("Обзор…", async () =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Tongue.T("Папка игры (где Exanima.exe)"),
                AllowMultiple = false,
            });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
            {
                PathBox.Text = path;
                Choose();
            }
        });
        string now = open != null ? $"Сейчас открыта: {open}" : "Сейчас игра не найдена: без неё сцену не из чего собрать.";
        Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(10,
                Ui.Text("Папка игры", 16, Ui.Accent, FontWeight.SemiBold),
                Ui.Text(now, 13),
                Ui.Text("Нужна папка, где лежат Exanima.exe, Exanima.rfp и Resource.rpk (у Steam — …\\steamapps\\common\\Exanima; " +
                        "если выбрать папку выше, игра найдётся в ней). Файлы игры редактор только читает. Папка запоминается " +
                        "в настройках комплекта (userdata\\settings.json) и читается при следующем запуске редактора.", 12, Ui.Dim),
                Ui.Row(PathBox, browse),
                State,
                Ui.Row(take, Restart, Ui.Button("Закрыть", Close))),
        };
    }

    public TextBox PathBox { get; }
    public TextBlock State { get; }
    public Button Restart { get; }

    /// <summary>«Выбрать»: checks the folder in the box and shows what happened.</summary>
    public bool Choose()
    {
        bool changed = _choose(PathBox.Text ?? "", out var message);
        bool bad = message.StartsWith("Это не папка игры", StringComparison.Ordinal);
        State.Text = message;
        State.Foreground = bad ? Ui.Bad : changed ? Ui.Good : Ui.Dim;
        Restart.IsVisible = _restartPending();
        return changed;
    }
}
