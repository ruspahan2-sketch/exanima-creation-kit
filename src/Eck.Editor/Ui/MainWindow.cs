using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The editor window: the 3D view in the middle (it looks like the game and starts with the character camera),
/// the scene's objects on the left, the selected object's properties on the right, the journal at the bottom.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly KitSettings _settings;
    private readonly ModelLibrary _library = new();
    private readonly RenderWorld _world = new();
    private readonly SceneViewport _view;
    private readonly TextBlock _hint, _cameraState, _status, _gameState, _stats;
    private readonly ListBox _objects = new() { Background = Brushes.Transparent };
    private readonly StackPanel _properties = new() { Spacing = 6 };
    private readonly Button _characterButton, _freeButton;
    private readonly NavigationGizmo _gizmo;
    private readonly TransformGizmo _transform;
    private readonly Thumbnails _thumbs;
    private readonly AssetBrowser _assets;
    private readonly AssetPreview _preview;
    private readonly TabControl _leftTabs = new();
    private readonly TabItem _sceneTab, _assetsTab, _itemsTab;
    private Control? _propertiesPanel;
    private MenuItem? _opponentItem, _workLightItem;
    private ToggleButton? _workLightButton;
    private WorldBuilder? _builder;
    private GameData? _game;
    private RenderItem? _selected;
    private string _sceneTitle = "";
    private bool _listSync, _sceneBuilt, _selfTestStarted;

    public MainWindow()
    {
        _settings = KitSettings.Load(AppPaths.SettingsFile);
        Title = $"Exanima Creation Kit {KitInfo.Version}";
        Icon = Ui.Icon;
        Width = 1440;
        Height = 880;
        // a check of the look on another screen: «1920x1040»
        if (Program.SelfTestDir != null && Environment.GetEnvironmentVariable("ECK_SELFTEST_WINDOW")?.Split('x') is [var w0, var h0] && int.TryParse(w0, out int wide) && int.TryParse(h0, out int high))
            (Width, Height) = (wide, high);
        MinWidth = 900;
        MinHeight = 560;
        Background = Ui.BarBack;
        _library.Post = a => Dispatcher.UIThread.Post(a);

        _view = new SceneViewport
        {
            World = _world,
            OrbitAroundCursor = _settings.NavOrbitAroundCursor,
            ZoomToCursor = _settings.NavZoomToCursor,
            EmulateMiddleButton = _settings.NavEmulateMiddleButton,
            Rest = ViewRests,
        };
        _view.Character = () => _characterPoint;
        ApplySavedFov();
        _view.SceneBounds = () => BoxOf(_world.Items.Where(i => i.Visible && _world.LayerVisible(i.Layer)));
        _view.SelectionBounds = () => ManySelected ? GroupBounds() : _selected != null ? BoxOf(Related(_selected)) : LevelView.BoxOf(_selectedEntry);
        _view.Ready += OnViewReady;
        _view.Failed += OnViewFailed;
        _view.CameraModeChanged += UpdateCameraState;
        // Shift + click: one more object chosen (or one less); a click on nothing with Shift keeps the chosen
        _view.Picked += (item, _, mods) =>
        {
            // the ground is not chosen: a click on it is a click past everything
            if (item?.Layer == LevelView.Terrain)
                item = null;
            if (!mods.HasFlag(KeyModifiers.Shift))
                Select(item);
            else if (item != null && EntryOf(item) is { } entry)
                ToggleSelect(entry);
        };

        _hint = Ui.Text("Средняя кнопка — вращать, с Shift — сдвиг, колесо — ближе и дальше · Num 0 — камера персонажа · левая — выбрать и тянуть · " +
                        "G / R / S / Del — двигать, повернуть, масштаб, удалить · P — физика · B — стены и пол · T — земля, трава, вода · все клавиши — в «Справке»", 12, Brushes.Gainsboro);
        _hint.TextWrapping = TextWrapping.Wrap;
        _cameraState = Ui.Text("", 13, Ui.Accent, FontWeight.SemiBold);
        _stats = Ui.Text("", 11, Ui.Dim);
        _status = Ui.Text("", 12, Ui.Dim);
        _gameState = Ui.Text("", 12, Ui.Dim);
        _characterButton = Ui.Button("Камера персонажа  (Num 0)", () => _view.ToCharacterCamera(), "Вид как в игре: сверху на персонажа (Num 0 или Num 1)");
        _freeButton = Ui.Button("Свободная камера", FreeCameraAtCurrent, "Свободный вид: средняя кнопка мыши — вращать, Shift + средняя — сдвигать, колесо — ближе и дальше");

        _gizmo = new NavigationGizmo(_view) { IsVisible = _settings.NavButtons };
        _transform = new TransformGizmo(_view) { IsVisible = _settings.TransformGizmo };
        _thumbs = new Thumbnails(_view);
        _assets = new AssetBrowser(_thumbs);
        _preview = new AssetPreview(_settings, SaveSettings);
        _assets.Selected += a =>
        {
            _rightShows = RightSide.Files;
            UpdateRightPanel();
            _preview.Show(a);
        };
        _thumbs.ItemOf = _preview.ItemOf = GarmentOf;
        _preview.OpenLevelRequested += OpenLevel;
        _preview.ToBlenderRequested += (name, items) => _ = ToBlender([new ExportThing(name, Matrix4x4.Identity, items)], name, Matrix4x4.Identity);
        Eck.Core.Export.BlenderApp.Chosen = _settings.BlenderPath;
        InitTextures();
        _assets.CatalogReady += () =>
        {
            if (_assets.Catalog is { } c)
                Log.Info("assets", $"Браузер ресурсов: {c.Items.Count:N0} ресурсов, миниатюры — {_thumbs.DiskDirectory}");
            if (_game is { OwnPackages.Count: > 0 } withOwn)
                _assets.RefreshOwn(withOwn, n => _ownTitles.GetValueOrDefault(n));
            FillLevelsMenu();
            RefreshPalette(files: true);
        };
        _sceneTab = new TabItem { Header = TabHeader("Сцена"), Content = SceneList() };
        _assetsTab = new TabItem { Header = TabHeader("Файлы"), Content = _assets };
        ToolTip.SetTip(_assetsTab, "Все файлы игры: модели, картинки, звуки, базы — посмотреть, вынуть, заменить своим");
        _palette = MakePalette();
        _itemsTab = new TabItem { Header = TabHeader("Библиотека"), Content = _palette };
        LoadPlugins();
        Content = Layout();
        UpdateCameraState();
        _objects.SelectionChanged += (_, _) =>
        {
            // only the user's own choice in the list selects; the list following a pick in the view does not
            if (_listSync)
                return;
            switch (_objects.SelectedItem)
            {
                case ListRow { Tag: ListGroup }:
                    // a group's title is not an object: the chosen one stays marked (a click on the title folds it)
                    Avalonia.Threading.Dispatcher.UIThread.Post(ApplySceneFilter);
                    break;
                case ListRow { Tag: RenderItem item } when item != _selected:
                    Select(item, fromList: true);
                    break;
                case ListRow { Tag: { } entry } when entry is not RenderItem && !Equals(entry, _selectedEntry):
                    SelectEntry(entry, fromList: true);
                    break;
            }
        };
        // a double click on a row shows the object in the view (as Num .)
        _objects.DoubleTapped += (_, _) => _view.FrameSelection();
        KeyDown += OnKey;
        Closing += (_, _) =>
        {
            RememberWindow();
            _settings.Save(AppPaths.SettingsFile);
        };
        // the game is read without the 3D view: its state shows (and F5 works) even when OpenGL does not start
        OpenGame();
        SetUpEditing();
        StartWorkspace();
        StartSounds();
        if (Program.SelfTestDir != null)
        {
            // the self-test must not pop up on the user's screen, take the keyboard or move the pointer
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(OffScreen.Far, OffScreen.Far);
            Ui.Quiet(this);
            SceneViewport.SystemCursor = false;
            // the view may never start (no OpenGL at all): the self-test then runs anyway and reports it
            Opened += (_, _) => DispatcherTimer.RunOnce(StartSelfTest, TimeSpan.FromSeconds(30));
        }
        else
        {
            RestoreWindow();
            Opened += (_, _) => DispatcherTimer.RunOnce(() => _ = OfferIsland(), TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The size the editor had when it was closed (kept in the kit's settings); the first start opens maximized.</summary>
    private void RestoreWindow()
    {
        if (_settings.WindowWidth >= MinWidth && _settings.WindowHeight >= MinHeight)
        {
            Width = _settings.WindowWidth;
            Height = _settings.WindowHeight;
        }
        if (_settings.WindowMaximized)
            WindowState = WindowState.Maximized;
    }

    private void RememberWindow()
    {
        if (Program.SelfTestDir != null)
            return;
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        // a maximized window reports the screen's size: keep the last normal size instead
        var size = ClientSize;
        if (WindowState == WindowState.Normal && size.Width >= MinWidth && size.Height >= MinHeight)
        {
            _settings.WindowWidth = (int)size.Width;
            _settings.WindowHeight = (int)size.Height;
        }
    }

    private void StartSelfTest()
    {
        if (Program.SelfTestDir == null || _selfTestStarted)
            return;
        _selfTestStarted = true;
        _ = new SelfTest(this, Program.SelfTestDir).RunAsync();
    }

    public SceneViewport View => _view;
    public NavigationGizmo Gizmo => _gizmo;
    public TransformGizmo Transform => _transform;
    public RenderItem? Selected => _selected;
    public RenderWorld World => _world;
    public WorldBuilder? Builder => _builder;
    public ModelLibrary Library => _library;
    public GameData? Game => _game;

    private Menu? _topMenu;

    /// <summary>The headers of the top menus, in order.</summary>
    public IReadOnlyList<MenuItem> TopMenus => _topMenu?.Items.OfType<MenuItem>().ToList() ?? [];
    public IReadOnlyList<string> TopMenuHeaders => _topMenu?.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList() ?? [];

    private Control Layout()
    {
        var menu = _topMenu = new Menu();
        menu.Items.Add(Ui.Menu("Файл",
        [
            Ui.Item("Начальный уровень: остров", () => LeaveLevel("открыть остров", () => ChooseStart(StartLevels.Island)), "Ctrl+N"),
            Ui.Item("Стартовая комната (малая, для проб)", () => LeaveLevel("открыть стартовую комнату", () => ChooseStart(StartLevels.Room))),
            _opponentItem = Ui.Check("Противник в стартовой комнате", _settings.StartRoomOpponent, SetOpponent),
            new Separator(),
            _levelsMenu = Ui.Menu("Открыть уровень игры", new MenuItem { Header = "Список уровней читается…", IsEnabled = false }),
            Ui.Hinted($"Тестовый уровень «{TestFacilityLevel.Title}»", "5 зон", OpenFacility),
            new Separator(),
            .. FileMenuEditItems(),
            new Separator(),
            Ui.Item("Сборка игры…", () => ShowGameBuild()),
            Ui.Item("Собрать мод для игроков…", () => ShowBuildMod()),
            new Separator(),
            Ui.Item("Выход", Close, "Alt+F4"),
        ]));
        menu.Items.Add(EditMenu());
        menu.Items.Add(ProjectMenu());
        menu.Items.Add(SceneMenu());
        menu.Items.Add(ObjectsMenu());
        var sounds = SoundMenuItems();
        menu.Items.Add(Ui.Menu("Вид",
            Ui.Hinted("Камера персонажа", "Num 0, Num 1", () => _view.ToCharacterCamera()),
            Ui.Item("Свободная камера", FreeCameraAtCurrent),
            Ui.Hinted("Вся сцена", "Home", () => _view.FrameScene()),
            Ui.Hinted("К выбранному объекту", "Num .", () => _view.FrameSelection()),
            new Separator(),
            Ui.Menu("Точка обзора",
                Ui.Hinted("Сверху", "Num 7", () => _view.LookFrom(ViewSide.Top)),
                Ui.Hinted("Снизу", "Ctrl + Num 7", () => _view.LookFrom(ViewSide.Bottom)),
                Ui.Hinted("Справа", "Num 3", () => _view.LookFrom(ViewSide.Right)),
                Ui.Hinted("Слева", "Ctrl + Num 3", () => _view.LookFrom(ViewSide.Left)),
                Ui.Hinted("Спереди", "шар осей: Z", () => _view.LookFrom(ViewSide.Front)),
                Ui.Hinted("Сзади", "Ctrl + Num 1", () => _view.LookFrom(ViewSide.Back)),
                new Separator(),
                Ui.Hinted("С обратной стороны", "Num 9", () => _view.LookFromOpposite())),
            Ui.Hinted("Перспектива / ортография", "Num 5", () => _view.ToggleOrthographic()),
            Ui.Item("Угол обзора (FOV)…", ShowFovPanel),
            _workLightItem = Tick("workLight", "Рабочий свет (ярче, чем в игре)", false, SetWorkLight),
            Ui.Hinted("Прогулка", "Shift + `", () => _view.StartWalk()),
            Ui.Menu("Навигация",
                Tick("orbitAroundCursor", "Вращать вокруг точки под указателем", _settings.NavOrbitAroundCursor, v =>
                {
                    _view.OrbitAroundCursor = _settings.NavOrbitAroundCursor = v;
                    SaveSettings();
                }),
                Tick("zoomToCursor", "Приближать к указателю", _settings.NavZoomToCursor, v =>
                {
                    _view.ZoomToCursor = _settings.NavZoomToCursor = v;
                    SaveSettings();
                }),
                Tick("altForMiddle", "Alt + левая кнопка вместо средней", _settings.NavEmulateMiddleButton, v =>
                {
                    _view.EmulateMiddleButton = _settings.NavEmulateMiddleButton = v;
                    SaveSettings();
                }),
                new Separator(),
                Tick("viewButtons", "Кнопки навигации в углу вида", _settings.NavButtons, v =>
                {
                    _gizmo.IsVisible = _settings.NavButtons = v;
                    SaveSettings();
                }),
                Tick("handles", "Ручки у выбранного: стрелки X, Y, Z и кольцо поворота", _settings.TransformGizmo, v =>
                {
                    _transform.IsVisible = _settings.TransformGizmo = v;
                    SaveSettings();
                })),
            new Separator(),
            LanguageMenu(),
            Ui.Check("Оформление как в игре (после перезапуска)", _settings.GameLook, v =>
            {
                _settings.GameLook = v;
                SaveSettings();
                _status.Text = v ? "Оформление игры включится при следующем запуске редактора." : "Обычное оформление — при следующем запуске редактора.";
            }),
            Ui.Item("Шрифт игры из русификатора…", () => _ = PickGameFont()),
            Ui.Check("Гладкий шрифт (после перезапуска)", _settings.SmoothFont, v =>
            {
                _settings.SmoothFont = v;
                SaveSettings();
                _status.Text = v ? "Гладкий шрифт (Tenor Sans, похож на английский шрифт игры) — при следующем запуске редактора."
                    : "Шрифт русификатора — при следующем запуске редактора.";
            }),
            new Separator(),
            Ui.Hinted("Файлы игры: модели, текстуры, звуки, уровни", "Ctrl + F", () =>
            {
                ShowAssets();
                _assets.FocusSearch();
            }),
            Ui.Item("Объекты сцены", () => ShowAssets(false)),
            Ui.Item("Библиотека: всё, что ставится в сцену", () => ShowLibrary()),
            Ui.Item("Предметы игры: цена, урон, защита", () => ShowItems()),
            Ui.Item("Ошибки и проверка проекта (внизу)", ShowProblems),
            Ui.Item("Состояние сборки (внизу)", ShowBuilds),
            Ui.Item("Консоль: команды eck (внизу)", ShowConsole),
            new Separator(),
            Tick("walls", "Стены, пол и земля", true, v => SetLayers(v, "walls", WorldBuilder.OwnMeshes, LevelView.Terrain)),
            Tick("roofs", "Крыши домов (вблизи тают сами, как в игре)", true, v => SetLayer(RenderWorld.Roofs, v)),
            Tick("objects", "Обстановка и предметы", true, v => SetLayers(v, "objects", LevelView.Items)),
            Tick("doors", "Двери, хранилища, механизмы", true, v => SetLayers(v, LevelView.Doors, LevelView.Containers, LevelView.Mechanisms)),
            Tick("character", "Персонаж", true, v => SetLayer("character", v)),
            Tick("creatures", "Противник и существа", true, v => SetLayer(StartRoom.OpponentLayer, v)),
            Tick("triggers", "Рамки триггеров", true, SetTriggers),
            Tick("lightMarks", "Значки света уровня", true, SetLightMarks),
            Tick("ties", "Кольца: кто враг, кто друг", true, SetTies),
            Remembered("grid", GridMenuItem(), SetGrid),
            Remembered("walk", WalkMenuItem(), ShowWalk),
            Remembered("physicsMarks", PhysicsMarksCheck(), SetPhysicsMarks),
            new Separator(),
            sounds[0], sounds[1],
            Tick("hint", "Подсказка по управлению", true, v => _hint.IsVisible = v)));
        if (menu.Items[^1] is MenuItem viewMenu)
        {
            foreach (var c in WindowMenuItems())
                viewMenu.Items.Insert(viewMenu.Items.Count - 1, c);
        }
        menu.Items.Add(Ui.Menu("Игра",
            Ui.Item("Играть вместе…", () => ShowTogether()),
            Ui.Item("Вся кампания вместе (мод UEMM)…", () => ShowCoop()),
            new Separator(),
            Ui.Item("Запустить игру", PlayNow, "F5"),
            Ui.Item("Продолжить с сохранения", PlaySaved, "Ctrl+F5"),
            Ui.Item("Вся игра с главным меню", PlayWhole, "Alt+F5"),
            Ui.Item("Настройки запуска…", () => RunTestCopy(), "Shift+F5"),
            Ui.Item("Закрыть игру", async () => _status.Text = await CloseGame() ? "Игра закрыта." : "Игра из редактора сейчас не запущена."),
            new Separator(),
            Ui.Item("Сборка игры…", () => ShowGameBuild()),
            new Separator(),
            Ui.Item("Открыть папку тестовой копии", OpenTestCopyFolder),
            Ui.Item("Папка игры…", () => ShowGameFolder()),
            Ui.Item("Проверить ресурсы игры (повреждённые файлы)", () => _ = CheckGameResources()),
            Ui.Item("Журнал игры (тестовая копия)", () => ShowGameLog()),
            Ui.Item("Камера к персонажу из игры", () => FrameLivePlayer())));
        menu.Items.Add(EditorsMenu());
        menu.Items.Add(PluginsMenu());
        menu.Items.Add(Ui.Menu("Справка",
            Ui.Item("Горячие клавиши", () => ShowHotkeys()),
            Ui.Item("Управление камерой", ShowControls),
            Ui.Item("О программе", ShowAbout)));

        // what else F5 can be: a save, the whole game (0.9.68)
        Button OtherStarts()
        {
            var b = Ui.Button("▾", () => { }, "Продолжить с сохранения, вся игра с главным меню, настройки запуска");
            var starts = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            starts.Items.Add(Ui.Item("В открытой сцене", PlayNow, "F5"));
            starts.Items.Add(Ui.Item("Продолжить с сохранения", PlaySaved, "Ctrl+F5"));
            starts.Items.Add(Ui.Item("Вся игра с главным меню", PlayWhole, "Alt+F5"));
            starts.Items.Add(new Separator());
            starts.Items.Add(Ui.Item("Настройки запуска…", () => RunTestCopy(), "Shift+F5"));
            b.Flyout = starts;
            b.Tag = "other-starts";
            return b;
        }
        // the buttons go over to a second row in a narrow window; the game's version and the language stand in the line of the menu
        var toolbar = new WrapPanel { Margin = new Thickness(6, 4), ItemSpacing = 4, LineSpacing = 4 };
        _workLightButton = Ui.Toggle("Рабочий свет");
        _workLightButton.Margin = new Thickness(2, 0);
        ToolTip.SetTip(_workLightButton, "Ровный свет, чтобы разглядеть тёмные места уровня (в игре так светло не бывает). Снова — свет как в игре.");
        _workLightButton.IsCheckedChanged += (_, _) => SetWorkLight(_workLightButton.IsChecked == true);
        toolbar.Children.AddRange([_characterButton, _freeButton, Ui.Button("Вся сцена  (Home)", () => _view.FrameScene(), "Показать всю сцену сверху"),
            FovButton(),
            _workLightButton,
            LiveButton(),
            new Border { Width = 18 },
            Ui.Button("Сборка игры", () => ShowGameBuild(), "Всё, что вы добавили, — в готовую игру со своим меню: играть без редактора и дать друзьям"),
            Ui.Button("Играть вместе", () => ShowTogether(), "Вдвоём, втроём, вчетвером в одном уровне — или две игры рядом на этом компьютере"),
            Ui.Button("▶ Запустить игру  (F5)", PlayNow, "Игра в открытой сцене: персонаж сразу стоит на месте. Настройки запуска — Shift + F5. " +
                                                       "Тестовая копия: оригинал и ваши сохранения не меняются"),
            OtherStarts()]);
        foreach (var c in toolbar.Children)
            c.VerticalAlignment = VerticalAlignment.Center;
        var topLine = new DockPanel();
        topLine.Children.Add(LanguageButton());
        DockPanel.SetDock(_gameState, Dock.Right);
        _gameState.VerticalAlignment = VerticalAlignment.Center;
        _gameState.TextWrapping = TextWrapping.NoWrap;
        _gameState.Margin = new Thickness(8, 0);
        _gameState.Cursor = new Cursor(StandardCursorType.Hand);
        _gameState.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_gameState).Properties.IsLeftButtonPressed)
                ShowGameFolder();
        };
        topLine.Children.Add(_gameState);
        if (GameLook.TitlePicture(22) is { } title)
        {
            DockPanel.SetDock(title, Dock.Right);
            topLine.Children.Add(title);
            // (in a narrow window the menu needs the place)
            topLine.SizeChanged += (_, e) => title.IsVisible = e.NewSize.Width > 1150;
        }
        topLine.Children.Add(menu);

        // the view with its overlays
        var overlayTop = new Border
        {
            Background = Ui.Overlay,
            CornerRadius = new CornerRadius(GameLook.On ? 0 : 4),
            BorderBrush = GameLook.On ? new SolidColorBrush(GameLook.LineDim) : null,
            BorderThickness = new Thickness(GameLook.On ? 1 : 0),
            Padding = new Thickness(8, 4),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = Ui.Column(2, _cameraState, _stats),
        };
        var overlayBottom = new Border
        {
            Background = Ui.Overlay,
            CornerRadius = new CornerRadius(GameLook.On ? 0 : 4),
            BorderBrush = GameLook.On ? new SolidColorBrush(GameLook.LineDim) : null,
            BorderThickness = new Thickness(GameLook.On ? 1 : 0),
            Padding = new Thickness(8, 4),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Child = _hint,
        };
        var viewHost = new Panel { Background = Brushes.Black };
        viewHost.Children.Add(_view);
        viewHost.Children.Add(_transform);
        // the view's overlays: over the view itself, or — with the game's windows over the view — in its free middle
        var overlays = GameLook.On ? new Panel() : viewHost;
        overlays.Children.Add(overlayTop);
        overlays.Children.Add(overlayBottom);
        overlays.Children.Add(ToolOverlay());
        overlays.Children.Add(BrushOverlay());
        overlays.Children.Add(GroundOverlay());
        overlays.Children.Add(_gizmo);
        _view.Rendered += UpdateStats;
        _view.Rendered += FollowWalk;

        // left: the scene's objects or the game's resources; right: the chosen object's properties or the resource itself
        _leftTabs.Background = Ui.PanelBack;
        _leftTabs.Padding = new Thickness(0);
        _leftTabs.ItemsSource = new[] { _sceneTab, _itemsTab, _assetsTab };
        _leftTabs.SelectionChanged += (_, e) =>
        {
            // a list inside a tab has choices of its own: they come here too
            if (!ReferenceEquals(e.Source, _leftTabs))
                return;
            _rightShows = _leftTabs.SelectedItem == _assetsTab ? RightSide.Files : _leftTabs.SelectedItem == _itemsTab ? RightSide.Library : RightSide.Scene;
            UpdateRightPanel();
        };

        var properties = new DockPanel { Background = Ui.PanelBack };
        // a game window has the title in its frame
        var rightTitle = new Border { Padding = new Thickness(8, 6), Child = Ui.Title("Свойства"), IsVisible = !GameLook.On };
        DockPanel.SetDock(rightTitle, Dock.Top);
        properties.Children.Add(rightTitle);
        properties.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(8, 0, 8, 8), Child = _properties } });
        _propertiesPanel = properties;
        var rightPanel = new Panel { Background = Ui.PanelBack };
        rightPanel.Children.Add(properties);
        rightPanel.Children.Add(_preview);
        _preview.IsVisible = false;
        _itemPanelHost = ItemPanelHost();
        _itemPanelHost.IsVisible = false;
        rightPanel.Children.Add(_itemPanelHost);
        if (GameLook.On)
        {
            var statusLine = new Border { Background = Ui.BarBack, Padding = new Thickness(8, 3), Child = _status };
            var shell = new DockPanel();
            DockPanel.SetDock(topLine, Dock.Top);
            DockPanel.SetDock(toolbar, Dock.Top);
            DockPanel.SetDock(statusLine, Dock.Bottom);
            shell.Children.Add(topLine);
            shell.Children.Add(toolbar);
            shell.Children.Add(statusLine);
            shell.Children.Add(WindowsBody(viewHost, overlays, _leftTabs, rightPanel, BottomPanel()));
            return shell;
        }
        var leftPanel = GameLook.Framed(_leftTabs);
        var rightFramed = GameLook.Framed(rightPanel);

        var middle = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,4,*,4,320"),
        };
        Grid.SetColumn(leftPanel, 0);
        Grid.SetColumn(viewHost, 2);
        Grid.SetColumn(rightFramed, 4);
        middle.Children.Add(leftPanel);
        middle.Children.Add(new GridSplitter { Background = Ui.BarBack, [Grid.ColumnProperty] = 1 });
        middle.Children.Add(viewHost);
        middle.Children.Add(new GridSplitter { Background = Ui.BarBack, [Grid.ColumnProperty] = 3 });
        middle.Children.Add(rightFramed);

        var body = new Grid { RowDefinitions = new RowDefinitions("*,4,170") };
        Grid.SetRow(middle, 0);
        body.Children.Add(middle);
        body.Children.Add(new GridSplitter { Background = Ui.BarBack, [Grid.RowProperty] = 1 });
        var log = GameLook.Framed(BottomPanel());
        Grid.SetRow(log, 2);
        body.Children.Add(log);

        var statusBar = new Border { Background = Ui.BarBack, Padding = new Thickness(8, 3), Child = _status };

        var root = new DockPanel();
        DockPanel.SetDock(topLine, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(topLine);
        root.Children.Add(toolbar);
        root.Children.Add(statusBar);
        root.Children.Add(body);
        return root;
    }

    // its colour is the tab's: the open one is bright
    private static TextBlock TabHeader(string text) => new() { Text = text, FontSize = GameLook.Size(14), FontWeight = GameLook.Font != null ? FontWeight.Normal : FontWeight.SemiBold };

    private Control SceneList()
    {
        var panel = new DockPanel { Background = Ui.PanelBack };
        var title = new Border { Padding = new Thickness(8, 6), Child = Ui.Title("Объекты сцены") };
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);
        var filter = SceneFilterBar();
        DockPanel.SetDock(filter, Dock.Top);
        panel.Children.Add(filter);
        panel.Children.Add(_objects);
        return panel;
    }

    /// <summary>
    /// The right panel shows what was touched last: properties of the scene's object, the chosen file of the game or the
    /// chosen thing of the library (up to 0.9.49 it followed the left tab: an object just put from the library had to be
    /// looked for in another tab).
    /// </summary>
    private void UpdateRightPanel()
    {
        bool assets = _rightShows == RightSide.Files, items = _rightShows == RightSide.Library;
        _preview.IsVisible = assets;
        if (_propertiesPanel != null)
            _propertiesPanel.IsVisible = !assets && !items;
        if (_itemPanelHost != null)
            _itemPanelHost.IsVisible = items;
        if (!assets)
            _preview.Pause();
        if (_leftTabs.SelectedItem == _itemsTab)
        {
            EnsureItems();
            if (_palette.Tiles.Count == 0)
                _palette.Refresh();
        }
        WindowTitles(assets, items);
    }

    /// <summary>An object of the scene was chosen: its properties take the right panel.</summary>
    private void ShowSceneSide()
    {
        if (_rightShows == RightSide.Scene)
            return;
        _rightShows = RightSide.Scene;
        UpdateRightPanel();
    }

    public AssetBrowser Assets => _assets;
    public AssetPreview Preview => _preview;
    public Thumbnails Thumbs => _thumbs;

    /// <summary>Opens the «Файлы» tab (or the scene's list again).</summary>
    public void ShowAssets(bool show = true)
    {
        _leftTabs.SelectedItem = show ? _assetsTab : _sceneTab;
        _rightShows = show ? RightSide.Files : RightSide.Scene;
        UpdateRightPanel();
    }

    // ---------------------------------------------------------------- game and scene

    private void OnViewReady(GlDevice device)
    {
        _library.Caps = device.Caps;
        _thumbs.Caps = device.Caps;
        _stats.Text = device.Describe();
        // a GL context made again (the view moved between windows) gets the same scene: the new renderer uploads it
        if (!_sceneBuilt)
        {
            _sceneBuilt = true;
            OpenFirst();
        }
        else
        {
            _view.Redraw();
        }
        StartSelfTest();
    }

    private void OnViewFailed(string why)
    {
        _status.Text = why + " — сцену показать нельзя. Запуск игры (F5) и совместная игра работают.";
        _status.Foreground = Ui.Bad;
        StartSelfTest();
    }

    private void OpenGame()
    {
        _game?.Dispose();
        _game = null;
        var dirs = new List<string>();
        if (!string.IsNullOrEmpty(_settings.GamePath))
            dirs.Add(_settings.GamePath);
        if (Environment.GetEnvironmentVariable("ECK_GAME_DIR") is { Length: > 0 } env)
            dirs.Add(env);
        dirs.AddRange(SteamLocator.FindGameDirectories());
        foreach (var dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var install = GameInstall.TryOpen(dir, out var problem);
            if (install == null)
            {
                Log.Warn("game", $"{dir}: {problem}");
                continue;
            }
            _game = GameData.Open(install);
            _settings.GamePath = dir;
            var v = install.Version;
            bool known = v.Known != null;
            _gameState.Text = $"Exanima {v.Label}" + (known ? " ✓" : " (сборка не проверена)");
            _gameState.Foreground = known ? Ui.Good : Ui.Accent;
            Log.Info("game", $"Игра: {dir}, {v.Label}, сборка Steam {install.SteamBuildId ?? "?"} — только чтение");
            break;
        }
        if (_game == null)
        {
            _gameState.Text = "Игра не найдена";
            _gameState.Foreground = Ui.Bad;
            Log.Warn("game", "Exanima не найдена: укажите папку игры — «Игра → Папка игры…» (или переменная ECK_GAME_DIR) — без неё комнату не из чего собрать");
        }
        UpdateGameState();
        _library.SetGame(_game);
        _thumbs.SetGame(_game);
        _assets.SetGame(_game);
        _preview.SetGame(_game);
        LoadOwnModels();
        FollowOwnItems();
    }

    /// <summary>
    /// The default scene: the kit's start room as the game gets it — F5 starts a new game in this same room
    /// (<see cref="StartRoom"/>, <see cref="StartRoomLevel"/>). It is edited like a level of the game; the project's
    /// edited room (levels/startroom.rfc) opens when there is one.
    /// </summary>
    public void NewStartRoom()
    {
        var saved = _project?.FindLevel(StartRoomLevel.ProjectSource) is { } entry ? _project.LevelPath(entry) : null;
        bool opponent = _settings.StartRoomOpponent;
        OpenWithAutosave(StartRoomLevel.ProjectSource, saved, edited =>
        {
            OpenLevelFrom(edited != null && edited != saved ? "Стартовая комната (автосохранение)" : "Стартовая комната",
                (game, globals) => LevelView.LoadStartRoom(game, globals, edited, opponent));
            Log.Info("scene", "Открыта стартовая комната" + (edited != null ? $" ({(edited == saved ? "правка проекта" : "автосохранение")}: {edited})" : ""));
        });
    }

    /// <summary>A start level of the kit's own is open in the view: the island or the room.</summary>
    public bool StartRoomOpen => _level?.IsStartRoom == true;

    /// <summary>The kit's level the game begins in: the open one, else what the project begins with.</summary>
    public AssetPath StartSource => _level is { IsStartRoom: true } open ? open.Path : StartLevels.Of(_project);

    /// <summary>The level a project begins with: the island, or the room when the project has chosen it (or had changed it before there was an island).</summary>
    public void OpenStartLevel()
    {
        if (StartLevels.IsIsland(StartLevels.Of(_project)))
            OpenIsland();
        else
            NewStartRoom();
    }

    /// <summary>One of the two is asked for by name: the project begins with it from now on.</summary>
    private void ChooseStart(AssetPath level)
    {
        if (_project != null)
            StartLevels.Choose(_project, level);
        if (StartLevels.IsIsland(level))
            OpenIsland();
        else
            NewStartRoom();
    }

    /// <summary>
    /// The island (0.9.75): a level of the project like any other. A project that has none gets the kit's, which is put together the first time it is wanted (some seconds, the status line tells how
    /// far it is); without a project one is made for it.
    /// </summary>
    public void OpenIsland()
    {
        if (_game == null)
        {
            NewStartRoom();
            return;
        }
        EckProject project;
        try
        {
            project = EnsureProject();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("island", "Проект для острова не создан", ex);
            NewStartRoom();
            return;
        }
        var saved = Core.Levels.Island.IslandStore.In(project) ? project.LevelPath(project.FindLevel(StartLevels.Island)!) : null;
        OpenWithAutosave(StartLevels.Island, saved, edited =>
        {
            OpenLevelFrom(edited != null && edited != saved ? "Остров (автосохранение)" : "Остров", (game, globals) =>
            {
                // (an island nobody has worked on follows the kit: that of an earlier version makes room for the new one)
                if (edited == null || edited == saved && Core.Levels.Island.IslandStore.Untouched(project))
                    try
                    {
                        Core.Levels.Island.IslandStore.Ready(game, globals, t => Dispatcher.UIThread.Post(() => _status.Text = $"Остров собирается из уровней вашей игры, один раз: {t}…"));
                        Dispatcher.UIThread.Invoke(() => Core.Levels.Island.IslandStore.Lay(game, globals, project));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException && edited != null)
                    {
                        Log.Warn("island", $"Остров в проекте не обновлён: {ex.Message}");
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // another build of the game may have other levels: then the project begins with the room, as before the island
                        Log.Error("island", "Остров не собрать из этой игры — открыта стартовая комната", ex);
                        Dispatcher.UIThread.Post(() => ChooseStart(StartLevels.Room));
                        throw;
                    }
                return LevelView.LoadIsland(game, globals, edited ?? project.LevelPath(project.FindLevel(StartLevels.Island)!));
            });
            Log.Info("scene", "Открыт остров" + (edited != null && edited != saved ? $" (автосохранение: {edited})" : ""));
        });
    }

    private void SetLayer(string layer, bool visible)
    {
        _world.SetLayer(layer, visible);
        _view.Redraw();
    }

    private void SetLayers(bool visible, params string[] layers)
    {
        foreach (var layer in layers)
            _world.SetLayer(layer, visible);
        _view.Redraw();
    }

    private void FreeCameraAtCurrent() => _view.SetFreeCamera(_view.Camera.Clone(), animate: false);

    /// <summary>The free camera where the view is now (the button «Свободная камера»).</summary>
    public void FreeCameraHere() => FreeCameraAtCurrent();

    /// <summary>Even light to see the dark parts of a level (indirect light everywhere): an editor's aid, the game is never this light.</summary>
    public static readonly Vector3 WorkIndirect = new(0.32f);

    /// <summary>The level's own indirect light while the work light is on.</summary>
    private Vector3 _gameIndirect = RenderWorld.DefaultIndirectBase;

    public bool WorkLight { get; private set; }

    public void SetWorkLight(bool on)
    {
        if (on && !WorkLight)
            _gameIndirect = _world.IndirectBase;
        if (!on && WorkLight)
            _world.IndirectBase = _gameIndirect;
        WorkLight = on;
        if (on)
            _world.IndirectBase = WorkIndirect;
        if (_workLightButton != null)
        {
            if (_workLightButton.IsChecked != on)
                _workLightButton.IsChecked = on;
            // bold = on, as the camera buttons show the camera in use
            _workLightButton.FontWeight = on ? FontWeight.Bold : FontWeight.Normal;
        }
        if (_workLightItem != null)
            _workLightItem.IsChecked = on;
        _view.Redraw();
    }

    /// <summary>
    /// A newly opened scene sets its own indirect light: with the work light on it becomes the level's light to return to,
    /// and the work light stays on (the button would show it on otherwise while the scene is lit as in the game).
    /// </summary>
    private void KeepWorkLight()
    {
        if (!WorkLight)
            return;
        _gameIndirect = _world.IndirectBase;
        _world.IndirectBase = WorkIndirect;
    }

    /// <summary>The box round some items of the scene; null — there are none.</summary>
    private static (Vector3 Min, Vector3 Max)? BoxOf(IEnumerable<RenderItem> items)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        bool any = false;
        foreach (var i in items)
        {
            var (a, b) = i.WorldBounds;
            min = Vector3.Min(min, a);
            max = Vector3.Max(max, b);
            any = true;
        }
        return any ? (min, max) : null;
    }

    private void UpdateCameraState()
    {
        _cameraState.Text = _view.ViewTitle + (!_view.FreeCamera || _view.Walking ? ""
            : _characterPoint != null ? "  ·  Num 0 — камера персонажа" : "  ·  в этом уровне нет точки персонажа");
        _characterButton.FontWeight = _view.FreeCamera ? FontWeight.Normal : FontWeight.Bold;
        _freeButton.FontWeight = _view.FreeCamera ? FontWeight.Bold : FontWeight.Normal;
    }

    private void UpdateStats()
    {
        var r = _view.Renderer;
        if (r == null)
            return;
        var loading = (_builder?.Pending ?? 0) + r.PendingUploads;
        _stats.Text = $"{_view.Fps:F0} к/с · объектов в кадре {r.LastVisibleItems} · вызовов {r.LastDrawCalls} · " +
                      $"светильников {r.LastLights}" + (loading > 0 ? $" · загрузка: {loading}" : "");
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        // a running edit tool (G, R) takes its keys wherever the focus is
        if (_view.Tool != null && FocusManager?.GetFocusedElement() is not TextBox && _view.ToolKey(e))
        {
            e.Handled = true;
        }
        // the view's keys (numpad, Home, Shift + `) work wherever the focus is, except while text is typed
        else if (e.Key != Key.None && FocusManager?.GetFocusedElement() is not TextBox && _view.NavigationKey(e))
        {
            e.Handled = true;
        }
        else if (EditKey(e))
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _drag != null)
        {
            EndDrag();
            _status.Text = "Ничего не поставлено.";
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            // Esc: a stroke of the brush is dropped, then the brush goes off, then the selection
            if (_view.Brush is { Stroking: true })
                _view.EndStroke(false);
            else if (BrushOn)
                SetBrush(false);
            else if (GroundOn)
                SetGroundBrush(false);
            else
                Select(null);
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                RunTestCopy();
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
                PlaySaved();
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
                PlayWhole();
            else
                PlayNow();
            e.Handled = true;
        }
        else if (e.Key == Key.N && e.KeyModifiers == KeyModifiers.Control)
        {
            LeaveLevel("открыть начальный уровень", OpenStartLevel);
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            ShowAssets();
            _assets.FocusSearch();
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- objects and properties

    private void RefreshObjects()
    {
        if (_level != null)
        {
            FillLevelList(_level);
            MarkInList(_selectedEntry);
            return;
        }
        var groups = new (string Layer, string Title)[]
        {
            ("character", "Персонаж"), (StartRoom.OpponentLayer, "Существа"), ("objects", "Факелы, предметы, обстановка"),
            ("walls", "Стены и пол"),
        };
        _listSync = true;
        try
        {
            FillObjects(groups);
            // the list was made anew: keep the selected object marked in it
            _objects.SelectedItem = _selected == null ? null : _listShown
                .FirstOrDefault(l => l.Tag is RenderItem t && Related(_selected).Contains(t));
        }
        finally
        {
            _listSync = false;
        }
    }

    private void FillObjects((string Layer, string Title)[] groups)
    {
        var rows = new List<ListRow>();
        foreach (var (layer, title) in groups)
        {
            var items = _world.Items.Where(i => i.Layer == layer).ToList();
            if (items.Count == 0)
                continue;
            bool bodies = layer is "character" or StartRoom.OpponentLayer;
            var people = bodies ? items.GroupBy(i => i.Tag).Select(g => g.First()).ToList() : items;
            rows.Add(GroupRow(title, people.Count));
            if (bodies)
            {
                foreach (var who in people)
                    rows.Add(new ListRow { Text = Label(who), Tag = who, Inset = 8 });
                continue;
            }
            if (layer == "walls")
            {
                rows.Add(new ListRow { Text = $"кусков стен и пола: {items.Count}", Tag = items[0], Inset = 8 });
                continue;
            }
            foreach (var i in items)
                rows.Add(new ListRow { Text = Label(i), Tag = i, Inset = 8 });
        }
        if (_builder?.Problems.Count > 0)
            rows.Add(new ListRow { Text = $"Не загрузилось: {_builder.Problems.Count}", Ink = Ui.Bad });
        SetList(rows);
    }

    public void Select(RenderItem? item, bool fromList = false)
    {
        // a plain choice: one object (a selection of many is made again on top of it, MainWindow.Multi.cs)
        _group.Clear();
        // the character is many parts: highlight all of them
        foreach (var i in _world.Items)
            i.Tint = i.Tint with { W = 0 };
        _selected = item;
        _selectedEntry = item == null ? null : EntryOf(item);
        if (item != null)
        {
            ShowSceneSide();
            foreach (var i in Related(item))
                i.Tint = i.Tint with { W = 1 };
        }
        DrawMarks();
        _view.Redraw();
        ShowProperties(item);
        if (fromList)
            return;
        if (_level != null)
        {
            MarkInList(_selectedEntry);
            return;
        }
        _listSync = true;
        try
        {
            var related = item == null ? [] : Related(item).ToList();
            _objects.SelectedItem = _listShown.FirstOrDefault(l => l.Tag is RenderItem t && related.Contains(t));
        }
        finally
        {
            _listSync = false;
        }
    }

    /// <summary>A body is many parts (and its clothes), a door — its frame and its leaves: all with the same layer and tag go together.</summary>
    private IEnumerable<RenderItem> Related(RenderItem item) =>
        item.Layer is "character" or StartRoom.OpponentLayer
            ? _world.Items.Where(i => i.Layer == item.Layer && Equals(i.Tag, item.Tag))
            : item.Part >= 0 && item.Tag is LevelObject or Eck.Core.Formats.Rfc.RfcPlacement
                ? _world.Items.Where(i => ReferenceEquals(i.Tag, item.Tag))
                : [item];

    /// <summary>What the list calls an object: the game's name of a level object, the marker's title, else the model.</summary>
    private static string Label(RenderItem item) => item.Tag switch
    {
        StartRoom.Marker m => m.Title,
        LevelView.CreatureMarker c => c.Title,
        LevelObject { Trigger: not null } o => o.Label,
        LevelObject o => (o.Title ?? o.Name) + (StartRoom.IsTorch(o.Model) ? " (горит)" : ""),
        Eck.Core.Formats.Rfc.RfcPlacement p => FurnitureTitle(p.Name.Text),
        _ => item.Model.Path.Name,
    };

    private void ShowProperties(RenderItem? item)
    {
        _properties.Children.Clear();
        if (item == null)
        {
            _properties.Children.Add(Ui.Text("Ничего не выбрано. Щёлкните по объекту в 3D-виде или в списке слева.", 13, Ui.Dim));
            AddSkyLine();
            if (_level != null)
                AddTriggerLegend();
            return;
        }
        var (min, max) = item.WorldBounds;
        var size = max - min;
        string what = item.Layer switch
        {
            "character" when _level != null && item.Tag is StartRoom.Marker who => who.Title,
            "character" => "Персонаж",
            StartRoom.OpponentLayer when item.Tag is LevelView.CreatureMarker c => c.Title,
            StartRoom.OpponentLayer => "Существо",
            "walls" => "Кусок стены или пола",
            _ => Label(item),
        };
        _properties.Children.Add(Ui.Text(what, 15, Brushes.White, FontWeight.SemiBold));
        AddEntryDetails(item.Tag is StartRoom.Marker or LevelView.CreatureMarker or LevelObject or Eck.Core.Formats.Rfc.RfcPlacement
            ? item.Tag : _selectedEntry is LevelView.GridEntry g ? g : null);
        _properties.Children.Add(Ui.Text($"Модель: {item.Model.Path}", 12, Ui.Dim));
        if (item.Part >= 0)
            _properties.Children.Add(Ui.Text($"Узел: {item.Model.Parts[item.Part].Name}", 12, Ui.Dim));
        var centre = (min + max) / 2;
        _properties.Children.Add(Ui.Text($"Где (середина модели): x {centre.X:F0}, низ {min.Y:F0}, z {centre.Z:F0} (см)", 13));
        _properties.Children.Add(Ui.Text($"Размер: {size.X / 100:F2} × {size.Y / 100:F2} × {size.Z / 100:F2} м", 13));
        _properties.Children.Add(BlenderButton(SelectedToBlender));
        _properties.Children.Add(Ui.Text("Материалы:", 13, Ui.Accent));
        foreach (var m in item.Model.Materials.Where(m => !m.Hidden))
        {
            _properties.Children.Add(Ui.Text($"• {m.Name}: {(m.MapNames.Length > 0 ? m.MapNames : "без текстур")}" +
                                             (m.TextureName != null ? $" ({m.TextureName})" : ""), 12));
        }
        _properties.Children.Add(Ui.Button("Показать в 3D-виде  (Num .)", () => _view.FrameSelection()));
        AddEditControls(_selectedEntry);
    }

    // ---------------------------------------------------------------- help

    private void ShowControls() => Info("Управление камерой",
        "Управление — как в Блендере.\n\n" +
        "Мышь:\n" +
        "• средняя кнопка — вращать вид вокруг его центра;\n" +
        "• Shift + средняя — сдвигать вид; Ctrl + средняя (вверх-вниз) — ближе и дальше;\n" +
        "• колесо — ближе и дальше; Ctrl + колесо — в стороны, Shift + колесо — вверх и вниз;\n" +
        "• Alt + щелчок средней — поставить центр вида в точку под указателем;\n" +
        "• левая кнопка — выбрать объект, Esc — снять выбор.\n\n" +
        "Правка уровня игры (как в Блендере):\n" +
        "• потяните объект левой кнопкой — он поедет по полу; G — двигать выбранное за мышью: X / Z — только по оси, Y — по высоте, " +
        "Ctrl — шагами по 10 см; левая кнопка или Enter — поставить, правая или Esc — вернуть;\n" +
        "• R — повернуть вокруг вертикали (Ctrl — по 15°); Shift + D — копия; Del или X — удалить;\n" +
        "• Ctrl + Z — отменить, Ctrl + Shift + Z — вернуть; Ctrl + S — сохранить уровень в проект (файлы игры не меняются);\n" +
        "• новое — из «Библиотеки» слева: перетащите плитку в сцену (или двойной щелчок).\n" +
        "• персонажа (себя) двигайте так же: игра по F5 начнётся там, где он стоит.\n\n" +
        "Цифровая клавиатура:\n" +
        "• Num 0 (и Num 1) — камера персонажа, как в игре; колесо в ней — ближе и дальше, как в игре;\n" +
        "• Num 7 — сверху, Num 3 — справа, с Ctrl — с обратной стороны; Ctrl + Num 1 — сзади; Num 9 — с обратной стороны;\n" +
        "• Num 4 6 8 2 — повернуть на 15°, с Ctrl — сдвинуть;\n" +
        "• Num 5 — перспектива или ортография; Num . — к выбранному объекту; Num + и Num − — ближе и дальше;\n" +
        "• Home — вся сцена.\n\n" +
        "Прогулка (Shift + `): мышь — взгляд, W A S D или стрелки — идти, Q / E — вниз / вверх, Shift — быстрее, колесо — скорость. " +
        "Левая кнопка или Enter — остаться в новом месте, правая или Esc — вернуться.\n\n" +
        "Облёт: зажмите правую кнопку мыши — взгляд за мышью, W A S D — лететь, Q / E — вниз / вверх, Shift — быстрее, колесо — скорость.\n\n" +
        "В правом верхнем углу вида — кнопки навигации: шар осей (потяните — вращение; щелчок по оси — вид с этой стороны), " +
        "ближе-дальше, сдвиг, камера персонажа, перспектива.\n\n" +
        "«Вид → Навигация»: вращать вокруг точки под указателем, приближать к указателю, Alt + левая кнопка вместо средней (для ноутбука).");

    private HotkeysWindow? _hotkeys;

    /// <summary>Opens (or brings forward) «Справка → Горячие клавиши».</summary>
    public HotkeysWindow ShowHotkeys()
    {
        if (_hotkeys is { IsVisible: true })
        {
            _hotkeys.Activate();
            return _hotkeys;
        }
        _hotkeys = new HotkeysWindow();
        if (Program.SelfTestDir != null)
        {
            _hotkeys.WindowStartupLocation = WindowStartupLocation.Manual;
            _hotkeys.Position = new PixelPoint(-20000, -20000);
            Ui.Quiet(_hotkeys);
        }
        GameLook.Dress(_hotkeys);
        _hotkeys.Closed += (_, _) => _hotkeys = null;
        _hotkeys.Show(this);
        return _hotkeys;
    }

    private void ShowAbout() => Info("О программе",
        $"Exanima Creation Kit {KitInfo.Version} — неофициальный редактор и набор для модов Exanima.\n" +
        "Игра только читается: её файлы не меняются. Новый редактор: Avalonia + OpenGL.");

    public void Info(string title, string text)
    {
        var w = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
            Content = new Border
            {
                Padding = new Thickness(16),
                Child = Ui.Column(12, Ui.Text(text, 13), Ui.Button("Закрыть", () => { })),
            },
        };
        if (((Border)w.Content).Child is StackPanel { Children: [_, Button close] })
        {
            // a compact button, as the game's
            close.HorizontalAlignment = HorizontalAlignment.Center;
            close.MinWidth = 120;
            close.Click += (_, _) => w.Close();
        }
        Ui.Quiet(w).ShowDialog(this);
    }
}
