using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// Editing a level of the game: the open level is a <see cref="LevelDocument"/>; its furniture (Objlib placements)
/// and the objects of its database (doors, chests, items, mechanisms, triggers) are moved (G, or a drag with the left
/// button), turned (R), copied (Shift+D), removed (Del) and added from the resource browser, with undo (Ctrl+Z).
/// Ctrl+S keeps the level in the project (levels/, with a backup) — never in the game; F5 puts it into the test copy.
/// </summary>
public sealed partial class MainWindow
{
    public const string DefaultProjectName = "Мои уровни";

    private EckProject? _project;
    private LevelDocument? _doc;
    /// <summary>The list's entry of every object of the level's database, also of those removed (undo brings them back).</summary>
    private readonly Dictionary<RfcObjectInstance, LevelObject> _wrappers = new(ReferenceEqualityComparer.Instance);
    /// <summary>Entries changed while their models still load: the models take the record's place when they arrive.</summary>
    private readonly HashSet<object> _syncEntries = new(ReferenceEqualityComparer.Instance);
    /// <summary>The marker of every creature record of the document, also of removed ones (undo brings them back).</summary>
    private readonly Dictionary<RfcCreature, LevelView.CreatureMarker> _creatureMarkers = new(ReferenceEqualityComparer.Instance);
    /// <summary>Body parts already moved with their creature (the others stand where their body was built).</summary>
    private readonly HashSet<RenderItem> _placedParts = new(ReferenceEqualityComparer.Instance);
    private TextBlock? _toolText;
    private Border? _toolOverlay;
    private MenuItem? _undoItem, _redoItem, _saveItem, _revertItem;
    private TextBox[]? _fields;
    /// <summary>X, Y, Z, turn, scale.</summary>
    private const int FieldCount = 5;
    private object? _fieldsFor;
    /// <summary>The sizes along the object's own axes, under the fields (scalable records).</summary>
    private TextBlock? _axesText;
    private bool _closeConfirmed;

    public EckProject? Project => _project;
    /// <summary>The level being edited; null — the scene is not a level of the game (the start room, the test level).</summary>
    public LevelDocument? Document => _doc;
    public LevelObjects.Globals? Globals => _globals;
    /// <summary>The level record behind the chosen entry when it can be edited.</summary>
    public object? SelectedRecord => EditableRecord(_selectedEntry);

    /// <summary>Hooks of editing, from the constructor.</summary>
    private void SetUpEditing()
    {
        BlockWindow.ThingLine = ThingLine;
        _view.LeftDrag = DragTool;
        _view.Meant = p => MeantAt(p);
        _view.HandlePress = HandleTool;
        // in the «Физика» mode the hand takes things, not the handles over them
        _transform.Target = () => PhysicsOn && !ManySelected ? null : ManySelected
            ? new GizmoTarget(GroupPivot(), Tilt: false, Turn: true, Scale: SelectedRecords.All(LevelDocument.CanScale))
            : SelectedRecord is { } r && _doc?.Contains(r) == true
            ? new GizmoTarget(LevelDocument.MatrixOf(r).Translation, Tilt: CanTilt(r), Turn: r is not RfcNode,
                             Scale: LevelDocument.CanScale(r))
            : null;
        _view.PickOverlay = PickLight;
        _view.ToolChanged += OnToolChanged;
        _preview.CanAddToLevel = a => CanAddToLevel(a.Path, a.Kind, a.IsLevel) == null;
        _preview.AddToLevelRequested += path =>
        {
            if (AddToLevel(path) is { } why)
                _preview.SetStatus(why, bad: true);
        };
        Closing += (_, e) =>
        {
            if (_closeConfirmed || Program.SelfTestDir != null || _doc is not { Dirty: true })
                return;
            e.Cancel = true;
            AskSave("закрыть редактор", () =>
            {
                _closeConfirmed = true;
                Close();
            });
        };
        Closed += (_, _) => ReleaseProjectLock();
        OpenLastProject();
        UpdateEditUi();
        StartAutosave();
    }

    /// <summary>Things lean; whoever stands only turns, a light does neither.</summary>
    private static bool CanTilt(object record) => record is RfcPlacement or RfcObjectInstance;

    /// <summary>What runs over the view while a tool works: what it does and its keys.</summary>
    private Control ToolOverlay()
    {
        _toolText = Ui.Text("", 13, Brushes.White, FontWeight.SemiBold);
        _toolText.TextWrapping = TextWrapping.Wrap;
        _toolOverlay = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x3A, 0x2A, 0x10)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 5),
            Margin = new Thickness(8, 54, 120, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            IsVisible = false,
            Child = _toolText,
        };
        return _toolOverlay;
    }

    private MenuItem EditMenu() => Ui.Menu("Правка",
    [
        _undoItem = Ui.Item("Отменить", UndoEdit, "Ctrl+Z"),
        _redoItem = Ui.Item("Вернуть", RedoEdit, "Ctrl+Shift+Z"),
        new Separator(),
        Ui.Item("Двигать выбранное", () => StartMove(), "G"),
        Ui.Item("Повернуть выбранное", () => StartRotate(), "R"),
        Ui.Item("Масштаб выбранного", () => StartScale(), "S"),
        Ui.Item("Копия выбранного", () => DuplicateSelected(), "Shift+D"),
        Ui.Item("Копировать", () => CopySelected(), "Ctrl+C"),
        Ui.Item("Вставить копию", () => PasteCopied(), "Ctrl+V"),
        Ui.Item("Удалить выбранное", DeleteSelected, "Delete"),
        SnapMenu(),
        new Separator(),
        Ui.Item("Кисть: стены и пол", () => SetBrush(!BrushOn), "B"),
        Ui.Item("Кисть: земля, трава, вода", () => SetGroundBrush(!GroundOn), "T"),
        new Separator(),
        .. AddItems(),
    ]);

    /// <summary>What can be put into the level: in «Правка» and in «Объекты».</summary>
    private Control[] AddItems() =>
    [
        Ui.Item("Добавить из ресурсов игры…", () =>
        {
            ShowAssets();
            _assets.FocusSearch();
            _status.Text = "Выберите модель (Objlib.rpk — обстановка, Objects.rpk — предметы, двери, сундуки) и нажмите «Добавить в уровень».";
        }),
        Ui.Item("Добавить предмет игры…", () =>
        {
            ShowItems();
            _palette.FocusSearch();
            _status.Text = "Найдите предмет (имя или номер) и перетащите его в 3D-вид; двойной щелчок — в середину вида.";
        }),
        Ui.Item("Добавить существо из базы уровня…", () => _ = AddCreatureDialog()),
        Ui.Item("Персонажа — в середину вида", () => _status.Text = PlaceCharacter() ?? _status.Text),
        Ui.Item("Добавить свет", () => AddLight()),
        TriggerMenu(),
        OwnModelItem(),
        ShapesMenu(),
    ];

    /// <summary>«Сцена» (ТЗ §4.1): what is open in the view and the level as a whole.</summary>
    private MenuItem SceneMenu() => Ui.Menu("Сцена",
        Ui.Item("Начальный уровень: остров", () => LeaveLevel("открыть остров", () => ChooseStart(StartLevels.Island)), "Ctrl+N"),
        Ui.Item("Стартовая комната (малая, для проб)", () => LeaveLevel("открыть стартовую комнату", () => ChooseStart(StartLevels.Room))),
        _sceneLevelsMenu = Ui.Menu("Открыть уровень игры", new MenuItem { Header = "Список уровней читается…", IsEnabled = false }),
        Ui.Item($"Тестовый уровень «{TestFacilityLevel.Title}»", OpenFacility),
        new Separator(),
        Ui.Item("Сохранить уровень в проект", () => SaveLevel(), "Ctrl+S"),
        Ui.Item("Вернуть уровень как в игре…", RevertLevel),
        new Separator(),
        Ui.Item("События уровня…", () => ShowEvents()),
        Ui.Item("Свои события уровня…", () => ShowRules()),
        Ui.Item("Небо и погода…", () => ShowSky()),
        Ui.Item("Список объектов сцены", () => ShowAssets(false)),
        Ui.Hinted("Вся сцена", "Home", () => _view.FrameScene()),
        new Separator(),
        Ui.Item("Запустить игру в этой сцене", PlayNow, "F5"),
        Ui.Item("Настройки запуска…", () => RunTestCopy(), "Shift+F5"));

    /// <summary>«Объекты» (ТЗ §4.1): putting objects into the level and working on the chosen ones.</summary>
    /// <summary>
    /// «Объекты → Лестницы и пандусы…» (ТЗ §5.3 «Лестницы», 0.9.38): the game builds stairs of Objlib.rpk models placed
    /// as furniture; the «Файлы» tab shows them (<see cref="AssetCatalog.StairsSearch"/>), a double click or a
    /// drag puts one in the level as the game's levels have it. False while the game's resources are being read.
    /// </summary>
    public bool ShowStairs()
    {
        ShowAssets();
        if (!_assets.ShowPreset(LevelScene.Library, AssetCatalog.StairsSearch))
        {
            _status.Text = "Ресурсы игры ещё читаются — откройте «Лестницы и пандусы» через несколько секунд.";
            return false;
        }
        _status.Text = $"Лестницы и пандусы игры ({_assets.Shown.Count}) — обстановка Objlib, как в уровнях игры (лестницы exanima07, " +
                       "приставные лестницы exanima01–04). Двойной щелчок или перетаскивание — поставить в уровень. Можно ли по ней подняться " +
                       "в игре, редактор не проверял (F5).";
        return true;
    }

    private MenuItem ObjectsMenu() => Ui.Menu("Объекты",
    [
        .. AddItems(),
        new Separator(),
        Ui.Item("Кисть: стены и пол", () => SetBrush(!BrushOn), "B"),
        Ui.Item("Кисть: земля, трава, вода", () => SetGroundBrush(!GroundOn), "T"),
        Ui.Hinted("Лестницы и пандусы…", "Лестницы, пандусы, ступени и приставные лестницы игры — во вкладке «Файлы»", () => ShowStairs()),
        new Separator(),
        Ui.Hinted("К выбранному объекту", "Num .", () => _view.FrameSelection()),
        Ui.Item("Копия выбранного", () => DuplicateSelected(), "Shift+D"),
        Ui.Item("Удалить выбранное", DeleteSelected, "Delete"),
        Ui.Item("Физика: хватать вещи и существ мышью", () => SetPhysics(!PhysicsOn), "P"),
        Ui.Hinted("Уронить выбранное по физике", "", () => DropSelected()),
        new Separator(),
        Ui.Item("Новая группа из выбранных", () => GroupSelected(), "Ctrl+G"),
        Ui.Item("Убрать выбранные из группы", () => UngroupSelected(), "Ctrl+Alt+G"),
        new Separator(),
        Ui.Item("Выбранное в Blender", SelectedToBlender, "Ctrl+E"),
        Ui.Item("Вся сцена в Blender", SceneToBlender),
    ]);

    private Control[] FileMenuEditItems() =>
    [
        _saveItem = Ui.Item("Сохранить уровень в проект", () => SaveLevel(), "Ctrl+S"),
        _revertItem = Ui.Item("Вернуть уровень как в игре…", RevertLevel),
        Ui.Item("Открыть проект…", () => _ = OpenProjectDialog()),
    ];

    /// <summary>«Проект → История проекта»: what was saved into the project and when (logs/history.log, newest first).</summary>
    public string ShowProjectHistory()
    {
        if (_project is not { } p)
        {
            _status.Text = "Проекта ещё нет: он появится при первом сохранении (Ctrl+S).";
            return "";
        }
        var lines = p.History(300);
        lines.Reverse();
        string text = lines.Count == 0
            ? "История пуста: сюда пишется каждое сохранение в проект — уровни, предметы, способности, физика, ИИ, моды, резервные копии."
            : string.Join("\n", lines);
        if (Program.SelfTestDir == null)
            Info($"История проекта «{p.Name}»", text + $"\n\nФайл: {p.RelativePath(p.HistoryFile)}");
        return text;
    }

    /// <summary>«Проект → Резервная копия проекта»: the project in one zip in backups/ (to keep or to move to another computer).</summary>
    public string? ArchiveProject()
    {
        if (_project is not { } p)
        {
            _status.Text = "Проекта ещё нет: он появится при первом сохранении (Ctrl+S).";
            return null;
        }
        try
        {
            var file = p.Archive();
            _status.Text = $"Резервная копия проекта: {file} ({Math.Max(1, new FileInfo(file).Length / 1024)} КБ). Без папок backups, builds и exports; " +
                           "перенести на другой компьютер — распаковать в пустую папку и «Файл → Открыть проект…».";
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _status.Text = "Резервная копия не сделана: " + ex.Message;
            return null;
        }
    }

    // ---------------------------------------------------------------- project

    private void OpenLastProject()
    {
        if (Program.SelfTestDir != null || _settings.LastProject is not { Length: > 0 } dir || !File.Exists(Path.Combine(dir, EckProject.FileName)))
            return;
        try
        {
            _project = EckProject.Load(dir);
            LoadTextureEdits();
            TakeProjectLock(_project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn("project", $"Проект {dir} не открыт: {ex.Message}");
        }
    }

    /// <summary>Works in this project from now on (the self-test gives its own): edited levels are read from it and saved there.</summary>
    public void UseProject(EckProject? project)
    {
        KeepWorkspace();
        _project = project;
        LoadTextureEdits();
        TakeProjectLock(project);
        RememberLevelStamp();
        _racesWindow?.Refresh();
        _talkWindow?.Refresh();
        _projectAbilities = null;
        _abilityWindow?.Refresh();
        _motionWindow?.Refresh();
        HeroOfProject();
        RulesChangeLevel();
        ApplySky();
        _powers?.ShowDomain(_powers.Domain);
        UpdateEditUi();
        TakeWorkspace();
    }

    /// <summary>
    /// The project to save into: the open one, else «Мои уровни» in Documents\ECK Projects (made on the first save and
    /// remembered as the last project).
    /// </summary>
    private EckProject EnsureProject()
    {
        if (_project != null)
            return _project;
        var root = Program.SelfTestDir != null ? Path.Combine(Program.SelfTestDir, "projects")
            : _settings.ProjectsFolder is { Length: > 0 } f ? f
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ECK Projects");
        var dir = Path.Combine(root, DefaultProjectName);
        // a folder of that name that is not a project is left alone
        for (int n = 2; Directory.Exists(dir) && !File.Exists(Path.Combine(dir, EckProject.FileName)) && Directory.EnumerateFileSystemEntries(dir).Any(); n++)
            dir = Path.Combine(root, $"{DefaultProjectName} {n}");
        _project = File.Exists(Path.Combine(dir, EckProject.FileName))
            ? EckProject.Load(dir)
            : EckProject.Create(dir, DefaultProjectName, _game?.Install);
        LoadTextureEdits();
        TakeProjectLock(_project);
        AdoptWorkspace();
        if (Program.SelfTestDir == null)
        {
            _settings.AddRecent(dir);
            SaveSettings();
        }
        return _project;
    }

    private async Task OpenProjectDialog()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Tongue.T("Папка проекта (с project.eck.json) или пустая папка для нового"),
            AllowMultiple = false,
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } dir)
            OpenProject(dir);
    }

    /// <summary>Opens the project of a folder, or makes a new one in it (an empty folder).</summary>
    public void OpenProject(string dir)
    {
        try
        {
            bool there = File.Exists(Path.Combine(dir, EckProject.FileName));
            var project = there
                ? EckProject.Load(dir)
                : EckProject.Create(dir, Path.GetFileName(dir.TrimEnd('\\', '/')), _game?.Install);
            void Open()
            {
                // (the windows of races, talks, abilities and events show the new project's too)
                UseProject(project);
                _settings.AddRecent(project.Directory);
                SaveSettings();
                if (there)
                    OpenFirst();
                else
                    _status.Text = $"Новый проект «{project.Name}». Открытый уровень сохраняется в него (Ctrl+S).";
            }
            // a project that was there opens as it was left: its level, its windows (0.9.58); a new one takes what is on the screen
            if (there)
                LeaveLevel($"открыть проект «{project.Name}»", Open);
            else
                Open();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _status.Text = "Проект не открыт: " + ex.Message;
            Log.Warn("project", _status.Text);
        }
    }

    private async void OpenProjectFolder()
    {
        if (_project != null && Directory.Exists(_project.Directory))
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_project.Directory));
        else
            _status.Text = "Проекта ещё нет: он появится при первом сохранении уровня (Ctrl+S) — в Документы\\ECK Projects\\" + DefaultProjectName + ".";
    }

    // ---------------------------------------------------------------- the document

    /// <summary>The scene is about to change: the level's document goes (its changes are not asked about here).</summary>
    private void ResetEditing()
    {
        _view.EndTool(false);
        SetBrush(false);
        SetGroundBrush(false);
        DropLive();
        if (_doc != null)
            _doc.Changed -= OnDocChanged;
        _doc = null;
        _wrappers.Clear();
        _syncEntries.Clear();
        _creatureMarkers.Clear();
        _placedParts.Clear();
        _fields = null;
        _fieldsFor = null;
        RulesChangeLevel();
        UpdateEditUi();
    }

    /// <summary>The level was read: its document takes the edits from now on.</summary>
    private void AttachDocument(LevelView.Level level)
    {
        _doc = level.Document;
        foreach (var o in level.Objects)
            _wrappers[o.Instance] = o;
        // the creatures of the document are those of the list, in the same order (both read the records one by one)
        if (_doc is { CreaturesEditable: true } d && d.Creatures.Count == level.Markers.Count)
        {
            for (int k = 0; k < d.Creatures.Count; k++)
            {
                level.Markers[k].Record = d.Creatures[k];
                _creatureMarkers[d.Creatures[k]] = level.Markers[k];
            }
        }
        if (_doc != null)
        {
            _doc.Names = NameOfRecord;
            _doc.Changed += OnDocChanged;
        }
        RememberLevelStamp();
        AfterAttach();
        RulesChangeLevel();
        ForgetAbsent();
        UpdateEditUi();
    }

    /// <summary>Leaves the open level (another scene opens, the editor closes): asks first when it has unsaved edits.</summary>
    private void LeaveLevel(string what, Action go)
    {
        _view.EndTool(false);
        // the self-test never waits for a question: what it changed is dropped
        if (_doc is not { Dirty: true } || Program.SelfTestDir != null)
        {
            go();
            return;
        }
        AskSave(what, go);
    }

    private async void AskSave(string what, Action go)
    {
        if (_doc is not { } doc)
            return;
        var w = new Window
        {
            Title = "Несохранённые правки",
            Width = 540,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        string? answer = null;
        Button Answer(string text, string a) => Ui.Button(text, () =>
        {
            answer = a;
            w.Close();
        });
        var save = Answer("Сохранить", "save");
        save.FontWeight = FontWeight.Bold;
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12,
                Ui.Text($"{(StartLevels.IsIsland(doc.Source) ? "На острове" : StartRoomLevel.IsProjectSource(doc.Source) ? "В стартовой комнате" : $"В уровне {LevelName(doc)}")} есть несохранённые правки ({doc.Edits}). Сохранить их в проект, прежде чем {what}?", 13),
                Ui.Text("Сохраняется в папку проекта (levels), файлы игры не меняются.", 12, Ui.Dim),
                Ui.Row(save, Answer("Не сохранять", "drop"), Answer("Отмена", "cancel"))),
        };
        await Ui.Quiet(w).ShowDialog(this);
        if (answer == "save")
        {
            if (SaveLevel())
                go();
        }
        else if (answer == "drop")
        {
            Log.Info("level", $"{doc.Source}: правки не сохранены по выбору пользователя ({doc.Edits})");
            DropAutosave(doc.Source);
            go();
        }
    }

    private static string LevelName(LevelDocument doc) =>
        StartRoomLevel.IsProjectSource(doc.Source) ? StartLevels.TitleOf(doc.Source) : Path.GetFileNameWithoutExtension(doc.Source.Entry);

    /// <summary>«Уровень exanima02» or «Стартовая комната» — the subject of the messages about saving.</summary>
    private static string LevelSubject(LevelDocument doc) =>
        StartLevels.IsIsland(doc.Source) ? "Остров" : StartRoomLevel.IsProjectSource(doc.Source) ? "Стартовая комната" : $"Уровень {LevelName(doc)}";

    /// <summary>What the edits and the list call a record: the game's name of a database object, the model of furniture.</summary>
    private string? NameOfRecord(object record) => record switch
    {
        RfcPlacement p => FurnitureTitle(p.Name.Text),
        RfcObjectInstance i when _wrappers.TryGetValue(i, out var o) => o.Label,
        RfcCreature c when _creatureMarkers.TryGetValue(c, out var m) => m.Title,
        RfcNode n => LightName(n),
        LevelStart => "Персонаж",
        _ => null,
    };

    /// <summary>The list's entry of a record (a placement is its own entry).</summary>
    private object? EntryOfRecord(object record) => record switch
    {
        RfcPlacement p => p,
        RfcObjectInstance i => _wrappers.GetValueOrDefault(i),
        RfcCreature c => _creatureMarkers.GetValueOrDefault(c),
        RfcNode n => n,
        LevelStart s when ReferenceEquals(s, _levelCharacter?.Start) => _levelCharacter,
        _ => null,
    };

    private static object? RecordOfEntry(object? entry) => entry switch
    {
        StartRoom.Marker { Start: { } start } => start,
        RfcPlacement p => p,
        LevelObject o => o.Instance,
        LevelView.CreatureMarker { Record: { } c } => c,
        RfcNode n => n,
        _ => null,
    };

    private object? EditableRecord(object? entry) =>
        _doc != null && RecordOfEntry(entry) is { } r && _doc.Contains(r) ? r : null;

    /// <summary>The menu, the title and the resource preview follow the document.</summary>
    private void UpdateEditUi()
    {
        var name = _doc != null ? LevelName(_doc) : null;
        Title = $"Exanima Creation Kit {KitInfo.Version}" + (name != null ? $" — {name}{(_doc!.Dirty ? " *" : "")}" : "") +
                (_project != null ? $" · проект «{_project.Name}»" : "");
        if (_undoItem != null)
        {
            _undoItem.Header = _doc?.UndoText is { } u ? $"Отменить: {u}" : "Отменить";
            _undoItem.IsEnabled = _doc?.CanUndo == true;
        }
        if (_redoItem != null)
        {
            _redoItem.Header = _doc?.RedoText is { } r ? $"Вернуть: {r}" : "Вернуть";
            _redoItem.IsEnabled = _doc?.CanRedo == true;
        }
        if (_saveItem != null)
            _saveItem.IsEnabled = _doc != null;
        if (_revertItem != null)
        {
            _revertItem.IsEnabled = _doc != null && _project?.FindLevel(_doc.Source) != null;
            _revertItem.Header = StartRoomOpen ? StartLevels.IsIsland(StartSource) ? "Вернуть остров как новый…" : "Вернуть стартовую комнату как новую…" : "Вернуть уровень как в игре…";
        }
        _preview.RefreshActions();
    }

    private void OnDocChanged(IReadOnlyList<LevelChange> changes)
    {
        if (_level == null || _doc == null)
            return;
        RefreshAiWindow();
        RefreshEventsWindow();
        bool listChanged = false;
        ForgetStrikes(changes);
        foreach (var c in changes)
        {
            if (c.Record is RfcGridChunk grid)
            {
                GridChanged(grid);
                continue;
            }
            if (c.Record is GroundChange or Ground)
            {
                GroundChanged(c.Record);
                continue;
            }
            switch (c.Kind)
            {
                case LevelChangeKind.Moved:
                    // a trigger's template changed: its frame, label and properties follow
                    if (c.Record is RfcObjectInstance changed && RefreshTrigger(changed))
                        listChanged = true;
                    ShowMatrix(c.Record);
                    if (c.Record is LevelStart start)
                        CharacterMoved(start);
                    break;
                case LevelChangeKind.Template when c.Record is LevelHero hero:
                    HeroChanged(hero);
                    break;
                case LevelChangeKind.Template:
                    // a thing's look, a trigger's volume or script, a chest's contents
                    if (c.Record is RfcObjectInstance thing)
                    {
                        if (RefreshTrigger(thing))
                            listChanged = true;
                        RefreshThing(thing);
                    }
                    ShowMatrix(c.Record);
                    break;
                case LevelChangeKind.Parts:
                    if (c.Record is RfcObjectInstance posed)
                        RebuildObject(posed);
                    ShowMatrix(c.Record);
                    break;
                case LevelChangeKind.Removed:
                    RemoveFromView(c.Record);
                    listChanged = true;
                    break;
                case LevelChangeKind.Added:
                    AddToView(c.Record);
                    listChanged = true;
                    break;
            }
            if ((_builder?.Pending ?? 0) > 0 && EntryOfRecord(c.Record) is { } entry)
                _syncEntries.Add(entry);
        }
        if (listChanged)
        {
            for (int k = 0; k < _level.Objects.Count; k++)
                _level.Objects[k].Index = k;
            FillLevelList(_level);
            MarkInList(_selectedEntry);
            ShowOpponentTick();
        }
        // (the foam of the water goes round what stands in it)
        if (changes.Any(c => c.Record is RfcPlacement) && _builder?.Ground is { PoolCount: > 0 } ground)
            ground.Pools();
        LiveFollows(changes);
        FollowRules();
        FollowTraders();
        _world.Touch();
        _view.Redraw();
        RefreshSelectionPanel();
        UpdateEditUi();
        RefreshWalk();
    }

    /// <summary>The models (and a torch's light) of a record go where its matrix says.</summary>
    private void ShowMatrix(object record)
    {
        if (record is RfcNode light)
        {
            SyncLight(light);
            return;
        }
        if (EntryOfRecord(record) is not { } entry)
            return;
        if (entry is LevelView.IBody body)
        {
            MoveBody(body);
            if (entry is LevelView.CreatureMarker creature)
            {
                SyncCreatureName(creature);
                SyncTie(creature);
            }
            _world.Touch();
            _view.Redraw();
            return;
        }
        var m = LevelDocument.MatrixOf(record);
        foreach (var item in _world.Items)
        {
            if (ReferenceEquals(item.Tag, entry))
                MoveItem(item, item.Local * m);
        }
        if (entry is LevelObject { Trigger: not null })
            DrawMarks();
        _world.Touch();
        _view.Redraw();
    }

    private void MoveItem(RenderItem item, Matrix4x4 to)
    {
        var from = item.World;
        if (from == to)
            return;
        item.World = to;
        var delta = LevelDocument.Delta(from, to);
        foreach (var light in _world.Lights)
        {
            if (!ReferenceEquals(light.Tag, item))
                continue;
            light.Position = Vector3.Transform(light.Position, delta);
            if (light.FlameAt is { } f)
                light.FlameAt = Vector3.Transform(f, delta);
        }
    }

    /// <summary>
    /// A body (a creature's, the player's character) follows its record: all its parts stand at one matrix, so each moves by
    /// the difference between the record's matrix it stands for and the record's matrix now.
    /// </summary>
    private void MoveBody(LevelView.IBody marker, List<RenderItem>? parts = null)
    {
        if (marker.Stands is not { } to)
            return;
        foreach (var item in parts ?? _world.Items)
        {
            if (!ReferenceEquals(item.Tag, marker))
                continue;
            var from = _placedParts.Contains(item) ? marker.Shown : marker.Built;
            // with its light, when it is a torch in the hand
            if (from != to)
                MoveItem(item, item.World * LevelDocument.Delta(from, to));
            _placedParts.Add(item);
        }
        marker.Shown = to;
    }

    private void RemoveItem(RenderItem item)
    {
        _world.Items.Remove(item);
        _world.Lights.RemoveAll(l => ReferenceEquals(l.Tag, item));
    }

    private void RemoveFromView(object record)
    {
        if (_level == null || EntryOfRecord(record) is not { } entry)
            return;
        if (record is RfcPlacement p)
            _level.Placements.Remove(p);
        else if (entry is LevelObject o)
            _level.Objects.Remove(o);
        else if (entry is LevelView.CreatureMarker m)
            _level.Markers.Remove(m);
        else if (record is RfcNode light)
            _world.Lights.RemoveAll(l => ReferenceEquals(l.Tag, light));
        foreach (var item in _world.Items.Where(i => ReferenceEquals(i.Tag, entry)).ToList())
            RemoveItem(item);
        if (ReferenceEquals(_selectedEntry, entry))
        {
            _selected = null;
            _selectedEntry = null;
        }
        if (entry is LevelObject { Trigger: not null } or RfcNode or LevelView.CreatureMarker)
            DrawMarks();
    }

    private void AddToView(object record)
    {
        if (_level == null || _doc == null || _builder == null)
            return;
        switch (record)
        {
            case RfcPlacement p:
                _level.Placements.Insert(Math.Clamp(_doc.IndexOf(p), 0, _level.Placements.Count), p);
                _builder.AddFurniture(p);
                _syncEntries.Add(p);
                break;
            case RfcObjectInstance i:
            {
                if (!_wrappers.TryGetValue(i, out var o) && _globals != null)
                    _wrappers[i] = o = LevelObjects.Describe(_doc.File, i, _globals);
                if (o == null)
                    return;
                _level.Objects.Insert(Math.Clamp(_doc.IndexOf(i), 0, _level.Objects.Count), o);
                _builder.LevelTemplates = _doc.File.ObjectDb?.Templates;
                if (_builder.AddLevelObject(o, o.Matrix, LevelView.LayerOf(o)))
                    _syncEntries.Add(o);
                else if (o.Trigger != null)
                {
                    DrawMarks();
                }
                break;
            }
            case RfcNode light:
                _builder.AddLevelLight(light, _doc.File.Nodes.ToList());
                DrawMarks();
                break;
            case RfcCreature c:
            {
                if (!_creatureMarkers.TryGetValue(c, out var marker))
                {
                    var info = new LevelCreatureRecord(_doc.IndexOf(c), c.Id, CreatureName(c.Id), c.Position, c.Yaw, c.State, c.Extra);
                    _creatureMarkers[c] = marker = new LevelView.CreatureMarker(info) { Record = c };
                }
                _level.Markers.Insert(Math.Clamp(_doc.IndexOf(c), 0, _level.Markers.Count), marker);
                // a new body stands where the record is now
                marker.Built = marker.Shown = c.Matrix;
                foreach (var part in _world.Items.Where(i => ReferenceEquals(i.Tag, marker)).ToList())
                    RemoveItem(part);
                marker.Look = LevelView.LookOf(_doc.CreatureBase, c.Id);
                marker.Worn = LevelView.WornBy(_doc.CreatureBase, c.Id);
                marker.Hands = LevelView.HandsOf(_doc.CreatureBase, c.Id);
                marker.LevelTemplates = _doc.File.ObjectDb?.Templates;
                LevelView.AddCreature(_builder, marker);
                _syncEntries.Add(marker);
                break;
            }
        }
    }

    /// <summary>The name of a creature template: another creature of the level with it, else the level's creature base.</summary>
    private string CreatureName(uint id)
    {
        if (_level?.Markers.FirstOrDefault(m => m.Creature.Id == id && m.Creature.Name.Length > 0) is { } same)
            return same.Creature.Name;
        return CreatureBase().FirstOrDefault(b => b.Id == (id & 0x0FFFFFFF)).Name ?? "";
    }

    /// <summary>The templates of the level's creature base (id, name of the character record).</summary>
    public List<(uint Id, string Name)> CreatureBase()
    {
        if (_doc == null || LevelCreatures.BaseChunk(_doc.File) is not { Length: > 8 } chunk)
            return [];
        return LevelCreatures.BaseNames(chunk.AsSpan(8)).ToList();
    }

    /// <summary>
    /// Templates a new creature can take: records of the current version 0xCDAC07 (as the start room's opponent, which
    /// stands and fights in the game); older ones (v5, v6) carry stale references and are left out.
    /// </summary>
    public List<(uint Id, string Name)> CreatureTemplates()
    {
        if (_doc == null || LevelCreatures.BaseChunk(_doc.File) is not { Length: > 8 } chunk)
            return [];
        return LevelCreatures.BaseNames(chunk.AsSpan(8))
            .Where(b => b.Name.Length > 0 && StartRoomLevel.FindCreatureTemplate(chunk.AsSpan(8), b.Name) == b.Id)
            .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>A new creature of template <paramref name="id"/> at <paramref name="at"/> (null: the middle of the view), facing the camera; chosen.</summary>
    public RfcCreature? AddCreature(uint id, string name, Vector3? where = null)
    {
        var at = where ?? DropPoint();
        if (_doc is not { CreaturesEditable: true } doc)
        {
            _status.Text = NotEditableText(null);
            return null;
        }
        var toCamera = _view.Camera.Eye - at;
        // yaw like the game's records [assumption: 0 faces +Z], as the start room's opponent
        float yaw = MathF.Atan2(toCamera.X, toCamera.Z);
        _view.EndTool(false);
        var c = doc.AddCreature(id, at, yaw, name);
        SelectRecord(c);
        _status.Text = $"Добавлено существо «{name}». G — двигать, R — повернуть, Ctrl + Z — отменить, Ctrl + S — сохранить уровень.";
        return c;
    }

    /// <summary>Who a template is, for the list: the race, whether it rots, what is in its hands and how many things it wears.</summary>
    private string CreatureSummary(uint id)
    {
        if (_game is not { } game || _doc is not { } doc || _globals is not { } globals || doc.CreatureBase?.Record(id) is not { } record || !CharacterRecord.IsValid(record))
            return "";
        var said = new List<string>();
        if (CharacterLook.Read(record) is { } look)
        {
            var race = RaceTable.Load(game).GetValueOrDefault(look.RaceId);
            said.Add(RaceStats.TitleOf(look.RaceId, race?.Name ?? $"раса {look.RaceId}").Split(" (")[0].ToLowerInvariant() + (look.RaceId == 1 && look.Female ? ", женщина" : "") + (race?.CanDecompose == true && look.F90 > 0.05f ? ", гниёт" : ""));
        }
        var held = new[] { CharacterRecord.Hand(record, 0), CharacterRecord.Hand(record, 1) }.Where(r => r != 0).Select(r => LevelObjects.DescribeRef(r, doc.File, globals)).Select(t => t.Title ?? t.Name).ToList();
        if (held.Count > 0)
            said.Add("в руках " + string.Join(" и ", held));
        if (CharacterRecord.WornCount(record) is > 0 and var worn)
            said.Add($"надето {worn}");
        return string.Join(", ", said);
    }

    private async Task AddCreatureDialog()
    {
        if (_doc == null || _level == null)
        {
            _status.Text = NotEditableText(null);
            return;
        }
        if (!_doc.CreaturesEditable)
        {
            _status.Text = "В этом уровне нет базы существ, которую комплект умеет записать: существ сюда не добавить.";
            return;
        }
        var templates = CreatureTemplates();
        if (templates.Count == 0)
        {
            _status.Text = "В базе существ уровня нет записей, которые комплект умеет ставить.";
            return;
        }
        var inLevel = _doc.Creatures.GroupBy(c => c.Template).ToDictionary(g => g.Key, g => g.Count());
        var list = new ListBox
        {
            Height = 360,
            ItemsSource = templates.Select(t => $"{t.Name}   ·   {CreatureSummary(t.Id)}" + (inLevel.GetValueOrDefault(t.Id) is > 0 and var n ? $"   ·   в уровне {n}" : "")).ToList(),
            SelectedIndex = 0,
        };
        var w = new Window
        {
            Title = "Добавить существо",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        int chosen = -1;
        void Take()
        {
            chosen = list.SelectedIndex;
            w.Close();
        }
        list.DoubleTapped += (_, _) => Take();
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(10,
                Ui.Text("Шаблоны базы существ этого уровня (их одежда и оружие — из него же). " +
                        "Новое существо встанет в центре вида, лицом к камере.", 12, Ui.Dim),
                list,
                Ui.Row(Ui.Button("Поставить", Take), Ui.Button("Отмена", () => w.Close()))),
        };
        await Ui.Quiet(w).ShowDialog(this);
        if (chosen < 0 || chosen >= templates.Count)
            return;
        var (id, name) = templates[chosen];
        AddCreature(id, name);
    }

    /// <summary>
    /// Models that arrive after their record changed (the level still loads, an object was just added): they take the
    /// record's place, the removed ones go, the chosen one gets selected.
    /// </summary>
    private void SyncPending()
    {
        if (_doc == null || _syncEntries.Count == 0)
            return;
        bool changed = false;
        foreach (var item in _world.Items.ToList())
        {
            if (item.Tag is not { } tag || !_syncEntries.Contains(tag) || RecordOfEntry(tag) is not { } record)
                continue;
            if (!_doc.Contains(record))
            {
                RemoveItem(item);
                changed = true;
                continue;
            }
            if (tag is LevelView.IBody body)
            {
                // the parts of a body that arrived stand where it was built: they follow the record
                if (!_placedParts.Contains(item))
                {
                    MoveBody(body);
                    changed = true;
                }
                if (ReferenceEquals(_selectedEntry, tag))
                    item.Tint = item.Tint with { W = 1 };
                continue;
            }
            var m = item.Local * LevelDocument.MatrixOf(record);
            if (item.World != m)
            {
                MoveItem(item, m);
                changed = true;
            }
            if (_selected == null && ReferenceEquals(_selectedEntry, tag) && _view.Tool == null)
                Select(item);
            else if (ReferenceEquals(_selectedEntry, tag))
                item.Tint = item.Tint with { W = 1 };
        }
        if ((_builder?.Pending ?? 0) == 0)
            _syncEntries.Clear();
        if (changed)
            _world.Touch();
    }

    private void SelectRecord(object record)
    {
        if (EntryOfRecord(record) is { } entry)
            SelectEntry(entry, fromList: false);
    }

    // ---------------------------------------------------------------- commands

    private string NotEditableText(object? entry) => entry switch
    {
        _ when _level == null => "Сцена ещё читается — подождите секунду.",
        _ when _level.Facility != null => "Тестовый уровень собирается программой — его не правят, а пересобирают (F5 запускает его в игре).",
        _ when _doc == null => "Этот уровень открыт только для просмотра (его устройство комплект не умеет записать).",
        LevelView.CreatureMarker => "Существа этого уровня не правятся: его блок существ комплект не разобрал до байта.",
        LevelView.GridEntry => "Стены и пол правятся кистью: клавиша B («Правка → Кисть: стены и пол»).",
        RfcNode => "Этот свет делит данные с другим узлом уровня (ссылка) — он не правится.",
        StartRoom.Marker m when ReferenceEquals(m, StartRoom.StartTorch) =>
            "Этот факел кладёт рядом с персонажем сама игра в начале новой игры: он идёт за персонажем, отдельно его не сдвинуть.",
        StartRoom.Marker => "Этот уровень открыт только для просмотра — персонажа в нём не передвинуть.",
        RenderItem or null => "Выберите объект уровня: обстановку, дверь, сундук, предмет, механизм или триггер.",
        _ => "Этот объект не правится.",
    };

    private bool CanEditSelection()
    {
        if (SelectedRecord != null)
            return true;
        _status.Text = _doc == null ? NotEditableText(null)
            : _selectedEntry == null ? "Сначала выберите объект уровня: щелчок в 3D-виде или строка в списке слева."
            : NotEditableText(_selectedEntry);
        return false;
    }

    /// <summary>Moving the chosen object with the pointer (G). <paramref name="from"/> — where the pointer starts; null — where it is now.</summary>
    public MoveTool? StartMove(Point? from = null)
    {
        if (!CanEditSelection())
            return null;
        if (ManySelected)
        {
            var group = CreateGroupMove(from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false);
            _view.StartTool(group);
            return group;
        }
        var tool = CreateMove(SelectedRecord!, from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false);
        _view.StartTool(tool);
        return tool;
    }

    /// <summary>Turning the chosen object about the vertical with the pointer (R).</summary>
    public RotateTool? StartRotate(Point? from = null)
    {
        if (!CanEditSelection())
            return null;
        if (ManySelected)
        {
            var group = CreateGroupRotate(from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false);
            _view.StartTool(group);
            return group;
        }
        if (SelectedRecord is RfcNode)
        {
            _status.Text = "Свет светит одинаково, как его ни поверни, — поворачивать нечего (свет «вниз» всегда светит вниз).";
            return null;
        }
        var tool = CreateRotate(SelectedRecord!, from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false);
        _view.StartTool(tool);
        return tool;
    }

    private RotateTool CreateRotate(object record, Point? from, bool drag, Vector3? axis = null)
    {
        var saved = SavedMatrix(record);
        var about = axis ?? Vector3.UnitY;
        return new RotateTool(LevelDocument.MatrixOf(record), from, m => PreviewMatrix(record, m),
            m => Finish(record, saved, m, about == Vector3.UnitY ? "Повернуть" : "Наклонить"))
        {
            ConfirmOnRelease = drag,
            TurnAxis = about,
        };
    }

    /// <summary>Making the chosen object bigger or smaller with the pointer (S): placements and objects of the level.</summary>
    public ScaleTool? StartScale(Point? from = null)
    {
        if (!CanEditSelection())
            return null;
        if (ManySelected)
        {
            if (CreateGroupScale(from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false) is not { } group)
                return null;
            _view.StartTool(group);
            return group;
        }
        if (!LevelDocument.CanScale(SelectedRecord!))
        {
            _status.Text = SelectedRecord is RfcNode
                ? "У света нет масштаба: докуда он светит — поле «Дальность, м» в свойствах."
                : "У существа нет масштаба: игра хранит только его место и поворот.";
            return null;
        }
        var tool = CreateScaleTool(SelectedRecord!, from ?? (_view.IsPointerOver ? _view.PointerAt : null), drag: false);
        _view.StartTool(tool);
        return tool;
    }

    private ScaleTool CreateScaleTool(object record, Point? from, bool drag)
    {
        var saved = SavedMatrix(record);
        return new ScaleTool(LevelDocument.MatrixOf(record), from, m => PreviewMatrix(record, m), m => Finish(record, saved, m, "Масштаб"))
        {
            ConfirmOnRelease = drag,
        };
    }

    private MoveTool CreateMove(object record, Point? from, bool drag, char axis = '\0')
    {
        var saved = SavedMatrix(record);
        return new MoveTool(LevelDocument.MatrixOf(record), from, m => PreviewMatrix(record, m), m => Finish(record, saved, m, "Передвинуть"))
        {
            ConfirmOnRelease = drag,
            Step = _settings.SnapStep > 0 ? _settings.SnapStep : 10,
            ToGrid = _settings.SnapToGrid,
            Axis = axis,
            AlongLine = axis != '\0',
            Ground = GroundUnder,
        };
    }

    /// <summary>A left press on a handle of the transform gizmo: its tool, run until the button is let go.</summary>
    private ViewTool? HandleTool(Point at)
    {
        if (_view.Tool != null || SelectedRecord is not { } record || _doc?.Contains(record) != true)
            return null;
        var handle = _transform.HandleAt(at);
        if (ManySelected)
        {
            if (GroupHandleTool(handle, at) is not { } groupTool)
                return null;
            _transform.Active = handle;
            return groupTool;
        }
        ViewTool? tool = handle switch
        {
            GizmoHandle.MoveX => CreateMove(record, at, drag: true, axis: 'X'),
            GizmoHandle.MoveY => CreateMove(record, at, drag: true, axis: 'Y'),
            GizmoHandle.MoveZ => CreateMove(record, at, drag: true, axis: 'Z'),
            GizmoHandle.MoveFree => CreateMove(record, at, drag: true),
            GizmoHandle.TurnY when record is not RfcNode => CreateRotate(record, at, drag: true),
            GizmoHandle.TurnX when CanTilt(record) => CreateRotate(record, at, drag: true, Vector3.UnitX),
            GizmoHandle.TurnZ when CanTilt(record) => CreateRotate(record, at, drag: true, Vector3.UnitZ),
            GizmoHandle.Scale when LevelDocument.CanScale(record) => CreateScaleTool(record, at, drag: true),
            _ => null,
        };
        if (tool != null)
            _transform.Active = handle;
        return tool;
    }

    /// <summary>A drag with the left button on an object of the level: it gets chosen and goes with the pointer.</summary>
    private ViewTool? DragTool(Point at)
    {
        if (_doc == null)
            return null;
        // a light's mark under the pointer goes before the models behind it
        if (LightAt(at) is { } light && EditableRecord(light) is { } lit)
        {
            if (ManySelected && SelectionEntries.Contains(light))
                return CreateGroupMove(at, drag: true);
            if (!ReferenceEquals(_selectedEntry, light))
                SelectEntry(light, fromList: false);
            return CreateMove(lit, at, drag: true);
        }
        if (PhysicsOn && !ManySelected)
            return GrabUnder(at);
        // from the floor, a wall or the void: a frame that chooses what is inside (MainWindow.Multi.cs)
        if (MeantAt(at) is not { } hit)
            return BoxTool(at);
        var entry = EntryOf(hit.Item);
        if (EditableRecord(entry) is not { } record)
            return BoxTool(at);
        // one of many chosen: they all go
        if (ManySelected && entry != null && SelectionEntries.Contains(entry))
            return CreateGroupMove(at, drag: true);
        if (!ReferenceEquals(_selectedEntry, entry))
            Select(hit.Item);
        return CreateMove(record, at, drag: true);
    }

    private const double NearPixels = 9;

    /// <summary>
    /// What a point of the view means: what is under it; when that does not fit (the floor, a wall, nothing) — the nearest thing a few pixels aside that
    /// does: a hammer and a key are thin, the pointer goes past them. <paramref name="fits"/> null — whatever of the level is small on the screen.
    /// </summary>
    public (RenderItem Item, float Distance, Vector3 Point)? MeantAt(Point p, Func<RenderItem, bool>? fits = null)
    {
        var hit = _view.PickAt(p);
        if (hit is { } h && (fits?.Invoke(h.Item) ?? EditableRecord(EntryOf(h.Item)) != null))
            return hit;
        bool Small(RenderItem i, Rect box) => Math.Min(box.Width, box.Height) < 40 && EditableRecord(EntryOf(i)) is not (null or RfcNode);
        var near = _world.Items.Where(i => i.Visible && _world.LayerVisible(i.Layer) && OnScreen(i) is { } box && box.Inflate(NearPixels).Contains(p) && (fits?.Invoke(i) ?? Small(i, box))).ToHashSet();
        if (near.Count == 0)
            return hit;
        for (double far = 3; far <= NearPixels; far += 3)
            for (int k = 0; k < 12; k++)
            {
                var q = new Point(p.X + far * Math.Cos(k * Math.PI / 6), p.Y + far * Math.Sin(k * Math.PI / 6));
                var (from, way) = _view.RayAt(q);
                if (_world.Pick(from, way, near.Contains) is { } found && _view.PickAt(q)?.Item == found.Item)
                    return found;
            }
        return hit;
    }

    /// <summary>The frame of a model on the screen; null — a part of it is behind the camera.</summary>
    private Rect? OnScreen(RenderItem item)
    {
        var (min, max) = item.WorldBounds;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        for (int c = 0; c < 8; c++)
        {
            if (_view.ToScreen(new Vector3((c & 1) == 0 ? min.X : max.X, (c & 2) == 0 ? min.Y : max.Y, (c & 4) == 0 ? min.Z : max.Z)) is not { } at)
                return null;
            (left, right, top, bottom) = (Math.Min(left, at.X), Math.Max(right, at.X), Math.Min(top, at.Y), Math.Max(bottom, at.Y));
        }
        return new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>What a tool restores when it ends: the record's matrix floats (a creature: x, y, z, yaw — its own bytes).</summary>
    private static float[] SavedMatrix(object record) => (float[])(record switch
    {
        RfcPlacement p => p.Matrix,
        RfcObjectInstance i => i.Matrix,
        RfcCreature c => new[] { c.Position.X, c.Position.Y, c.Position.Z, c.Yaw },
        LevelStart s => new[] { s.Feet.X, s.Feet.Y, s.Feet.Z, s.Yaw },
        RfcNode n => n.Matrix,
        _ => throw new ArgumentException($"Не запись уровня: {record}"),
    }).Clone();

    /// <summary>The matrix of what <see cref="SavedMatrix"/> kept.</summary>
    private static Matrix4x4 SavedToMatrix(float[] saved) => saved.Length == 4
        ? Matrix4x4.CreateRotationY(saved[3]) * Matrix4x4.CreateTranslation(saved[0], saved[1], saved[2])
        : RfcMatrix.ToMatrix(saved);

    private static void PutMatrix(object record, float[] matrix)
    {
        switch (record)
        {
            case RfcCreature c when matrix.Length == 4:
                c.Position = new Vector3(matrix[0], matrix[1], matrix[2]);
                c.Yaw = matrix[3];
                break;
            case RfcCreature c:
                // a tool's preview: the place only, the bones of a lying body go with the final move (LevelDocument.Move)
                c.SetPlace(RfcMatrix.ToMatrix(matrix));
                break;
            case LevelStart s when matrix.Length == 4:
                s.Put(new StandPlace(new Vector3(matrix[0], matrix[1], matrix[2]), matrix[3]));
                break;
            case LevelStart s:
                s.SetPlace(RfcMatrix.ToMatrix(matrix));
                break;
            case RfcPlacement p:
                p.Matrix = (float[])matrix.Clone();
                break;
            case RfcObjectInstance i:
                i.Matrix = (float[])matrix.Clone();
                break;
            case RfcNode n:
                n.Matrix = (float[])matrix.Clone();
                break;
        }
    }

    /// <summary>The record shows at a matrix while a tool runs (the document gets the final one as one edit).</summary>
    private void PreviewMatrix(object record, Matrix4x4 m)
    {
        PutMatrix(record, RfcMatrix.FromMatrix(m));
        ShowMatrix(record);
        UpdateFields();
    }

    private void Finish(object record, float[] saved, Matrix4x4? to, string verb)
    {
        // back to exactly what it was: the edit keeps the true "before" (its part poses move by the difference)
        PutMatrix(record, saved);
        if (to is { } m && _doc != null && _doc.Contains(record) && m != LevelDocument.MatrixOf(record))
        {
            _doc.Move(record, m, $"{verb} «{NameOfRecord(record)}»");
            var d = m.Translation - SavedToMatrix(saved).Translation;
            _status.Text = $"{verb}: «{NameOfRecord(record)}»" +
                           (verb == "Передвинуть" ? $" на x {d.X:0}, y {d.Y:0}, z {d.Z:0} см"
                               : verb == "Масштаб" ? $" — {ScaleText(m)} (было {ScaleText(SavedToMatrix(saved))})"
                               : $" на {RotateTool.YawDegrees(m) - RotateTool.YawDegrees(SavedToMatrix(saved)):0}°") +
                           ". Ctrl + Z — отменить, Ctrl + S — сохранить уровень.";
        }
        else
        {
            ShowMatrix(record);
            UpdateFields();
        }
    }

    private void OnToolChanged()
    {
        if (_view.Tool == null)
            _transform.Active = GizmoHandle.None;
        if (_view.Tool is { } tool)
        {
            tool.Updated += () =>
            {
                if (_toolText != null && _view.Tool == tool)
                    _toolText.Text = tool.Text;
            };
            if (_toolText != null)
                _toolText.Text = tool.Text;
            if (_toolOverlay != null)
                _toolOverlay.IsVisible = true;
        }
        else
        {
            ShowToolText();
        }
    }

    /// <summary>With no tool running: what the mode does that is on, else nothing.</summary>
    private void ShowToolText()
    {
        if (_toolOverlay == null || _toolText == null || _view.Tool != null)
            return;
        _toolOverlay.IsVisible = PhysicsOn;
        if (PhysicsOn)
            _toolText.Text = LiveText;
    }

    public void DeleteSelected()
    {
        if (!CanEditSelection())
            return;
        if (ManySelected)
        {
            DeleteGroup();
            return;
        }
        var record = SelectedRecord!;
        var name = NameOfRecord(record);
        _view.EndTool(false);
        try
        {
            _doc!.Remove(record);
        }
        catch (InvalidOperationException ex)
        {
            _status.Text = ex.Message;
            return;
        }
        Select(null);
        _status.Text = $"Удалено: «{name}». Ctrl + Z — вернуть.";
    }

    /// <summary>A copy of the chosen object in its place (Shift+D), chosen and moving with the pointer.</summary>
    public object? DuplicateSelected(bool move = true)
    {
        if (!CanEditSelection())
            return null;
        if (ManySelected)
            return DuplicateGroup(move);
        var record = SelectedRecord!;
        if (record is LevelStart || TorchRefusal(ModelOf(record)) != null)
        {
            _status.Text = record is LevelStart ? "Персонаж игрока один — копии у него нет. Другие существа — в «Библиотеке» слева." : TorchRefusal(ModelOf(record));
            return null;
        }
        _view.EndTool(false);
        var copy = _doc!.Duplicate(record, LevelDocument.MatrixOf(record));
        GroupCopies([(record, copy)]);
        SelectRecord(copy);
        _status.Text = $"Копия «{NameOfRecord(copy)}» — на месте оригинала; ведите мышью, левая кнопка — поставить.";
        if (move)
        {
            var tool = CreateMove(copy, _view.IsPointerOver ? _view.PointerAt : null, drag: false);
            _view.StartTool(tool);
        }
        return copy;
    }

    private string? ModelOf(object record) => record switch
    {
        RfcPlacement p => p.Name.Text,
        RfcObjectInstance i => _wrappers.GetValueOrDefault(i)?.Model,
        _ => null,
    };

    /// <summary>
    /// The game's rule for exanima01: the torch the game lays by the player at the start must be the level's first
    /// object of model TorchA02 (docs/RESEARCH.md §4.11) — the level gets none of its own. The start room may have them:
    /// it is only played in the kit's test copy, whose exe lays no torch there (StartPoint.TestLevel, 0.9.50).
    /// </summary>
    private string? TorchRefusal(string? model) =>
        _doc != null && LevelView.SamePath(_doc.Source, StoryStart.Level) &&
        string.Equals(model, StartRoom.StartTorchModel.Entry, StringComparison.OrdinalIgnoreCase)
            ? "В exanima01 нельзя ставить объекты с моделью TorchA02: факел, который игра кладёт рядом с персонажем в начале, " +
              "должен быть первым таким объектом уровня, иначе «Unknown application error» и противники стоят на месте. Возьмите другой светильник."
            : null;

    public void UndoEdit()
    {
        // what still falls is put down first: that is what is taken back
        if (_view.Tool == null)
            LiveFlush();
        if (_view.Tool != null || _view.Brush is { Stroking: true } || _doc is not { CanUndo: true } doc)
            return;
        var text = doc.UndoText;
        doc.Undo();
        _status.Text = $"Отменено: {text}. Ctrl + Shift + Z — вернуть.";
    }

    public void RedoEdit()
    {
        if (_view.Tool != null || _view.Brush is { Stroking: true } || _doc is not { CanRedo: true } doc)
            return;
        var text = doc.RedoText;
        doc.Redo();
        _status.Text = $"Возвращено: {text}.";
    }

    /// <summary>Keeps the open level in the project (levels/, the previous version in backups/); the game is not touched.</summary>
    public bool SaveLevel()
    {
        if (_doc is not { } doc)
        {
            _status.Text = "Сохранять нечего: эта сцена не правится (правятся стартовая комната и уровни игры).";
            return false;
        }
        _view.EndTool(true);
        LiveFlush();
        try
        {
            var project = EnsureProject();
            KeepCharacter();
            if (!doc.Dirty && (project.FindLevel(doc.Source) != null || doc.Start is { Moved: true }))
            {
                _status.Text = project.FindLevel(doc.Source) != null ? $"Новых правок нет: {LevelSubject(doc)} — уже в проекте «{project.Name}»."
                    : $"Место персонажа — в проекте «{project.Name}»; сам уровень не менялся.";
                return true;
            }
            if (LevelChangedElsewhere(doc, project))
                return false;
            var entry = project.SaveLevel(doc.Source, doc.Write(), doc.Edits);
            LevelGrounds.Keep(project, entry, doc.GroundChanges());
            doc.MarkSaved();
            RememberLevelStamp();
            // the groups name their objects by the numbers of the file just written
            SaveGroups(doc);
            DropAutosave(doc.Source);
            UpdateEditUi();
            _status.Text = $"{LevelSubject(doc)} — сохранено в проект «{project.Name}»: {project.LevelPath(entry)}. " +
                           "Игра не изменена; F5 — проверить в тестовой копии.";
            Log.Info("level", $"{doc.Source} сохранён в проект: {project.LevelPath(entry)}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Log.Error("level", "Уровень не сохранён", ex);
            _status.Text = "Уровень не сохранён: " + ex.Message;
            return false;
        }
    }

    /// <summary>What <see cref="EditedLevels"/> calls the open level's state that is not saved yet.</summary>
    public const string UnsavedSource = "редактор (не сохранено)";

    /// <summary>
    /// The edited levels F5 puts into the test copy: the project's (levels/) and the open level as it is now when it
    /// has unsaved edits (in place of its saved version). The start room is not among them (<see cref="RoomEdits"/>).
    /// </summary>
    public List<BuiltLevel> EditedLevels()
    {
        var list = new List<BuiltLevel>();
        if (_project != null)
            LevelPlaytest.AddProjectLevels(_project, list);
        if (_doc is { Dirty: true } doc && !StartRoomLevel.IsProjectSource(doc.Source))
        {
            list.RemoveAll(b => LevelView.SamePath(b.Target, doc.Source));
            list.Add(LevelPlaytest.FromFile(UnsavedSource, doc.Source, doc.Write()) with { Ground = doc.GroundChanges() });
        }
        return list;
    }

    /// <summary>
    /// The start room's edits F5 takes: (unsaved bytes of the open room or null, whether the room differs from the
    /// kit's — saved in the project or edited now).
    /// </summary>
    public (byte[]? Unsaved, bool Edited) RoomEdits()
    {
        var unsaved = StartRoomOpen && _doc is { Dirty: true } doc ? doc.Write() : null;
        // (an island nobody has touched yet is the kit's, though it lies in the project)
        return (unsaved, unsaved != null || _project?.FindLevel(StartSource) is { } kept && (kept.Edits > 0 || !StartLevels.IsIsland(StartSource)));
    }

    /// <summary>Drops the project's version of the open level (kept in backups/) and opens it as the game has it.</summary>
    private async void RevertLevel()
    {
        if (_doc is not { } doc || _project is not { } project || project.FindLevel(doc.Source) == null)
        {
            _status.Text = "У открытого уровня нет сохранённой правки в проекте.";
            return;
        }
        bool room = StartRoomLevel.IsProjectSource(doc.Source), island = StartLevels.IsIsland(doc.Source);
        var w = new Window
        {
            Title = island ? "Вернуть остров как новый" : room ? "Вернуть стартовую комнату как новую" : "Вернуть уровень как в игре",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        bool yes = false;
        var ok = Ui.Button(room ? "Вернуть как новую" : "Вернуть как в игре", () =>
        {
            yes = true;
            w.Close();
        });
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12,
                Ui.Text(island ? $"Убрать вашу правку острова из проекта «{project.Name}»? Остров откроется таким, каким его собирает комплект." : room ? $"Убрать вашу правку стартовой комнаты из проекта «{project.Name}»? Комната откроется такой, какой её собирает комплект."
                    : $"Убрать вашу правку {LevelName(doc)} из проекта «{project.Name}»? Уровень откроется таким, как в игре.", 13),
                Ui.Text("Файл правки не пропадёт: он уходит в папку backups проекта.", 12, Ui.Dim),
                Ui.Row(ok, Ui.Button("Отмена", () => w.Close()))),
        };
        await Ui.Quiet(w).ShowDialog(this);
        if (!yes)
            return;
        var path = doc.Source;
        try
        {
            project.RemoveLevel(path);
            if (island && _game is { } game && _globals is { } globals)
                Core.Levels.Island.IslandStore.Lay(game, globals, project, anew: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "Правка не убрана: " + ex.Message;
            return;
        }
        ResetEditing();
        if (island)
            OpenIsland();
        else if (room)
            NewStartRoom();
        else
            OpenLevelNow(path);
    }

    // ---------------------------------------------------------------- adding from the resource browser

    /// <summary>Why a resource cannot go into the open level; null — it can.</summary>
    public string? CanAddToLevel(AssetPath path, AssetKind kind, bool isLevel)
    {
        if (_doc == null)
            return "Добавлять некуда: эта сцена не правится (правятся стартовая комната и уровни игры).";
        if (kind != AssetKind.Model || isLevel || path.Inner != null)
            return "В уровень ставятся модели.";
        if (IsFurniture(path))
            return Name16.IsValid(path.Entry, out var problem) ? null : problem;
        if (string.Equals(path.Package, LevelObjects.Library, StringComparison.OrdinalIgnoreCase))
            return null;
        return "В уровень ставятся модели из Objlib.rpk (обстановка) и Objects.rpk (предметы, двери, сундуки).";
    }

    /// <summary>A model a level places by name: of the game's library or the project's own.</summary>
    private static bool IsFurniture(AssetPath path) =>
        string.Equals(path.Package, LevelScene.Library, StringComparison.OrdinalIgnoreCase) || string.Equals(path.Package, GameData.OwnModels, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Puts a model of the resource browser into the open level at <paramref name="at"/> (null — the surface in the
    /// middle of the view), standing on it with its lowest point: an Objlib.rpk model as furniture; an Objects.rpk
    /// model as an object of the database — a copy of the level's own object with that model when it has one (its
    /// settings and turn come along), else the first template of objdb.rdb with that model (long things — swords,
    /// bars — lie on their flat side, as the game's physics would leave them). The model is read first (at once when
    /// it is loaded already); the new object is then chosen. Returns why it cannot be put; null — it is being put.
    /// </summary>
    /// <param name="wall">Dropped on a wall: which way it looks; what is dropped has its back to it (<see cref="WallMount"/>).</param>
    public string? AddToLevel(AssetPath model, Vector3? at = null, Vector3? wall = null)
    {
        if (CanAddToLevel(model, AssetKind.Model, false) is { } why)
            return Refuse(why);
        var doc = _doc!;
        var place = at ?? DropPoint();
        string name = model.Entry;
        bool furniture = IsFurniture(model), own = GameData.IsOwn(model.Package);
        LevelObject? like = null;
        (uint Id, string Name) template = (0, "");
        bool lieDown = false;
        if (!furniture)
        {
            if (TorchRefusal(name) is { } torch)
                return Refuse(torch);
            like = _level?.Objects.FirstOrDefault(o => o.Trigger == null && string.Equals(o.Model, name, StringComparison.OrdinalIgnoreCase)
                                                      && doc.Contains(o.Instance));
            if (like == null)
            {
                if (_globals == null)
                    return Refuse("База объектов игры ещё не прочитана.");
                var templates = LevelObjects.TemplatesWithModel(_globals, name);
                if (templates.Count == 0)
                    return Refuse($"У модели «{name}» нет шаблона в базе игры (objdb.rdb): объектом уровня её не поставить.");
                template = templates[0];
                // things to pick up lie down; doors, chests and mechanisms stand as made
                var kind = LevelObjects.Describe(doc.File, new RfcObjectInstance { Ref = template.Id }, _globals).Category;
                lieDown = kind is LevelObjectKind.Item or LevelObjectKind.Weapon or LevelObjectKind.Apparel or LevelObjectKind.Shield;
            }
        }
        _status.Text = $"Добавляю «{name}»…";
        _library.Request(model, (cpu, error) =>
        {
            // another level opened meanwhile: nothing to add to
            if (_doc != doc)
                return;
            if (cpu == null)
            {
                Refuse($"Модель «{name}» не читается ({error}) — в уровень её не поставить.");
                return;
            }
            var turn = like?.Matrix ?? Matrix4x4.Identity;
            if (lieDown && LongAndUpright(cpu))
                turn = Matrix4x4.CreateRotationX(MathF.PI / 2);
            // a door goes into the doorway it is put by, else where the pointer says
            var doorway = furniture ? null : FreeDoorway(DoorModel(model), place, DoorwayNear);
            var plate = furniture ? null : PlateCell(name, place);
            var m = doorway?.Door ?? (plate is { } cell ? FloorPlates.Place(doc.Grid!, cell) : wall is { } w ? ByWall(cpu.BoundsMin, cpu.BoundsMax, place, w)
                : Resting(cpu, turn, place));
            object record;
            string how;
            if (plate is { } hole)
            {
                RfcObjectInstance made = null!;
                doc.Batch($"Добавить «{name}»", () =>
                {
                    doc.SetGrid(FloorPlates.WithTile(doc.Grid!, hole), "Плитка с выемкой");
                    made = like != null ? (RfcObjectInstance)doc.Duplicate(like.Instance, m) : doc.AddInstance(template.Id, m, template.Name);
                });
                record = made;
                how = "нажимная плита, под неё — плитка пола с выемкой, как в игре";
            }
            else if (furniture)
            {
                record = doc.AddPlacement(name, m);
                how = own ? "своя модель; размеры и материалы — в свойствах справа" : "обстановка уровня";
            }
            else if (like != null)
            {
                record = doc.Duplicate(like.Instance, m);
                how = $"копия объекта уровня «{like.Label}» (с его настройками)";
            }
            else
            {
                record = doc.AddInstance(template.Id, m, template.Name, StartPoses(template.Id, name, m));
                how = $"объект шаблона «{template.Name}» (№{template.Id}) базы игры";
            }
            SelectRecord(record);
            var p = m.Translation;
            _status.Text = $"Добавлено: «{NameOfRecord(record) ?? name}» — {how}, {(doorway != null ? "в ближайшем проёме" : $"в точке ({p.X:0}, {p.Y:0}, {p.Z:0})")}. " +
                           "G — двигать, R — повернуть, Ctrl + Z — отменить.";
            Log.Info("level", $"{doc.Source}: добавлен {model} — {how} в ({p.X:0}, {p.Y:0}, {p.Z:0})");
        });
        return null;

        string Refuse(string text)
        {
            _status.Text = text;
            return text;
        }
    }

    /// <summary>A model taller than it is wide (a sword, a bar) — on the floor it lies on its side.</summary>
    private static bool LongAndUpright(CpuModel model) => LongAndUpright(model.BoundsMin, model.BoundsMax);

    private static bool LongAndUpright(Vector3 min, Vector3 max)
    {
        var s = max - min;
        return s.Y > 40f && s.Y > 1.5f * MathF.Max(s.X, s.Z);
    }

    /// <summary>The matrix that stands a model, turned as <paramref name="turn"/>, on a point: its footprint centred there, its lowest point 1 cm above.</summary>
    public static Matrix4x4 Resting(CpuModel model, Matrix4x4 turn, Vector3 at) => Resting(model.BoundsMin, model.BoundsMax, turn, at);

    /// <summary>The same for a box of the thing's own space (a weapon of several parts).</summary>
    public static Matrix4x4 Resting(Vector3 boundsMin, Vector3 boundsMax, Matrix4x4 turn, Vector3 at)
    {
        turn.Translation = Vector3.Zero;
        var (min, max) = RenderItem.Transform(boundsMin, boundsMax, turn);
        turn.Translation = new Vector3(at.X - (min.X + max.X) / 2, at.Y - min.Y + 1f, at.Z - (min.Z + max.Z) / 2);
        return turn;
    }

    /// <summary>
    /// «Положить в уровень» of the «Предметы» tab: the game's item <paramref name="id"/> (objdb.rdb) goes into the open
    /// level as an object of exactly that template, at <paramref name="at"/> (null — the surface in the middle of the
    /// view), things to pick up lying down. A weapon the game assembles ("@…") shows put together. The model is read
    /// first; the new object is then chosen. Returns why it cannot be put; null — it is being put.
    /// </summary>
    public string? AddItemToLevel(uint id, Vector3? at = null, Vector3? wall = null)
    {
        if (_doc is not { } doc)
            return Refuse(NotEditableText(null));
        if (_globals is not { } globals || _game is not { } game)
            return Refuse("База предметов игры ещё не прочитана — подождите секунду.");
        var db = globals.Database;
        var title = ItemCatalog.Title(globals, id);
        var model = db.Model(id);
        if (!db.Contains(id) || string.IsNullOrEmpty(model))
            return Refuse($"У «{title}» нет модели — положить в уровень нечего.");
        if (TorchRefusal(model) is { } torch)
            return Refuse(torch);
        bool forged = FactoryRecipe.EntryOf(model) != null;
        if (forged && FactoryRecipe.Load(game, model) == null)
            return Refuse($"«{title}» игра собирает из деталей ({model}), а рецепта в Factories.rpk нет — показать его нечем.");
        var place = at ?? DropPoint();
        var kind = LevelObjects.Describe(doc.File, new RfcObjectInstance { Ref = id }, globals).Category;
        bool lieDown = kind is LevelObjectKind.Item or LevelObjectKind.Weapon or LevelObjectKind.Apparel or LevelObjectKind.Shield;
        var name = db.Name(id) ?? title;
        _status.Text = $"Кладу «{title}»…";
        if (forged)
            _library.RunAsync(() => _library.Weapon(game, model, db.Part(id, RdbPart.Weapon), WorldBuilder.ExampleSeed(id)), Put);
        else
            _library.Request(new AssetPath(LevelObjects.Library, model), Put);
        return null;

        void Put(CpuModel? cpu, string? error)
        {
            if (_doc != doc)
                return;
            if (cpu == null)
            {
                Refuse($"«{title}»: модель не читается ({error ?? "деталей нет"}) — в уровень не положить.");
                return;
            }
            var (min, max) = (cpu.BoundsMin, cpu.BoundsMax);
            var turn = lieDown && LongAndUpright(min, max) ? Matrix4x4.CreateRotationX(MathF.PI / 2) : Matrix4x4.Identity;
            var doorway = kind == LevelObjectKind.Door ? FreeDoorway(DoorModel(new AssetPath(LevelObjects.Library, model)), place, DoorwayNear) : null;
            var plate = PlateCell(model, place);
            var m = doorway?.Door ?? (plate is { } cell ? FloorPlates.Place(doc.Grid!, cell) : wall is { } w && !lieDown ? ByWall(min, max, place, w)
                : Resting(min, max, turn, place));
            RfcObjectInstance record = null!;
            void Add() => record = doc.AddInstance(id, m, name, forged ? null : StartPoses(id, model, m));
            if (plate is { } hole)
                doc.Batch($"Добавить «{name}»", () =>
                {
                    doc.SetGrid(FloorPlates.WithTile(doc.Grid!, hole), "Плитка с выемкой");
                    Add();
                });
            else
                Add();
            SelectRecord(record);
            var p = m.Translation;
            _status.Text = $"Положено: «{title}» (G{id}) {(doorway != null ? "в ближайший проём" : plate != null ? "в пол, в плитку с выемкой" : $"в точке ({p.X:0}, {p.Y:0}, {p.Z:0})")}" +
                           (forged ? $", собран из деталей: {cpu.Data?.NodeCount}" : "") +
                           ". G — двигать, R — повернуть, Ctrl + Z — отменить; свойства — справа.";
            Log.Info("level", $"{doc.Source}: положен предмет {id} «{title}» ({model}) в ({p.X:0}, {p.Y:0}, {p.Z:0})");
        }

        string Refuse(string text)
        {
            _status.Text = text;
            return text;
        }
    }

    /// <summary>The cell whose floor takes a pressure plate put at a point (<see cref="FloorPlates"/>); null — no such plate or floor.</summary>
    private (int Column, int Row)? PlateCell(string? model, Vector3 at) =>
        FloorPlates.Fits(model) && _doc?.Grid is { } grid ? FloorPlates.Cell(grid, at) : null;

    /// <summary>
    /// A thing by a wall (<see cref="WallMount"/>): what hangs — at the point; what stands — on the floor, before the foot of the wall,
    /// which sticks out of it.
    /// </summary>
    private Matrix4x4 ByWall(Vector3 min, Vector3 max, Vector3 at, Vector3 wall)
    {
        const float reach = 150;
        float floor = FloorBy(at, wall, 110).Y, foot = 0;
        if (!WallMount.MadeForWall(min, max) && _world.Pick(at with { Y = floor + 8 } + wall * reach, -wall, Solid) is { } hit)
            foot = Math.Clamp(reach - hit.Distance, 0, 80);
        return WallMount.Place(min, max, at + wall * foot, wall, floor);
    }

    /// <summary>What a thing can stand on or by: not people, not what is being dragged.</summary>
    private static bool Solid(RenderItem i) => i.Layer is not (GhostLayer or "character" or StartRoom.OpponentLayer or LevelView.Creatures);

    /// <summary>The floor <paramref name="reach"/> cm before a point of a wall.</summary>
    private Vector3 FloorBy(Vector3 at, Vector3 wall, float reach)
    {
        var before = at + wall * reach + new Vector3(0, 5, 0);
        return _world.Pick(before, -Vector3.UnitY, Solid) is { } floor
            ? floor.Point : before with { Y = _characterPoint?.Feet.Y ?? 0 };
    }

    /// <summary>
    /// Where a new object goes: the surface in the middle of the view, else in front of the character, else the view's
    /// centre. The character camera looks at the character: what lands there would lie under its feet, unseen — it goes
    /// onto the floor on the camera's side of the character instead (beyond it, it would be hidden behind the body).
    /// </summary>
    private Vector3 DropPoint()
    {
        Func<RenderItem, bool> solid = i => i.Layer is not ("character" or StartRoom.OpponentLayer);
        var size = _view.Bounds.Size;
        if (size.Width > 0 && size.Height > 0)
        {
            var (o, d) = _view.RayAt(new Point(size.Width / 2, size.Height / 2));
            if (_world.Pick(o, d, solid) is { } hit)
            {
                if (_view.FreeCamera || _characterPoint is not { } who || Vector2.Distance(new(hit.Point.X, hit.Point.Z), new(who.Feet.X, who.Feet.Z)) > 130f)
                    return hit.Point;
            }
        }
        if (_characterPoint is { } c)
        {
            bool aside = _view.FreeCamera || size.Width <= 0;
            var front = c.Feet + Camera.Direction(c.Yaw, 0) * (aside ? 150f : -110f);
            // the floor there (a step, a slope): straight down from above the character's head
            return _world.Pick(front with { Y = c.Feet.Y + 150f }, -Vector3.UnitY, solid) is { } floor && floor.Point.Y > c.Feet.Y - 100f
                ? floor.Point
                : front;
        }
        return _view.Camera.Pivot;
    }

    // ---------------------------------------------------------------- properties

    /// <summary>The edit part of the properties panel (fields and buttons), or why the entry is not edited.</summary>
    private void AddEditControls(object? entry)
    {
        _fields = null;
        _fieldsFor = null;
        if (EditableRecord(entry) is not { } record)
        {
            _properties.Children.Add(Ui.Text(NotEditableText(entry), 12, Ui.Dim));
            return;
        }
        _properties.Children.Add(Ui.Text("Правка", 14, Ui.Accent, FontWeight.SemiBold));
        string[] names = ["X, см", "Y (высота), см", "Z, см", "Поворот, °", "Масштаб, %"];
        bool light = record is RfcNode, scalable = LevelDocument.CanScale(record);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto") };
        var fields = new TextBox[FieldCount];
        for (int k = 0; k < FieldCount; k++)
        {
            int axis = k;
            var box = new TextBox { MinWidth = 100, Margin = new Thickness(8, 1, 0, 1) };
            ToolTip.SetTip(box, k switch
            {
                < 3 => "Число и Enter — поставить точно сюда",
                3 => "Поворот вокруг вертикали в градусах, Enter — повернуть",
                _ => $"Размер против модели игры: 100 — как есть, 200 — вдвое больше ({LevelDocument.MinScale * 100:0}–{LevelDocument.MaxScale * 100:0}), Enter — применить",
            });
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ApplyField(record, axis, box.Text);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    UpdateFields(force: true);
                    _view.Focus();
                    e.Handled = true;
                }
            };
            box.LostFocus += (_, _) => ApplyField(record, axis, box.Text);
            var label = Ui.Text(names[k], 12);
            label.VerticalAlignment = VerticalAlignment.Center;
            // a light is not turned: its turn field is not shown; creatures and lights have no scale
            label.IsVisible = box.IsVisible = k switch { 3 => !light, 4 => scalable, _ => true };
            Grid.SetRow(label, k);
            Grid.SetRow(box, k);
            Grid.SetColumn(box, 1);
            grid.Children.Add(label);
            grid.Children.Add(box);
            fields[k] = box;
        }
        _fields = fields;
        _fieldsFor = record;
        _axesText = scalable ? Ui.Text("", 12, Ui.Dim) : null;
        UpdateFields(force: true);
        _properties.Children.Add(grid);
        if (_axesText != null)
            _properties.Children.Add(_axesText);
        var buttons = new WrapPanel
        {
            Children =
            {
                Ui.Button("Двигать (G)", () => StartMove(), "Объект едет за мышью по полу: X / Z — по оси, Y — по высоте, Ctrl — шагами; левая кнопка — поставить, правая — отмена"),
                Ui.Button("Повернуть (R)", () => StartRotate(), "Ведите мышь вокруг объекта; Ctrl — по 15°; левая кнопка — готово, правая — отмена"),
                Ui.Button("Масштаб (S)", () => StartScale(), "Ведите мышь от объекта — больше, к объекту — меньше; Ctrl — шагами по 10 %; левая кнопка — готово, правая — отмена"),
                Ui.Button("Удалить (Del)", DeleteSelected, "Убрать из уровня (Ctrl + Z вернёт)"),
                Ui.Button("Копия (Shift+D)", () => DuplicateSelected(), "Копия на месте оригинала, едет за мышью"),
            },
        };
        // the player is one: neither a copy nor a removal
        if (record is LevelStart)
            buttons.Children.RemoveRange(3, 2);
        if (!scalable)
            buttons.Children.RemoveAt(2);
        if (light)
            buttons.Children.RemoveAt(1);
        if (CanDrop(record))
            buttons.Children.Add(Ui.Button("Уронить по физике", () => DropSelected(),
                "Предмет падает на пол или на то, что под ним, по своим шарам столкновений и центру масс, и остаётся там, где лёг. " +
                "Приближённый расчёт комплекта, не игры. Ctrl + Z — вернуть"));
        foreach (var b in buttons.Children.OfType<Button>())
            b.Margin = new Thickness(0, 0, 6, 4);
        _properties.Children.Add(buttons);
        if (entry is LevelView.CreatureMarker { Record: { HasPose: false } somebody })
            AddTieControls([somebody]);
        AddRuleControls(entry, record);
        if (record is LevelStart start)
        {
            AddCharacterStartControls(start);
            AddHeroControls();
        }
        if (entry is LevelView.CreatureMarker { Record: { } creature })
            _properties.Children.Add(Ui.Text(creature.HasPose
                ? "Лежащее тело: игра кладёт его по позе костей из записи. Кости едут и поворачиваются вместе с ним; редактор показывает тело стоя."
                : "Существо уровня: в игре встанет в этой точке. Копия — то же существо (шаблон, одежда, оружие).", 12, Ui.Accent));
        if (entry is LevelView.CreatureMarker { Record: { } own } who)
            AddCharacterControls(who, own);
        if (entry is LevelObject { Trigger: { } t } trigger)
        {
            if (_doc != null && trigger.Instance.UsesLevelTemplate)
                AddTriggerControls(trigger, t);
            else
                _properties.Children.Add(Ui.Text(t.Kind is TriggerKind.Exit or TriggerKind.Arrival
                    ? "Это триггер перехода: игра переводит и ставит персонажа по нему — двигайте осторожно."
                    : "Это триггер: невидимый объём, по которому игра запускает событие.", 12, Ui.Accent));
        }
        if (entry is LevelObject levelObject)
            AddObjectTemplateControls(levelObject);
        if (record is RfcPlacement furniture)
            AddOwnModelControls(furniture);
        if (record is RfcNode lamp)
            AddLightControls(lamp);
        _properties.Children.Add(Ui.Text("Мышью: потяните объект левой кнопкой — он поедет по полу. Ctrl + Z — отменить, " +
                                         "Ctrl + S — сохранить уровень в проект (файлы игры не меняются), F5 — проверить в игре.", 12, Ui.Dim));
    }

    /// <summary>The fields show the record's place and turn (a field being typed in is left alone unless <paramref name="force"/>).</summary>
    private void UpdateFields(bool force = false)
    {
        if (_fields == null || _fieldsFor == null || _doc == null || !_doc.Contains(_fieldsFor))
            return;
        var m = LevelDocument.MatrixOf(_fieldsFor);
        // rounded as shown, and never minus zero
        float[] values = [m.M41, m.M42, m.M43, RotateTool.YawDegrees(m), LevelDocument.ScaleOf(m) * 100f];
        for (int k = 0; k < FieldCount; k++)
            values[k] = MathF.Round(values[k], 1) + 0f;
        for (int k = 0; k < FieldCount; k++)
        {
            if (force || !_fields[k].IsFocused)
                _fields[k].Text = values[k].ToString("0.#", CultureInfo.InvariantCulture);
        }
        if (_axesText != null)
        {
            var a = LevelDocument.AxisScales(m) * 100f;
            _axesText.Text = Uneven(m)
                ? $"По своим осям объекта: X {a.X:0.#} %, Y {a.Y:0.#} %, Z {a.Z:0.#} % (поле «Масштаб» — среднее; меняет все оси вместе). S, затем X / Y / Z — вдоль одной оси."
                : "S, затем X / Y / Z — масштаб вдоль одной своей оси объекта (как в Blender).";
        }
    }

    /// <summary>The sizes along the model's own axes differ (more than 0.1 %).</summary>
    private static bool Uneven(Matrix4x4 m)
    {
        var a = LevelDocument.AxisScales(m);
        return MathF.Max(a.X, MathF.Max(a.Y, a.Z)) - MathF.Min(a.X, MathF.Min(a.Y, a.Z)) > 0.001f * MathF.Max(a.X, 1e-6f);
    }

    /// <summary>«120 %» or, when the axes differ, «X 100 %, Y 250 %, Z 100 %».</summary>
    private static string ScaleText(Matrix4x4 m)
    {
        if (!Uneven(m))
            return $"{LevelDocument.ScaleOf(m) * 100:0} %";
        var a = LevelDocument.AxisScales(m) * 100f;
        return $"X {a.X:0} %, Y {a.Y:0} %, Z {a.Z:0} %";
    }

    private void ApplyField(object record, int axis, string? text)
    {
        if (_doc == null || !_doc.Contains(record))
            return;
        if (!float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !float.IsFinite(v))
        {
            UpdateFields(force: true);
            return;
        }
        var m = LevelDocument.MatrixOf(record);
        float[] now = [m.M41, m.M42, m.M43, RotateTool.YawDegrees(m), LevelDocument.ScaleOf(m) * 100f];
        // the field shows a rounded value: the same text changes nothing
        if (MathF.Abs(now[axis] - v) < 0.05f)
            return;
        Matrix4x4 to;
        if (axis < 3)
        {
            to = m;
            var t = m.Translation;
            to.Translation = axis switch { 0 => t with { X = v }, 1 => t with { Y = v }, _ => t with { Z = v } };
        }
        else if (axis == 3)
        {
            to = RotateTool.TurnedBy(m, (v - now[3]) * MathF.PI / 180f);
        }
        else
        {
            if (!LevelDocument.CanScale(record))
                return;
            float scale = Math.Clamp(v / 100f, LevelDocument.MinScale, LevelDocument.MaxScale);
            to = LevelDocument.Scaled(m, scale);
            if (scale * 100f != v)
                _status.Text = $"Масштаб — от {LevelDocument.MinScale * 100:0} до {LevelDocument.MaxScale * 100:0} %: поставлено {scale * 100:0} %.";
        }
        _doc.Move(record, to, $"{(axis < 3 ? "Передвинуть" : axis == 3 ? "Повернуть" : "Масштаб")} «{NameOfRecord(record)}»");
        if (axis == 4)
            UpdateFields(force: true);
    }

    /// <summary>The properties follow a change of the level (the fields in place while one is typed in).</summary>
    private void RefreshSelectionPanel()
    {
        // a change of many is being made: once, after it; many chosen still — their panel
        if (_groupEdit || RefreshGroup())
            return;
        if (_fields != null && _fieldsFor != null && ReferenceEquals(_fieldsFor, SelectedRecord) && _fields.Any(f => f.IsFocused))
        {
            UpdateFields();
            return;
        }
        if (_selected != null && _world.Items.Contains(_selected))
            ShowProperties(_selected);
        else if (_selectedEntry != null)
            ShowEntryProperties(_selectedEntry);
        else
            ShowProperties(null);
    }

    // ---------------------------------------------------------------- keys

    /// <summary>The edit keys (Blender's): G, R, S, Shift+D, Del / X, Ctrl+Z, Ctrl+Shift+Z / Ctrl+Y, Ctrl+S.</summary>
    private bool EditKey(KeyEventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is TextBox)
            return false;
        var mods = e.KeyModifiers;
        bool ctrl = mods.HasFlag(KeyModifiers.Control), shift = mods.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.G && mods == (KeyModifiers.Control | KeyModifiers.Alt))
        {
            // as in Blender: Ctrl+Alt+G — out of the group
            UngroupSelected();
            return true;
        }
        if (mods.HasFlag(KeyModifiers.Alt) || mods.HasFlag(KeyModifiers.Meta))
            return false;
        switch (e.Key)
        {
            case Key.Z when ctrl && shift:
            case Key.Y when ctrl && !shift:
                RedoEdit();
                return true;
            case Key.Z when ctrl:
                UndoEdit();
                return true;
            case Key.S when ctrl && !shift:
                SaveLevel();
                return true;
            case Key.C when ctrl && !shift:
                CopySelected();
                return true;
            case Key.E when ctrl && !shift:
                SelectedToBlender();
                return true;
            case Key.V when ctrl && !shift:
                PasteCopied();
                return true;
            case Key.B when mods == KeyModifiers.None:
                SetBrush(!BrushOn);
                return true;
            case Key.T when mods == KeyModifiers.None:
                SetGroundBrush(!GroundOn);
                return true;
            case Key.OemOpenBrackets or Key.OemCloseBrackets when GroundOn && !ctrl:
                SetGroundRadius(_groundRadius * (e.Key == Key.OemCloseBrackets ? 1.15f : 1 / 1.15f));
                return true;
            case Key.P when mods == KeyModifiers.None:
                SetPhysics(!PhysicsOn);
                return true;
            case Key.G when mods == KeyModifiers.None:
                StartMove();
                return true;
            case Key.G when ctrl && !shift:
                GroupSelected();
                return true;
            case Key.R when mods == KeyModifiers.None:
                StartRotate();
                return true;
            case Key.S when mods == KeyModifiers.None:
                StartScale();
                return true;
            case Key.D when shift && !ctrl:
                DuplicateSelected();
                return true;
            case Key.Delete when mods == KeyModifiers.None:
            case Key.X when mods == KeyModifiers.None:
                DeleteSelected();
                return true;
            default:
                return false;
        }
    }
}
