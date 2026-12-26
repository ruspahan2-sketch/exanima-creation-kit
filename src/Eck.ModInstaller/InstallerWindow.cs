using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Language;
using Eck.Core.Mods;
using Eck.Core.Projects;

namespace Eck.Installer;

/// <summary>
/// One window: the game found on this computer, the mods to install (checked against this game at once), the folder
/// of the copy, «Установить» / «Играть»; below — the copies with mods already on this computer (play, open, remove).
/// The game's own files are only read.
/// </summary>
public sealed class InstallerWindow : Window
{
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x4A));
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromRgb(0x9A, 0x96, 0x90));
    private static readonly IBrush Good = new SolidColorBrush(Color.FromRgb(0x7C, 0xC4, 0x7A));
    private static readonly IBrush Bad = new SolidColorBrush(Color.FromRgb(0xE0, 0x6A, 0x5A));
    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x1E, 0x1D, 0x1C));
    private static readonly IBrush Card = new SolidColorBrush(Color.FromRgb(0x26, 0x24, 0x22));

    private GameData? _game;
    private readonly List<ModPackage> _mods = new();
    /// <summary>The kit's own mods, which the installer has in itself (<see cref="KitMods"/>): a button for each that is not in the list yet.</summary>
    private readonly StackPanel _kit = new() { Spacing = 6 };
    private ModPlan? _plan;
    private bool _folderTouched;
    private bool _busy;

    private readonly TextBlock _gameText = Text("", 13);
    private readonly StackPanel _modList = new() { Spacing = 6 };
    private readonly TextBlock _check = Text("", 13);
    private readonly TextBox _folder = new() { MinWidth = 440 };
    private readonly TextBlock _folderNote = Text("", 12, Dim);
    private readonly TextBlock _status = Text("", 13);
    private readonly StackPanel _copies = new() { Spacing = 6 };
    private readonly Button _install;
    private readonly Button _play;
    /// <summary>Seen after an error: the log of this run, for whoever is asked to help.</summary>
    private readonly Button _log;

    public InstallerWindow(IEnumerable<string> files)
    {
        Title = $"Установщик модов Exanima — {KitInfo.Name} {KitInfo.Version}";
        using (var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://ExanimaModInstaller/Assets/icon.ico")))
            Icon = new WindowIcon(icon);
        Width = 760;
        Height = 760;
        MinWidth = 600;
        Background = Back;
        _install = Button("Установить", Install);
        _install.FontWeight = FontWeight.Bold;
        _play = Button("Играть", () => Play(_folder.Text ?? ""));
        _play.IsVisible = false;
        _log = Button("Показать журнал", ShowLog);
        _log.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        _log.IsVisible = false;
        ToolTip.SetTip(_log, "Файл журнала этого запуска: по нему видно, что именно не получилось. Его можно отправить тому, кто поможет");
        _folder.TextChanged += (_, _) =>
        {
            _folderTouched |= _folder.IsFocused;
            UpdateFolderNote();
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
            foreach (var p in paths.Where(p => p.EndsWith(ModManifest.Extension, StringComparison.OrdinalIgnoreCase)))
                AddMod(p);
        });
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Spacing = 12,
                Children =
                {
                    Head(),
                    Text("Ставит моды, сделанные в Exanima Creation Kit. Файлы игры не меняются: установщик собирает отдельную " +
                         "копию игры с модами (на том же диске почти не занимает места). У копии свои сохранения.", 12, Dim),
                    Text("В главном меню этой копии есть «Моды»: включать и выключать их можно прямо в игре. Сетевая игра, сохранение и загрузка — тоже моды, они уже в списке; лишний уберите крестиком.", 12, Dim),
                    Section("Игра", new StackPanel { Spacing = 6, Children = { _gameText, Row(Button("Указать папку игры…", PickGame)) } }),
                    Section("Моды", new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            _modList,
                            Row(Button("＋ Добавить мод…", PickMods), Text("или перетащите файлы .eckmod в это окно", 12, Dim)),
                            _kit,
                            _check,
                        },
                    }),
                    Section("Куда поставить", new StackPanel
                    {
                        Spacing = 6,
                        Children = { Row(_folder, Button("Обзор…", PickFolder)), _folderNote },
                    }),
                    Row(_install, _play),
                    _status,
                    _log,
                    Section("Копии игры с модами на этом компьютере", _copies),
                },
            },
        };
        FindGame(null);
        // (what every copy had till 0.9.78 is in the list already, as mods: whoever does not want one takes it out)
        foreach (var feature in KitMods.Usual)
            AddKitMod(feature);
        foreach (var f in files)
            AddMod(f);
        Refresh();
    }

    /// <summary>The name of the program, and at the right the other language: a press changes it at once.</summary>
    private Grid Head()
    {
        var other = Button(Tongue.English ? "Русский" : "English", () => { });
        Tongue.Changed += () => other.Content = Tongue.English ? "Русский" : "English";
        other.Click += (_, _) =>
        {
            Speak(!Tongue.English);
            try
            {
                File.WriteAllText(LanguageFile, Tongue.English ? "en" : "ru");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // it will ask Windows again next time
            }
        };
        other.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        return new Grid { Children = { Text("Установщик модов Exanima", 18, Accent, FontWeight.SemiBold), other } };
    }

    /// <summary>The window in the other language; the mods have names of their own in each.</summary>
    public void Speak(bool english)
    {
        Tongue.Speak(english);
        if (!_busy)
            Refresh();
    }

    private static string LanguageFile => Path.Combine(Program.DataDir, "language.txt");

    /// <summary>English was chosen here before; nothing was — as Windows speaks.</summary>
    public static bool EnglishChosen()
    {
        try
        {
            return File.Exists(LanguageFile) ? File.ReadAllText(LanguageFile).Trim() == "en" : Tongue.EnglishAtFirst;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Tongue.EnglishAtFirst;
        }
    }

    // ---------------------------------------------------------------- state for the self-test

    public GameData? Game => _game;
    public IReadOnlyList<ModPackage> Mods => _mods;
    public ModPlan? Plan => _plan;
    public TextBox Folder => _folder;
    public TextBlock Status => _status;
    public StackPanel CopyList => _copies;
    public bool Busy => _busy;

    // ---------------------------------------------------------------- game

    /// <summary>The game from <paramref name="dir"/>, else ECK_GAME_DIR, else Steam's libraries.</summary>
    public void FindGame(string? dir)
    {
        var candidates = new List<string>();
        if (dir != null)
            candidates.Add(dir);
        if (Environment.GetEnvironmentVariable("ECK_GAME_DIR") is { Length: > 0 } env)
            candidates.Add(env);
        try
        {
            candidates.AddRange(SteamLocator.FindGameDirectories());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("game", "Steam не прочитан: " + ex.Message);
        }
        string? problem = null;
        foreach (var c in candidates)
        {
            if (GameInstall.TryOpen(c, out var p) is { } install)
            {
                _game?.Dispose();
                _game = GameData.Open(install);
                break;
            }
            problem ??= p;
            if (dir != null)
                break;
        }
        if (_game == null)
        {
            _gameText.Text = "Игра не найдена. Укажите папку, где лежит Exanima.exe." + (problem != null ? $" ({problem})" : "");
            _gameText.Foreground = Bad;
        }
        else
        {
            var v = _game.Install.Version;
            _gameText.Text = $"{_game.Install.Directory} — версия {v.Label}" + (v.IsKnown ? "" : " (эту версию комплект не проверял)");
            _gameText.Foreground = Good;
        }
    }

    private async void PickGame()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Папка игры Exanima (где Exanima.exe)" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
        {
            var before = _game;
            FindGame(path);
            if (_game == before && GameInstall.TryOpen(path, out var problem) == null)
                SetStatus($"В папке {path} нет игры: {problem}", Bad);
            Refresh();
        }
    }

    // ---------------------------------------------------------------- mods

    public bool AddMod(string path)
    {
        try
        {
            var mod = ModPackage.Open(path);
            _mods.RemoveAll(m => string.Equals(m.FilePath, mod.FilePath, StringComparison.OrdinalIgnoreCase)
                                 || m.Manifest.Id.Length > 0 && m.Manifest.Id == mod.Manifest.Id);
            _mods.Add(mod);
            Log.Info("mod", $"Мод добавлен: {mod.Title} ({path})");
            SetStatus("", Dim);
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SetStatus($"Файл {Path.GetFileName(path)} не открыт как мод: {SafeFiles.Explain(ex)}", Bad);
            return false;
        }
    }

    /// <summary>One of the kit's own: its file is written beside the logs of the installer and added like any other.</summary>
    public bool AddKitMod(string feature)
    {
        try
        {
            return AddMod(KitMods.Write(feature, Path.Combine(Program.DataDir, "mods")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Мод комплекта не записан: " + SafeFiles.Explain(ex), Bad);
            return false;
        }
    }

    /// <summary>It is one of the kit's own: a wish of its module, nothing of the game changes.</summary>
    private static bool Kits(ModPackage mod) => ModShelf.FeatureOf(mod.Manifest) != null;

    private void ShowKitMods()
    {
        _kit.Children.Clear();
        foreach (var feature in KitMods.All.Where(f => _mods.All(m => ModShelf.FeatureOf(m.Manifest) != f)))
            _kit.Children.Add(Row(Button("＋ " + KitMods.Manifest(feature).Name, () => AddKitMod(feature)), Text("мод самого комплекта, он уже здесь: " + KitMods.Short(feature), 12, Dim)));
    }

    private async void PickMods()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Файлы модов",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Мод Exanima") { Patterns = ["*" + ModManifest.Extension] }],
        });
        foreach (var f in picked)
        {
            if (f.TryGetLocalPath() is { } p)
                AddMod(p);
        }
    }

    private void Refresh()
    {
        _modList.Children.Clear();
        if (_mods.All(Kits))
            _modList.Children.Add(Text("Других модов пока нет. Можно поставить и так: игра будет как есть, только с тем, что в списке.", 13, Dim));
        foreach (var mod in _mods.OrderBy(Kits))
        {
            var m = mod.Manifest;
            var remove = Button("✕", () =>
            {
                _mods.Remove(mod);
                Refresh();
            });
            ToolTip.SetTip(remove, "Убрать из списка");
            var body = new StackPanel { Spacing = 2 };
            body.Children.Add(Text($"{m.Title}" + (m.Author.Length > 0 ? $" — автор {m.Author}" : ""), 14, null, FontWeight.SemiBold));
            if (m.Description.Length > 0)
                body.Children.Add(Text(Tongue.Own(m.Description), 12));
            // (a mod of a level with water has a line «Вода» for each of its pictures: once is enough)
            body.Children.Add(Text(string.Join("\n", mod.Lines.Distinct().Select(l => "• " + l)), 12, Dim));
            if (m.Requires is { Count: > 0 } requires)
                body.Children.Add(Text("Требует: " + string.Join(", ", requires.Select(r => r.Title)) + " — добавьте их в список (они встанут раньше).", 12, Accent));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            grid.Children.Add(body);
            Grid.SetColumn(remove, 1);
            remove.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(remove);
            _modList.Children.Add(new Border { Background = Card, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(4), Child = grid });
        }
        ShowKitMods();
        _plan = _game != null && _mods.Count > 0 ? ModInstaller.Plan(_game, _mods) : null;
        if (_plan == null)
        {
            _check.Text = _game == null ? "Без игры моды не проверить." : "";
            _check.Foreground = Dim;
        }
        else if (_plan.CanInstall)
        {
            _check.Text = "✓ Подходит к вашей игре." + string.Concat(_plan.Warnings.Select(w => "\n! " + w));
            _check.Foreground = _plan.Warnings.Count > 0 ? Accent : Good;
        }
        else
        {
            _check.Text = string.Join("\n", _plan.Problems.Select(p => "✕ " + p).Concat(_plan.Warnings.Select(w => "! " + w)));
            _check.Foreground = Bad;
        }
        if (!_folderTouched && _game != null)
            _folder.Text = ModInstaller.DefaultFolder(_game.Install, _mods.FirstOrDefault(m => !Kits(m))?.Manifest.Name ?? "Exanima");
        UpdateFolderNote();
        RefreshCopies();
    }

    // ---------------------------------------------------------------- folder

    private async void PickFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Папка для копии игры с модами" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
        {
            _folderTouched = true;
            var name = _mods.FirstOrDefault(m => !Kits(m)) is { } first ? SafeFiles.SafeFileName(first.Manifest.Name) : "Exanima с модами";
            bool empty = !Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any();
            _folder.Text = empty || ModInstaller.ReadCopy(path) != null ? path : Path.Combine(path, name);
        }
    }

    /// <summary>There is a copy in a folder, and its game can be played.</summary>
    private static bool Ready(string dir)
    {
        try
        {
            return File.Exists(Path.Combine(dir, GameInstall.ExeName)) && ModInstaller.ReadCopy(dir) is { Unfinished: false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private void UpdateFolderNote()
    {
        var dir = _folder.Text?.Trim() ?? "";
        bool ready = _game != null && (_plan is { CanInstall: true } || _mods.Count == 0) && dir.Length > 0 && !_busy;
        _install.IsEnabled = ready;
        _play.IsVisible = dir.Length > 0 && Ready(dir);
        if (_game == null || dir.Length == 0)
        {
            _folderNote.Text = "";
            return;
        }
        string note;
        try
        {
            var full = Path.GetFullPath(dir);
            if (SafeFiles.IsSameOrInside(full, _game.Install.Directory))
                note = "Эта папка внутри папки игры — выберите другую.";
            else if (ModInstaller.ReadCopy(full) is { Unfinished: true })
                note = "Здесь недоделанная копия: прошлая установка не дошла до конца. «Установить» соберёт её заново; сохранения, если они есть, останутся.";
            else if (ModInstaller.ReadCopy(full) is { } info)
                note = (info.Mods.Count > 0 ? $"Здесь уже стоит: {string.Join(", ", info.Mods.Select(m => $"«{m.Name}» {m.Version}"))}. " : "") +
                       "«Установить» соберёт копию заново с выбранными модами; сохранения копии останутся.";
            else if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any())
                note = "Папка не пуста — выберите пустую или новую.";
            else if (SafeFiles.SameVolume(Path.GetPathRoot(full)!, _game.Install.Directory))
                note = "Тот же диск, что и у игры: пакеты игры подключаются ссылками, копия почти не занимает места.";
            else
            {
                long size = _game.Install.PackagePaths.Sum(p => new FileInfo(p).Length);
                note = $"Другой диск: пакеты игры будут скопированы — около {Eck.Core.Playtest.GameCopy.Gb(size)}. " +
                       $"Чтобы не тратить место, выберите папку на диске {Path.GetPathRoot(_game.Install.Directory)}.";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            note = "Путь не понят: " + SafeFiles.Explain(ex);
        }
        _folderNote.Text = note;
    }

    // ---------------------------------------------------------------- install, play, remove

    private async void Install()
    {
        if (_game is not { } game || _plan is not { CanInstall: true } && _mods.Count > 0 || _busy)
            return;
        var dir = _folder.Text?.Trim() ?? "";
        if (dir.Length == 0)
            return;
        _busy = true;
        _log.IsVisible = false;
        UpdateFolderNote();
        var mods = _mods.ToList();
        var progress = new Progress<string>(s => SetStatus(s, Dim));
        SetStatus("Собираю копию игры с модами…", Dim);
        try
        {
            var result = await Task.Run(() => ModInstaller.Install(game, mods, dir, new ModInstallOptions(Progress: progress) { Plain = true, Words = mods.All(Kits), Helper = ModShelf.FindHelper() }));
            await Task.Delay(50); // let the last progress line arrive before the result
            SetStatus($"Готово: копия игры — в {result.Directory}. Нажмите «Играть» или запустите Exanima.exe из этой папки " +
                      "(начните новую игру — сохранения у копии свои)." +
                      (result.Fixed.Count > 0 ? $"\nВ копии заодно исправлены ошибки самой игры в боях: {result.Fixed.Count}." : "") +
                      string.Concat(result.Warnings.Select(w => "\n! " + w)), Good);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            Log.Error("mod", "Моды не поставлены", ex);
            await Task.Delay(50);
            SetStatus("Не получилось: " + SafeFiles.Explain(ex), Bad);
            _log.IsVisible = Log.FilePath != null;
        }
        finally
        {
            _busy = false;
            UpdateFolderNote();
            RefreshCopies();
        }
    }

    /// <summary>The folder of the logs with that of this run chosen in it.</summary>
    private void ShowLog()
    {
        if (Log.FilePath is not { } file || Program.SelfTestDir != null)
            return;
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus($"Журнал лежит здесь: {file}", Dim);
        }
    }

    public void Play(string dir)
    {
        try
        {
            using var p = ModInstaller.Launch(dir.Trim());
            SetStatus($"Игра запущена из {dir}.", Good);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            SetStatus("Игра не запустилась: " + ex.Message, Bad);
        }
    }

    /// <summary>The copies under "&lt;drive&gt;:\Exanima Mods" of the game's drive and the chosen folder's parent.</summary>
    public void RefreshCopies()
    {
        _copies.Children.Clear();
        var roots = new List<string>();
        if (_game != null)
            roots.Add(Path.GetDirectoryName(ModInstaller.DefaultFolder(_game.Install, "x"))!);
        try
        {
            if (_folder.Text is { Length: > 0 } f && Path.GetDirectoryName(Path.GetFullPath(f)) is { } parent)
                roots.Add(parent);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
        }
        var found = new List<(string Dir, ModCopyInfo Info)>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(root))
                {
                    if (ModInstaller.ReadCopy(d) is { } info && !found.Any(x => string.Equals(x.Dir, d, StringComparison.OrdinalIgnoreCase)))
                        found.Add((d, info));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("mod", $"Папка {root} не прочитана: {ex.Message}");
            }
        }
        if (found.Count == 0)
            _copies.Children.Add(Text("Пока нет.", 13, Dim));
        foreach (var (dir, info) in found)
        {
            bool there = File.Exists(Path.Combine(dir, GameInstall.ExeName));
            var what = info.Unfinished ? "копия не доделана: установка не дошла до конца" : info.Mods.Count > 0 ? string.Join(", ", info.Mods.Select(m => $"«{m.Name}» {m.Version}")) : there ? "без модов" : "моды удалены, остались сохранения";
            var body = new StackPanel { Spacing = 2 };
            body.Children.Add(Text(what, 14, null, FontWeight.SemiBold));
            body.Children.Add(Text(dir, 12, Dim));
            if (_game != null && !info.Unfinished && ModInstaller.Stale(info, _game.Install) is { } stale)
                body.Children.Add(Text(stale, 12, Accent));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (there && !info.Unfinished)
                buttons.Children.Add(Button("Играть", () => Play(dir)));
            buttons.Children.Add(Button("Папка", async () => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir))));
            buttons.Children.Add(Button("Удалить…", () => AskRemove(dir, what)));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            grid.Children.Add(body);
            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);
            _copies.Children.Add(new Border { Background = Card, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(4), Child = grid, Tag = dir });
        }
    }

    private void AskRemove(string dir, string what)
    {
        var saves = new CheckBox { Content = Text("Удалить и сохранения этой копии", 13) };
        var w = new Window
        {
            Title = "Удалить копию с модами",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Back,
        };
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                Text($"Удалить копию игры ({what})?\n{dir}", 13),
                Text("Файлы самой игры не пострадают: в копии только ссылки на них и собранные заново пакеты.", 12, Dim),
                saves,
                Row(Button("Удалить", () =>
                {
                    w.Close();
                    RemoveCopy(dir, keepSaves: saves.IsChecked != true);
                }), Button("Отмена", () => w.Close())),
            },
        };
        if (Program.SelfTestDir != null)
        {
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
        }
        w.ShowDialog(this);
    }

    public void RemoveCopy(string dir, bool keepSaves)
    {
        try
        {
            SetStatus(ModInstaller.Remove(dir, keepSaves), Good);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.Error("mod", "Копия не удалена", ex);
            SetStatus("Копия не удалена: " + SafeFiles.Explain(ex), Bad);
            _log.IsVisible = Log.FilePath != null;
        }
        RefreshCopies();
        UpdateFolderNote();
    }

    private void SetStatus(string text, IBrush color)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetStatus(text, color));
            return;
        }
        _status.Text = text;
        _status.Foreground = color;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _game?.Dispose();
    }

    // ---------------------------------------------------------------- small helpers

    private static TextBlock Text(string text, double size = 13, IBrush? color = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color ?? Brushes.Gainsboro,
        FontWeight = weight,
        TextWrapping = TextWrapping.Wrap,
    };

    private static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 5) };
        b.Click += (_, _) => click();
        return b;
    }

    private static StackPanel Row(params Control[] children)
    {
        var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var c in children)
        {
            c.VerticalAlignment = VerticalAlignment.Center;
            r.Children.Add(c);
        }
        return r;
    }

    private static Control Section(string title, Control body) => new StackPanel
    {
        Spacing = 6,
        Children = { Text(title, 15, Accent, FontWeight.SemiBold), body },
    };
}
