using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Powers;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>The project's own movements for the block «Своё движение».</summary>
/// <param name="All">All of them now.</param>
/// <param name="Add">One out of a file: it is in the project then; null — it was not taken.</param>
/// <param name="Open">The window of movements, at one.</param>
public sealed record MotionLinks(Func<IReadOnlyList<Eck.Core.Motions.LoadedMotion>> All, Func<string?, Task<Eck.Core.Motions.OwnMotion?>> Add, Action<uint?> Open);

/// <summary>
/// A window with a sheet of blocks and a panel: «Свои способности» (<see cref="AbilityWindow"/>) and «Свои события уровня» (<see cref="RuleWindow"/>).
/// The panel has two pages: of the ability or the event itself, and of the chosen block. Every change counts at once.
/// </summary>
public abstract class BlockWindow : Window
{
    protected readonly GameData _game;
    protected readonly AbilityCanvas _canvas;
    protected readonly StackPanel _panel = new() { Spacing = 6 };
    protected readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    protected readonly Button _blockButton;
    private readonly StackPanel _problems = new() { Spacing = 2 };
    private readonly ToggleButton _ownPage, _blockPage = Ui.Toggle("Блок", flat: true);
    protected int _node;
    protected bool _onBlock;
    private List<AbilitySound>? _sounds;

    protected BlockWindow(GameData game, AbilityCanvas canvas, string ownPage)
    {
        _game = game;
        _canvas = canvas;
        _ownPage = Ui.Toggle(ownPage, flat: true);
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _blockButton = Ui.Button("＋ Блок ▾", () => { }, "Новый блок после выбранного. Можно и двойным щелчком по пустому месту, и потянув стрелку из точки под блоком");
        _blockButton.Flyout = BlockMenu(kind => AddAfter(kind));
        _ownPage.Click += (_, _) => ShowPage(false);
        _blockPage.Click += (_, _) => ShowPage(true);
        _canvas.Chosen += ChooseNode;
        _canvas.HeadChosen += () =>
        {
            _node = 0;
            _onBlock = false;
            _canvas.Show(Script, 0);
            BuildPanel();
        };
        _canvas.Moved += _ => Change(() => { }, rebuild: false);
        _canvas.DeleteAsked += DeleteNode;
        _canvas.NewAt += p => BlockMenu(kind => AddAt(kind, p)).ShowAt(_canvas, showAtPointer: true);
        _canvas.Linked += OnLinked;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && FocusManager?.GetFocusedElement() is not TextBox)
            {
                Undo();
                e.Handled = true;
            }
            else if (e.Key == Key.F5)
            {
                Play();
                e.Handled = true;
            }
        };
        Closed += (_, _) => WavePlayer.Stop();
    }

    // ---------------------------------------------------------------- what differs

    /// <summary>What is open: an ability, an event; null — nothing.</summary>
    protected abstract BlockScript? Script { get; }
    /// <summary>One change: made and written, it can be undone. <paramref name="rebuild"/> false — the caller shows the window anew itself.</summary>
    protected abstract void Change(Action change, bool rebuild = true);
    public abstract void Undo();
    protected abstract void Play();
    protected abstract void ShowAll(bool fit = false);
    /// <summary>The page of the ability or the event itself.</summary>
    protected abstract void BuildOwn();
    /// <summary>An event of a level: the blocks that speak of a level are offered too, «на игрока» stands for «на себя».</summary>
    protected virtual bool OfLevel => false;
    /// <summary>A field for something of the level or of the game that only the window itself can offer; null — there is none for it.</summary>
    protected virtual Control? OwnField(AbilityParam p, Values values, AbilityNode? node) => null;
    /// <summary>The things of the game a character can carry.</summary>
    protected abstract IReadOnlyList<(uint Id, string Label)> Items { get; }

    // ---------------------------------------------------------------- the window

    /// <summary>The common shape: the bar on top, the sheet in the middle (something may stand on its left), the panel on its right, what is wrong below.</summary>
    protected Control Layout(Control bar, Control? left = null)
    {
        var tools = Ui.Row(_blockButton, Ui.Button("Показать всё", () => _canvas.Fit(), "Home"), Mark(AbilityCanvas.AskColour, "спрашивает"), Mark(AbilityCanvas.ActColour, "делает"), Mark(AbilityCanvas.FlowColour, "пауза и повтор"));
        tools.Margin = new Thickness(8, 2, 8, 4);
        var sheet = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        sheet.Children.Add(tools);
        sheet.Children.Add(_canvas);

        var pages = Ui.Row(_ownPage, _blockPage);
        pages.Margin = new Thickness(8, 6, 8, 2);
        var right = new DockPanel { Background = Ui.BarBack };
        DockPanel.SetDock(pages, Dock.Top);
        right.Children.Add(pages);
        right.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(10, 6, 18, 12), Child = _panel } });

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions(left != null ? "250,5,*,5,470" : "0,0,*,5,470") };
        void Put(Control c, int column)
        {
            Grid.SetColumn(c, column);
            middle.Children.Add(c);
        }
        GridSplitter Split() => new() { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        if (left != null)
        {
            Put(left, 0);
            Put(Split(), 1);
        }
        Put(sheet, 2);
        Put(Split(), 3);
        Put(right, 4);
        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = Ui.Column(3, _state, _problems) };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        return root;
    }

    private static Control Mark(Color c, string word) =>
        new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Children = { new Rectangle { Width = 5, Height = 14, Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center }, Ui.Text(word, 12, Ui.Dim) },
        };

    public int ChosenNode => _node;
    public AbilityCanvas Canvas => _canvas;
    public StackPanel Panel => _panel;
    public string StateText => _state.Text ?? "";
    public string ProblemsText => string.Join("\n", _problems.Children.OfType<TextBlock>().Select(t => t.Text));

    protected void ShowProblems(List<AbilityProblem>? list)
    {
        _problems.Children.Clear();
        if (list == null)
            return;
        foreach (var p in list.Take(4))
        {
            var line = Ui.Text((p.Fatal ? "Ошибка: " : "Внимание: ") + p.Text, 12, p.Fatal ? Ui.Bad : Ui.Dim);
            if (p.Node is { } node)
            {
                line.Cursor = new Cursor(StandardCursorType.Hand);
                ToolTip.SetTip(line, "Щелчок — показать этот блок");
                line.PointerPressed += (_, _) => ChooseNode(node.Id);
            }
            _problems.Children.Add(line);
        }
        if (list.Count > 4)
            _problems.Children.Add(Ui.Text($"… и ещё {list.Count - 4}", 12, Ui.Dim));
        if (list.Count == 0)
            _problems.Children.Add(Ui.Text("Замечаний нет.", 12, Ui.Dim));
    }

    // ---------------------------------------------------------------- blocks

    /// <summary>The kinds of blocks as a menu; <paramref name="unlink"/> — at the end of an arrow that leads somewhere now.</summary>
    private MenuFlyout BlockMenu(Action<string> pick, Action? unlink = null)
    {
        var menu = new MenuFlyout();
        if (unlink != null)
        {
            menu.Items.Add(Ui.Item("Убрать связь", unlink));
            menu.Items.Add(Ui.Separator());
        }
        MenuItem Item(AbilityBlock b)
        {
            var item = Ui.Item(b.Title, () => pick(b.Key));
            ToolTip.SetTip(item, b.Help);
            return item;
        }
        // those of a level first: they are what an event is made for
        var all = AbilityBlocks.All.Where(b => OfLevel || !b.OfLevel).OrderBy(b => !b.OfLevel).ToList();
        foreach (var (group, title) in new[] { (AbilityGroup.Act, "Сделать"), (AbilityGroup.Ask, "Спросить") })
        {
            var sub = new MenuItem { Header = title };
            bool level = false;
            foreach (var b in all.Where(b => b.Group == group))
            {
                if (level && !b.OfLevel)
                    sub.Items.Add(Ui.Separator());
                level = b.OfLevel;
                sub.Items.Add(Item(b));
            }
            menu.Items.Add(sub);
        }
        foreach (var b in all.Where(b => b.Group == AbilityGroup.Flow))
            menu.Items.Add(Item(b));
        return menu;
    }

    private const float Step = 124;

    /// <summary>A new block after the chosen one (or at the end of the course): what came after comes after the new one.</summary>
    public AbilityNode? AddAfter(string kind)
    {
        if (Script is not { } a || a is Eck.Core.Rules.LevelRule { IsBeing: true })
            return null;
        AbilityNode? made = null;
        Change(() =>
        {
            var after = a.Node(_node) ?? Last(a);
            if (after == null)
            {
                made = a.Add(kind, 40, OfLevel ? 116 : 60);
                return;
            }
            made = a.Add(kind, after.X, after.Y + Step);
            made.Next = after.Next;
            after.Next = made.Id;
            // those under it make room
            if (a.Nodes.Any(n => n != made && Math.Abs(n.X - made.X) < AbilityCanvas.BoxWidth && Math.Abs(n.Y - made.Y) < AbilityCanvas.BoxHeight + 20))
                foreach (var n in a.Nodes.Where(n => n != made && n != after && Math.Abs(n.X - made.X) < AbilityCanvas.BoxWidth && n.Y > after.Y + 10))
                    n.Y += Step;
        }, rebuild: false);
        Made(made);
        return made;
    }

    /// <summary>A new block at a place of the sheet: the chosen one leads to it when it led nowhere.</summary>
    public AbilityNode? AddAt(string kind, Point at)
    {
        if (Script is not { } a)
            return null;
        AbilityNode? made = null;
        Change(() =>
        {
            var from = a.Node(_node) ?? Last(a);
            made = a.Add(kind, MathF.Round((float)at.X), MathF.Round((float)at.Y));
            if (from != null && from != made && from.Next == 0)
                from.Next = made.Id;
        }, rebuild: false);
        Made(made);
        return made;
    }

    private void Made(AbilityNode? node)
    {
        _node = node?.Id ?? _node;
        _onBlock = node != null;
        ShowAll();
        _canvas.Reveal(_node);
    }

    /// <summary>The last block of the course from the first one along the usual ways out.</summary>
    private static AbilityNode? Last(BlockScript a)
    {
        var seen = new HashSet<int>();
        var n = a.Node(a.Start);
        while (n != null && seen.Add(n.Id) && a.Node(n.Next) is { } next && !seen.Contains(next.Id))
            n = next;
        return n;
    }

    private void OnLinked(int from, bool second, int to, Point at)
    {
        if (Script is not { } a || a.Node(from) is not { } source)
            return;
        if (to != 0)
        {
            Link(from, second, to);
            return;
        }
        int now = second ? source.Other : source.Next;
        BlockMenu(kind =>
        {
            AbilityNode? made = null;
            Change(() =>
            {
                made = a.Add(kind, MathF.Round((float)at.X), MathF.Round((float)at.Y));
                Lead(a.Node(from)!, second, made.Id);
            }, rebuild: false);
            Made(made);
        }, now == 0 ? null : () => Link(from, second, 0)).ShowAt(_canvas, showAtPointer: true);
    }

    private static void Lead(AbilityNode from, bool second, int to)
    {
        if (second)
            from.Other = to;
        else
            from.Next = to;
    }

    /// <summary>Leads a way out of a block to another one, 0 — to the end.</summary>
    public void Link(int from, bool second, int to)
    {
        if (from == to)
        {
            _state.Text = "Блок не может вести к самому себе: повтор делает блок «Повторить».";
            return;
        }
        if (Script is { } a)
            Change(() => Lead(a.Node(from)!, second, to));
    }

    public void DeleteNode(int id)
    {
        if (Script is not { } a || a.Node(id) is not { } node)
            return;
        int next = node.Next;
        Change(() => a.Remove(node), rebuild: false);
        _node = a.Node(next) != null ? next : 0;
        _onBlock = _node != 0;
        ShowAll();
    }

    public void ChooseNode(int id)
    {
        _node = Script?.Node(id)?.Id ?? 0;
        _onBlock = _node != 0;
        _canvas.Show(Script, _node);
        _canvas.Reveal(_node);
        BuildPanel();
    }

    /// <summary>The right panel: the chosen block or the ability, the event itself.</summary>
    public void ShowPage(bool block)
    {
        if (block && _node == 0 && Script is { Start: > 0 } a)
        {
            ChooseNode(a.Start);
            return;
        }
        _onBlock = block && _node != 0;
        BuildPanel();
    }

    protected void BuildPanel()
    {
        _panel.Children.Clear();
        _ownPage.IsChecked = !_onBlock;
        _blockPage.IsChecked = _onBlock;
        _blockPage.IsEnabled = Script is { Nodes.Count: > 0 };
        if (_onBlock && Script is { } a && a.Node(_node) is { } node)
            BuildBlock(a, node);
        else
            BuildOwn();
    }

    // ---------------------------------------------------------------- the chosen block

    /// <summary>Numbers and words by the keys of their parameters: of a block, of an event.</summary>
    protected sealed record Values(Func<string, float> Number, Action<string, float> SetNumber, Func<string, string> Text, Action<string, string> SetText, string Tag);

    private static Values Of(AbilityNode n) => new(k => n[k], (k, v) => n[k] = v, n.Text, n.SetText, "block-");

    private void BuildBlock(BlockScript a, AbilityNode node)
    {
        var numbers = AbilityEdits.Numbers(a);
        string Name(AbilityNode n) => (numbers.TryGetValue(n.Id, out int k) ? $"{k}. " : "") + (AbilityBlocks.Find(n.Kind)?.Title ?? n.Kind);
        if (AbilityBlocks.Find(node.Kind) is not { } block)
        {
            _panel.Children.Add(Ui.Text($"Блок «{node.Kind}» этому комплекту не известен.", 13, Ui.Bad));
            _panel.Children.Add(Ui.Row(Ui.Button("Удалить блок", () => DeleteNode(node.Id))));
            return;
        }
        _panel.Children.Add(Ui.Text(Name(node), 15, new SolidColorBrush(AbilityCanvas.ColourOf(node))));
        _panel.Children.Add(Ui.Text(block.Help, 12, Ui.Dim));
        var form = new Form();
        if (block.OnWhom)
            form.Row("На кого", Fields.Choice(["на цель", OfLevel ? "на игрока" : "на себя"], node.OnTarget ? 0 : 1, k => Change(() => node.OnTarget = k == 0)),
                OfLevel ? "Цель — тот, о ком событие, или кого выбрал блок «Существо уровня», «Найти цель», «Появляется»" : "Цель находит блок «Найти цель»").Tag = "block-whom";
        // (what does not matter now is not asked)
        foreach (var p in block.Params.Where(p => AbilityBlocks.Asked(node, p)))
            AddParam(form, Of(node), p, node);
        // where it goes on
        var others = a.Nodes.Where(n => n != node).OrderBy(n => numbers.GetValueOrDefault(n.Id, int.MaxValue)).ToList();
        void Way(string label, bool second, string tip)
        {
            int now = second ? node.Other : node.Next;
            var labels = new List<string> { "— конец —" };
            labels.AddRange(others.Select(Name));
            form.Row(label, Fields.Choice(labels, others.FindIndex(n => n.Id == now) + 1, k => Link(node.Id, second, k == 0 ? 0 : others[k - 1].Id)), tip).Tag = second ? "block-other" : "block-next";
        }
        if (block.Ways is { } ways)
        {
            Way($"Если «{ways.Yes}»", false, "К какому блоку идёт зелёная стрелка");
            Way($"Если «{ways.No}»", true, "К какому блоку идёт красная стрелка");
        }
        else
            Way("Потом", false, "Что дальше. Удобнее — потянуть стрелку из точки под блоком");
        _panel.Children.Add(form);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        void Button(string text, Action click, string tip, bool enabled = true)
        {
            var b = Ui.Button(text, click, tip);
            b.IsEnabled = enabled;
            b.Margin = new Thickness(0, 0, 6, 4);
            buttons.Children.Add(b);
        }
        Button("Сделать первым", () => Change(() => a.Start = node.Id), OfLevel ? "С него начнётся то, что делает событие" : "С него начнётся способность", a.Start != node.Id);
        Button("Копия", () =>
        {
            AbilityNode? made = null;
            Change(() =>
            {
                made = node.Clone();
                made.Id = a.Nodes.Max(n => n.Id) + 1;
                (made.X, made.Y, made.Next, made.Other) = (node.X + 40, node.Y + 40, node.Next, 0);
                a.Nodes.Add(made);
                node.Next = made.Id;
            }, rebuild: false);
            Made(made);
        }, "Такой же блок сразу после этого");
        Button("Удалить блок", () => DeleteNode(node.Id), "Delete — что вело к нему, поведёт к следующему");
        _panel.Children.Add(buttons);
    }

    /// <summary>The project's own movements (0.9.63); null — the window is not joined to them.</summary>
    public MotionLinks? Motions { get; set; }

    /// <summary>A movement was written or is gone: the block shows it.</summary>
    public abstract void MotionsChanged();

    private async Task AddMotion(Action<string> set)
    {
        if (Motions == null)
            return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Файл с движением"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Движения: Blender, FBX, glTF, BVH")) { Patterns = Eck.Core.Motions.MotionImport.Extensions.Select(e => "*" + e).ToList() }],
            SuggestedStartLocation = MotionWindow.LastFolder == null ? null : await StorageProvider.TryGetFolderFromPathAsync(MotionWindow.LastFolder),
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } file)
            return;
        _state.Text = $"Блендер читает «{System.IO.Path.GetFileName(file)}»… это несколько секунд.";
        if (await Motions.Add(file) is { } made)
            set(new LevelRef(made.Id, made.Name).ToString());
        else
            _state.Text = $"Движение не взято: {System.IO.Path.GetFileName(file)}. Почему — в окне «Свои движения».";
    }

    /// <summary>The field of a parameter: of a block, or of the event itself (<paramref name="node"/> null).</summary>
    protected void AddParam(Form form, Values values, AbilityParam p, AbilityNode? node = null)
    {
        string? tip = p.Help.Length > 0 ? p.Help : null;
        void Number(float v) => Change(() => values.SetNumber(p.Key, v));
        void Words(string text) => Change(() => values.SetText(p.Key, text));
        switch (p.Field)
        {
            case AbilityField.Number:
            {
                var box = Fields.Number(values.Number(p.Key), p.Min, p.Max, p.Step, Number);
                box.Tag = values.Tag + p.Key;
                Control field = p.Unit.Length > 0 ? Ui.Row(box, Ui.Text(p.Unit, 12, Ui.Dim)) : box;
                form.Row(p.Title, field, tip);
                break;
            }
            case AbilityField.Choice:
                form.Row(p.Title, Fields.Choice(OfLevel ? p.Choices! : p.Choices!.Take(p.Choices!.Count - p.ForLevel).ToList(), Math.Clamp((int)MathF.Round(values.Number(p.Key)), 0, p.Choices!.Count - 1), k => Number(k)), tip).Tag = values.Tag + p.Key;
                break;
            case AbilityField.Text:
            {
                var box = new TextBox { MaxLength = AbilityEdits.TextMax, TextWrapping = TextWrapping.Wrap, Tag = values.Tag + p.Key };
                Fields.Committed(box, () => values.Text(p.Key), text => Words(text.Trim()));
                form.Row(p.Title, box, tip);
                break;
            }
            case AbilityField.Power when OwnField(p, values, node) is { } own:
                form.Row(p.Title, own, tip);
                break;
            case AbilityField.Power:
            {
                var powers = PowerCatalog.All;
                form.Row(p.Title, Fields.Choice(powers.Select(PowerLabel).ToList(), powers.ToList().FindIndex(x => x.Identity == (uint)values.Number(p.Key)), k => Number(powers[k].Identity)), tip).Tag = values.Tag + p.Key;
                break;
            }
            case AbilityField.Sound:
            {
                _sounds ??= AbilitySounds.Of(_game);
                var now = values.Text(p.Key);
                var choice = Fields.Choice(_sounds.Select(s => s.Title).ToList(), _sounds.FindIndex(s => s.Set.Equals(now, StringComparison.OrdinalIgnoreCase)), k =>
                {
                    Words(_sounds[k].Set);
                    Listen(_sounds[k].Set);
                });
                choice.Tag = values.Tag + p.Key;
                var play = Ui.Button("▶", () => Listen(values.Text(p.Key)), "Послушать");
                var row = new DockPanel();
                DockPanel.SetDock(play, Dock.Right);
                row.Children.Add(play);
                row.Children.Add(choice);
                form.Row(p.Title, row, tip);
                break;
            }
            case AbilityField.Item:
                form.Row(p.Title, ItemField(values, p.Key, Words), tip);
                break;
            case AbilityField.Motion:
            {
                var all = Motions?.All() ?? [];
                var now = LevelRef.Of(values.Text(p.Key));
                var labels = all.Select(l => l.Motion.Name).ToList();
                int at = all.ToList().FindIndex(l => l.Motion.Id == now.Id);
                if (at < 0 && now.Id != 0)
                    labels.Add($"{now.Name} — в проекте нет");
                var choice = Fields.Choice(labels, at >= 0 ? at : now.Id != 0 ? labels.Count - 1 : -1, k =>
                {
                    if (k < all.Count)
                        Words(new LevelRef(all[k].Motion.Id, all[k].Motion.Name).ToString());
                });
                choice.PlaceholderText = labels.Count == 0 ? "движений ещё нет" : "выберите движение";
                choice.Tag = values.Tag + p.Key;
                form.Row(p.Title, choice, "Движения проекта: сделанные в Блендере или взятые с Mixamo");
                form.Row("", Ui.Row(Ui.Button("Добавить из файла…", () => _ = AddMotion(Words), "Файл Блендера, FBX с Mixamo, glTF или BVH"),
                    Ui.Button("Посмотреть…", () => Motions?.Open(now.Id == 0 ? null : now.Id), "Окно «Свои движения»: как оно идёт, с какого кадра, что бьёт")));
                break;
            }
            case AbilityField.Script:
                form.Row(p.Title, ScriptField(values, p.Key), "Actor[0] — цель, Actor[1] — " + (OfLevel ? "игрок" : "кто применил"));
                break;
            default:
                if (OwnField(p, values, node) is { } mine)
                    form.Row(p.Title, mine, tip);
                break;
        }
    }

    /// <summary>A thing out of the game's list; one of the level (its own template) is shown by its name.</summary>
    protected virtual Control ItemField(Values values, string key, Action<string> set)
    {
        var now = LevelRef.Of(values.Text(key));
        int at = Items.ToList().FindIndex(i => i.Id == now.Id);
        var labels = Items.Select(i => i.Label).ToList();
        if (now.Id != 0 && at < 0)
        {
            labels.Insert(0, now.Name + ((now.Id & 0x80000000) != 0 ? " (из уровня)" : ""));
            at = 0;
        }
        int extra = labels.Count - Items.Count;
        var list = Fields.Choice(labels, now.Id == 0 ? -1 : at, k =>
        {
            if (k >= extra)
                // (the number of the list's line is kept beside the name already)
                set(new LevelRef(Items[k - extra].Id, Items[k - extra].Label.Split(" (G")[0]).ToString());
        });
        list.PlaceholderText = "— не выбрано —";
        list.Tag = values.Tag + key;
        if (ThingLine is { } line)
            SearchList.SetView(list, new PickView(() => labels.Select((l, i) => i >= extra ? line(Items[i - extra].Id, l) : new PickRow(l)).ToList(),
                [.. Eck.Core.Items.ItemWords.HeldGroups, .. Eck.Core.Items.ItemWords.WornGroups]));
        return list;
    }

    /// <summary>What the search says of a thing of the game (<see cref="MainWindow"/> knows its picture and its word).</summary>
    public static Func<uint, string, PickRow>? ThingLine { get; set; }

    protected static string PowerLabel(PowerInfo x) => $"{x.Title} — {PowerKey.DomainName(x.Domain).ToLowerInvariant()}";

    private void Listen(string set)
    {
        try
        {
            if (AbilitySounds.First(_game, set) is { } wav && App.Program.SelfTestDir == null)
                WavePlayer.Play(wav);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            _state.Text = "Звук не прочитан: " + ex.Message;
            Log.Warn("sound", $"{set}: {ex.Message}");
        }
    }

    /// <summary>A ready action with its number, or a script of one's own.</summary>
    private Control ScriptField(Values values, string key)
    {
        var script = values.Text(key);
        void Words(string text) => Change(() => values.SetText(key, text));
        var found = Eck.Core.Talk.TalkScripts.Find(AbilityBlocks.Scripts, script);
        var labels = AbilityBlocks.Scripts.Select(s => s.Title).ToList();
        labels.Add("свой скрипт…");
        int now = found is { } f ? AbilityBlocks.Scripts.TakeWhile(s => s.Key != f.Kind.Key).Count() : labels.Count - 1;
        var panel = new StackPanel { Spacing = 3 };
        var choice = Fields.Choice(labels, now, k => Words(k == labels.Count - 1 ? script + (script.EndsWith(' ') ? "" : " ") : AbilityBlocks.Scripts[k].Make(AbilityBlocks.Scripts[k].Default)));
        choice.Tag = "block-script";
        panel.Children.Add(choice);
        if (found is not { } ready)
        {
            var box = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 60, MaxLength = 1500 };
            Fields.Committed(box, () => values.Text(key).Replace("\r\n", "\n"), text => Words(text.Trim().Replace("\r\n", "\n")));
            panel.Children.Add(box);
            panel.Children.Add(Ui.Text($"Язык скриптов игры: Actor[0] — цель, Actor[1] — {(OfLevel ? "игрок" : "кто применил")}; каждое действие кончается «;».", 12, Ui.Dim));
            return panel;
        }
        if (ready.Kind.Param == Eck.Core.Talk.TalkParam.Number)
            panel.Children.Add(Fields.Number(float.TryParse(ready.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : 0, 1, 1000, 10,
                n => Words(ready.Kind.Make(((int)n).ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        panel.Children.Add(Ui.Text(ready.Kind.Help, 12, Ui.Dim));
        return panel;
    }
}
