using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Levels of the game in the main 3D view: «Файл → Открыть уровень игры» or «Открыть в 3D-виде» of the resource
/// browser (editing them: MainWindow.Edit.cs). The list on the left shows the level's contents by groups; things
/// without a model in the view (triggers, logic) are chosen there and framed by the camera.
/// </summary>
public sealed partial class MainWindow
{
    private LevelView.Level? _level;
    private LevelObjects.Globals? _globals;
    /// <summary>What is chosen when it has no model in the view (a trigger, a logic object); else the chosen item's entry.</summary>
    private object? _selectedEntry;
    private (Vector3 Feet, float Yaw)? _characterPoint = (StartRoom.CharacterFeet, StartRoom.CameraYaw);
    private StartRoom.Marker? _levelCharacter;
    private readonly Dictionary<object, ListRow> _rows = new();
    private bool _showTriggers = true, _levelLoaded;
    private MenuItem? _levelsMenu, _sceneLevelsMenu;

    /// <summary>The game level open in the view; null — the start room.</summary>
    public LevelView.Level? OpenedLevel => _level;
    public bool LevelLoaded => _levelLoaded;
    public object? SelectedEntry => _selectedEntry;
    public IReadOnlyDictionary<object, ListRow> LevelRows => _rows;
    public double LastListMs { get; private set; }
    /// <summary>The scene's list on the left (the self-test chooses rows in it as the user would).</summary>
    public ListBox ObjectList => _objects;
    public IEnumerable<Control> PropertyLines => _properties.Children;

    /// <summary>The levels of the game in «Файл → Открыть уровень игры» and «Сцена → Открыть уровень игры» (once the resource list is read).</summary>
    private void FillLevelsMenu()
    {
        foreach (var menu in new[] { _levelsMenu, _sceneLevelsMenu })
        {
            if (menu == null)
                continue;
            menu.Items.Clear();
            var levels = _assets.Catalog?.Items.Where(a => a.IsLevel).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (levels == null || levels.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = _game == null ? "Игра не найдена" : "Уровней не найдено", IsEnabled = false });
                continue;
            }
            foreach (var a in levels)
            {
                var path = a.Path;
                menu.Items.Add(Ui.Hinted(Path.GetFileNameWithoutExtension(a.Name), ShortHint(a.Name), () => OpenLevel(path)));
            }
        }
    }

    /// <summary>A few words on where a level is seen in the game (only what the kit has checked is said firmly).</summary>
    public static string ShortHint(string entry)
    {
        var n = Path.GetFileNameWithoutExtension(entry).ToLowerInvariant();
        return n switch
        {
            "menuscene" => "фон главного меню",
            "exanima01" => "начало сюжета",
            _ when n.StartsWith("arena") => "арена",
            _ when n.StartsWith("exanima") => "сюжет",
            _ => "",
        };
    }

    /// <summary>
    /// Opens a level of the game in the view: its walls and floors, furniture, doors, chests, items, mechanisms,
    /// creatures, lights and trigger frames — the project's edited version when it has one. The camera starts as the
    /// game's at the level's start point. Unsaved edits of the open level are asked about first.
    /// </summary>
    public void OpenLevel(AssetPath path) => LeaveLevel("открыть другой уровень", () => OpenLevelNow(path));

    private void OpenLevelNow(AssetPath path)
    {
        var saved = _project?.FindLevel(path) is { } entry ? _project.LevelPath(entry) : null;
        var name = Path.GetFileNameWithoutExtension(path.Entry);
        OpenWithAutosave(path, saved, edited =>
            OpenLevelFrom(edited == null ? $"Уровень {name}" : edited == saved ? $"Уровень {name} (ваша правка)" : $"Уровень {name} (автосохранение)",
                (game, globals) => LevelView.Load(game, path, globals, edited)));
    }

    /// <summary>
    /// The kit's test level «Creation Kit — Systems Test Facility» in the view, read-only (built from the game the same
    /// way F5 builds it for the test copy); F5 then offers to run it.
    /// </summary>
    public void OpenFacility() => LeaveLevel("открыть тестовый уровень", () =>
        OpenLevelFrom($"Тестовый уровень «{TestFacilityLevel.Title}»", (game, globals) =>
        {
            var facility = TestFacilityLevel.Build(game, globals);
            foreach (var n in facility.Notes)
                Log.Warn("facility", n);
            return new LevelView.Level(StoryStart.Level, facility.Level, facility.Objects.ToList(), LevelCreatures.Read(facility.Level))
            {
                Title = TestFacilityLevel.Title,
                Facility = facility,
            };
        }));

    /// <summary>The test level is open in the view.</summary>
    public bool FacilityOpen => _level?.Facility != null;

    private void OpenLevelFrom(string title, Func<GameData, LevelObjects.Globals, LevelView.Level> read)
    {
        // the camera of the level that goes
        KeepWorkspace();
        _builder?.Cancel();
        ResetEditing();
        _world.Clear();
        _selected = null;
        _selectedEntry = null;
        _level = null;
        _levelLoaded = false;
        _levelCharacter = null;
        _characterPoint = null;
        ForgetWalk();
        _rows.Clear();
        _sceneTitle = title;
        ShowProperties(null);
        SetList([new ListRow { Text = "Уровень читается…", Ink = Ui.Dim }]);
        ShowAssets(false);
        var builder = _builder = new WorldBuilder(_world, _library);
        var started = Stopwatch.StartNew();
        builder.Changed += () =>
        {
            SyncPending();
            KeepGroupsHidden();
            FollowGround();
            _view.Redraw();
            if (!_levelLoaded && _level != null && builder.Pending == 0)
                LevelFinished(builder, started.Elapsed);
        };
        if (_game == null)
        {
            _status.Text = "Игра не найдена — уровень не из чего собрать.";
            return;
        }
        _status.Text = $"{_sceneTitle}: читаю…";
        var globals = _globals;
        // a project just opened: its own models get ready first, the level's things may be made of them
        var own = _ownReady.Task;
        builder.Load(_sceneTitle, game =>
        {
            own.Wait(TimeSpan.FromSeconds(60));
            globals ??= LevelObjects.Globals.Load(game);
            return new LevelRead(read(game, globals), globals);
        }, r =>
        {
            _globals = r.Globals;
            var level = _level = r.Level;
            AttachDocument(level);
            int unseen = LevelView.Build(builder, _world, level, _showTriggers);
            ApplySky();
            DrawMarks();
            KeepWorkLight();
            PutCharacter(level, builder);
            if (_characterPoint != null)
            {
                _view.ToCharacterCamera(animate: false);
            }
            else if (LevelView.Bounds(level) is { } box)
            {
                _view.Frame(box.Min, box.Max, animate: false);
            }
            TakeView(level);
            FillLevelList(level);
            ShowOpponentTick();
            ShowProperties(null);
            RefreshWalk();
            int triggers = level.Triggers.Count();
            if (StartLevels.IsIsland(level.Path))
            {
                _status.Text = $"{_sceneTitle}: 384 × 384 м моря и суши, обстановки {level.Placements.Count:N0}, вещей {level.Objects.Count - triggers - unseen:N0}, существ {level.Creatures.Count}. " +
                               "F5 — новая игра начнётся на берегу. Крыши вблизи тают, как в игре (Вид → Крыши домов). " + EditHint;
                Log.Info("scene", $"Остров открыт: обстановки {level.Placements.Count}, объектов {level.Objects.Count}, существ {level.Creatures.Count}, триггеров {triggers}");
                return;
            }
            if (level.IsStartRoom)
            {
                _status.Text = $"{_sceneTitle}{(level.EditedFile != null && !FromAutosave(level) ? " (ваша правка из проекта)" : "")}: комната 18 × 18 м из стен и пола игры, " +
                               $"факелы на стенах, оружие и щиты на полу, существ {level.Creatures.Count}" +
                               ". F5 — новая игра начнётся в ней. " + EditHint;
                return;
            }
            _status.Text = $"{_sceneTitle}: обстановки {level.Placements.Count:N0}, объектов уровня {level.Objects.Count - triggers - unseen:N0}, " +
                           $"существ {level.Creatures.Count}, триггеров {triggers}, без модели {unseen}, светильников {_world.Lights.Count}. " +
                           "Модели подгружаются… " +
                           (level.Facility != null ? "F5 — запустить этот уровень в игре."
                               : level.Document != null ? (FromAutosave(level) ? "Открыто автосохранение — в проект ещё не сохранено (Ctrl + S). "
                                   : level.EditedFile != null ? "Открыта ваша правка из проекта. " : "") + EditHint
                               : "Только просмотр.");
            Log.Info("scene", $"Открыт уровень {level.Path}: обстановки {level.Placements.Count}, объектов {level.Objects.Count}, " +
                              $"существ {level.Creatures.Count}, триггеров {triggers}");
        });
    }

    private static bool FromAutosave(LevelView.Level level) =>
        level.EditedFile != null && level.EditedFile.StartsWith(AutosaveDir, StringComparison.OrdinalIgnoreCase);

    private sealed record LevelRead(LevelView.Level Level, LevelObjects.Globals Globals);

    private const string EditHint = "Правка: выберите объект — G двигать (или тяните мышью), R повернуть, Del удалить, Shift+D копия, " +
                                    "Ctrl+Z отменить, Ctrl+S сохранить в проект; добавлять — из «Библиотеки» слева.";

    private void LevelFinished(WorldBuilder builder, TimeSpan took)
    {
        _levelLoaded = true;
        if (_level is not { } level)
            return;
        int items = _world.Items.Count(i => i.Layer != "walls" && i.Layer != LevelView.Terrain && i.Layer != "character" && i.Layer != LevelView.Creatures);
        _status.Text = $"{_sceneTitle}: загружено за {took.TotalSeconds:F0} с — кусков стен и пола {builder.WallPieces:N0}" +
                       (builder.TerrainTiles > 0 ? $", участков земли {builder.TerrainTiles:N0}" : "") + $", моделей объектов {items:N0}, " +
                       $"существ {level.Creatures.Count}, триггеров {level.Triggers.Count()}, светильников {_world.Lights.Count}" +
                       (builder.Problems.Count > 0 ? $", не загрузилось {builder.Problems.Count} (см. журнал)" : "") +
                       ". " + (level.Document != null ? EditHint : "Только просмотр.") + " Home — весь уровень, Num 0 — камера персонажа.";
        foreach (var p in builder.Problems.Take(10))
            Log.Warn("scene", p);
        if (builder.Problems.Count > 10)
            Log.Warn("scene", $"…и ещё {builder.Problems.Count - 10}");
        Log.Info("scene", $"{level.Path}: загружено за {took.TotalSeconds:F1} с, кусков стен {builder.WallPieces}, участков земли {builder.TerrainTiles} " +
                          $"({builder.TerrainTriangles:N0} треугольников), объектов в виде {_world.Items.Count}");
    }

    // ---------------------------------------------------------------- the list

    /// <summary>A group's title row: a click folds or unfolds the group (MainWindow.SceneList.cs).</summary>
    private ListRow GroupRow(string title, int count, bool menu = false)
    {
        ListRow row = null!;
        row = new ListRow { Text = title, Tag = new ListGroup(title, count), Menu = menu ? () => KindGroupMenu(row) : null };
        return row;
    }

    /// <summary>
    /// The level's contents by groups, made once (the models arriving later do not remake it). The user's own groups
    /// come first (inner ones under theirs); an object of an own group is listed there and not under its kind.
    /// </summary>
    private void FillLevelList(LevelView.Level level)
    {
        var sw = Stopwatch.StartNew();
        _rows.Clear();
        var rows = new List<ListRow>();
        var own = _doc != null ? GroupsNow() : null;
        // the rows of the objects of own groups, by record: put under their groups at the end
        var grouped = new Dictionary<object, (object Tag, string Text, IBrush? Mark)>(ReferenceEqualityComparer.Instance);
        bool InOwn(object tag, string text, IBrush? mark)
        {
            if (own == null || own.Count == 0 || RecordOfEntry(tag) is not { } r || own.GroupOf(r) == null || !_doc!.Contains(r))
                return false;
            grouped[r] = (tag, text, mark);
            return true;
        }
        void Row(object tag, string text, IBrush? mark = null)
        {
            var row = new ListRow { Text = text, Tag = tag, Mark = mark, Inset = 8, Menu = MenuOf(tag) };
            _rows[tag] = row;
            rows.Add(row);
        }
        // a kind's title and its rows, without the objects of own groups (no title when all of them are in groups)
        void Kind(string title, IEnumerable<(object Tag, string Text, IBrush? Mark)> items)
        {
            var left = items.Where(i => !InOwn(i.Tag, i.Text, i.Mark)).ToList();
            if (left.Count == 0)
                return;
            rows.Add(GroupRow(title, left.Count, menu: _doc != null));
            foreach (var (tag, text, mark) in left)
                Row(tag, text, mark);
        }

        if (_levelCharacter is { } who)
        {
            rows.Add(GroupRow("Персонаж", 1));
            Row(who, who.Title);
        }
        Kind("Существа", level.Markers.Select(m => ((object)m, m.Title, TieMark(m))));
        var shown = level.Objects.Where(LevelView.Shows).ToList();
        foreach (var (layer, title) in new[]
                 {
                     (LevelView.Doors, "Двери, решётки, ворота"), (LevelView.Containers, "Хранилища"),
                     (LevelView.Mechanisms, "Механизмы"), (LevelView.Items, "Предметы"),
                 })
        {
            Kind(title, shown.Where(o => LevelView.LayerOf(o) == layer)
                .Select(o => ((object)o, o.Label + (o.Detail != null ? $" — {o.Detail}" : ""), (IBrush?)null)));
        }
        Kind("Триггеры (рамки)", level.Triggers.Select(o => ((object)o, o.Label, (IBrush?)TriggerMark(o))));
        Kind("Без модели: логика", level.WithoutModel.Select(o =>
            ((object)o, o.Label + (o.BuiltFromParts ? " — собирается из частей, рецепта нет" : " — логика"), (IBrush?)null)));
        Kind("Свет", LevelView.LightsOf(level).Select(n => ((object)n, LightText(n), (IBrush?)LightMark(n))));
        Kind("Обстановка", level.Placements.Select(p => ((object)p, FurnitureTitle(p.Name.Text), (IBrush?)null)));
        if (level.Grid is { } grid)
        {
            rows.Add(GroupRow("Стены и пол", 1));
            Row(grid, grid.Title);
        }
        if (own != null && own.Count > 0)
            rows.InsertRange(rows.FindIndex(r => r.Tag is ListGroup) is var first and >= 0 ? first : rows.Count, OwnGroupRows(own, grouped));
        SetList(rows);
        LastListMs = sw.Elapsed.TotalMilliseconds;
        // the library's creatures are this level's
        if (_palette.Section.Title == CreaturesSection && (!ReferenceEquals(_creaturesOf.Doc, _doc) || _creaturesOf.Count != (_doc?.CreatureBase?.Entries.Count ?? 0)))
            RefreshPalette();
        KeepGroupsHidden();
    }

    private Func<ContextMenu>? MenuOf(object tag) => tag is LevelView.CreatureMarker { Record: { } } marker ? () => CreatureMenu(marker) : null;

    /// <summary>The own groups' titles (inner ones under theirs, set in by their depth) and the rows of their objects.</summary>
    private List<ListRow> OwnGroupRows(Eck.Core.Levels.SceneGroups own, Dictionary<object, (object Tag, string Text, IBrush? Mark)> grouped)
    {
        var rows = new List<ListRow>();
        foreach (var g in own.All)
        {
            int depth = g.Depth;
            double inset = 14 * depth;
            int count = own.MembersDeep(g).Count(grouped.ContainsKey);
            rows.Add(new ListRow { Text = g.Name, Tag = new ListGroup(g.Name, count, depth, g), Inset = inset, Menu = () => OwnGroupMenu(g) });
            foreach (var r in g.Members)
            {
                if (!grouped.TryGetValue(r, out var it))
                    continue;
                var row = new ListRow { Text = it.Text, Tag = it.Tag, Mark = it.Mark, Inset = inset + 8, Menu = MenuOf(it.Tag) };
                _rows[it.Tag] = row;
                rows.Add(row);
            }
        }
        return rows;
    }

    private static IBrush TriggerMark(LevelObject o)
    {
        var c = LevelView.TriggerColour(o.Trigger!.Kind);
        return new SolidColorBrush(Color.FromRgb((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255)));
    }

    /// <summary>The level's entry a model of the view stands for (all wall pieces — the grid's one row).</summary>
    private object? EntryOf(RenderItem item) =>
        item.Layer == "walls" && _level?.Grid is { } grid ? grid : item.Tag;

    /// <summary>Chooses an entry of the level's list: its model when the view has one, else the entry itself.</summary>
    /// <summary>Chooses an entry of the level as a click in the view would (the self-test).</summary>
    public void SelectEntry(object entry) => SelectEntry(entry, fromList: false);

    private void SelectEntry(object entry, bool fromList)
    {
        _group.Clear();
        var item = entry is LevelView.GridEntry
            ? _world.Items.FirstOrDefault(i => i.Layer == "walls")
            : _world.Items.FirstOrDefault(i => Equals(i.Tag, entry));
        if (item != null)
        {
            Select(item, fromList);
            return;
        }
        foreach (var i in _world.Items)
            i.Tint = i.Tint with { W = 0 };
        _selected = null;
        _selectedEntry = entry;
        ShowSceneSide();
        DrawMarks();
        _view.Redraw();
        ShowEntryProperties(entry);
        if (!fromList)
            MarkInList(entry);
    }

    private void MarkInList(object? entry)
    {
        _listSync = true;
        try
        {
            _objects.SelectedItem = entry != null && _rows.TryGetValue(entry, out var row) && _listShown.Contains(row) ? row : null;
        }
        finally
        {
            _listSync = false;
        }
    }

    private void SetTriggers(bool visible)
    {
        _showTriggers = visible;
        DrawMarks();
        _view.Redraw();
    }

    // ---------------------------------------------------------------- properties

    /// <summary>Properties of an entry that has no model in the view (a trigger, a logic object, a model still loading).</summary>
    private void ShowEntryProperties(object entry)
    {
        _properties.Children.Clear();
        _properties.Children.Add(Ui.Text(EntryTitle(entry), 15, Brushes.White, FontWeight.SemiBold));
        AddEntryDetails(entry);
        _properties.Children.Add(Ui.Button("Показать в 3D-виде  (Num .)", () => _view.FrameSelection()));
        AddEditControls(entry);
    }

    private static string EntryTitle(object? entry) => entry switch
    {
        StartRoom.Marker m => m.Title,
        LevelView.CreatureMarker c => c.Title,
        LevelObject o => o.Label,
        RfcPlacement p => FurnitureTitle(p.Name.Text),
        LevelView.GridEntry g => g.Title,
        RfcNode => "Свет уровня",
        _ => "",
    };

    /// <summary>What the level (or the start room) says about an entry, as lines of the properties panel.</summary>
    private void AddEntryDetails(object? entry)
    {
        void Line(string text, IBrush? colour = null) => _properties.Children.Add(Ui.Text(text, 12, colour));
        switch (entry)
        {
            case StartRoom.Marker m:
                Line(m.Details);
                break;
            case LevelView.CreatureMarker c:
            {
                Line(c.Details);
                var p = c.Position;
                Line($"Запись: x {p.X:F0}, y {p.Y:F0}, z {p.Z:F0} (см), угол {c.Yaw * 180 / MathF.PI:F0}°", Ui.Dim);
                break;
            }
            case LevelObject o:
            {
                Line($"Объект уровня №{o.Index + 1}: шаблон «{o.Name}», {o.CategoryText}" +
                     (o.Title != null && !o.Title.Equals(o.Name, StringComparison.OrdinalIgnoreCase) ? $"; в игре — «{o.Title}»" : ""));
                if (o.Detail != null)
                    Line(o.Detail);
                if (!o.TemplateFound)
                    Line("Шаблон не найден ни в базе уровня, ни в objdb.rdb.", Ui.Bad);
                if (o.BuiltFromParts)
                    Line($"Игра собирает его из деталей по рецепту {o.Model} (Factories.rpk). Детали, материалы и краски — ниже, «Вид».", Ui.Dim);
                else if (!o.HasModel && o.Trigger == null)
                    Line("Модели нет: объект логики, в игре невидим.", Ui.Dim);
                if (o.Trigger is { } t)
                {
                    Line($"Триггер — {TriggerPurpose(t.Kind)}. Объём {2 * t.Size.X / 100:0.##} × {2 * t.Size.Y / 100:0.##} × {2 * t.Size.Z / 100:0.##} м, " +
                         $"флаги 0x{t.Flags:X}, a = {t.A}, b = {t.B}" +
                         (t.Kind is TriggerKind.Exit or TriggerKind.Arrival && LevelObjects.LevelName(t.B) is { } to ? $" (уровень {to})" : ""));
                    if (t.Script.Length > 0)
                        _properties.Children.Add(Ui.Text("Скрипт: " + t.Script, 12, Brushes.White));
                }
                var p = o.Position;
                Line($"Точка: x {p.X:F0}, y {p.Y:F0}, z {p.Z:F0} (см)", Ui.Dim);
                break;
            }
            case RfcPlacement placed when _own.Find(placed.Name.Text) != null:
                Line("Своя модель проекта: в игре стоит как обстановка.");
                break;
            case RfcPlacement:
                Line("Обстановка уровня (библиотека Objlib): стоит там, где её поставил уровень.");
                break;
            case LevelView.GridEntry:
                Line("Стены, пол и колонны клеток сетки уровня: игра собирает их из наборов кусков (gews_*, gefs_*). Потолки не показаны.");
                break;
            case RfcNode light:
                AddLightDetails(light);
                break;
        }
    }

    private static string TriggerPurpose(TriggerKind kind) =>
        LevelView.TriggerLegend.FirstOrDefault(l => l.Kind == kind).Text ?? "другое";

    /// <summary>With nothing chosen in a level: what the colours of the frames mean.</summary>
    private void AddTriggerLegend()
    {
        _properties.Children.Add(Ui.Text("Рамки триггеров (невидимых в игре объёмов):", 13, Ui.Accent));
        foreach (var (kind, text) in LevelView.TriggerLegend)
        {
            var c = LevelView.TriggerColour(kind);
            _properties.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new Border
                    {
                        Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
                        Background = new SolidColorBrush(Color.FromRgb((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255))),
                    },
                    Ui.Text(text, 12),
                },
            });
        }
        _properties.Children.Add(Ui.Text("Триггеры выбираются в списке слева (группа «Триггеры»); «Вид → Рамки триггеров» прячет их.", 12, Ui.Dim));
    }
}
