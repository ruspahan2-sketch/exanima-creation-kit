using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfi;
using Eck.Core.Game;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// «Способности»: the game's power trees (thaumaturgy, ТЗ §8) as the game draws them, with what the files can change —
/// names, descriptions, positions, prerequisites, the Insight technique a power needs, which power of the exe a node
/// casts, adding and removing nodes — and the powers' focus costs (in the test copy's exe). Every change is written into
/// the project at once (<see cref="PowerEdits"/>); the game's files are never touched. New effects are abilities of the
/// project's own (0.9.52, <see cref="AbilityWindow"/>): here they have their place in the tree.
/// </summary>
public sealed class PowersWindow : Window
{
    private readonly GameData _game;
    private readonly Func<EckProject?> _project;
    private readonly Action<string> _report;
    private readonly Func<IReadOnlyList<OwnAbility>> _own;
    private readonly Action<uint?> _openAbility;
    private readonly HashSet<uint> _ownShown = [];
    private readonly PowerTreeCanvas _canvas = new();
    private readonly StackPanel _props = new() { Spacing = 6 };
    private readonly TextBlock _source = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _problems = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly Dictionary<PowerDomain, ToggleButton> _domainButtons = new();
    private readonly Dictionary<PowerDomain, (Bitmap? Atlas, int Columns, int Rows)> _atlases = new();
    private readonly List<byte[]> _undo = new();
    private readonly Button _undoButton, _resetButton, _addButton;
    private PowerDomain _domain = PowerDomain.Force;
    private PowerTree? _tree;
    private bool _fromProject;
    private PowerCosts _costs = new();
    private Dictionary<uint, float>? _exeCosts;
    private bool _sync;

    /// <param name="own">The project's abilities of its own.</param>
    /// <param name="openAbility">Opens their window at one of them (null — as it is).</param>
    public PowersWindow(GameData game, Func<EckProject?> project, Action<string> report, Func<IReadOnlyList<OwnAbility>> own, Action<uint?> openAbility)
    {
        _game = game;
        _project = project;
        _report = report;
        _own = own;
        _openAbility = openAbility;
        Title = "Деревья сил игры";
        Width = 1320;
        Height = 860;
        MinWidth = 900;
        MinHeight = 560;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var domains = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var d in PowerKey.FileDomains)
        {
            var b = Ui.Toggle(PowerKey.DomainName(d));
            b.Tag = d;
            b.Click += (_, _) => ShowDomain(d);
            _domainButtons[d] = b;
            domains.Children.Add(b);
        }
        _addButton = Ui.Button("Добавить силу ▾", () => { }, "Новый узел дерева: сила, которую умеет игра, или своя (её можно изучить, но не применить)");
        _addButton.Flyout = new MenuFlyout();
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — отменить последнюю правку дерева");
        _resetButton = Ui.Button("Как в игре", ResetToGame, "Убрать правку этого дерева из проекта: снова дерево игры");
        var fit = Ui.Button("Показать всё", () => _canvas.Fit(), "Home");
        var top = new DockPanel { Margin = new Thickness(8, 6), LastChildFill = true };
        var buttons = Ui.Row(_addButton, _undoButton, _resetButton, fit);
        buttons.Spacing = 6;
        DockPanel.SetDock(domains, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(domains);
        top.Children.Add(buttons);
        top.Children.Add(new Border { Padding = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center, Child = _source });

        var right = new Border
        {
            Width = 400,
            Background = Ui.BarBack,
            Child = new ScrollViewer { Content = new Border { Padding = new Thickness(10), Child = _props } },
        };
        var bottom = new Border
        {
            Background = Ui.BarBack,
            Padding = new Thickness(10, 6),
            Child = Ui.Column(3, _state, _problems),
        };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(right);
        root.Children.Add(_canvas);
        Content = root;

        _canvas.Selected += _ => ShowProperties();
        _canvas.Edited += (what, before) =>
        {
            Remember(before);
            Save(what);
        };
        _canvas.Refused += why =>
        {
            _state.Text = why;
            _state.Foreground = Ui.Bad;
        };
        _canvas.Picked += PickedPrerequisite;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !(FocusManager?.GetFocusedElement() is TextBox))
            {
                Undo();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _canvas.PickMode)
            {
                StopPicking();
                e.Handled = true;
            }
        };
        try
        {
            _exeCosts = PowerCatalog.ReadCosts(File.ReadAllBytes(Path.Combine(game.Install.Directory, GameInstall.ExeName)));
        }
        catch (IOException ex)
        {
            Log.Warn("powers", "Exanima.exe не прочитан: " + ex.Message);
        }
        ShowDomain(PowerDomain.Force);
    }

    // ---------------------------------------------------------------- for checks

    public PowerTreeCanvas Canvas => _canvas;
    public PowerTree? Tree => _tree;
    public PowerDomain Domain => _domain;
    public bool FromProject => _fromProject;
    public StackPanel Properties => _props;
    public string ProblemsText => _problems.Text ?? "";
    public string StateText => _state.Text ?? "";
    public int UndoCount => _undo.Count;
    /// <summary>Costs as the game's exe has them (null: another build).</summary>
    public IReadOnlyDictionary<uint, float>? ExeCosts => _exeCosts;

    public void Select(PowerNode? node)
    {
        _canvas.SelectedNode = node;
        ShowProperties();
    }

    private bool CanEdit => _project() != null;

    // ---------------------------------------------------------------- loading

    public void ShowDomain(PowerDomain domain)
    {
        StopPicking();
        _domain = domain;
        foreach (var (d, b) in _domainButtons)
            b.IsChecked = d == domain;
        _undo.Clear();
        var project = _project();
        try
        {
            _costs = project != null ? PowerEdits.LoadCosts(project) : new PowerCosts();
            var mine = project != null ? PowerEdits.ProjectTree(project, domain) : null;
            _fromProject = mine != null;
            _tree = mine ?? PowerEdits.GameTree(_game, domain);
            AbilityEdits.TakeOut(_tree, _own().Where(a => a.Domain == domain && a.IsMove));
            _ownShown.Clear();
            PutOwn();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Error("powers", $"Дерево сил «{PowerKey.DomainName(domain)}» не прочитано", ex);
            _tree = null;
            _state.Text = "Дерево не прочитано: " + ex.Message;
            _state.Foreground = Ui.Bad;
        }
        _canvas.Tree = _tree;
        _canvas.SelectedNode = null;
        _canvas.IsEnabledForEdit = CanEdit;
        FillAddMenu();
        LoadAtlas(domain);
        Refresh();
        ShowProperties();
        Dispatcher.UIThread.Post(() => _canvas.Fit(), DispatcherPriority.Background);
    }

    /// <summary>(a move of the body is learned in the window of skills: the tree has magic only — 0.9.77)</summary>
    private List<OwnAbility> OwnHere() => _own().Where(a => a.Domain == _domain && !a.IsMove).ToList();

    /// <summary>The project's abilities stand in the tree as they will in the game; it is written with them at the first change here.</summary>
    private void PutOwn()
    {
        if (_tree == null)
            return;
        AbilityEdits.TakeOut(_tree, _own().Where(a => a.Domain == _domain && a.IsMove));
        var own = OwnHere();
        foreach (uint gone in _ownShown.Where(k => own.All(a => !AbilityEdits.Same(a.Identity, k))).ToList())
            if (_tree.Nodes.FirstOrDefault(n => AbilityEdits.Same(n.Key.Value, gone)) is { } node)
                _tree.Remove(node);
        _ownShown.Clear();
        _canvas.Own.Clear();
        foreach (var a in own)
        {
            AbilityEdits.Put(_tree, a);
            _ownShown.Add(a.Identity);
            _canvas.Own.Add(a.Identity & 0xFFFF);
        }
    }

    private OwnAbility? OwnAt(PowerNode node) => _canvas.Own.Contains(node.Key.Value & 0xFFFF) ? OwnHere().FirstOrDefault(a => AbilityEdits.Same(a.Identity, node.Key.Value)) : null;

    /// <summary>An ability of the project's own was changed, made or taken away in its window.</summary>
    public void OwnChanged()
    {
        PutOwn();
        LoadAtlas(_domain);
        FillAddMenu();
        Refresh();
        ShowProperties();
    }

    /// <summary>Shows an ability's place: its tree, the node chosen.</summary>
    public void ShowOwn(OwnAbility a)
    {
        ShowDomain(a.Domain);
        Select(_tree?.Nodes.FirstOrDefault(n => AbilityEdits.Same(n.Key.Value, a.Identity)));
    }

    private async void LoadAtlas(PowerDomain domain)
    {
        if (OwnHere() is { Count: > 0 } own)
        {
            // with the icons of the project's abilities: read anew, they may have been changed
            try
            {
                var project = _project();
                var copies = own.Select(a => a.Clone()).ToList();
                var (sheet, columns, lines) = await Task.Run(() =>
                {
                    var (rgba, c, r) = AbilityEdits.SheetPicture(_game, project, domain, copies, 256);
                    return (new Picture(c * 256, r * 256, rgba), c, r);
                });
                if (_domain == domain)
                    _canvas.SetAtlas(sheet.ToBitmap(), columns, lines);
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or ArgumentException)
            {
                Log.Warn("powers", $"Значки своих способностей не прочитаны: {ex.Message}");
            }
        }
        if (_atlases.TryGetValue(domain, out var known))
        {
            _canvas.SetAtlas(known.Atlas, known.Columns, known.Rows);
            return;
        }
        _canvas.SetAtlas(null, 1, 1);
        try
        {
            var (picture, cols, rows) = await Task.Run(() =>
            {
                var t = RfiTexture.Parse(_game.Read(new AssetPath("Resource.rpk", PowerKey.IconAtlas(domain))));
                // the game's grid: 512-pixel cells of the full texture (FUN_1001d3e30: width >> 9, height >> 9)
                return (TexturePictures.Decode(t, 1024), Math.Max(1, t.Width >> 9), Math.Max(1, t.Height >> 9));
            });
            var bitmap = picture.ToBitmap();
            _atlases[domain] = (bitmap, cols, rows);
            if (_domain == domain)
                _canvas.SetAtlas(bitmap, cols, rows);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or ArgumentException)
        {
            _atlases[domain] = (null, 1, 1);
            Log.Warn("powers", $"Значки домена «{PowerKey.DomainName(domain)}» не прочитаны: {ex.Message}");
        }
    }

    /// <summary>True when the window has the domain's icons (for checks).</summary>
    public bool HasIcons(PowerDomain d) => _atlases.TryGetValue(d, out var a) && a.Atlas != null;

    private void FillAddMenu()
    {
        var menu = (MenuFlyout)_addButton.Flyout!;
        menu.Items.Clear();
        foreach (var p in PowerCatalog.Of(_domain))
        {
            bool inTree = _tree?.Nodes.Any(n => n.Key.Identity == p.Identity) == true;
            menu.Items.Add(Ui.Item($"{p.Title} · {PowerKey.BindingName(p.Key.Binding)}{(inTree ? " · уже в дереве" : "")}{(p.InTree ? "" : " · в игре только у NPC")}",
                () => AddPower(p)));
        }
        menu.Items.Add(new Separator());
        var ability = Ui.Item("Своя способность из блоков…", () => _openAbility(null));
        ToolTip.SetTip(ability, "Сила со своим значком, которая делает то, что вы сложите из блоков; в дерево встаёт сама");
        menu.Items.Add(ability);
        menu.Items.Add(Ui.Item("Пустой узел (изучить можно, применить нельзя)", () => AddPower(null)));
        _addButton.IsEnabled = CanEdit && _tree != null;
    }

    // ---------------------------------------------------------------- editing

    /// <summary>
    /// One change: the tree before it goes on the undo list, the change is made, the tree is saved into the project
    /// (unless the game would choke on it — then it stays here, with the problems shown, until fixed or undone).
    /// </summary>
    private void Edit(string what, Action change)
    {
        if (_tree == null)
            return;
        if (!CanEdit)
        {
            _state.Text = "Откройте или создайте проект (меню «Файл»): правки сил сохраняются в проект.";
            _state.Foreground = Ui.Bad;
            return;
        }
        var before = _tree.Write();
        try
        {
            change();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _state.Text = ex.Message;
            _state.Foreground = Ui.Bad;
            return;
        }
        Remember(before);
        Save(what);
    }

    private void Remember(byte[] before)
    {
        _undo.Add(before);
        if (_undo.Count > 100)
            _undo.RemoveAt(0);
    }

    private void Save(string what)
    {
        if (_tree == null || _project() is not { } project)
            return;
        var fatal = _tree.Problems(_domain).FirstOrDefault(p => p.Fatal);
        if (fatal != null)
        {
            _state.Text = $"{what}. Не сохранено: {fatal.Text}. Исправьте или отмените (Ctrl+Z).";
            _state.Foreground = Ui.Bad;
        }
        else
        {
            try
            {
                PowerEdits.SaveTree(project, _domain, _tree);
                _fromProject = true;
                _state.Text = $"{what}. Сохранено в проект; в игре — по F5.";
                _state.Foreground = Ui.Good;
                _report($"Силы: {what}");
                Log.Info("powers", what);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _state.Text = "Не сохранено: " + ex.Message;
                _state.Foreground = Ui.Bad;
                Log.Error("powers", "Дерево сил не сохранено", ex);
            }
        }
        Refresh();
        ShowProperties();
    }

    public void Undo()
    {
        if (_undo.Count == 0 || _tree == null)
            return;
        int selected = _canvas.SelectedNode is { } s ? _tree.Nodes.IndexOf(s) : -1;
        var data = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _tree = PowerTree.Parse(data);
        _canvas.Tree = _tree;
        _canvas.SelectedNode = selected >= 0 && selected < _tree.Nodes.Count ? _tree.Nodes[selected] : null;
        FillAddMenu();
        Save("Правка отменена");
    }

    public void ResetToGame()
    {
        if (_project() is not { } project)
            return;
        if (PowerEdits.RemoveTree(project, _domain))
        {
            _report($"Силы: дерево «{PowerKey.DomainName(_domain)}» снова как в игре");
            ShowDomain(_domain);
            _state.Text = "Правка дерева убрана из проекта (файл — в backups): снова дерево игры.";
            _state.Foreground = Ui.Good;
        }
    }

    /// <summary>Adds a node: a power of the exe (null — a power of one's own, the next free number).</summary>
    public PowerNode? AddPower(PowerInfo? power)
    {
        if (_tree == null)
            return null;
        PowerNode? added = null;
        var parent = _canvas.SelectedNode ?? _tree.Nodes.FirstOrDefault();
        Edit(power != null ? $"Добавлена сила «{power.Russian}»" : "Добавлена своя сила", () =>
        {
            var key = power?.Key ?? PowerKey.Make(_domain, FreeNumber(), PowerBinding.Instant);
            var (x, y) = _canvas.FreeSpot(parent);
            string name = power?.English ?? "New Power";
            if (_tree.TextCodePage == 1251)
                name = power?.Russian ?? "Новая сила";
            added = new PowerNode
            {
                Key = key,
                NameIndex = _tree.AddText(name),
                DescriptionIndex = _tree.AddText(power != null ? "" : "A power of one's own: it can be studied but not cast."),
                X = MathF.Round(x, 2),
                Y = MathF.Round(y, 2),
            };
            _tree.Nodes.Add(added);
            if (parent != null)
                _tree.Link(added, parent);
            _canvas.SelectedNode = added;
        });
        FillAddMenu();
        _canvas.InvalidateVisual();
        return added;
    }

    private int FreeNumber()
    {
        var used = _tree!.Nodes.Select(n => n.Key.Number).Concat(PowerCatalog.Of(_domain).Select(p => p.Key.Number)).ToHashSet();
        int n = 1;
        while (used.Contains(n) && n < 255)
            n++;
        return n;
    }

    public void RemoveSelected()
    {
        if (_tree == null || _canvas.SelectedNode is not { } node)
            return;
        string name = _tree.NameOf(node);
        Edit($"Узел «{name}» убран", () =>
        {
            _tree.Remove(node);
            _canvas.SelectedNode = null;
        });
        FillAddMenu();
    }

    public void StartPicking()
    {
        if (_canvas.SelectedNode == null || !CanEdit)
            return;
        _canvas.PickMode = true;
        _canvas.InvalidateVisual();
        _state.Text = "Щёлкните на дереве узел, который нужен выбранному (Esc — отмена).";
        _state.Foreground = Ui.Accent;
    }

    private void StopPicking()
    {
        if (!_canvas.PickMode)
            return;
        _canvas.PickMode = false;
        _canvas.InvalidateVisual();
    }

    private void PickedPrerequisite(PowerNode needed)
    {
        StopPicking();
        AddPrerequisite(needed);
    }

    /// <summary>The selected node needs <paramref name="needed"/> (a straight link). False when it cannot.</summary>
    public bool AddPrerequisite(PowerNode needed)
    {
        StopPicking();
        if (_tree == null || _canvas.SelectedNode is not { } node)
            return false;
        if (_tree.CannotLink(node, needed) is { } why)
        {
            _state.Text = why;
            _state.Foreground = Ui.Bad;
            return false;
        }
        Edit($"«{_tree.NameOf(node)}» теперь требует «{_tree.NameOf(needed)}»", () => _tree.Link(node, needed));
        return true;
    }

    public void RemovePrerequisite(PowerNode node, PowerLink link)
    {
        if (_tree == null)
            return;
        Edit($"У «{_tree.NameOf(node)}» убрано требование «{(link.Target is { } t ? _tree.NameOf(t) : "?")}»", () => node.Links.Remove(link));
    }

    public void SetText(PowerNode node, bool description, string text)
    {
        if (_tree == null)
            return;
        var old = description ? _tree.DescriptionOf(node) : _tree.NameOf(node);
        if (old == text.Replace("\r\n", "\n").Replace("\n", "\r\n"))
            return;
        if (_tree.CannotHold(text) is { } why)
        {
            _state.Text = why;
            _state.Foreground = Ui.Bad;
            return;
        }
        int codePage = _tree.TextCodePage;
        Edit(description ? $"Описание «{_tree.NameOf(node)}» изменено" : $"«{old}» переименован в «{text}»",
            () => _tree.SetNodeText(node, description, text));
        if (codePage != 1251 && _tree.TextCodePage == 1251 && Eck.Core.Fonts.RussianLetters.Problem(_game) is { } dark)
        {
            _state.Text += " " + dark;
            _state.Foreground = Ui.Accent;
        }
    }

    public void SetKey(PowerNode node, PowerKey key, string what)
    {
        if (_tree == null || node.Key == key)
            return;
        Edit($"«{_tree.NameOf(node)}»: {what}", () => node.Key = key);
        FillAddMenu();
    }

    /// <summary>A power's focus cost (share 0…1; null — the game's).</summary>
    public void SetCost(PowerInfo power, float? cost)
    {
        if (_project() is not { } project)
            return;
        try
        {
            if (!_costs.Set(power.Identity, cost))
                return;
            PowerEdits.SaveCosts(project, _costs);
            float now = _costs.Get(power.Identity) ?? power.Cost;
            _state.Text = $"«{power.Russian}»: стоимость {Percent(now)} фокуса{(now == power.Cost ? " — как в игре" : $" (в игре {Percent(power.Cost)})")}. " +
                          "Сохранено; действует по F5 и с модом.";
            _state.Foreground = Ui.Good;
            _report($"Силы: стоимость «{power.Russian}» {Percent(now)}");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _state.Text = ex.Message;
            _state.Foreground = Ui.Bad;
        }
        ShowProperties();
    }

    private static string Percent(float share) => (share * 100).ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + " %";

    // ---------------------------------------------------------------- showing

    private void Refresh()
    {
        if (_tree == null)
            return;
        var problems = _tree.Problems(_domain);
        _canvas.Bad.Clear();
        foreach (var p in problems.Where(p => p.Fatal && p.Node != null))
            _canvas.Bad.Add(p.Node!);
        _canvas.InvalidateVisual();
        int fatal = problems.Count(p => p.Fatal);
        _problems.Text = problems.Count == 0 ? "Проверка: ошибок нет."
            : (fatal > 0 ? $"Ошибки, на которых игра сломается ({fatal}): " : "Замечания: ") +
              string.Join(" · ", problems.OrderByDescending(p => p.Fatal).Take(5).Select(p => p.Text)) + (problems.Count > 5 ? $" … и ещё {problems.Count - 5}" : "");
        _problems.Foreground = fatal > 0 ? Ui.Bad : Ui.Dim;
        _problems.TextWrapping = TextWrapping.Wrap;
        var project = _project();
        int castable = _tree.Nodes.Count(n => PowerCatalog.Find(n.Key) != null);
        _source.Text = $"{PowerKey.DomainName(_domain)}: {_tree.Nodes.Count} узлов, игра применяет {castable}{(_ownShown.Count > 0 ? $", своих способностей {_ownShown.Count}" : "")}. " +
                       (project == null ? "Проекта нет — только просмотр." : _fromProject ? $"Правка проекта «{project.Name}»." : "Как в игре.") +
                       (_tree.TextCodePage == 1251 ? " Тексты русские." : "");
        _undoButton.IsEnabled = _undo.Count > 0;
        _resetButton.IsEnabled = _fromProject && project != null;
        if (_state.Text is null or "")
        {
            _state.Text = project == null ? "Откройте или создайте проект (меню «Файл»), чтобы менять силы." :
                "Выберите узел. Правки сохраняются в проект сразу; в игре — по F5 (тестовая копия).";
            _state.Foreground = Ui.Dim;
        }
    }

    private void ShowProperties()
    {
        _sync = true;
        _props.Children.Clear();
        if (_tree == null)
        {
            _sync = false;
            return;
        }
        if (_canvas.SelectedNode is not { } node || !_tree.Nodes.Contains(node))
        {
            _props.Children.Add(Ui.Title("Дерево сил"));
            _props.Children.Add(Wrap(
                "Так игра показывает силы домена на экране тауматургии. Узел — сила; линии — требования: узел открыт для изучения, " +
                "когда изучены все узлы, к которым идут его линии. Выберите узел, чтобы изменить его. Узлы двигаются мышью, а точки на концах " +
                "линий — вокруг круга или на другой узел.", Ui.Dim));
            _props.Children.Add(Wrap(
                "Что можно: названия и описания, места на экране, требования, нужную технику Прозрения, какую силу игры применяет узел, " +
                "добавить и убрать узлы, стоимость сил в фокусе. Новые эффекты — это свои способности: их складывают из блоков.", Ui.Dim));
            _props.Children.Add(Ui.Row(Ui.Button("Свои способности…", () => _openAbility(null), "Окно, где способность складывается из блоков")));
            _props.Children.Add(Ui.Title("Силы, которые умеет игра"));
            foreach (var p in PowerCatalog.Of(_domain))
            {
                bool inTree = _tree.Nodes.Any(n => n.Key.Identity == p.Identity);
                float cost = _costs.Get(p.Identity) ?? p.Cost;
                _props.Children.Add(Wrap($"{p.Title} — {PowerKey.BindingName(p.Key.Binding)}, {Percent(cost)} фокуса" +
                                         (p.Npc ? ", применяют NPC" : "") + (inTree ? "" : " · нет в дереве"), inTree ? Brushes.Gainsboro : Ui.Dim));
            }
            _sync = false;
            return;
        }
        var key = node.Key;
        bool root = _tree.Nodes.IndexOf(node) == 0;
        var power = PowerCatalog.Find(key);
        if (OwnAt(node) is { } own)
        {
            ShowOwnProperties(node, own);
            _sync = false;
            return;
        }
        _props.Children.Add(Ui.Title(_tree.NameOf(node) is { Length: > 0 } n ? n : "(без названия)"));
        _props.Children.Add(Ui.Text($"Узел {_tree.Nodes.IndexOf(node) + 1} из {_tree.Nodes.Count}{(root ? " — корень дерева" : "")} · ключ {key}", 12, Ui.Dim));

        // texts
        var name = new TextBox { Text = _tree.NameOf(node), IsEnabled = CanEdit, Tag = "name" };
        name.LostFocus += (_, _) => { if (!_sync) SetText(node, false, name.Text ?? ""); };
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetText(node, false, name.Text ?? ""); };
        var description = new TextBox
        {
            Text = _tree.DescriptionOf(node).Replace("\r\n", "\n"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90,
            IsEnabled = CanEdit, Tag = "description",
        };
        description.LostFocus += (_, _) => { if (!_sync) SetText(node, true, description.Text ?? ""); };
        _props.Children.Add(Label("Название"));
        _props.Children.Add(name);
        _props.Children.Add(Label("Описание (подсказка в игре)"));
        _props.Children.Add(description);

        // what it casts
        _props.Children.Add(Label("Какую силу применяет"));
        var choices = PowerCatalog.Of(_domain).ToList();
        var items = choices.Select(p => $"{p.Title} · {PowerKey.BindingName(p.Key.Binding)}").ToList();
        if (power == null)
            items.Add($"Своя: номер {key.Number}, {PowerKey.BindingName(key.Binding)} — игра не применяет");
        var which = new ComboBox
        {
            ItemsSource = items, SelectedIndex = power != null ? choices.IndexOf(power) : items.Count - 1,
            HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = CanEdit, Tag = "power",
        };
        which.SelectionChanged += (_, _) =>
        {
            if (_sync || which.SelectedIndex < 0 || which.SelectedIndex >= choices.Count)
                return;
            var p = choices[which.SelectedIndex];
            var k = new PowerKey(p.Identity).WithTechnique(key.Technique).WithVariant(key.Variant & 1);
            Later(() => SetKey(node, k, $"применяет «{p.Russian}»"));
        };
        _props.Children.Add(which);
        if (power != null)
        {
            _props.Children.Add(Wrap($"Игра применяет: {power.Title}. " + (power.Npc ? "Её применяют и NPC в бою." : "NPC её не применяют.") +
                                     (power.NameIsGuess ? " Название — по имени класса в exe (в игре у силы нет подписи)." : ""), Ui.Good));
        }
        else
        {
            _props.Children.Add(Wrap("× Такой силы нет в коде игры: узел можно изучить, но применить нельзя (игра отвечает звуком неудачи).", Ui.Bad));
        }
        var number = new NumericUpDown
        {
            Minimum = 1, Maximum = 255, Increment = 1, Value = key.Number, FormatString = "0", Width = 150, IsEnabled = CanEdit, Tag = "number",
        };
        number.ValueChanged += (_, _) =>
        {
            if (!_sync && number.Value is { } v)
                Later(() => SetKey(node, key.WithNumber((int)v), $"номер силы {(int)v}"));
        };
        var binding = new ComboBox
        {
            ItemsSource = new[] { PowerBinding.Instant, PowerBinding.Sustained, PowerBinding.Continuous }.Select(PowerKey.BindingName).ToList(),
            SelectedIndex = Math.Clamp((int)key.Binding, 0, 2), Width = 170, IsEnabled = CanEdit, Tag = "binding",
        };
        binding.SelectionChanged += (_, _) =>
        {
            if (!_sync && binding.SelectedIndex >= 0)
                Later(() => SetKey(node, key.WithBinding((PowerBinding)binding.SelectedIndex), $"привязка «{PowerKey.BindingName((PowerBinding)binding.SelectedIndex)}»"));
        };
        _props.Children.Add(Ui.Row(Ui.Column(2, Label("Номер (и значок)"), number), Ui.Column(2, Label("Привязка"), binding)));
        _props.Children.Add(Wrap("Номер и привязка вместе выбирают силу в коде игры; длительной силе нужна техника Сосредоточения «Непрерывность».", Ui.Dim));

        // requirements of the character
        var technique = new ComboBox
        {
            ItemsSource = PowerKey.Techniques, SelectedIndex = Math.Clamp(key.Technique, 0, PowerKey.Techniques.Count - 1),
            HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = CanEdit, Tag = "technique",
        };
        technique.SelectionChanged += (_, _) =>
        {
            if (!_sync && technique.SelectedIndex >= 0)
                Later(() => SetKey(node, key.WithTechnique(technique.SelectedIndex), $"нужна техника «{PowerKey.TechniqueName(technique.SelectedIndex)}»"));
        };
        _props.Children.Add(Label("Нужная техника навыка «Прозрение» (Insight)"));
        _props.Children.Add(technique);
        var variant = new ComboBox
        {
            ItemsSource = PowerKey.Variants, SelectedIndex = Math.Clamp(key.Variant, 0, PowerKey.Variants.Count - 1),
            HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = CanEdit, Tag = "variant",
        };
        variant.SelectionChanged += (_, _) =>
        {
            if (!_sync && variant.SelectedIndex >= 0)
                Later(() => SetKey(node, key.WithVariant(variant.SelectedIndex), $"вид узла «{PowerKey.VariantName(variant.SelectedIndex)}»"));
        };
        _props.Children.Add(Label("Вид узла"));
        _props.Children.Add(variant);
        if (key.Variant > 1)
            _props.Children.Add(Wrap("«Массовая» и «Направленная» — другие силы для игры: таких в её коде нет, применить нельзя.", Ui.Dim));

        // cost
        if (power != null)
        {
            float game = power.Cost, mine = _costs.Get(power.Identity) ?? game;
            _props.Children.Add(Label("Стоимость, % фокуса"));
            var cost = new NumericUpDown
            {
                Minimum = 0, Maximum = 100, Increment = 1, Value = (decimal)Math.Round(mine * 100, 1), FormatString = "0.#", Width = 150,
                IsEnabled = CanEdit && _exeCosts != null, Tag = "cost",
            };
            cost.ValueChanged += (_, _) =>
            {
                if (!_sync && cost.Value is { } v)
                    Later(() => SetCost(power, (float)Math.Round((double)v / 100, 4)));
            };
            var back = Ui.Button($"Как в игре ({Percent(game)})", () => SetCost(power, null));
            back.IsEnabled = CanEdit && mine != game;
            _props.Children.Add(Ui.Row(cost, back));
            _props.Children.Add(Wrap(_exeCosts == null
                ? "Стоимость меняется только для сборки игры V 0.9.5.2g — у вас другая, поле закрыто."
                : "Стоимость — у самой силы (всех её узлов и у NPC). Действует в тестовой копии (F5) и в моде для игроков.", Ui.Dim));
        }

        AddPlace(node, root);
        if (!root)
        {
            var remove = Ui.Button("Убрать узел", RemoveSelected,
                "Сохранённые персонажи потеряют эту силу, когда откроют дерево (так устроена игра)");
            remove.IsEnabled = CanEdit;
            remove.Foreground = Ui.Bad;
            _props.Children.Add(remove);
            _props.Children.Add(Wrap("Если узел убрать или поменять ему силу, персонажи из старых сохранений потеряют её, открыв дерево.", Ui.Dim));
        }
        _sync = false;
    }

    /// <summary>A node of an ability of the project's own: here — its place and what is needed before it, the rest is in its window.</summary>
    private void ShowOwnProperties(PowerNode node, OwnAbility own)
    {
        _props.Children.Add(Ui.Title(own.Name));
        _props.Children.Add(Ui.Text($"Своя способность проекта, {AbilityEdits.KindName(own.Kind)}", 12, Ui.Dim));
        if (own.Description.Trim().Length > 0)
            _props.Children.Add(Wrap(own.Description, Brushes.Gainsboro));
        _props.Children.Add(Ui.Row(Ui.Button("Изменить…", () => _openAbility(own.Identity), "Название, значок, стоимость и блоки — в окне своих способностей")));
        AddPlace(node, root: false);
    }

    /// <summary>What a node needs and where it stands.</summary>
    private void AddPlace(PowerNode node, bool root)
    {
        var tree = _tree!;
        // prerequisites
        _props.Children.Add(Label(root ? "Требования: у корня их нет" : "Требует (все должны быть изучены)"));
        foreach (var l in node.Links.ToList())
        {
            var t = l.Target;
            var row = new DockPanel();
            var drop = Ui.Button("убрать", () => RemovePrerequisite(node, l));
            drop.IsEnabled = CanEdit;
            DockPanel.SetDock(drop, Dock.Right);
            row.Children.Add(drop);
            row.Children.Add(Ui.Text(t != null ? $"• {tree.NameOf(t)}" : $"• узел {l.RawTarget} — его нет", 13, t != null ? Brushes.Gainsboro : Ui.Bad));
            _props.Children.Add(row);
        }
        if (!root)
        {
            var add = Ui.Button(_canvas.PickMode ? "Щёлкните узел на дереве…" : "Добавить требование…", StartPicking,
                "Затем щёлкните на дереве узел, который нужен этому");
            add.IsEnabled = CanEdit;
            _props.Children.Add(add);
        }
        var dependents = tree.Dependents(node).Select(tree.NameOf).ToList();
        if (dependents.Count > 0)
            _props.Children.Add(Wrap("Нужен для: " + string.Join(", ", dependents), Ui.Dim));

        // position
        var x = new NumericUpDown { Minimum = -2000, Maximum = 2000, Increment = 1, Value = (decimal)node.X, FormatString = "0.##", Width = 170, IsEnabled = CanEdit, Tag = "x" };
        var y = new NumericUpDown { Minimum = -2000, Maximum = 2000, Increment = 1, Value = (decimal)node.Y, FormatString = "0.##", Width = 170, IsEnabled = CanEdit, Tag = "y" };
        void Move()
        {
            if (_sync || x.Value is not { } vx || y.Value is not { } vy || ((float)vx == node.X && (float)vy == node.Y))
                return;
            Later(() => Edit($"«{tree.NameOf(node)}» передвинут", () =>
            {
                node.X = (float)vx;
                node.Y = (float)vy;
            }));
        }
        x.ValueChanged += (_, _) => Move();
        y.ValueChanged += (_, _) => Move();
        _props.Children.Add(Ui.Row(Ui.Column(2, Label("X"), x), Ui.Column(2, Label("Y (вверх — меньше)"), y)));
    }

    private static TextBlock Label(string text) => Ui.Text(text, 12, Ui.Accent);

    private static TextBlock Wrap(string text, IBrush color)
    {
        var t = Ui.Text(text, 12, color);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    /// <summary>After the current input event (a list's own selection handling finishes first).</summary>
    private static void Later(Action a) => Dispatcher.UIThread.Post(a, DispatcherPriority.Background);
}
