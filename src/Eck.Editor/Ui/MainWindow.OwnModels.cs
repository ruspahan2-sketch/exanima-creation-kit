using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Mods;
using Eck.Core.Physics;
using Eck.Core.Projects;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// Own models of the project (spec §5.2, 0.9.48): a file of another program (OBJ, glTF, FBX) or a simple shape becomes
/// furniture of the level — «Объекты → Своя модель из файла…», «Простая форма»; its sizes and materials are in the
/// properties of the placed object. The models live in the project (<see cref="OwnModels"/>), every level may use them.
/// </summary>
public sealed partial class MainWindow
{
    private OwnModelSet _own = new();
    /// <summary>What the project's models are called, by their names in the game: the scene list and the titles say it.</summary>
    private static IReadOnlyDictionary<string, string> _ownTitles = new Dictionary<string, string>();
    private int _ownTurn;
    /// <summary>The materials of the last shape: the next one starts with them.</summary>
    private (string Sides, string Top) _lastMaterials = (GameMaterials.Default, GameMaterials.Default);

    /// <summary>The project's own models as they are now (the self-test reads them).</summary>
    public OwnModelSet OwnModelList => _own;
    /// <summary>The models are being built for the view.</summary>
    public bool OwnModelsBusy { get; private set; }
    /// <summary>Done when the models of the project are where the view looks for them: a level that is opened waits for it.</summary>
    private TaskCompletionSource _ownReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string FurnitureTitle(string name) => _ownTitles.GetValueOrDefault(name) ?? name;

    // ---------------------------------------------------------------- the menu

    private MenuItem OwnModelItem() => Ui.Hinted("Своя модель из файла…", "OBJ, glTF (.glb), FBX — из Блендера и других программ", () => _ = AddOwnModelDialog());

    private MenuItem ShapesMenu() => Ui.Menu("Простая форма",
        ShapeKind.All.Select(s => (Control)Ui.Hinted(s.Title, s.Hint, () => AddShape(s.Kind))).ToArray());

    private async Task AddOwnModelDialog()
    {
        if (await PickModelFile("Своя модель: файл OBJ, glTF или FBX") is { } file)
            AddOwnModel(file);
    }

    private async Task<string?> PickModelFile(string title)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T(title), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Модели (Blender, GLB, glTF, FBX, OBJ)")) { Patterns = ModelFiles.Extensions.Select(e => "*" + e).ToList() }],
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    /// <summary>
    /// Takes a model file into the project and puts it into the open level. Reading goes on a worker; what went wrong is told in
    /// the status line and nothing is kept.
    /// </summary>
    public void AddOwnModel(string file)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не найдена — своей модели не из чего взять материалы.";
            return;
        }
        var project = EnsureProject();
        _status.Text = $"Читаю «{Path.GetFileName(file)}»…";
        var notes = new List<string>();
        OwnModelsBusy = true;
        Task.Run(() => OwnModels.Import(game, project, file, notes)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            OwnModelsBusy = false;
            if (t.Exception?.GetBaseException() is { } ex)
            {
                _status.Text = $"«{Path.GetFileName(file)}»: {ex.Message}";
                Log.Warn("models", _status.Text);
                return;
            }
            var model = t.Result;
            LoadOwnModels(() => PutOwnModel(model, notes));
        }));
    }

    /// <summary>
    /// A new simple shape with its usual sizes, put into the open level at <paramref name="at"/> (null — the middle of the view)
    /// and chosen: the sizes are in the properties. Returns why not.
    /// </summary>
    public string? AddShape(string kind, Vector3? at = null)
    {
        if (_game is not { } game)
            return _status.Text = "Игра не найдена — форму не из чего сделать.";
        try
        {
            var model = OwnModels.AddShape(game, EnsureProject(), ShapeSizes.Default(kind), _lastMaterials.Sides, _lastMaterials.Top);
            _status.Text = $"Делаю: {model.Shape!.Describe()}…";
            LoadOwnModels(() => PutOwnModel(model, [], at));
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            return _status.Text = "Форма не сделана: " + ex.Message;
        }
    }

    private void PutOwnModel(OwnModel model, List<string> notes, Vector3? at = null)
    {
        var path = new AssetPath(GameData.OwnModels, model.Name);
        if (_game?.FindEntry(path) == null)
            return; // told by LoadOwnModels
        if (_doc == null)
        {
            ShowAssets();
            _assets.Reveal(path);
            _status.Text = $"Своя модель «{model.Title}» — в проекте, в «Библиотеке», раздел «Своё». Откройте уровень, чтобы поставить её.";
            return;
        }
        AddToLevel(path, at);
        // the notes stay to be read: the placing says its own line first
        if (notes.Count > 0)
            Dispatcher.UIThread.Post(() => _status.Text += " " + string.Join(". ", notes) + ".", DispatcherPriority.Background);
    }

    // ---------------------------------------------------------------- the models as the view shows them

    /// <summary>
    /// Reads the project's own models and builds them as for the game, on a worker; then the resources list and the placed
    /// objects show them as they are now. <paramref name="then"/> runs at the end, when no newer change came meanwhile.
    /// </summary>
    private void LoadOwnModels(Action? then = null)
    {
        int turn = ++_ownTurn;
        var (game, project) = (_game, _project);
        if (_ownReady.Task.IsCompleted)
            _ownReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _own = project == null ? new OwnModelSet() : OwnModels.Load(project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            _own = new OwnModelSet();
            _status.Text = $"{OwnModels.File} не читается: {ex.Message}";
            Log.Warn("models", _status.Text);
        }
        _ownTitles = _own.Models.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Title, StringComparer.OrdinalIgnoreCase);
        if (game == null || _own.Models.Count == 0 && game.OwnPackages.Count == 0)
        {
            OwnModelsBusy = false;
            _ownReady.TrySetResult();
            then?.Invoke();
            return;
        }
        OwnModelsBusy = true;
        Task.Run(() => project == null ? OwnFiles.None : OwnModels.BuildAll(game, project)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (turn != _ownTurn || game != _game)
                return;
            OwnModelsBusy = false;
            if (t.Exception?.GetBaseException() is { } ex)
            {
                _ownReady.TrySetResult();
                _status.Text = "Свои модели не собраны: " + ex.Message;
                Log.Error("models", "Свои модели не собраны", ex);
                return;
            }
            var changed = OwnModels.Put(game, t.Result);
            _ownReady.TrySetResult();
            _assets.RefreshOwn(game, n => _ownTitles.GetValueOrDefault(n));
            RefreshPalette();
            _preview.RefreshOwn();
            FollowOwnModels(changed);
            if (t.Result.Problems.Count > 0)
                _status.Text = "Своя модель: " + string.Join("; ", t.Result.Problems);
            then?.Invoke();
            RefreshSelectionPanel();
        }));
    }

    /// <summary>The placed objects of changed models get the new ones; the level itself does not change.</summary>
    private void FollowOwnModels(IReadOnlyList<string> changed)
    {
        if (_level == null || _builder == null || changed.Count == 0 || _game == null)
            return;
        var names = new HashSet<string>(changed, StringComparer.OrdinalIgnoreCase);
        foreach (var p in _level.Placements.Where(p => names.Contains(p.Name.Text)).ToList())
        {
            foreach (var item in _world.Items.Where(i => ReferenceEquals(i.Tag, p)).ToList())
            {
                if (ReferenceEquals(_selected, item))
                    _selected = null;
                RemoveItem(item);
            }
            if (_game.FurniturePath(p.Name.Text).Package.Equals(GameData.OwnModels, StringComparison.OrdinalIgnoreCase))
            {
                _builder.AddFurniture(p);
                _syncEntries.Add(p);
            }
        }
        // the project's own items may have such a model (0.9.49)
        if (_globals is { } globals)
        {
            var level = _level.File;
            var templates = level.ObjectDb?.Templates is { } t && t.Length > 0 ? RdbDatabase.Parse(t) : null;
            RedrawThings(r => (r & 0xC0000000) != 0x40000000 && LoadedPart.Of(r, RdbPart.Item, templates, globals.Database) is { Length: >= 16 } item && names.Contains(RdbDatabase.Text16(item)));
        }
        _world.Touch();
        _view.Redraw();
        RefreshWalk();
    }

    // ---------------------------------------------------------------- the properties

    /// <summary>A change of a model's settings: into the project, the view and the history of the open level (Ctrl+Z).</summary>
    private void ChangeOwnModel(OwnModel model, Action<OwnModel> change, string text)
    {
        if (_project is not { } project)
            return;
        var before = model.Clone();
        var after = model.Clone();
        change(after);
        if (after.Shape?.Problem() is { } bad)
        {
            _status.Text = bad + ".";
            RefreshSelectionPanel();
            return;
        }
        void Put(OwnModel m)
        {
            try
            {
                OwnModels.Update(project, m.Clone());
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                _status.Text = "Своя модель не изменена: " + ex.Message;
                return;
            }
            LoadOwnModels();
        }
        _status.Text = $"«{model.Title}»: {text}. Ctrl + Z — отменить.";
        if (_doc is { } doc)
            doc.Beside($"«{model.Title}»: {text}", undo => Put(undo ? before : after));
        else
            Put(after);
    }

    /// <summary>The block «Своя модель» of a placed own model: its sizes or file, its materials.</summary>
    private void AddOwnModelControls(RfcPlacement p)
    {
        if (_own.Find(p.Name.Text) is not { } model || _game is not { } game)
            return;
        var title = Ui.Text("Своя модель", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 6, 0, 2);
        _properties.Children.Add(title);
        var shown = _library.TryGet(new AssetPath(GameData.OwnModels, model.Name));
        var size = shown == null ? "" : $", {shown.BoundsMax.X - shown.BoundsMin.X:0} × {shown.BoundsMax.Y - shown.BoundsMin.Y:0} × {shown.BoundsMax.Z - shown.BoundsMin.Z:0} см, " +
                                        $"{shown.Data?.TriangleCount ?? 0:N0} {ModBuilder.Plural(shown.Data?.TriangleCount ?? 0, "треугольник", "треугольника", "треугольников")}";
        int here = _level?.Placements.Count(q => q.Name.Text.Equals(model.Name, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var about = Ui.Text((model.Shape != null ? "Простая форма" : "Из файла " + Path.GetExtension(model.File)!.TrimStart('.').ToUpperInvariant()) + $" (в игре — «{model.Name}»){size}. " +
                            $"Правка меняет все такие объекты проекта{(here > 1 ? $", в этом уровне их {here}" : "")}.", 12, Ui.Dim);
        about.Tag = "own-about";
        _properties.Children.Add(about);

        string? warn = null;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("92,*"), Margin = new Thickness(0, 2, 0, 4) };
        void Row(string label, Control field, string tip)
        {
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(text, tip);
            ToolTip.SetTip(field, tip);
            Grid.SetRow(text, grid.RowDefinitions.Count);
            Grid.SetRow(field, grid.RowDefinitions.Count);
            Grid.SetColumn(field, 1);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(text);
            grid.Children.Add(field);
        }
        void Number(string label, string tag, double value, double min, double max, double step, Action<OwnModel, float> put, string tip, string unit = "см")
        {
            var box = new NumericUpDown
            {
                Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, Value = (decimal)Math.Round(value, 1), FormatString = "0.#", Tag = tag,
                Margin = new Thickness(4, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            box.ValueChanged += (_, e) =>
            {
                if (e.NewValue is { } v && Math.Abs((double)v - value) > 0.049)
                    Later(() => ChangeOwnModel(model, m => put(m, (float)v), $"{label.Split(',')[0].ToLowerInvariant()} {v:0.#} {unit}"));
            };
            Row(label, box, tip);
        }

        var name = new TextBox { Text = model.Title, Margin = new Thickness(4, 1, 0, 1), Tag = "own-title" };
        void Rename()
        {
            var to = name.Text?.Trim();
            if (!string.IsNullOrEmpty(to) && to != model.Title)
                Later(() => ChangeOwnModel(model, m => m.Title = to, $"название «{to}»"));
        }
        name.LostFocus += (_, _) => Rename();
        name.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter)
                return;
            Rename();
            e.Handled = true;
        };
        Row("Название", name, "Как модель называется в редакторе; Enter — записать");

        if (model.Shape is { } shape)
        {
            void Size(string label, string tag, float value, float step, Func<ShapeSizes, float, ShapeSizes> put, string tip, float max = ShapeSizes.Most, string unit = "см", float min = ShapeSizes.Least) =>
                Number(label, tag, value, min, max, step, (m, v) => m.Shape = put(m.Shape!, v), tip, unit);
            bool column = shape.Kind == ShapeKind.Column, steps = shape.Kind == ShapeKind.Stairs, slope = steps || shape.Kind == ShapeKind.Ramp;
            Size(column ? "Диаметр, см" : "Ширина, см", "own-width", shape.Width, 10, (s, v) => column ? s with { Width = v, Depth = v } : s with { Width = v }, "Поперёк, по оси X формы");
            Size(slope ? "Подъём, см" : "Высота, см", "own-height", shape.Height, 10, (s, v) => s with { Height = v },
                slope ? "До чего поднимается. Высоту уровня под свой этаж комплект подбирает сам: игра не пускает людей выше 190 см от нуля уровня, пока он не выше"
                    : "Снизу вверх. Человек игры ростом около 180 см, дверь — от 210");
            if (!column)
                Size(slope ? "Длина, см" : shape.Kind == ShapeKind.Wall ? "Толщина, см" : "Глубина, см", "own-depth", shape.Depth, 10, (s, v) => s with { Depth = v }, "Вдоль, по оси Z формы");
            if (steps)
                Size("Ступеней", "own-steps", shape.Steps, 1, (s, v) => s with { Steps = (int)MathF.Round(v) },
                    $"Сейчас ступень {shape.Height / shape.Steps:0.#} см высотой и {shape.Depth / shape.Steps:0.#} см глубиной; удобная — около 17 и 29. " +
                    $"На ступень выше {WalkMap.StepUp * WalkMap.Step} см люди не шагают", ShapeSizes.MostSteps, "шт.");
            if (steps && shape.Height / shape.Steps > WalkMap.StepUp * WalkMap.Step)
                warn = $"Ступень {shape.Height / shape.Steps:0.#} см: выше {WalkMap.StepUp * WalkMap.Step} см люди не шагают — добавьте ступеней.";
            if (shape.Kind == ShapeKind.Wall)
            {
                Size("Проём, см", "own-opening", shape.Opening, 10, (s, v) => s with { Opening = v }, "Ширина проёма; 0 — стена без проёма", min: 0);
                if (shape.Opening > 0)
                {
                    Size("Его высота", "own-opening-height", shape.OpeningHeight, 10, (s, v) => s with { OpeningHeight = v }, "Высота проёма, см");
                    Size("От пола, см", "own-opening-from", shape.OpeningFrom, 10, (s, v) => s with { OpeningFrom = v }, "0 — дверь, больше — окно", min: 0);
                    var round = new CheckBox { Content = "Круглый верх", IsChecked = shape.Round, FontSize = 12, Margin = new Thickness(4, 0, 0, 0), Tag = "own-round" };
                    round.IsCheckedChanged += (_, _) => Later(() => ChangeOwnModel(model, m => m.Shape = m.Shape! with { Round = round.IsChecked == true }, round.IsChecked == true ? "проём аркой" : "проём прямой"));
                    Row("", round, "Проём аркой");
                }
            }
        }
        else if (shown != null)
        {
            float tall = shown.BoundsMax.Y - shown.BoundsMin.Y;
            Number("Высота, см", "own-tall", tall, 0.1, 5000, 10, (m, v) => m.Scale *= v / MathF.Max(tall, 0.001f), "Модель растёт или уменьшается целиком: ширина и глубина — в ту же сторону");
            string[] ups = ["y", "z", "x"];
            var up = Choice(["Y — как в игре и glTF", "Z — как в Блендере", "X"], Array.IndexOf(ups, model.Up), k => ChangeOwnModel(model, m => m.Up = ups[k], $"вверх — ось {ups[k].ToUpperInvariant()}"));
            up.Margin = new Thickness(4, 1, 0, 1);
            up.Tag = "own-up";
            Row("Верх файла", up, "Если модель лежит на боку, выберите другую ось");
        }
        _properties.Children.Add(grid);

        var head = Ui.Text("Материалы", 12, Ui.Dim);
        _properties.Children.Add(head);
        foreach (var slot in model.Materials)
            AddOwnMaterial(game, model, slot);

        if (warn != null)
        {
            var bad = Ui.Text(warn, 12, Ui.Bad);
            bad.Tag = "own-warning";
            _properties.Children.Add(bad);
        }
        var solid = new CheckBox { Content = "Твёрдая: сквозь неё не пройти", IsChecked = model.Solid, FontSize = 12, Tag = "own-solid", Margin = new Thickness(0, 2) };
        ToolTip.SetTip(solid, "Люди и вещи упираются в саму её поверхность. Снимите — для травы, паутины, света");
        solid.IsCheckedChanged += (_, _) => Later(() => ChangeOwnModel(model, m => m.Solid = solid.IsChecked == true, solid.IsChecked == true ? "твёрдая" : "сквозь неё можно пройти"));
        _properties.Children.Add(solid);
        var moves = new CheckBox { Content = "Подвижная: падает и двигается", IsChecked = model.Mass != null, FontSize = 12, Tag = "own-moves", Margin = new Thickness(0, 2) };
        ToolTip.SetTip(moves, "Как ящики и бочки игры: у вещи есть масса, она падает, её можно сдвинуть и сбить ударом; низкую человек отбрасывает ногами, перед высокой останавливается. " +
                              "Без галочки — стоит на месте, как стена");
        moves.IsCheckedChanged += (_, _) => Later(() => ChangeOwnModel(model, m => m.Mass = moves.IsChecked == true ? OwnModels.UsualMass(m, shown == null ? null : shown.BoundsMax - shown.BoundsMin) : null,
            moves.IsChecked == true ? "подвижная" : "стоит на месте"));
        _properties.Children.Add(moves);
        if (model.Mass is { } mass)
        {
            grid = new Grid { ColumnDefinitions = new ColumnDefinitions("92,*"), Margin = new Thickness(0, 0, 0, 4) };
            Number("Масса, кг", "own-mass", mass, PhysicsBody.MinMass, PhysicsBody.MaxMass, mass < 5 ? 0.5 : 5, (m, v) => m.Mass = v,
                "Табурет игры — около 4 кг, ящик — 15–40, шкаф — 100 и больше; человек сдвигает то, что легче его самого", "кг");
            _properties.Children.Add(grid);
        }

        var buttons = new WrapPanel();
        if (model.Shape == null)
            buttons.Children.Add(Ui.Button("Обновить из файла…", () => _ = RefreshOwnModelDialog(model), "Прочитать изменённый файл: место, размеры и материалы останутся"));
        buttons.Children.Add(Ui.Button("Убрать из проекта", () => RemoveOwnModel(model), "Когда в уровнях её больше нет. Файлы уйдут в папку backups проекта"));
        _properties.Children.Add(buttons);
    }

    private async Task RefreshOwnModelDialog(OwnModel model)
    {
        if (_game is not { } game || _project is not { } project || await PickModelFile($"Новый файл модели «{model.Title}»") is not { } file)
            return;
        var notes = new List<string>();
        _status.Text = $"Читаю «{Path.GetFileName(file)}»…";
        try
        {
            await Task.Run(() => OwnModels.Refresh(game, project, model.Name, file, notes));
            _status.Text = $"«{model.Title}» обновлена из {Path.GetFileName(file)}." + (notes.Count > 0 ? " " + string.Join(". ", notes) + "." : "");
            LoadOwnModels();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            _status.Text = $"«{Path.GetFileName(file)}»: {ex.Message}";
        }
    }

    /// <summary>Takes a model out of the project when the open level does not use it. Returns why it stays; null — it is out.</summary>
    public string? RemoveOwnModel(OwnModel model)
    {
        string Refuse(string text)
        {
            _status.Text = text;
            return text;
        }
        if (_project is not { } project)
            return Refuse("Проект не открыт.");
        int used = _level?.Placements.Count(p => p.Name.Text.Equals(model.Name, StringComparison.OrdinalIgnoreCase)) ?? 0;
        if (used > 0)
            return Refuse($"«{model.Title}» стоит в этом уровне ({used}): сначала удалите её оттуда (Del).");
        foreach (var level in project.Levels)
        {
            // another level of the project: its file is read, the model may stand there too
            try
            {
                if (level.SourceRef is { } source && _doc?.Source != source && File.Exists(project.LevelPath(level)) &&
                    RfcReader.Parse(File.ReadAllBytes(project.LevelPath(level))).Placements.Any(p => p.Name.Text.Equals(model.Name, StringComparison.OrdinalIgnoreCase)))
                    return Refuse($"«{model.Title}» стоит в уровне {source.Entry} проекта: сначала удалите её оттуда.");
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException)
            {
                Log.Debug("models", $"{level.File}: {ex.Message}");
            }
        }
        OwnModels.Remove(project, model.Name);
        _status.Text = $"«{model.Title}» убрана из проекта, файлы — в папке backups.";
        LoadOwnModels();
        return null;
    }

    // ---------------------------------------------------------------- a surface's material

    private void AddOwnMaterial(GameData game, OwnModel model, OwnMaterial slot)
    {
        int at = model.Materials.IndexOf(slot);
        void Change(Action<OwnMaterial> change, string text) => ChangeOwnModel(model, m => change(m.Materials[at]), $"{Name()} — {text}");
        string Name() => slot.Slot.Length > 0 ? slot.Slot.ToLowerInvariant() : "поверхность";

        var picture = new Image { Width = 34, Height = 34, Stretch = Stretch.UniformToFill };
        var under = new Border { Width = 36, Height = 36, BorderBrush = Ui.Dim, BorderThickness = new Thickness(1), Child = picture, Background = ColourBrush(slot.Game == null ? slot.Colour : "#404040") };
        ShowMaterialPicture(game, slot, picture);
        var what = slot.Game != null ? GameMaterials.Title(slot.Game) : slot.Picture != null ? "своя: " + Path.GetFileName(slot.Picture) : "цвет без картинки";
        var label = Ui.Column(0, Ui.Text(slot.Slot.Length > 0 ? slot.Slot : "Поверхность", 12, Ui.Dim), Ui.Text(what, 12, Brushes.White));
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(6, 0, 0, 0);
        var content = new DockPanel { Children = { under, label } };
        var flyout = new Flyout { Placement = PlacementMode.LeftEdgeAlignedTop };
        flyout.Content = new MaterialPalette(game, _thumbs, slot, chosen =>
        {
            flyout.Hide();
            if (chosen == slot.Game)
                return;
            if (model.Shape != null)
                _lastMaterials = at == Shapes.Top ? (_lastMaterials.Sides, chosen) : (chosen, model.Materials.Count > 1 && model.Materials[1].Game == slot.Game ? chosen : _lastMaterials.Top);
            Later(() => Change(m =>
            {
                m.Game = chosen;
                m.Size = 0;
            }, GameMaterials.Title(chosen)));
        }, own =>
        {
            flyout.Hide();
            if (own == null)
                _ = PickOwnPicture(model, at);
            else
                Later(() => Change(m =>
                {
                    m.Game = null;
                    if (own == false)
                        (m.Picture, m.Normal, m.Rough) = (null, null, null);
                }, own == true ? "картинка из файла" : "цвет без картинки"));
        });
        var button = new Button
        {
            Content = content, Flyout = flyout, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(3), Margin = new Thickness(0, 2), Tag = $"own-material:{at}",
        };
        ToolTip.SetTip(button, "Выбрать материал игры или свою картинку");
        _properties.Children.Add(button);

        if (slot.Game != null)
        {
            float usual = GameMaterials.Of(slot.Game)?.Size ?? GameMaterials.DefaultSize, now = slot.Size > 0 ? slot.Size : usual;
            var size = new NumericUpDown { Minimum = 5, Maximum = 5000, Increment = 25, Value = (decimal)now, FormatString = "0", Tag = $"own-size:{at}", MinWidth = 110 };
            ToolTip.SetTip(size, $"Сколько сантиметров занимает рисунок; у моделей игры — около {usual:0}");
            size.ValueChanged += (_, e) =>
            {
                if (e.NewValue is { } v && Math.Abs((float)v - now) > 0.5f)
                    Later(() => Change(m => m.Size = Math.Abs((float)v - usual) < 0.5f ? 0 : (float)v, $"рисунок {v:0} см"));
            };
            var line = Ui.Row(Ui.Text("Рисунок, см ", 12, Ui.Dim), size);
            line.Margin = new Thickness(10, 0, 0, 2);
            _properties.Children.Add(line);
            return;
        }

        // an own picture or a colour: tint, shine, metal, how it sounds
        var tints = new DyePalette(-1);
        var tint = new Flyout { Content = tints, Placement = PlacementMode.BottomEdgeAlignedRight };
        var swatch = new Button
        {
            Content = new Border { Width = 26, Height = 16, Background = ColourBrush(slot.Colour), BorderBrush = Ui.Dim, BorderThickness = new Thickness(1) },
            Padding = new Thickness(3), Flyout = tint, Tag = $"own-colour:{at}",
        };
        ToolTip.SetTip(swatch, slot.Picture != null ? "Оттенок: картинка умножается на него" : "Цвет поверхности");
        tints.Picked += n =>
        {
            tint.Hide();
            Later(() => Change(m => m.Colour = OwnModels.Hex(Dyes.Colour(n)), "другой цвет"));
        };
        var white = Ui.Button("Белый", () => Later(() => Change(m => m.Colour = "#ffffff", "без оттенка")), "Картинка как есть");
        var shine = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 10, Value = (decimal)MathF.Round((1 - slot.Roughness) * 100), FormatString = "0", Tag = $"own-shine:{at}", MinWidth = 100 };
        ToolTip.SetTip(shine, "Блеск, %: 0 — матовая, 100 — зеркальная");
        shine.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v)
                Later(() => Change(m => m.Roughness = 1 - (float)v / 100, $"блеск {v:0} %"));
        };
        var metal = new CheckBox { Content = "Металл", IsChecked = slot.Metal > 0.5f, FontSize = 12, Tag = $"own-metal:{at}" };
        metal.IsCheckedChanged += (_, _) => Later(() => Change(m => m.Metal = metal.IsChecked == true ? 1 : 0, metal.IsChecked == true ? "металл" : "не металл"));
        var sounds = PhysicsMaterials.All.ToList();
        var sound = Choice(sounds.Select(s => s.Title).ToList(), Math.Max(0, sounds.FindIndex(s => s.Code == slot.Physics)), k => Change(m => m.Physics = sounds[k].Code, $"звук удара — {sounds[k].Title}"));
        sound.Margin = new Thickness(0);
        ToolTip.SetTip(sound, "Физический материал: как поверхность звучит от удара");
        var rows = Ui.Column(2, Ui.Row(Ui.Text("Цвет ", 12, Ui.Dim), swatch, white), Ui.Row(Ui.Text("Блеск, % ", 12, Ui.Dim), shine), metal, Ui.Row(Ui.Text("Звук ", 12, Ui.Dim), sound));
        rows.Margin = new Thickness(10, 0, 0, 4);
        _properties.Children.Add(rows);
    }

    private async Task PickOwnPicture(OwnModel model, int slot)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Своя картинка для поверхности"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Картинки")) { Patterns = TextureEdits.PictureExtensions.Select(e => "*" + e).ToList() }],
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } file)
            UseOwnPicture(model, slot, file);
    }

    /// <summary>A picture file for a surface of an own model: copied into the project.</summary>
    public void UseOwnPicture(OwnModel model, int slot, string file)
    {
        if (_project is not { } project)
            return;
        try
        {
            var kept = OwnModels.TakePicture(project, model, file);
            ChangeOwnModel(model, m =>
            {
                var s = m.Materials[slot];
                (s.Game, s.Picture, s.Normal, s.Rough) = (null, kept, null, null);
            }, $"своя картинка {Path.GetFileName(file)}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _status.Text = $"Картинка «{Path.GetFileName(file)}» не взята: {ex.Message}";
        }
    }

    private static IBrush ColourBrush(string hex)
    {
        var c = OwnModels.Colour(hex) * 255;
        return new SolidColorBrush(Color.FromRgb((byte)c.X, (byte)c.Y, (byte)c.Z));
    }

    private void ShowMaterialPicture(GameData game, OwnMaterial slot, Image image)
    {
        if (slot.Game is { } name)
        {
            MaterialPalette.Show(game, _thumbs, name, image);
            return;
        }
        if (slot.Picture is not { } relative || _project is not { } project)
            return;
        var file = project.ScenePath(relative);
        Task.Run(() =>
        {
            var (rgba, w, h) = Eck.Core.Formats.Rfi.ImageOps.Load(File.ReadAllBytes(file));
            return new Picture(64, 64, Eck.Core.Formats.Rfi.ImageOps.Resize(rgba, w, h, 64, 64)).ToBitmap();
        }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (t.Status == TaskStatus.RanToCompletion)
                image.Source = t.Result;
        }));
    }
}
