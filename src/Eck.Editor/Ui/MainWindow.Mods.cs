using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Diagnostics;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>«Файл → Собрать мод для игроков…»: the project's saved changes as a mod file (<see cref="ModBuilder"/>).</summary>
public sealed partial class MainWindow
{
    /// <summary>Controls of the open mod dialog (the self-test fills them in and presses the button).</summary>
    /// <param name="AddRequirement">Adds a required mod by its file (as «Добавить мод…» does); the error for people or null.</param>
    public sealed record ModDialogParts(Window Window, TextBox Name, TextBox Author, TextBox Version, TextBox File, CheckBox StartRoom,
        Button Build, TextBlock State, Func<string, string?> AddRequirement, IReadOnlyList<ModRequirement> Requires);

    public ModDialogParts? ModDialog { get; private set; }

    /// <summary>The last mod built in this session (the self-test reads it).</summary>
    public ModBuildResult? LastMod { get; private set; }

    public Window? ShowBuildMod()
    {
        if (_game is not { } game)
        {
            Info("Игра не найдена", "Мод собирается как разница с файлами игры — без игры его не собрать.");
            return null;
        }
        var project = _project;
        var name = new TextBox { Text = project?.Name ?? DefaultProjectName, MinWidth = 380 };
        var author = new TextBox { Text = _settings.ModAuthor ?? "", MinWidth = 380 };
        var version = new TextBox { Text = "1.0", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var description = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, MinWidth = 380 };
        var room = new CheckBox { Content = Ui.Text("Новая игра начинается в начальном уровне проекта (вместо первого уровня игры)", 13) };
        var opponent = new CheckBox { Content = Ui.Text("С противником (зомби)", 13), Margin = new Thickness(28, 0, 0, 0), IsEnabled = false };
        var bars = new CheckBox { Content = Ui.Text("Полоски здоровья над всеми (в игре H — показать и убрать)", 13), IsChecked = project?.ModBars == true };
        ToolTip.SetTip(bars, "Длина — по здоровью, засечка — каждые 100 (столько у человека), цвет — враг, нейтральный, друг; кого не ранят, у того она прозрачная. Своя полоска игрока — тоже по его здоровью. " +
                             "У вас по F5 они есть и так.");
        var words = new CheckBox { Content = Ui.Text("Игра на русском (игрок меняет язык в настройках игры)", 13), IsChecked = project?.ModWords != false };
        ToolTip.SetTip(words, "Меню, предметы, силы, записки и разговоры — на русском, в настройках игры появляется выбор «Русский / English», а «Manual» из меню убран. Перевод свой, комплекта: " +
                              "его кладёт установщик, в файле мода только эта пометка. Если у игрока игра уже с переводом, она останется с ним. У вас по F5 это есть и так.");
        // the project's character: asked only when he is somebody else than the game's own new one
        var hero = new CheckBox
        {
            Content = Ui.Text("Персонаж игрока начинает с вещами и способностями вашего", 13), IsChecked = project?.ModHero != false,
            IsVisible = !Eck.Core.Characters.Hero.IsPlain(Eck.Core.Characters.Hero.Load(project)),
        };
        ToolTip.SetTip(hero, "Что надето, в руках и в сумке, силы на панели и приёмы — из блока «Персонаж» у «Персонаж (вы)» в сцене. Тело и имя игрок делает себе сам, как в игре");
        // the body that grows (0.9.64): as in the project's game, unless the author says no
        bool growing = Eck.Core.Characters.BodyRules.Load(project).Grows;
        var body = new CheckBox { Content = Ui.Text("Тело героя растёт, новая сумка, еда", 13), IsChecked = growing && project?.ModBody != false, IsEnabled = growing, Tag = "mod-body" };
        ToolTip.SetTip(body, "Мускулы — от боёв и движения, жир — от еды и питья; сумка больше и показывает, каким стал герой. Как настроено в «Редакторы → Тело героя и еда…»" +
                             (growing ? "" : " — там оно сейчас выключено") + ". У вас по F5 это есть и так.");
        // the kit's moves of close combat (0.9.77): as in the author's own game, unless he says no
        var fight = new CheckBox { Content = Ui.Text("Приёмы ближнего боя: удары, блок, перекат (навыки, клавиша K)", 13), IsChecked = project?.ModMoves != false, Tag = "mod-moves" };
        ToolTip.SetTip(fight, "Игрок изучает их в окне навыков, рядом с Close Combat. Какие из них есть в игре — «Редакторы → Свои способности…». У вас по F5 они есть и так.");
        var contents = Ui.Text("", 13, Ui.Good);
        var unsaved = Ui.Text("", 12, Ui.Accent);
        var file = new TextBox();
        var state = Ui.Text("", 12, Ui.Dim);
        var requires = new List<ModRequirement>(project?.ModRequires ?? []);
        var requireList = new StackPanel { Spacing = 4 };
        void ShowRequires()
        {
            requireList.Children.Clear();
            if (requires.Count == 0)
                requireList.Children.Add(Ui.Text("нет — мод ставится сам по себе", 12, Ui.Dim));
            foreach (var r in requires.ToList())
            {
                var line = Ui.Text("• " + r.Title, 13);
                line.VerticalAlignment = VerticalAlignment.Center;
                requireList.Children.Add(Ui.Row(line, Ui.Button("Убрать", () =>
                {
                    requires.Remove(r);
                    ShowRequires();
                }, $"Мод больше не будет требовать {r.Title}")));
            }
        }
        string? AddRequirement(string path)
        {
            try
            {
                var m = ModPackage.Open(path).Manifest;
                if (_project is { } own && string.Equals(m.Id, own.Id, StringComparison.OrdinalIgnoreCase))
                    return $"{m.Title} — мод этого же проекта: требовать самого себя мод не может.";
                requires.RemoveAll(x => string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase));
                requires.Add(ModRequirement.Of(m));
                ShowRequires();
                return null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return $"Файл {Path.GetFileName(path)} не открыт как мод: {ex.Message}";
            }
        }
        ShowRequires();
        bool fileTouched = false;
        string DefaultFile()
        {
            var info = new ModInfo(name.Text ?? "", "", version.Text ?? "");
            var dir = _project?.BuildDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ECK Projects");
            return Path.Combine(dir, ModBuilder.DefaultFileName(info.Name.Trim().Length > 0 ? info : info with { Name = "Мод" }));
        }
        // a room of the project has the creatures it has (0.9.50): the question is only for the kit's own room
        bool OwnRoom() => _project?.FindLevel(StartRoomLevel.ProjectSource) != null || StartRoomOpen && _doc is { Dirty: true } || StartLevels.IsIsland(StartLevels.Of(_project));
        void Refresh()
        {
            opponent.IsEnabled = room.IsChecked == true;
            opponent.IsVisible = !OwnRoom();
            contents.Text = string.Join("\n", ModContentLines(_project, room.IsChecked == true, opponent.IsVisible && opponent.IsChecked == true));
            unsaved.Text = _doc is { Dirty: true } doc
                ? $"У открытого уровня ({LevelSubject(doc)}) есть несохранённые правки — перед сборкой они сохранятся в проект."
                : "";
            unsaved.IsVisible = unsaved.Text.Length > 0;
            if (!fileTouched)
                file.Text = DefaultFile();
        }
        name.TextChanged += (_, _) => Refresh();
        version.TextChanged += (_, _) => Refresh();
        file.TextChanged += (_, _) => fileTouched = file.IsFocused || fileTouched;
        room.IsCheckedChanged += (_, _) => Refresh();
        opponent.IsCheckedChanged += (_, _) => Refresh();
        Refresh();

        var w = new Window
        {
            Title = "Собрать мод для игроков",
            Width = 660,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        Button build = null!, close = null!, folder = null!, player = null!;
        build = Ui.Button("Собрать мод", async () =>
        {
            var target = file.Text?.Trim() ?? "";
            if ((name.Text ?? "").Trim().Length == 0 || target.Length == 0)
            {
                state.Text = "Нужны название мода и файл.";
                state.Foreground = Ui.Bad;
                return;
            }
            if (!target.EndsWith(ModManifest.Extension, StringComparison.OrdinalIgnoreCase))
                target += ModManifest.Extension;
            // the mod is made of the saved project: unsaved edits of the open level are saved first
            if (_doc is { Dirty: true } && !SaveLevel())
            {
                state.Text = "Правки открытого уровня не сохранились — мод не собран. " + _status.Text;
                state.Foreground = Ui.Bad;
                return;
            }
            var p = _project ?? EnsureProject();
            var info = new ModInfo(name.Text!.Trim(), author.Text?.Trim() ?? "", version.Text?.Trim() ?? "", description.Text?.Trim() ?? "",
                requires.ToList());
            bool inRoom = room.IsChecked == true;
            p.ModBars = bars.IsChecked == true;
            p.ModWords = words.IsChecked == true;
            if (hero.IsVisible)
                p.ModHero = hero.IsChecked == true;
            p.ModBody = body.IsChecked == true;
            p.ModMoves = fight.IsChecked == true;
            // a room kept by an earlier kit has no opponent of its own: it gets the one the editor shows in it
            bool withOpponent = OwnRoom() ? _settings.StartRoomOpponent : opponent.IsChecked == true;
            build.IsEnabled = close.IsEnabled = false;
            var run = BuildStarted($"мод «{info.Name}»");
            try
            {
                // ТЗ §13.3: first the project, its resources and its errors (the same check as «Проект → Проверить проект»)
                state.Text = "Проверяю проект…";
                state.Foreground = Ui.Dim;
                var check = await CheckProject("перед сборкой мода");
                if (check is { Errors: > 0 })
                {
                    state.Text = $"Мод не собран: проверка проекта нашла {check.Errors} {ModBuilder.Plural(check.Errors, "ошибку", "ошибки", "ошибок")}. " +
                                 "Они — во вкладке «Ошибки» внизу и в «Проект → Проверить проект»; исправьте и соберите снова.";
                    state.Foreground = Ui.Bad;
                    BuildFinished(run, false, "проверка проекта нашла ошибки", ProblemsView?.CheckLines);
                    ShowProblems();
                    return;
                }
                state.Text = "Собираю мод…";
                var result = await Task.Run(() =>
                {
                    var content = ModBuilder.Collect(game, p, inRoom, withOpponent);
                    return ModBuilder.Build(game, p.Id, info, content, target);
                });
                LastMod = result;
                _settings.ModAuthor = info.Author;
                SaveSettings();
                // the next version of the mod starts with the same requirements
                p.ModRequires = requires.Count > 0 ? requires.ToList() : null;
                p.Save();
                p.Note($"Мод собран: {result.Manifest.Title}, {Path.GetFileName(result.File)} ({result.Bytes:N0} байт)");
                state.Text = $"Мод собран: {result.File} ({Math.Max(1, result.Bytes / 1024)} КБ).\n" +
                             (requires.Count > 0 ? $"Требует: {string.Join(", ", requires.Select(r => r.Title))} — игроку нужно добавить их в установщик вместе с ним.\n" : "") +
                             "Файлов игры в нём нет — только ваши правки, его можно выкладывать. Игроку нужен «Установщик модов Exanima» " +
                             "(в папке комплекта: installer\\ExanimaModInstaller.exe): он соберёт у игрока отдельную копию игры с модом." +
                             (result.Notes.Count > 0 ? "\nЗамечания: " + string.Join("; ", result.Notes) : "");
                state.Foreground = Ui.Good;
                folder.IsVisible = true;
                player.IsVisible = InstallerExe() != null;
                _status.Text = $"Мод {result.Manifest.Title} собран: {result.File}";
                BuildFinished(run, true, $"{Path.GetFileName(result.File)}, {Math.Max(1, result.Bytes / 1024)} КБ",
                    new[] { "проверка проекта: " + (check?.Summary ?? "проекта нет") }
                        .Concat(result.Manifest.Changes.Select(c => c.Title))
                        .Concat(result.Notes.Select(n => "замечание: " + n)),
                    Path.GetDirectoryName(result.File));
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                           or ArgumentException)
            {
                Log.Error("mod", "Мод не собран", ex);
                state.Text = "Мод не собран: " + Eck.Core.IO.SafeFiles.Explain(ex);
                state.Foreground = Ui.Bad;
                BuildFinished(run, false, ex.Message);
            }
            finally
            {
                BuildFinished(run, false, "прервано"); // no-op when the build already ended
                build.IsEnabled = close.IsEnabled = true;
                Refresh();
            }
        });
        build.FontWeight = FontWeight.Bold;
        folder = Ui.Button("Открыть папку с модом", async () =>
        {
            if (LastMod?.File is { } f && Path.GetDirectoryName(f) is { } dir && Directory.Exists(dir))
                await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
        });
        folder.IsVisible = false;
        player = Ui.Button("Проверить как игрок…", () =>
        {
            if (LastMod?.File is not { } f || InstallerExe() is not { } exe)
                return;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
                psi.ArgumentList.Add(f);
                using var p = System.Diagnostics.Process.Start(psi);
                Log.Info("mod", $"Открыт установщик модов с {f}");
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                state.Text = "Установщик не запустился: " + ex.Message;
                state.Foreground = Ui.Bad;
            }
        }, "Откроет «Установщик модов Exanima» с этим модом — так, как его увидит игрок.");
        player.IsVisible = false;
        close = Ui.Button("Закрыть", () => w.Close());
        var addRequire = Ui.Button("Добавить мод…", async () =>
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Tongue.T("Мод, без которого ваш не работает"),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType(Tongue.T("Мод Exanima")) { Patterns = ["*" + ModManifest.Extension] }],
            });
            foreach (var f in picked)
            {
                if (f.TryGetLocalPath() is { } path && AddRequirement(path) is { } error)
                {
                    state.Text = error;
                    state.Foreground = Ui.Bad;
                }
            }
        }, "Выберите файл .eckmod: ваш мод будет требовать этот мод, его версию или новее");
        addRequire.HorizontalAlignment = HorizontalAlignment.Left;
        var browse = Ui.Button("Обзор…", async () =>
        {
            var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Tongue.T("Куда сохранить мод"),
                SuggestedFileName = Path.GetFileName(file.Text ?? DefaultFile()),
                DefaultExtension = "eckmod",
                FileTypeChoices = [new FilePickerFileType(Tongue.T("Мод Exanima")) { Patterns = ["*" + ModManifest.Extension] }],
            });
            if (picked?.TryGetLocalPath() is { } path)
            {
                fileTouched = true;
                file.Text = path;
            }
        });
        Grid Field(string label, Control box, int row, Grid grid)
        {
            var l = Ui.Text(label, 13);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(l, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            grid.Children.Add(l);
            grid.Children.Add(box);
            return grid;
        }
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), RowSpacing = 6 };
        Field("Название", name, 0, fields);
        Field("Автор", author, 1, fields);
        Field("Версия", version, 2, fields);
        Field("Описание", description, 3, fields);
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(10,
                Ui.Text("Собрать мод для игроков", 16, Ui.Accent, FontWeight.SemiBold),
                Ui.Text("Мод — небольшой файл .eckmod. В нём только ваши правки (разница с файлами игры), самих файлов игры нет, " +
                        "поэтому его можно выкладывать. Игрок ставит мод «Установщиком модов Exanima»: тот проверит, что мод подходит " +
                        "к его версии игры, и соберёт отдельную копию игры с модом. Файлы игры игрока не меняются.", 12),
                fields,
                Ui.Text("Требует моды:", 13, null, FontWeight.SemiBold),
                Ui.Text("Если ваш мод работает только вместе с другим модом, добавьте файл того мода. Установщик не поставит ваш мод " +
                        "без него (или с его более старой версией) и поставит его раньше вашего; в числах предметов победит ваш. " +
                        "Один и тот же уровень два мода менять по-прежнему не могут.", 12, Ui.Dim),
                requireList,
                addRequire,
                Ui.Text("Что войдёт в мод (из сохранённого проекта):", 13, null, FontWeight.SemiBold),
                contents,
                room,
                opponent,
                hero,
                bars,
                words,
                body,
                fight,
                unsaved,
                FileRow(Ui.Text("Файл мода:", 13), file, browse),
                state,
                Ui.Row(build, folder, player, close)),
        };
        w.Closed += (_, _) => ModDialog = null;
        ModDialog = new ModDialogParts(w, name, author, version, file, room, build, state, AddRequirement, requires);
        Ui.Quiet(w).ShowDialog(this);
        return w;
    }

    /// <summary>Label, a box that takes the rest of the width (a long path must not push the button out of the window), button.</summary>
    private static Grid FileRow(TextBlock label, TextBox box, Button button)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(box, 1);
        Grid.SetColumn(button, 2);
        row.Children.Add(label);
        row.Children.Add(box);
        row.Children.Add(button);
        return row;
    }

    /// <summary>
    /// The player's installer: next to the kit (dist: installer\ExanimaModInstaller.exe), else the developer's build of
    /// src/Eck.ModInstaller; null when there is none.
    /// </summary>
    public static string? InstallerExe()
    {
        const string name = "ExanimaModInstaller.exe";
        var near = Path.Combine(AppContext.BaseDirectory, "installer", name);
        if (File.Exists(near))
            return near;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var dev = Path.Combine(dir.FullName, "src", "Eck.ModInstaller", "bin", "Debug", "net8.0", name);
            if (File.Exists(dev))
                return dev;
        }
        return null;
    }

    /// <summary>What the mod of <paramref name="project"/> would hold, one line each (for the dialog).</summary>
    private static List<string> ModContentLines(EckProject? project, bool room, bool opponent)
    {
        var lines = new List<string>();
        if (project != null)
        {
            foreach (var l in project.Levels)
            {
                if (l.SourceRef is not { } src || StartRoomLevel.IsProjectSource(src) || project.FindLevel(src) == null)
                    continue;
                if (room && src.Equals(StoryStart.Level))
                {
                    lines.Add($"• Правки уровня {Path.GetFileNameWithoutExtension(src.Entry)} не войдут: на его месте начальный уровень проекта");
                    continue;
                }
                lines.Add($"• Уровень {Path.GetFileNameWithoutExtension(src.Entry)} — {l.Edits} {ModBuilder.Plural(l.Edits, "правка", "правки", "правок")}, " +
                          $"сохранён {l.SavedUtc.ToLocalTime():dd.MM HH:mm}");
            }
            try
            {
                var items = ItemEdits.Load(project);
                if (items.Count > 0)
                    lines.Add("• " + ModBuilder.ItemsTitle(items));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                lines.Add("• Предметы: файл правок не читается — " + ex.Message);
            }
            // abilities of one's own (0.9.52)
            var faults = new List<string>();
            var abilities = Eck.Core.Abilities.AbilityEdits.Ready(Eck.Core.Abilities.AbilityEdits.Load(project, faults), faults);
            if (abilities.Count > 0)
                lines.Add($"• Свои способности ({abilities.Count}): {string.Join(", ", abilities.Select(a => $"«{a.Name}»"))}");
            lines.AddRange(faults.Select(f => "• Способности: " + f));
            // the movements of one's own that go with them (0.9.63)
            faults.Clear();
            var played = Eck.Core.Motions.MotionEdits.UsedBy(abilities.Cast<Eck.Core.Abilities.BlockScript>().Concat(Eck.Core.Rules.RuleEdits.LoadAll(project).SelectMany(s => s.Rules)));
            var moves = played.Count == 0 ? [] : Eck.Core.Motions.MotionEdits.Load(project, faults).Where(l => played.Contains(l.Motion.Id)).ToList();
            if (moves.Count > 0)
                lines.Add($"• Свои движения ({moves.Count}): {string.Join(", ", moves.Select(l => $"«{l.Motion.Name}»"))}");
            lines.AddRange(faults.Select(f => "• Движения: " + f));
            // events of the levels that go into it (0.9.53)
            faults.Clear();
            var events = Eck.Core.Rules.RuleEdits.LoadAll(project, faults).Where(s => Eck.Core.Assets.AssetPath.TryParse(s.Level, out var at) &&
                (StartRoomLevel.IsProjectSource(at) ? room && at.Equals(StartLevels.Of(project)) : !room || !at.Equals(StoryStart.Level))).Select(s => new Eck.Core.Rules.LevelRuleSet { Level = s.Level, Rules = Eck.Core.Rules.RuleEdits.Ready(s, faults) }).Where(s => s.Rules.Count > 0).ToList();
            if (events.Count > 0)
                lines.Add("• " + Eck.Core.Rules.RuleEdits.Title(events));
            lines.AddRange(faults.Select(f => "• События: " + f));
            // the numbers of the game's code (0.9.51)
            var unread = new List<string>();
            lines.AddRange((ModNumbers.Of(project, unread)?.Lines() ?? []).Concat(unread).Select(l => "• " + l));
        }
        if (room)
        {
            var first = StartLevels.Of(project);
            bool edited = project?.FindLevel(first) is { } kept && (kept.Edits > 0 || StartLevels.IsRoom(first));
            // (whole sentences: they are said in two languages)
            lines.Add(StartLevels.IsIsland(first) ? edited ? "• Остров с вашими правками вместо первого уровня" : "• Остров вместо первого уровня"
                : edited ? opponent ? "• Стартовая комната с вашими правками и противником вместо первого уровня" : "• Стартовая комната с вашими правками вместо первого уровня"
                : opponent ? "• Стартовая комната с противником вместо первого уровня" : "• Стартовая комната вместо первого уровня");
        }
        // the place goes into the mod (0.9.50): the player's new game begins there too
        if (LevelStarts.Find(project, room ? StartLevels.Of(project) : StoryStart.Level) != null && (room || project?.FindLevel(StoryStart.Level) != null))
            lines.Add("• Начало игры — там, где вы поставили персонажа");
        if (lines.Count == 0)
            lines.Add("• пока ничего: сохраните правки уровня (Ctrl+S), измените предметы или поставьте галочку начального уровня");
        return lines;
    }
}
