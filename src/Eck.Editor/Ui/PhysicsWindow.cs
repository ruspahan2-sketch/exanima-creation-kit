using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Physics;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Физика предметов» (ТЗ §10): the physics bodies of the game's models — collision spheres, the four particles and
/// the centre of mass, the mass, the links (hinges, ropes, slides) and the physical material of each surface (it
/// picks the impact sound) — shown front and side, with what can be changed: mass, centre of mass,
/// a link's numbers (a rope's length, strength, softness), physical material.
/// Every change goes into the project at once (<see cref="PhysicsEdits"/>, <c>physics/edits.json</c>) and reaches
/// the game as a changed copy of the model file (F5 or a mod); the game's files are never touched.
/// </summary>
public sealed partial class PhysicsWindow : Window
{
    /// <summary>Packages whose models have bodies (counted over the whole game: Objects 1230, Objlib 1503, Resource 37, Characters 12).</summary>
    public static readonly string[] Packages = ["Objects.rpk", "Objlib.rpk", "Resource.rpk", "Characters.rpk"];
    private static readonly byte[] TagBytes = BitConverter.GetBytes(PhysicsBody.ChunkType);
    private static List<AssetPath>? _scanned;
    private static string? _scannedFor;

    private readonly GameData _game;
    private readonly Func<EckProject?> _project;
    private readonly Action<string> _report;
    private readonly Action<bool>? _showInScene;
    private readonly PhysicsCanvas _canvas = new();
    private readonly ListBox _list = new() { Background = Ui.PanelBack };
    private readonly TextBox _search = new() { PlaceholderText = "поиск по имени", Width = 220 };
    private readonly ComboBox _filter = new() { Width = 190 };
    private readonly StackPanel _props = new() { Spacing = 6 };
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _source = Ui.Text("", 12, Ui.Dim);
    private readonly Button _undoButton, _resetButton;
    private readonly ToggleButton _sceneToggle;
    private readonly List<string> _undo = new();
    private readonly Dictionary<string, int> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private PhysicsEditSet _set = new();
    private List<AssetPath> _models = new();
    private AssetPath? _path;
    private byte[]? _file;
    private RfcFile? _rfc;
    private PhysicsModel? _model;
    private PhysicsBody[] _bodies = [];
    private string[] _codes = [];
    private int _body;
    private int _link;
    private bool _sync;

    public PhysicsWindow(GameData game, Func<EckProject?> project, Action<string> report, Action<bool>? showInScene = null, bool sceneOn = false)
    {
        _game = game;
        _project = project;
        _report = report;
        _showInScene = showInScene;
        Title = "Физика предметов";
        Width = 1400;
        Height = 880;
        MinWidth = 960;
        MinHeight = 560;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _filter.ItemsSource = new[] { "все модели", "предметы (Objects)", "обстановка (Objlib)", "прочие", "изменённые в проекте" };
        _filter.SelectedIndex = 0;
        _filter.SelectionChanged += (_, _) => FillList();
        _search.TextChanged += (_, _) => FillList();
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — отменить последнюю правку физики");
        _resetButton = Ui.Button("Как в игре", ResetModel, "Убрать все правки этой модели из проекта");
        _sceneToggle = Ui.Toggle("Показывать в сцене");
        _sceneToggle.IsChecked = sceneOn;
        ToolTip.SetTip(_sceneToggle, "Шары, центр масс и связи у выбранных объектов в окне уровня («Вид → Физика выбранного»)");
        _sceneToggle.Click += (_, _) => _showInScene?.Invoke(_sceneToggle.IsChecked == true);
        var top = new DockPanel { Margin = new Thickness(8, 6), LastChildFill = true };
        var left = Ui.Row(_search, _filter);
        left.Spacing = 6;
        var world = Ui.Button("Физика мира…", ShowWorld, "Тяжесть, сопротивление и трение для всей игры — в тестовой копии");
        world.Tag = "physics-world";
        var buttons = Ui.Row(_undoButton, _resetButton, _sceneToggle, world);
        buttons.Spacing = 6;
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(left);
        top.Children.Add(buttons);
        top.Children.Add(new Border { Padding = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center, Child = _source });

        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _list.SelectedItem is ListBoxItem { Tag: AssetPath p })
                ShowModel(p);
        };
        var listBorder = new Border { Width = 300, Background = Ui.PanelBack, Child = _list };
        var right = new Border
        {
            Width = 420,
            Background = Ui.BarBack,
            Child = new ScrollViewer { Content = new Border { Padding = new Thickness(10), Child = _props } },
        };
        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = _state };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(listBorder, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(listBorder);
        root.Children.Add(right);
        root.Children.Add(_canvas);
        Content = root;

        _canvas.BodyPicked += b =>
        {
            _body = b;
            ShowProperties();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !(FocusManager?.GetFocusedElement() is TextBox))
            {
                Undo();
                e.Handled = true;
            }
        };
        LoadSet();
        CountSounds();
        ShowProperties();
        UpdateButtons();
        _ = ScanAsync();
    }

    // ---------------------------------------------------------------- for checks

    public PhysicsCanvas Canvas => _canvas;
    public IReadOnlyList<AssetPath> Models => _models;
    public PhysicsModel? Model => _model;
    public IReadOnlyList<PhysicsBody> Bodies => _bodies;
    public IReadOnlyList<string> Codes => _codes;
    public AssetPath? CurrentPath => _path;
    public int CurrentBody => _body;
    /// <summary>The chosen link of the chosen body (−1 — the body has none).</summary>
    public int CurrentLink => _body < _bodies.Length && _link < _bodies[_body].Links.Count ? _link : -1;
    public PhysicsEditSet EditSet => _set;
    public StackPanel Properties => _props;
    public string StateText => _state.Text ?? "";
    public int UndoCount => _undo.Count;
    public int ListCount => _list.ItemCount;
    /// <summary>The list of models is ready (the background search over the packages finished).</summary>
    public bool Scanned => _scanned != null && _scannedFor == _game.Install.Directory;
    public void SetSearch(string text) => _search.Text = text;
    public void SetFilter(int index) => _filter.SelectedIndex = index;
    public int SoundsOf(string code) => _sounds.TryGetValue(PhysicsMaterials.SoundStem(code), out var n) ? n : 0;

    public void SelectBody(int index)
    {
        if (index < 0 || index >= _bodies.Length)
            return;
        _body = index;
        _link = 0;
        _canvas.SelectedBody = index;
        _canvas.SelectedLink = 0;
        ShowProperties();
    }

    /// <summary>Chooses a link of the chosen body (its fields in the panel, its rope zone on the views).</summary>
    public void SelectLink(int index)
    {
        if (_body >= _bodies.Length || index < 0 || index >= _bodies[_body].Links.Count)
            return;
        _link = index;
        _canvas.SelectedLink = index;
        ShowProperties();
    }

    /// <summary>The list scan finished (awaitable for checks).</summary>
    public Task Scanning { get; private set; } = Task.CompletedTask;

    // ---------------------------------------------------------------- the list

    private Task ScanAsync()
    {
        if (Scanned)
        {
            _models = _scanned!;
            FillList();
            return Scanning = Task.CompletedTask;
        }
        _source.Text = "Ищу модели с физическими телами в пакетах игры…";
        var dir = _game.Install.Directory;
        Scanning = Task.Run(() => Scan(dir)).ContinueWith(t =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (t.Exception is { } ex)
                {
                    _source.Text = "Список моделей не собран: " + ex.InnerException?.Message;
                    Log.Warn("physics", _source.Text);
                    return;
                }
                _scanned = t.Result;
                _scannedFor = dir;
                _models = t.Result;
                FillList();
            });
        });
        return Scanning;
    }

    /// <summary>Models of the packages whose bytes hold the body tag (checked by a parse when shown).</summary>
    public static List<AssetPath> Scan(string gameDir)
    {
        var result = new List<AssetPath>();
        foreach (var name in Packages)
        {
            var path = Path.Combine(gameDir, name);
            if (!File.Exists(path))
                continue;
            using var rpk = RpkArchive.Open(path);
            foreach (var e in rpk.Entries)
            {
                if (e.Size < 64 || (name == "Resource.rpk" && !e.Name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (!RfcReader.LooksLikeRfc(rpk.ReadHead(e, 16)))
                    continue;
                var data = rpk.Read(e);
                if (data.AsSpan().IndexOf(TagBytes) >= 0)
                    result.Add(new AssetPath(name, e.Name));
            }
        }
        return result;
    }

    private void FillList()
    {
        _sync = true;
        try
        {
            var text = _search.Text?.Trim() ?? "";
            var items = new List<ListBoxItem>();
            foreach (var p in _models)
            {
                bool changed = _set.Find(p) != null;
                bool keep = _filter.SelectedIndex switch
                {
                    1 => p.Package == "Objects.rpk",
                    2 => p.Package == "Objlib.rpk",
                    3 => p.Package is not ("Objects.rpk" or "Objlib.rpk"),
                    4 => changed,
                    _ => true,
                };
                if (!keep || (text.Length > 0 && !p.Entry.Contains(text, StringComparison.OrdinalIgnoreCase)))
                    continue;
                items.Add(new ListBoxItem
                {
                    Tag = p,
                    Content = Ui.Text((changed ? "✎ " : "") + p.Entry + "   " + Path.GetFileNameWithoutExtension(p.Package), 13, changed ? Ui.Accent : null),
                    Padding = new Thickness(8, 3),
                });
            }
            _list.ItemsSource = items;
            _list.SelectedItem = items.FirstOrDefault(i => _path is { } cur && i.Tag is AssetPath ip && ip.Equals(cur));
            _source.Text = $"Моделей с телами: {_models.Count}; в списке: {items.Count}; изменено в проекте: {_set.Models.Count}";
        }
        finally
        {
            _sync = false;
        }
    }

    // ---------------------------------------------------------------- a model

    /// <summary>Shows a model of the game (its physics as the project changes it). False — it has no body or does not read.</summary>
    public bool ShowModel(AssetPath path)
    {
        try
        {
            _file = _game.Read(path);
            _rfc = RfcReader.Parse(_file);
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or InvalidDataException)
        {
            _state.Text = $"{path}: не читается — {ex.Message}";
            _state.Foreground = Ui.Bad;
            return false;
        }
        _path = path;
        _body = 0;
        _link = 0;
        _canvas.SelectedLink = 0;
        _undo.Clear();
        Refresh();
        _sync = true;
        try
        {
            _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is AssetPath p && p.Equals(path));
            if (_list.SelectedItem != null)
                _list.ScrollIntoView(_list.SelectedItem);
        }
        finally
        {
            _sync = false;
        }
        _state.Text = _model is { HasBody: true }
            ? $"{path}: тел {_model.Parts.Count}, масса {PhysicsCanvas.FormatMass(_bodies.Sum(b => float.IsFinite(b.Mass) ? b.Mass : 0))}"
            : $"{path}: физического тела нет — модель стоит неподвижно (стены, пол, крупная обстановка).";
        _state.Foreground = Ui.Dim;
        return _model is { HasBody: true };
    }

    /// <summary>Reads the model again with the project's changes and redraws.</summary>
    private void Refresh()
    {
        if (_path is not { } path || _file == null || _rfc == null)
            return;
        var problems = new List<string>();
        (_model, _bodies, _codes) = PhysicsEdits.Apply(_file, _set.Find(path), problems);
        ModelData? mesh = null;
        try
        {
            mesh = ModelBuilder.Build(_rfc, objectSpace: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            Log.Warn("physics", $"{path}: сетка не построена — {ex.Message}");
        }
        if (_body >= _bodies.Length)
            _body = 0;
        _canvas.SelectedBody = _bodies.Length > 0 ? _body : -1;
        var main = _codes.Where(c => c.Length > 0).GroupBy(PhysicsMaterials.Normalize).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
        _canvas.Show(_model, _bodies, mesh, CodeOfMaterial, main);
        ShowProperties();
        UpdateButtons();
        if (problems.Count > 0)
        {
            _state.Text = string.Join("; ", problems);
            _state.Foreground = Ui.Bad;
        }
    }

    /// <summary>The physical code of a surface material by its name: the model's own (as changed), else the libraries'.</summary>
    private string CodeOfMaterial(string name)
    {
        if (_model != null)
        {
            int i = _model.Materials.FindIndex(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && i < _codes.Length)
                return _codes[i];
        }
        try
        {
            return _game.FindMaterial(name, _rfc).Material is { } m ? PhysicsMaterials.CodeOf(m) : "";
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException)
        {
            return "";
        }
    }

    // ---------------------------------------------------------------- properties

    private bool CanEdit => _project() != null && _model is { HasBody: true };

    private void ShowProperties()
    {
        _sync = true;
        try
        {
            _props.Children.Clear();
            if (_model == null || _path is not { } path)
            {
                _props.Children.Add(Ui.Title("Физика предметов"));
                _props.Children.Add(Wrap("Слева — модели игры, у которых есть физическое тело (их можно толкать, ронять, носить). " +
                                         "Выберите модель: в середине — её шары столкновений, частицы, центр масс и связи, здесь — масса, центр масс и физический материал.", Ui.Dim));
                if (_project() == null)
                    _props.Children.Add(Wrap("Для правок откройте или создайте проект (меню «Файл»).", Ui.Bad));
                return;
            }
            _props.Children.Add(Ui.Title(path.Entry));
            _props.Children.Add(Wrap($"{path.Package}; тел: {_model.Parts.Count}; материалов в файле: {_model.Materials.Count}", Ui.Dim));
            if (!_model.HasBody)
                return;
            if (_bodies.Length > 1)
            {
                var chooser = new ComboBox
                {
                    ItemsSource = _model.Parts.Select(p => $"{p.Index + 1}. {p.NodeName} — {PhysicsCanvas.FormatMass(_bodies[p.Index].Mass)}").ToList(),
                    SelectedIndex = _body, HorizontalAlignment = HorizontalAlignment.Stretch, Tag = "body",
                };
                chooser.SelectionChanged += (_, _) =>
                {
                    if (!_sync && chooser.SelectedIndex >= 0)
                        Later(() => SelectBody(chooser.SelectedIndex));
                };
                _props.Children.Add(Label("Тело (часть модели)"));
                _props.Children.Add(chooser);
            }
            var part = _model.Parts[_body];
            var body = _bodies[_body];
            bool edit = CanEdit && part.Offset >= 0;

            // mass
            _props.Children.Add(Label("Масса, кг"));
            var mass = new NumericUpDown
            {
                Minimum = (decimal)PhysicsBody.MinMass, Maximum = (decimal)PhysicsBody.MaxMass, Increment = MassStep(body.Mass),
                Value = (decimal)Math.Round(body.Mass, 3), FormatString = "0.###", Width = 160, IsEnabled = edit, Tag = "mass",
            };
            mass.ValueChanged += (_, _) =>
            {
                if (!_sync && mass.Value is { } v && v > 0)
                    Later(() => SetMass((float)v));
            };
            var massBack = Ui.Button($"Как в игре ({PhysicsCanvas.FormatMass(part.Body.Mass)})", () => SetMass(part.Body.Mass));
            massBack.IsEnabled = edit && body.InverseMass != part.Body.InverseMass;
            _props.Children.Add(Ui.Row(mass, massBack));
            _props.Children.Add(Wrap("Игра хранит 1/массу; тяжёлое тело медленнее тащить и глуше звучит при ударе. Единица — кг (по числам: двери 26–87, мечи 0,1–3).", Ui.Dim));

            // density: the kit's way to the mass (0.9.49)
            if (_rfc != null && PhysicsVolume.Of(_rfc, part) is { } volume)
            {
                _props.Children.Add(Label("Плотность, кг/м³"));
                float own = PhysicsVolume.Density(body.Mass, volume.Litres);
                var density = new NumericUpDown
                {
                    Minimum = 0.1m, Maximum = 1_000_000m, Increment = own < 300 ? 10m : 100m, Value = (decimal)Math.Clamp(Math.Round(own, own < 10 ? 2 : 0), 0.1, 1_000_000),
                    FormatString = "0.##", Width = 160, IsEnabled = edit, Tag = "density",
                };
                float litres = volume.Litres;
                density.ValueChanged += (_, _) =>
                {
                    if (!_sync && density.Value is { } v && v > 0)
                        Later(() => SetMass(Math.Clamp(PhysicsVolume.Mass((float)v, litres), PhysicsBody.MinMass, PhysicsBody.MaxMass)));
                };
                _props.Children.Add(density);
                _props.Children.Add(Wrap($"Объём части — {litres:0.##} л{(volume.Closed ? "" : " (сетка не замкнута, примерно)")}. Игра плотности не знает: число переводится в массу. " +
                                         "Дерево — 500–700, камень — 2600, железо — 7800; вещи игры внутри пустые и обычно легче.", Ui.Dim));
            }

            // centre of mass
            _props.Children.Add(Label("Центр масс, см (координаты части)"));
            var com = body.CentreOfMass;
            var boxes = new NumericUpDown[3];
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                boxes[i] = new NumericUpDown
                {
                    Value = (decimal)Math.Round(axis == 0 ? com.X : axis == 1 ? com.Y : com.Z, 2), Increment = 0.5m, FormatString = "0.##",
                    Width = 220, IsEnabled = edit, Tag = "com" + "xyz"[axis],
                };
                boxes[i].ValueChanged += (_, _) =>
                {
                    if (_sync || boxes.Any(b => b.Value == null))
                        return;
                    var c = new Vector3((float)boxes[0].Value!.Value, (float)boxes[1].Value!.Value, (float)boxes[2].Value!.Value);
                    Later(() => SetCentre(c));
                };
            }
            for (int i = 0; i < 3; i++)
            {
                var name = Ui.Text("XYZ"[i] + (i == 1 ? " (вверх)" : ""), 12, Ui.Dim);
                name.Width = 70;
                _props.Children.Add(Ui.Row(name, boxes[i]));
            }
            var comBack = Ui.Button("Как в игре", () => SetCentre(null));
            comBack.IsEnabled = edit && Enumerable.Range(0, 4).Any(i => body.Factors[i] != part.Body.Factors[i]);
            var middle = Ui.Button("В середину частиц", () => SetCentre(body.ParticleMiddle));
            middle.IsEnabled = edit;
            _props.Children.Add(Ui.Row(comBack, middle));
            _props.Children.Add(Wrap($"Доли массы частиц: {string.Join(" / ", Enumerable.Range(0, 4).Select(i => (body.Share(i) * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%"))}. " +
                                     "Центр масс двигается только внутри тетраэдра частиц (фиолетовый пунктир): игра считает его как среднее частиц по их долям.", Ui.Dim));

            // what the body is made of
            _props.Children.Add(Label("Столкновения"));
            var radii = body.Spheres.Count > 0 ? $"радиус {body.Spheres.Min(s => s.Radius):0.#}–{body.Spheres.Max(s => s.Radius):0.#} см" : "";
            int pins = body.Links.Count(l => l.IsPin), ropes = body.Links.Count(l => !l.IsPin), slides = body.Links.Count(l => l.Slides);
            var box = body.SphereBounds is { } sb ? sb.Max - sb.Min : Vector3.Zero;
            _props.Children.Add(Wrap($"Шаров: {body.Spheres.Count} ({radii}); рамка шаров {box.X:0}×{box.Y:0}×{box.Z:0} см.\n" +
                                     (body.Links.Count > 0
                                         ? $"Связи: шарниров {pins}, тросов {ropes}{(slides > 0 ? $", скольжение по оси {slides}" : "")} — тело держится за опору (дверь, крышка, механизм)."
                                         : "Связей нет: тело свободное (падает, катится, его можно носить).") +
                                     $"\nФлаги тела 0x{body.Flags:X8}; сочленений {body.Joints.Count}.", Ui.Fore));
            _props.Children.Add(Wrap("Форму столкновений (шары) комплект показывает, но не меняет; новые связи не добавляет. У связей правятся три числа — ниже.", Ui.Dim));

            // links: a rope's length, strength, softness
            if (body.Links.Count > 0)
                LinkFields(part, body, edit);

            // physical materials
            _props.Children.Add(Label("Физический материал поверхностей"));
            if (_model.Materials.Count == 0)
                _props.Children.Add(Wrap("Материалы модели — в общих библиотеках игры; здесь их код не меняется.", Ui.Dim));
            var codes = PhysicsMaterials.All.Select(m => m.Code).ToList();
            foreach (var slot in _model.Materials)
            {
                var current = slot.Index < _codes.Length ? _codes[slot.Index] : slot.Code;
                var list = PhysicsMaterials.All.Select(m => $"{m.Title} — звуков удара: {SoundsOf(m.Code)}").ToList();
                int index = codes.FindIndex(c => c == PhysicsMaterials.Normalize(current));
                if (index < 0)
                {
                    list.Add($"{current} (свой код)");
                    index = list.Count - 1;
                }
                var combo = new ComboBox { ItemsSource = list, SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = CanEdit && slot.Offset >= 0, Tag = "code" + slot.Index };
                var s = slot;
                combo.SelectionChanged += (_, _) =>
                {
                    if (!_sync && combo.SelectedIndex >= 0 && combo.SelectedIndex < codes.Count)
                        Later(() => SetCode(s.Index, codes[combo.SelectedIndex]));
                };
                var swatch = new Border
                {
                    Width = 12, Height = 12, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(PhysicsCanvas.ToColour(PhysicsMaterials.Of(current).Colour, 0xFF)),
                };
                _props.Children.Add(Ui.Row(swatch, Ui.Text(slot.Name + (current != slot.Code ? $"  (в игре: {PhysicsMaterials.Of(slot.Code).Title})" : ""), 12, Ui.Fore)));
                _props.Children.Add(combo);
            }
            _props.Children.Add(Wrap("Код материала выбирает набор звуков удара из Sound.rpk («stn» → stncol01…06; проверено в игре). Меняет ли он трение или отскок — не известно.", Ui.Dim));

            _props.Children.Add(Label("Где это действует"));
            _props.Children.Add(Wrap("Правка меняет модель целиком: все такие предметы во всех уровнях. В тестовой копии (F5) и в моде — как изменённый файл модели. " +
                                     "Проверено в игре: масса (табурет в 120 кг персонаж не сдвинул, свой, в 2 кг, отлетел) и звук материала; центр масс и связи — ещё нет.", Ui.Dim));
            if (_project() == null)
                _props.Children.Add(Wrap("Для правок откройте или создайте проект (меню «Файл»).", Ui.Bad));
            else if (part.Offset < 0)
                _props.Children.Add(Wrap("Это тело не найдено в файле однозначно — его не изменить.", Ui.Bad));
        }
        finally
        {
            _sync = false;
        }
    }

    /// <summary>The «Связи» section: a chooser of the body's links and the three numbers of the chosen one.</summary>
    private void LinkFields(PhysicsPart part, PhysicsBody body, bool edit)
    {
        if (_link >= body.Links.Count)
            _link = 0;
        _props.Children.Add(Label("Связи"));
        var chooser = new ComboBox
        {
            ItemsSource = body.Links.Select((l, i) => $"{i + 1}. {l.KindText}" + (l.IsRope ? $" — {Cm(l.MaxDistance)}" : "") +
                                                      (l != body.OriginalLink(i) ? " (изменена)" : "")).ToList(),
            SelectedIndex = _link, HorizontalAlignment = HorizontalAlignment.Stretch, Tag = "link",
        };
        chooser.SelectionChanged += (_, _) =>
        {
            if (!_sync && chooser.SelectedIndex >= 0)
                Later(() => SelectLink(chooser.SelectedIndex));
        };
        _props.Children.Add(chooser);
        var link = body.Links[_link];
        var game = body.OriginalLink(_link);
        int index = _link;
        _props.Children.Add(Wrap(link.IsPin
            ? "Шарнир: точка тела (квадрат) держится в точке опоры; два шарнира на одной линии — петля."
            : link.Slides
                ? "Скольжение: точка тела ходит вдоль оси (пунктир) — так ездят решётки, потайные двери, кнопки. Число в поле длины у него значит другое, оно не правится."
                : "Трос: точка тела (кружок) держится не дальше длины троса от точки опоры (крестик; круг на схеме — где точка может быть). " + RopeText(index, body), Ui.Fore));
        if (link.IsRope && LeafOf(_body) is { Slides: false } leaf && _model!.Parts[_body].Swing(game, link.MaxDistance) is { } now && now < MathF.Abs(leaf.Shut) * 180 / MathF.PI - 0.5f)
            _props.Children.Add(Wrap($"С такой длиной створка не закроется: до конца ей не хватит {MathF.Abs(leaf.Shut) * 180 / MathF.PI - now:0}°.", Ui.Bad));

        NumericUpDown Field(string tag, decimal min, decimal max, decimal step, float value, string format, bool enabled, Action<float> set)
        {
            var box = new NumericUpDown
            {
                Minimum = min, Maximum = max, Increment = step, Value = (decimal)Math.Round(value, 3), FormatString = format,
                Width = 160, IsEnabled = enabled, Tag = tag,
            };
            box.ValueChanged += (_, _) =>
            {
                if (!_sync && box.Value is { } v)
                    Later(() => set((float)v));
            };
            return box;
        }
        if (link.IsRope)
        {
            decimal min = Math.Ceiling((decimal)body.MinRope(index) * 100) / 100;
            var length = Field("ropeLength", min, (decimal)PhysicsBody.MaxRope, link.MaxDistance >= 20 ? 1m : 0.1m, link.MaxDistance, "0.##", edit,
                v => SetLink(index, length: v));
            var lengthBack = Ui.Button($"Как в игре ({Cm(game.MaxDistance)})", () => SetLink(index, length: game.MaxDistance));
            lengthBack.IsEnabled = edit && link.MaxDistance != game.MaxDistance;
            _props.Children.Add(Ui.Text("Длина троса, см", 12, Ui.Dim));
            _props.Children.Add(Ui.Row(length, lengthBack));
        }
        var strength = Field("linkStrength", 0, (decimal)PhysicsBody.MaxStrength, 0.1m, link.Strength, "0.###", edit, v => SetLink(index, strength: v));
        var softness = Field("linkSoftness", (decimal)PhysicsBody.MinSoftness, (decimal)PhysicsBody.MaxSoftness, 0.05m, link.Softness, "0.###", edit,
            v => SetLink(index, softness: v));
        string In(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        _props.Children.Add(Ui.Row(Fixed(Ui.Text($"Сила (в игре {In(game.Strength)})", 12, Ui.Dim)), strength));
        _props.Children.Add(Ui.Row(Fixed(Ui.Text($"Мягкость (в игре {In(game.Softness)})", 12, Ui.Dim)), softness));
        var back = Ui.Button("Связь как в игре", () => ResetLink(index));
        back.IsEnabled = edit && link != game;
        _props.Children.Add(back);
        _props.Children.Add(Wrap("Шаг тела в игре (FUN_100089d80) тянет точку назад, когда она дальше длины; «сила» — множитель этой тяги " +
                                 "(у 856 из 895 связей игры — 1), «мягкость» входит как 1 − мягкость (обычно 0,2). Как именно это меняет " +
                                 "поведение, в игре не проверено (UNKNOWN).", Ui.Dim));
    }

    /// <summary>The leaf of a door a body is (by its hinge); null — no door.</summary>
    private DoorLeaf? LeafOf(int body) =>
        _model is { } m && body < m.Parts.Count ? DoorLeaf.Of(RfcReader.Parse(m.File)).FirstOrDefault(l => l.Index == m.Parts[body].NodeIndex) : null;

    /// <summary>What a rope does here: a leaf's stop — how far it swings; else how near its points stand.</summary>
    private string RopeText(int rope, PhysicsBody body)
    {
        var part = _model!.Parts[_body];
        var game = body.OriginalLink(rope);
        if (LeafOf(_body) is { Slides: false } && part.Swing(game, body.Links[rope].MaxDistance) is { } swing)
            return $"У створки это упор: в модели она приоткрыта, и трос пускает её на {swing:0}° в обе стороны — от закрытой до распахнутой, всего {2 * swing:0}°. " +
                   "Длиннее — раскроется шире, но и за раму зайдёт дальше.";
        return $"Сейчас точки в {Cm(body.RestDistance(game))} друг от друга: короче нельзя, тело дёрнется.";
    }

    private static TextBlock Fixed(TextBlock text)
    {
        text.Width = 150;
        text.VerticalAlignment = VerticalAlignment.Center;
        return text;
    }

    private static string Cm(float v) => v.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU")) + " см";

    private static decimal MassStep(float mass) => mass switch
    {
        >= 100 => 5m,
        >= 10 => 1m,
        >= 1 => 0.1m,
        _ => 0.01m,
    };

    // ---------------------------------------------------------------- edits

    /// <summary>Sets the chosen body's mass (kg).</summary>
    public void SetMass(float mass) => EditBody($"масса «{CurrentNode}»: {PhysicsCanvas.FormatMass(mass)}", b => b.SetMass(mass));

    /// <summary>Moves the chosen body's centre of mass (node coordinates); null — back to the game's.</summary>
    public void SetCentre(Vector3? centre) => EditBody(centre == null ? $"центр масс «{CurrentNode}» как в игре" : $"центр масс «{CurrentNode}» перенесён", b =>
    {
        if (centre == null)
            b.ResetCentreOfMass();
        else if (!b.SetCentreOfMass(centre.Value))
            throw new ArgumentException("Центр масс можно ставить только внутри тетраэдра частиц (фиолетовый пунктир) — точка вне его.");
    });

    /// <summary>Changes a link of the chosen body (null — keep that number).</summary>
    public void SetLink(int link, float? length = null, float? strength = null, float? softness = null)
    {
        var what = length != null ? $"длина троса {link + 1} «{CurrentNode}»: {Cm(length.Value)}"
            : strength != null ? $"сила связи {link + 1} «{CurrentNode}»: {strength.Value.ToString("0.###", CultureInfo.InvariantCulture)}"
            : $"мягкость связи {link + 1} «{CurrentNode}»: {softness.GetValueOrDefault().ToString("0.###", CultureInfo.InvariantCulture)}";
        _link = link;
        _canvas.SelectedLink = link;
        EditBody(what, b => b.SetLink(link, length, strength, softness));
    }

    /// <summary>Puts a link of the chosen body back to the game's.</summary>
    public void ResetLink(int link) => EditBody($"связь {link + 1} «{CurrentNode}» как в игре", b => b.ResetLinks(link));

    /// <summary>Sets a surface material's physical code.</summary>
    public void SetCode(int slot, string code)
    {
        if (_model == null || _path is not { } path || slot < 0 || slot >= _model.Materials.Count)
            return;
        var s = _model.Materials[slot];
        Edit($"материал «{s.Name}»: {PhysicsMaterials.Of(code).Title}", () => _set.SetCode(path, s, code));
    }

    private string CurrentNode => _model != null && _body < _model.Parts.Count ? _model.Parts[_body].NodeName : "";

    private void EditBody(string what, Action<PhysicsBody> change)
    {
        if (_model == null || _path is not { } path || _body >= _bodies.Length)
            return;
        var part = _model.Parts[_body];
        var body = _bodies[_body].Clone();
        Edit(what, () =>
        {
            change(body);
            return _set.SetBody(path, part, body);
        });
    }

    private void Edit(string what, Func<bool> change)
    {
        if (!CanEdit)
        {
            _state.Text = _project() == null ? "Откройте или создайте проект (меню «Файл»): правки физики сохраняются в проект." : "У этой модели нет физического тела.";
            _state.Foreground = Ui.Bad;
            return;
        }
        var before = JsonSerializer.Serialize(_set, EckJson.Options);
        bool changed;
        try
        {
            changed = change();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _state.Text = ex.Message;
            _state.Foreground = Ui.Bad;
            Refresh();
            return;
        }
        if (!changed)
        {
            Refresh();
            return;
        }
        _undo.Add(before);
        if (_undo.Count > 100)
            _undo.RemoveAt(0);
        Save(what);
    }

    private void Save(string what)
    {
        if (_project() is not { } project)
            return;
        try
        {
            PhysicsEdits.Save(project, _set);
            _state.Text = $"{what}. Сохранено в проект; в игре — по F5.";
            _state.Foreground = Ui.Good;
            _report($"Физика: {what}");
            Log.Info("physics", what);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _state.Text = $"{what}. Не сохранено: {ex.Message}";
            _state.Foreground = Ui.Bad;
        }
        Refresh();
        FillList();
    }

    public void Undo()
    {
        if (_undo.Count == 0)
            return;
        var json = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _set = JsonSerializer.Deserialize<PhysicsEditSet>(json, EckJson.Options) ?? new PhysicsEditSet();
        Save("отменена последняя правка");
    }

    /// <summary>Drops every change of the shown model.</summary>
    public void ResetModel()
    {
        if (_path is not { } path || _set.Find(path) == null)
            return;
        Edit($"«{path.Entry}» снова как в игре", () => _set.Reset(path));
    }

    private void LoadSet()
    {
        try
        {
            _set = _project() is { } p ? PhysicsEdits.Load(p) : new PhysicsEditSet();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            _set = new PhysicsEditSet();
            _state.Text = $"{PhysicsEdits.File} не прочитан: {ex.Message}";
            _state.Foreground = Ui.Bad;
        }
    }

    private void CountSounds()
    {
        try
        {
            foreach (var e in _game.Package("Sound.rpk").Entries)
            {
                var name = e.Name;
                int digits = name.Length;
                while (digits > 0 && char.IsDigit(name[digits - 1]))
                    digits--;
                if (digits == name.Length || !name[..digits].EndsWith("col", StringComparison.OrdinalIgnoreCase))
                    continue;
                var stem = name[..digits].ToLowerInvariant();
                _sounds[stem] = _sounds.TryGetValue(stem, out var n) ? n + 1 : 1;
            }
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException)
        {
            Log.Warn("physics", "Sound.rpk не прочитан: " + ex.Message);
        }
    }

    private void UpdateButtons()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        _resetButton.IsEnabled = _path is { } p && _set.Find(p) != null && _project() != null;
    }

    /// <summary>Syncs the «show in the scene» button with the main window's menu.</summary>
    public void SetSceneToggle(bool on) => _sceneToggle.IsChecked = on;

    private static TextBlock Label(string text) => Ui.Text(text, 12, Ui.Accent);

    private static TextBlock Wrap(string text, IBrush color)
    {
        var t = Ui.Text(text, 12, color);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    private static void Later(Action a) => Dispatcher.UIThread.Post(a, DispatcherPriority.Background);
}
