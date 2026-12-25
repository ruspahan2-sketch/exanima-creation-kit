using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfi;
using Eck.Core.Levels;
using Eck.Core.Motions;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>What the window of abilities asks of the main one.</summary>
/// <param name="Changed">An ability was written, or taken away.</param>
/// <param name="Give">Gives an ability (its key) to the creature chosen in the level; a word why not, null — given.</param>
/// <param name="Users">Who has it, in words («» — nobody).</param>
/// <param name="Forget">Takes it from every creature before it is deleted; false — it cannot be.</param>
/// <param name="Renumbered">It went to another tree: the creatures that have the first key are to have the second.</param>
/// <param name="Play">Starts the game (F5).</param>
/// <param name="ShowTree">Opens the tree of powers at it.</param>
/// <param name="Items">The things of the game a character can carry.</param>
public sealed record AbilityLinks(Action Changed, Func<uint, string?> Give, Func<uint, string> Users, Func<uint, bool> Forget, Action<uint, uint> Renumbered, Action Play, Action<OwnAbility> ShowTree,
    IReadOnlyList<(uint Id, string Label)> Items);

/// <summary>
/// «Свои способности» (0.9.52, ТЗ §8.2–8.3): powers of the project's own, built of blocks — what the ability asks, what it does, in which order —
/// with a name, an icon, a cost and a place in the tree. Every change is in the project at once (<c>abilities/&lt;tree&gt;-&lt;number&gt;.json</c>), goes
/// into the test copy (F5) and into the mod; in the game the kit's module runs it (src/Eck.Runtime/eck_abilities.c).
/// </summary>
public sealed class AbilityWindow : BlockWindow
{
    private readonly Func<EckProject?> _project;
    private readonly Func<EckProject> _ensureProject;
    private readonly AbilityLinks _links;

    private readonly ComboBox _list = new() { MinWidth = 240, MaxDropDownHeight = 420 };
    private readonly TextBlock _who = Ui.Text("", 12, Ui.Dim);
    private readonly Button _undoButton, _giveButton, _playButton, _deleteButton;

    private List<OwnAbility> _abilities = [];
    private OwnAbility? _ability;
    private string _saved = "";
    private readonly Stack<string> _undo = new();
    private bool _sync;
    private Task<List<(uint Key, string Title, Bitmap Picture)>>? _icons;

    public AbilityWindow(GameData game, Func<EckProject?> project, Func<EckProject> ensureProject, AbilityLinks links)
        : base(game, new AbilityCanvas
        {
            NothingText = "Своих способностей в проекте ещё нет — «＋ Новая способность».",
            EmptyText = "Двойной щелчок здесь или «＋ Блок» — первое, что делает способность.",
        }, "Способность")
    {
        _project = project;
        _ensureProject = ensureProject;
        _links = links;
        Title = "Свои способности";
        Width = 1360;
        Height = 880;
        MinWidth = 1000;
        MinHeight = 600;

        var add = Ui.Button("＋ Новая способность ▾", () => { }, "Готовая способность за основу или пустая");
        add.Flyout = NewMenu();
        _deleteButton = Ui.Button("Удалить", Delete, "Убрать из проекта (файл — в backups). Приём комплекта — выключить; изменённый вами — вернуть, каким он был");
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — вернуть, как было до последней правки");
        _giveButton = Ui.Button("Дать выбранному существу", Give, "Существо, выбранное в уровне, будет применять её в бою");
        _playButton = Ui.Button("▶ В игру", () =>
        {
            _links.Play();
            _state.Text = PlayHint();
        }, "F5 — уровень запускается в игре, способность уже есть у вашего персонажа");
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2) };
        foreach (var c in new Control[] { _list, add, Ui.Button("Копия", Copy, "Такая же способность под другим номером"), _deleteButton, _undoButton, _giveButton, _playButton })
        {
            c.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(c);
        }
        _who.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_who);

        Content = Layout(bar);

        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _list.SelectedIndex >= 0 && _list.SelectedIndex < _abilities.Count)
                Choose(_abilities[_list.SelectedIndex].Identity);
        };
        Refresh();
    }

    // ---------------------------------------------------------------- for the self-test and the main window

    /// <summary>The project's own; the kit's moves of close combat stand after them in the list (<see cref="Moves"/>).</summary>
    public IReadOnlyList<OwnAbility> Abilities => _abilities.Where(a => !IsKits(a)).ToList();
    /// <summary>The moves of the kit as they are: nothing of them is in the project's files (0.9.77).</summary>
    public IReadOnlyList<OwnAbility> Moves => _abilities.Where(IsKits).ToList();
    public OwnAbility? Ability => _ability;

    protected override BlockScript? Script => _ability;
    protected override void Play() => _links.Play();
    protected override IReadOnlyList<(uint Id, string Label)> Items => _links.Items;
    protected override void Change(Action change, bool rebuild = true) => Edit(_ => change(), rebuild);
    public override void MotionsChanged() => Refresh();

    /// <summary>The icons to choose from, when they are read (for checks).</summary>
    public int IconCount => _icons is { IsCompletedSuccessfully: true } t ? t.Result.Count : 0;

    /// <summary>Reads the project's abilities again (another project, a snapshot put back).</summary>
    public void Refresh()
    {
        var faults = new List<string>();
        uint keep = _ability?.Identity ?? 0;
        _abilities = _project() is { } p ? AbilityEdits.Load(p, faults) : [];
        AddMoves();
        _ability = null;
        FillList();
        Choose((_abilities.FirstOrDefault(a => AbilityEdits.Same(a.Identity, keep)) ?? _abilities.FirstOrDefault())?.Identity ?? 0);
        _state.Text = faults.Count > 0 ? string.Join("; ", faults)
            : Abilities.Count == 0 ? "Своих способностей в проекте нет. Новая — кнопкой «＋ Новая способность»: возьмите готовую и меняйте." : $"В проекте своих способностей: {_abilities.Count}.";
    }

    public void Choose(uint key)
    {
        _ability = _abilities.FirstOrDefault(a => AbilityEdits.Same(a.Identity, key));
        _undo.Clear();
        _saved = _ability == null ? "" : Text(_ability);
        _node = 0;
        _onBlock = false;
        _sync = true;
        _list.SelectedIndex = _ability == null ? -1 : _abilities.IndexOf(_ability);
        _sync = false;
        ShowAll(fit: true);
    }

    private static string Text(OwnAbility a) => JsonSerializer.Serialize(a, EckJson.Options);

    // ---------------------------------------------------------------- the kit's moves of close combat (0.9.77)

    /// <summary>It is as the kit has it: no file of it in the project.</summary>
    private static bool IsKits(OwnAbility a) => KitMoves.IsAsKit(a);

    private bool IsOff(OwnAbility a) => KitMoves.Find(a) is { } m && _project()?.MovesOff?.Contains(m.Key) == true;

    /// <summary>The kit's moves after the project's own: also those that are off — here they are put on again.</summary>
    private void AddMoves()
    {
        _abilities.RemoveAll(IsKits);
        _abilities.AddRange(KitMoves.Of((IReadOnlyCollection<string>?)null, _abilities));
    }

    /// <summary>A move of the kit is in the game of this project, or not.</summary>
    public void PutMove(bool there)
    {
        if (_ability is not { } a || KitMoves.Find(a) is not { } move)
            return;
        var p = _ensureProject();
        var off = (p.MovesOff ?? []).Where(k => k != move.Key).Concat(there ? [] : new[] { move.Key }).Order(StringComparer.Ordinal).ToList();
        p.MovesOff = off.Count > 0 ? off : null;
        p.Save();
        FillList();
        ShowAll();
        _state.Text = there ? $"Приём «{a.Name}» есть в игре этого проекта." : $"Приёма «{a.Name}» в игре этого проекта не будет.";
        _links.Changed();
    }

    /// <summary>A new ability from a ready one; it is chosen and in the project.</summary>
    public OwnAbility? New(AbilityTemplate template) => Add(Spoken.In(template.Make()), template.Motion);

    /// <summary>A technique of a movement of the project's own (<see cref="MotionWindow"/>): what it is for is known from the movement.</summary>
    public OwnAbility? NewTechnique(LoadedMotion l) => Add(Spoken.In(AbilityTemplates.Technique(l.Motion.Id, l.Motion.Name, l.Motion.Lies, l.Motion.Strike > 0)), null, l);

    /// <param name="motion">The movement of the kit it plays: it goes into the project with it.</param>
    /// <param name="own">The movement of the project it plays: its picture is the icon.</param>
    private OwnAbility? Add(OwnAbility a, string? motion = null, LoadedMotion? own = null)
    {
        try
        {
            var p = _ensureProject();
            if (motion != null)
                MotionEdits.Prepare(p, a, motion, MotionImport.Body(_game), Tongue.T);
            else if (own != null)
                MotionEdits.Dress(p, a, own, MotionImport.Body(_game));
            a.Number = AbilityEdits.NextNumber(_abilities, a.Domain);
            a.Name = FreeName(a.Name);
            // a new character has it at once, in a place of the bar nobody has taken (1 and 2 are the game's own first powers)
            var taken = _abilities.Where(o => o.OnBar).Select(o => o.Slot).ToHashSet();
            if (a.OnBar)
                a.Slot = Enumerable.Range(3, 8).FirstOrDefault(s => !taken.Contains(s));
            AbilityEdits.Save(p, a);
            _abilities.Add(a);
            Sort();
            FillList();
            Choose(a.Identity);
            _state.Text = $"Новая способность «{a.Name}» — в проекте. {PlayHint()}";
            _links.Changed();
            return a;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            _state.Text = "Способность не создана: " + ex.Message;
            Log.Error("abilities", "новая способность", ex);
            return null;
        }
    }

    /// <summary>The project's own by their numbers, the kit's moves after them.</summary>
    private void Sort()
    {
        _abilities = _abilities.Where(a => !IsKits(a)).OrderBy(o => o.Domain).ThenBy(o => o.Number).ToList();
        AddMoves();
    }

    /// <summary>What to press in the game to see it.</summary>
    private string PlayHint() => _ability switch
    {
        { Kind: AbilityKind.Passive, Slot: > 0 } => "В игре она работает сама.",
        { Kind: not AbilityKind.Passive, OnBar: false } a => a.By switch
            {
                AbilityStart.Fallen when a.OnBack => "В игре: сработает сама, когда вашего персонажа собьют с ног и он упадёт на спину.",
                AbilityStart.Fallen => "В игре: сработает сама, когда вашего персонажа собьют с ног.",
                AbilityStart.Hurt => "В игре: сработает сама, когда вашего персонажа ранят и здоровья останется меньше трети.",
                AbilityStart.Kicked => "В игре: сработает сама, когда вашего персонажа бьют ногой в голову.",
                AbilityStart.Guard => "В игре: сработает сама, когда вашего персонажа бьют, а он нет.",
                var by => $"В игре: {AbilityEdits.StartName(by)}.",
            } +
            (a.IsMove ? " Где включают и изучают — навыки, клавиша K." : a.Slot > 0 ? "" : " В пробной игре он её уже знает; в моде её сначала изучают: P — дерево сил."),
        { Slot: > 0 } a => $"В игре: C — панель сил, затем {a.Slot % 10} — применить. P — дерево сил.",
        { } a => a.IsMove ? "В игре её сначала изучают: K — навыки." : "В игре её сначала изучают: P — дерево сил.",
        _ => "",
    };

    private string FreeName(string name)
    {
        if (_abilities.All(t => t.Name != name))
            return name;
        for (int i = 2; ; i++)
            if (_abilities.All(t => t.Name != $"{name} {i}"))
                return $"{name} {i}";
    }

    private MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout();
        foreach (var t in AbilityTemplates.All)
        {
            var item = Ui.Item(t.Title, () => New(t));
            ToolTip.SetTip(item, t.Help);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void Copy()
    {
        if (_ability == null)
            return;
        var copy = _ability.Clone();
        (copy.TreeX, copy.TreeY) = (null, null);
        Add(copy);
    }

    private void Delete()
    {
        if (_ability is not { } a)
            return;
        if (IsKits(a))
        {
            PutMove(IsOff(a));
            return;
        }
        if (_project() is not { } p)
            return;
        try
        {
            if (KitMoves.Find(a) == null && !_links.Forget(a.Identity))
                return;
            AbilityEdits.Remove(p, a);
            _abilities.Remove(a);
            _ability = null;
            Sort();
            FillList();
            // (a move of the kit the author had changed is again as the kit has it)
            var again = KitMoves.Find(a) is { } ? _abilities.FirstOrDefault(o => AbilityEdits.Same(o.Identity, a.Identity)) : null;
            Choose((again ?? _abilities.FirstOrDefault())?.Identity ?? 0);
            _state.Text = again != null ? $"Приём «{again.Name}» — снова как в комплекте (ваш файл — в backups)." : $"Способность «{a.Name}» убрана из проекта (файл — в backups).";
            _links.Changed();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _state.Text = "Не удалилось: " + ex.Message;
        }
    }

    private void Give()
    {
        if (_ability is not { } a)
            return;
        _state.Text = _links.Give(a.Identity) is { } why ? why
            : $"«{a.Name}» — у выбранного существа" + (a.Kind == AbilityKind.Passive || a.By >= AbilityStart.Fallen ? ": работает сама." : AbilityUse.Of(a.Creatures) is < 3 and var often ? $": в бою применяет её {AbilityUse.Choices[often].Title}."
                : ". Но «Противники применяют» — «никогда»: в бою оно её не применит.");
        ShowUsers();
    }

    // ---------------------------------------------------------------- editing

    /// <summary>One change: made and written. What cannot go into the game yet is written too, and named below.</summary>
    public void Edit(Action<OwnAbility> change, bool rebuild = true)
    {
        if (_ability is not { } a)
            return;
        var before = _saved;
        change(a);
        var now = Text(a);
        if (now == before)
            return;
        _undo.Push(before);
        _saved = now;
        Save();
        if (rebuild)
            ShowAll();
        else
        {
            _canvas.InvalidateVisual();
            ShowProblems();
        }
    }

    private void Save()
    {
        if (_ability is not { } a)
            return;
        try
        {
            AbilityEdits.Save(_ensureProject(), a);
            _state.Text = $"Сохранено в проект: {AbilityEdits.Folder}/{a.FileName}. В игре — после F5.";
            _links.Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Не сохранилось: " + ex.Message;
            Log.Error("abilities", "сохранение способности", ex);
        }
    }

    public override void Undo()
    {
        if (_ability is not { } now || !_undo.TryPop(out var before))
            return;
        var back = JsonSerializer.Deserialize<OwnAbility>(before, EckJson.Options)!;
        _abilities[_abilities.IndexOf(now)] = back;
        _ability = back;
        _saved = before;
        if (back.Node(_node) == null)
            _node = 0;
        Save();
        if (back.FileName != now.FileName && _project() is { } p)
        {
            // it goes back to the tree it was in
            AbilityEdits.Remove(p, now);
            _links.Renumbered(now.Identity, back.Identity);
            _links.Changed();
        }
        FillList();
        ShowAll();
        _state.Text = "Отменено. " + _state.Text;
    }

    /// <summary>Another tree: another number and file; the creatures that have it follow.</summary>
    public void MoveTo(PowerDomain domain)
    {
        if (_ability is not { } a || a.Domain == domain || _project() is not { } p)
            return;
        try
        {
            var before = _saved;
            uint old = a.Identity;
            AbilityEdits.Move(p, a, domain);
            _undo.Push(before);
            _saved = Text(a);
            _links.Renumbered(old, a.Identity);
            _links.Changed();
            _abilities = _abilities.OrderBy(o => o.Domain).ThenBy(o => o.Number).ToList();
            FillList();
            ShowAll();
            ShowUsers();
            _state.Text = $"«{a.Name}» теперь в дереве «{PowerKey.DomainName(domain)}», номер {a.Number}.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            _state.Text = "Не перенеслась: " + ex.Message;
            ShowAll();
        }
    }

    // ---------------------------------------------------------------- showing

    private void FillList()
    {
        _sync = true;
        _list.ItemsSource = _abilities.Select(NameOf).ToList();
        _list.PlaceholderText = _abilities.Count == 0 ? "способностей нет" : "выберите способность";
        _list.SelectedIndex = _ability == null ? -1 : _abilities.IndexOf(_ability);
        _sync = false;
    }

    private string NameOf(OwnAbility a) => IsKits(a) ? $"{a.Name}  ·  приём{(IsOff(a) ? ", выключен" : "")}" : a.Name;

    protected override void ShowAll(bool fit = false)
    {
        if (_ability != null && _list.SelectedIndex >= 0 && (_list.ItemsSource as IList<string>)?[_list.SelectedIndex] != NameOf(_ability))
            FillList();
        _deleteButton.Content = _ability is { } kits && KitMoves.Find(kits) != null ? IsKits(kits) ? IsOff(kits) ? "Включить" : "Выключить" : "Как в комплекте" : "Удалить";
        _canvas.Show(_ability, _node, fit);
        BuildPanel();
        ShowProblems();
        // (who has it is read from the level files: when an ability is chosen, given or moved, not at every change)
        if (fit)
            ShowUsers();
        _giveButton.IsEnabled = _playButton.IsEnabled = _blockButton.IsEnabled = _ability != null;
    }

    /// <summary>Who has it, beside the buttons (called again when a creature is given another).</summary>
    public void ShowUsers() => _who.Text = _ability == null ? "" : _links.Users(_ability.Identity) is { Length: > 0 } w ? "  У кого: " + w : "";

    private void ShowProblems()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        if (_ability is not { } a)
        {
            base.ShowProblems(null);
            return;
        }
        var list = AbilityEdits.Problems(a);
        if (_abilities.FirstOrDefault(o => o != a && o.OnBar && a.OnBar && o.Slot == a.Slot && a.Slot > 0) is { } same)
            list.Add(new AbilityProblem(false, $"Ячейка {a.Slot} панели — и у «{same.Name}»: у нового персонажа в ней будет одна из двух."));
        if (_project() is { } p && a.Nodes.Any(n => n.Kind == MotionEdits.Block))
            list.AddRange(MotionEdits.Missing([a], MotionEdits.Load(p).Select(l => l.Motion.Id).ToHashSet()).Select(m => new AbilityProblem(true, char.ToUpper(m[0]) + m[1..] + ".")));
        // (of the moves of one press the player chooses one himself, in the window of skills; those of two clicks go by turns)
        if (a.Kind != AbilityKind.Passive && a.By is AbilityStart.Fallen or AbilityStart.Kicked or AbilityStart.Guard or AbilityStart.Prone && !IsOff(a) &&
            _abilities.FirstOrDefault(o => !IsOff(o) && o != a && o.Kind != AbilityKind.Passive && o.By == a.By) is { } rival)
            list.Add(new AbilityProblem(false, $"«{rival.Name}» начинается так же: сработает та из двух, что готова и стоит в списке раньше."));
        if (LevelSkies.Missing(_project(), null, a) is { } dark)
            list.Add(dark);
        base.ShowProblems(list);
    }

    // ---------------------------------------------------------------- the ability itself

    protected override void BuildOwn()
    {
        if (_ability is not { } a)
        {
            _panel.Children.Add(Ui.Text("Способность — это сила со своим названием, значком и местом в дереве сил игры. Что она делает, складывается из блоков: найти цель, ударить, толкнуть, вылечить, подождать, повторить…", 13, Ui.Dim));
            _panel.Children.Add(Ui.Text("Начните с готовой: «＋ Новая способность».", 13));
            return;
        }
        // the icon beside the name
        var picture = new Image { Width = 84, Height = 84, Stretch = Stretch.Uniform };
        _ = ShowIcon(a, picture);
        var icon = Ui.Button("Значок ▾", () => { }, "Значок одной из сил игры или своя картинка");
        icon.Tag = "ability-icon";
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Flyout = IconPicker();
        var name = new TextBox { MaxLength = AbilityEdits.NameMax, Tag = "ability-name" };
        Fields.Committed(name, () => a.Name, text => Edit(x => x.Name = text.Trim()));
        ToolTip.SetTip(name, "Под этим именем она в игре: в дереве сил (P) или среди приёмов (K)");
        var words = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 62, MaxLength = AbilityEdits.DescriptionMax, Tag = "ability-words" };
        Fields.Committed(words, () => a.Description.Replace("\r\n", "\n"), text => Edit(x => x.Description = text.Trim()));
        ToolTip.SetTip(words, "Описание там же, в игре");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var side = Ui.Column(4, picture, icon);
        side.Margin = new Thickness(0, 0, 12, 0);
        var texts = Ui.Column(4, Ui.Text("Название", 12, Ui.Dim), name, Ui.Text("Описание", 12, Ui.Dim), words);
        Grid.SetColumn(texts, 1);
        head.Children.Add(side);
        head.Children.Add(texts);
        _panel.Children.Add(head);

        bool passive = a.Kind == AbilityKind.Passive, lasting = a.Kind == AbilityKind.Lasting;
        var form = new Form();
        NumericUpDown Number(string label, float value, float min, float max, float step, string tip, string tag, Action<float> set)
        {
            var box = Fields.Number(value, min, max, step, set);
            box.Tag = tag;
            form.Row(label, box, tip);
            return box;
        }

        form.Row("Как работает", Fields.Choice(["применил — сработала", "включил — работает, пока не выключит", "работает сама, всегда"], (int)a.Kind, k => Edit(x =>
            {
                x.Kind = (AbilityKind)k;
                if (x.Kind != AbilityKind.Passive && x.Slot == 0)
                    x.Slot = 3;
            })),
            "Мгновенная, длительная (второе нажатие её выключает) или пассивная").Tag = "ability-kind";
        if (!passive)
        {
            var starts = Enum.GetValues<AbilityStart>();
            form.Row("Когда", Fields.Choice(starts.Select(b => b == AbilityStart.Bar ? "по клавише на панели сил" : AbilityEdits.StartName(b)).ToList(), Array.IndexOf(starts, a.By), k => Edit(x =>
                {
                    bool had = x.OnBar;
                    x.By = starts[k];
                    if (x.OnBar != had)
                        x.Slot = x.OnBar ? 3 : Math.Min(x.Slot, 1);
                })), "Alt + ЛКМ — вместо укола игры; двойной щелчок — вместо её тяжёлого удара; «когда сбили с ног» — вместо того, как он встаёт сам; «когда ранят» — здоровья осталось меньше трети").Tag = "ability-by";
            if (a.By == AbilityStart.Fallen)
                form.Row("Упал", Fields.Choice(["на спину", "как угодно"], a.OnBack ? 0 : 1, k => Edit(x => x.OnBack = k == 0)),
                    "На спину — с живота и с бока он встаёт, как в самой игре. Как угодно — с живота он сначала перевернётся").Tag = "ability-back";
            if (!a.OnBar)
                form.Row("Оружие в руках", Fields.Choice(["не мешает", "только пустыми руками"], a.OnlyBareHands ? 1 : 0, k => Edit(x => x.BareHands = k == 1)),
                    "Пустыми руками — ни оружия, ни щита, ни факела: иначе щелчок остаётся за игрой").Tag = "ability-bare";
            if (a.By != AbilityStart.AltClickUnarmed && !a.OnlyBareHands)
                form.Row("С двуручным оружием", Fields.Choice(["можно", "нельзя"], a.WithTwoHanded ? 0 : 1, k => Edit(x => x.TwoHanded = k == 0)),
                    "Двуручное — всё, что держат обеими руками: большой меч, секира, алебарда, копьё. Нельзя — с таким оружием способность не срабатывает: Alt + левая кнопка остаётся ударом игры").Tag = "ability-two-handed";
            Number("Стоимость, % фокуса", a.Cost, 0, 100, 5, "Сколько фокуса уходит, пока руки её готовят. У «Взрыва» игры — 10", "ability-cost", v => Edit(x => x.Cost = v));
            if (lasting)
                Number("Держит фокуса, %", a.Upkeep, 0, 100, 5, "Пока она работает, фокуса у него меньше на столько. У «Пузыря» игры — 25", "ability-upkeep", v => Edit(x => x.Upkeep = v));
            if (a.OnBar)
                Number("Готовится, с", a.Windup, 0, 10, 0.1f, "Столько она готовится: его можно сбить. 0 — срабатывает сразу", "ability-windup", v => Edit(x => x.Windup = v));
            if (a.OnBar && a.Windup > 0)
            {
                var hands = AbilityBlocks.Hands;
                form.Row("Руки при этом", Fields.Choice(hands.Select(h => h.Seconds > 0 ? $"{h.Title} ({AbilityBlocks.Show(h.Seconds)} с)" : h.Title).ToList(), hands.ToList().FindIndex(h => h.Motion == a.Hands), k => Edit(x => x.Hands = hands[k].Motion)),
                    "Движение из игры. Если оно короче, чем готовится способность, она сработает раньше");
            }
            Number("Отдых, с", a.Cooldown, 0, 3600, 1, "Столько после применения её нельзя применить снова", "ability-cooldown", v => Edit(x => x.Cooldown = v));
        }
        if (passive || lasting)
            Number("Срабатывает раз в, с", a.Period, 0.1f, 600, 0.5f, "Как часто она заново проходит свои блоки", "ability-period", v => Edit(x => x.Period = v));
        _panel.Children.Add(form);

        _panel.Children.Add(Ui.Title("Кому и откуда"));
        form = new Form();
        var domains = PowerKey.FileDomains;
        form.Row("Изучается", Fields.Choice([$"решает комплект: {(a.LooksLikeMove ? "среди приёмов, K" : "в дереве сил, P")}", "в дереве сил (P)", "среди приёмов ближнего боя (K)"], (int)a.Home, k => Edit(x => x.Home = (AbilityHome)k)),
            "Приёмы тела — в окне навыков игры, рядом с Close Combat; магия — в дереве сил").Tag = "ability-home";
        if (!a.IsMove)
            form.Row("Дерево сил", Fields.Choice(domains.Select(PowerKey.DomainName).ToList(), domains.ToList().IndexOf(a.Domain), k => MoveTo(domains[k])),
            "В каком из четырёх деревьев игры она растёт (клавиша P в игре)").Tag = "ability-domain";
        if (!a.OnBar)
            form.Row("У нового персонажа", Fields.Choice(["нет: надо изучить", "есть сразу"], a.Slot > 0 ? 1 : 0, k => Edit(x => x.Slot = k)), "Есть ли она у персонажа, который начинает игру");
        else
        {
            var slots = new List<string> { "нет: надо изучить" };
            slots.AddRange(Enumerable.Range(1, 10).Select(s => $"есть, в ячейке {s}" + (s <= 2 ? " (вместо силы игры)" : "")));
            form.Row("У нового персонажа", Fields.Choice(slots, a.Slot, k => Edit(x => x.Slot = k)), "В какой ячейке панели сил она стоит у персонажа, который начинает игру (F5 — тоже). В игре C открывает панель, цифра применяет").Tag = "ability-slot";
        }
        if (!a.IsMove)
            form.Row("Нужна техника", Fields.Choice(PowerKey.Techniques, Math.Clamp(a.Technique, 0, PowerKey.Techniques.Count - 1), k => Edit(x => x.Technique = k)), "Какая техника навыка «Прозрение» нужна, чтобы её изучить в дереве");
        // (what begins by itself — knocked down, wounded — does so with them too)
        if (!passive && a.By is not (AbilityStart.Fallen or AbilityStart.Hurt or AbilityStart.Prone))
            form.Row("Противники применяют", Fields.Choice(AbilityUse.Choices.Select(c => c.Title).ToList(), AbilityUse.Of(a.Creatures), k => Edit(x => x.Creatures = AbilityUse.Choices[k].Seconds)),
                "Как часто существо, у которого она есть, применяет её в бою — и только когда она что-нибудь даст. Чем выше его «Боевое умение», тем короче передышка: мастер бьёт снова, едва отдышится, неумелый медлит").Tag = "ability-creatures";
        _panel.Children.Add(form);
        if (!a.IsMove)
            _panel.Children.Add(Ui.Row(Ui.Button("Место в дереве…", () => _links.ShowTree(a), "Дерево сил: передвинуть её и выбрать, что надо изучить до неё")));
        _panel.Children.Add(Ui.Text(PlayHint(), 12, Ui.Dim));
    }

    private async Task ShowIcon(OwnAbility a, Image image)
    {
        try
        {
            var project = _project();
            var copy = a.Clone();
            image.Source = await Task.Run(() => new Picture(168, 168, ImageOps.Resize(AbilityEdits.Icon(_game, project, copy), 512, 512, 168, 168)).ToBitmap());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or ArgumentException)
        {
            _state.Text = "Значок не прочитан: " + ex.Message;
        }
    }

    /// <summary>The game's icons and «своя картинка…», opened at the button.</summary>
    private Flyout IconPicker()
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, Width = 392 };
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var own = Ui.Button("Своя картинка…", () =>
        {
            flyout.Hide();
            _ = PickPicture();
        }, "PNG, JPG и другие; комплект сам сделает её круглой, как значки игры");
        own.HorizontalAlignment = HorizontalAlignment.Left;
        flyout.Content = Ui.Column(8, panel, own);
        flyout.Opened += async (_, _) =>
        {
            if (panel.Children.Count > 0)
                return;
            foreach (var (key, title, picture) in await Icons())
            {
                var button = new Button { Content = new Image { Source = picture, Width = 46, Height = 46 }, Padding = new Thickness(3), Margin = new Thickness(1), Background = Brushes.Transparent, Tag = key };
                ToolTip.SetTip(button, title);
                button.Click += (_, _) =>
                {
                    flyout.Hide();
                    Edit(x => x.Icon = $"power:{key:X}");
                };
                panel.Children.Add(button);
            }
        };
        return flyout;
    }

    public Task<List<(uint Key, string Title, Bitmap Picture)>> Icons() => _icons ??= PowerPictures.Game(_game);

    private async Task PickPicture()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Картинка для значка способности"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Картинки")) { Patterns = TextureEdits.PictureExtensions.Select(e => "*" + e).ToList() }],
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } file)
            UsePicture(file);
    }

    /// <summary>A picture file as the icon: copied into the project.</summary>
    public void UsePicture(string file)
    {
        try
        {
            var kept = AbilityEdits.TakeIcon(_ensureProject(), file);
            Edit(a => a.Icon = kept);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _state.Text = $"Картинка «{System.IO.Path.GetFileName(file)}» не взята: {ex.Message}";
        }
    }
}
