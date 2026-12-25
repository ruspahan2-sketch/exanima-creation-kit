using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Eck.Core.Diagnostics;
using Eck.Core.Motions;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>What the window of movements asks of the main one.</summary>
/// <param name="Changed">A movement was written, or taken away.</param>
/// <param name="Users">Which abilities and events play it, in words («» — none).</param>
/// <param name="Technique">Makes an ability of it and opens it.</param>
/// <param name="Blender">Where Blender is; the user shows it when the kit does not find it; false — there is none.</param>
public sealed record MotionWindowLinks(Action Changed, Func<uint, string> Users, Action<LoadedMotion> Technique, Func<Task<bool>> Blender);

/// <summary>
/// «Свои движения» (0.9.63, the user's point 25): movements made in Blender or taken from Mixamo. A file is read by Blender, the kit fits it to the game's body and finds by itself how
/// it begins, what strikes and which frames are worth playing; here it is looked at and put right. Every change is in the project at once (<c>motions/</c>).
/// </summary>
public sealed class MotionWindow : Window
{
    private readonly Func<EckProject?> _project;
    private readonly Func<EckProject> _ensureProject;
    private readonly MotionWindowLinks _links;
    private readonly MotionBody _body;

    private readonly ListBox _list = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly MotionView _view;
    private readonly Slider _slider = new() { Minimum = 1, Maximum = 2, SmallChange = 1, LargeChange = 5 };
    private readonly TextBlock _frame = Ui.Text("", 12, Ui.Dim), _state = Ui.Text("", 12, Ui.Dim), _empty = Ui.Text("", 13, Ui.Dim);
    private readonly ToggleButton _play = Ui.Toggle("▶", tip: "Проигрывать по кругу; пробел");
    private readonly StackPanel _panel = new() { Spacing = 6 };
    private readonly Button _addButton, _undoButton;

    private List<LoadedMotion> _motions = [];
    private LoadedMotion? _motion;
    private readonly Stack<string> _undo = new();
    /// <summary>What a file has besides the movement taken from it, as long as the window is open: its name — all of them.</summary>
    private readonly Dictionary<uint, IReadOnlyList<SourceAction>> _actions = new();
    private bool _sync, _reading;

    public MotionWindow(MotionBody body, Func<EckProject?> project, Func<EckProject> ensureProject, MotionWindowLinks links)
    {
        _project = project;
        _ensureProject = ensureProject;
        _links = links;
        _body = body;
        _view = new MotionView(_body);
        Title = "Свои движения";
        Width = 1220;
        Height = 760;
        MinWidth = 900;
        MinHeight = 520;

        _addButton = Ui.Button("＋ Движение из файла…", () => _ = Pick(), "Файл Блендера, FBX с Mixamo, glTF или BVH. Читает его Блендер — это несколько секунд");
        var ready = Ui.Button("＋ Готовое ▾", () => { }, "Движения, которые есть в комплекте");
        var menu = new MenuFlyout();
        foreach (var (key, name, _) in MotionEdits.Ready.Where(r => MotionEdits.Has(r.Key)))
            menu.Items.Add(Ui.Item(name, () => AddReady(key)));
        ready.Flyout = menu;
        _undoButton = Ui.Button("Отменить", Undo, "Ctrl+Z — вернуть, как было до последней правки");
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2) };
        foreach (var c in new Control[] { _addButton, ready, _undoButton })
        {
            c.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(c);
        }

        _play.IsChecked = true;
        _play.IsCheckedChanged += (_, _) => _view.Plays = _play.IsChecked == true;
        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _sync)
                return;
            _play.IsChecked = false;
            _view.Hold((float)_slider.Value - 1);
            ShowFrame();
        };
        _view.Went += ShowFrame;
        _frame.VerticalAlignment = VerticalAlignment.Center;
        _frame.MinWidth = 150;
        _frame.Margin = new Thickness(8, 0, 0, 0);
        var under = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(_play, Dock.Left);
        DockPanel.SetDock(_frame, Dock.Right);
        under.Children.Add(_play);
        under.Children.Add(_frame);
        under.Children.Add(_slider);

        _empty.TextAlignment = TextAlignment.Center;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.MaxWidth = 420;
        _empty.IsHitTestVisible = false;
        var stage = new Panel { ClipToBounds = true, Background = Brushes.Black, Children = { _view, _empty } };
        var middle = new DockPanel { Margin = new Thickness(6, 0) };
        DockPanel.SetDock(under, Dock.Bottom);
        middle.Children.Add(under);
        middle.Children.Add(stage);

        _state.Margin = new Thickness(24, 4, 24, 6);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*,404"), Margin = new Thickness(6, 2, 6, 0) };
        grid.Children.Add(Ui.Panel(_list, new Thickness(2)));
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);
        var right = Ui.Panel(new ScrollViewer { Content = _panel, Padding = new Thickness(4, 0, 10, 0) });
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        var whole = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_state, Dock.Bottom);
        whole.Children.Add(bar);
        whole.Children.Add(_state);
        whole.Children.Add(grid);
        Content = whole;

        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _list.SelectedIndex >= 0 && _list.SelectedIndex < _motions.Count)
                Choose(_motions[_list.SelectedIndex].Motion.Id);
        };
        // a file thrown onto the window
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Dropped(e) != null ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (Dropped(e) is { } file)
                _ = Add(file);
        });
        Refresh();
    }

    private static string? Dropped(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p != null && MotionImport.Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- for the self-test and the main window

    public IReadOnlyList<LoadedMotion> Motions => _motions;
    public LoadedMotion? Motion => _motion;
    public MotionView View => _view;
    public string StateText => _state.Text ?? "";
    public bool Reading => _reading;

    /// <summary>Reads the project's movements again (another project, a snapshot put back, a movement taken in another window).</summary>
    public void Refresh(uint? choose = null)
    {
        var faults = new List<string>();
        uint keep = choose ?? _motion?.Motion.Id ?? 0;
        _motions = _project() is { } p ? MotionEdits.Load(p, faults) : [];
        FillList();
        Choose((_motions.FirstOrDefault(l => l.Motion.Id == keep) ?? _motions.FirstOrDefault())?.Motion.Id ?? 0);
        _state.Text = faults.Count > 0 ? string.Join("; ", faults)
            : _motions.Count == 0 ? "Своих движений в проекте нет." : $"Движений: {_motions.Count}. Их играет блок «Своё движение» способности или события.";
    }

    public void Choose(uint id)
    {
        if (_motion?.Motion.Id != id)
            _undo.Clear();
        _motion = _motions.FirstOrDefault(l => l.Motion.Id == id);
        _sync = true;
        _list.SelectedIndex = _motion == null ? -1 : _motions.IndexOf(_motion);
        _sync = false;
        ShowAll();
    }

    // ---------------------------------------------------------------- out of a file

    private async Task Pick()
    {
        if (_reading)
            return;
        var start = LastFolder ?? (_project() is { } p && Directory.Exists(p.Directory) ? p.Directory : null);
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Файл с движением"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Движения: Blender, FBX, glTF, BVH")) { Patterns = MotionImport.Extensions.Select(e => "*" + e).ToList() }],
            SuggestedStartLocation = start == null ? null : await StorageProvider.TryGetFolderFromPathAsync(start),
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } file)
            await Add(file);
    }

    /// <summary>Where the last file was taken from, for the next one.</summary>
    public static string? LastFolder { get; set; }

    /// <summary>A movement of a file as a new one of the project; null — it was not taken, the line below says why.</summary>
    public async Task<LoadedMotion?> Add(string file, string? action = null)
    {
        if (await Read(file, action) is not { } source)
            return null;
        LastFolder = Path.GetDirectoryName(file);
        return Take(() =>
        {
            var made = MotionEdits.Make(source, file, _body);
            made.Motion.Name = FreeName(made.Motion.Name);
            _actions[made.Motion.Id] = source.Actions;
            return made;
        }, source);
    }

    public LoadedMotion? AddReady(string key)
    {
        uint id = MotionEdits.Ready.First(r => r.Key == key).Id;
        if (_motions.Any(l => l.Motion.Id == id))
        {
            Choose(id);
            _state.Text = "Это движение уже в проекте.";
            return _motion;
        }
        return Take(() =>
        {
            var made = MotionEdits.OfKit(key, _body);
            made.Motion.Name = FreeName(Tongue.T(made.Motion.Name));
            return made;
        }, null);
    }

    private LoadedMotion? Take(Func<LoadedMotion> make, SourceMotion? source)
    {
        try
        {
            var made = make();
            MotionEdits.Save(_ensureProject(), made);
            Refresh(made.Motion.Id);
            _state.Text = $"«{made.Motion.Name}» — в проекте: {MotionFacts.Say(made.Motion, made.Clip)}." +
                          (source is { Actions.Count: > 1 } ? $" В файле движений {source.Actions.Count}: другое — в списке справа." : "");
            _links.Changed();
            return _motion;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Движение не взято: " + ex.Message;
            Log.Warn("motions", ex.Message);
            return null;
        }
    }

    private async Task<SourceMotion?> Read(string file, string? action)
    {
        if (_reading || File.Exists(file) && !await _links.Blender())
        {
            if (!_reading)
                _state.Text = "Движение не взято: файл читает Блендер, а его на этом компьютере не нашлось. Удар ногой и подъём прыжком есть готовые: «＋ Готовое».";
            return null;
        }
        _reading = true;
        _addButton.IsEnabled = false;
        _state.Text = $"Блендер читает «{Path.GetFileName(file)}»… это несколько секунд.";
        try
        {
            return await Task.Run(() => MotionImport.Read(file, action));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _state.Text = "Движение не взято: " + ex.Message;
            Log.Warn("motions", $"{file}: {ex.Message}");
            return null;
        }
        finally
        {
            _reading = false;
            _addButton.IsEnabled = true;
        }
    }

    /// <summary>The chosen one read from its file again, the same or another movement of it.</summary>
    public async Task Again(string? action = null)
    {
        if (_motion is not { } l)
            return;
        var file = l.Motion.Source;
        if (!File.Exists(file))
        {
            _state.Text = $"Файла, из которого оно взято, нет на месте: {file}";
            return;
        }
        if (await Read(file, action ?? (l.Motion.Action.Length > 0 ? l.Motion.Action : null)) is not { } source)
            return;
        try
        {
            var made = action != null && action != l.Motion.Action ? MotionEdits.Make(source, file, _body) : MotionEdits.Again(l, source, _body);
            made.Motion.Id = l.Motion.Id;
            made.Motion.Name = l.Motion.Name;
            _actions[l.Motion.Id] = source.Actions;
            MotionEdits.Save(_ensureProject(), made);
            Refresh(made.Motion.Id);
            _state.Text = $"Прочитано заново: {MotionFacts.Say(made.Motion, made.Clip)}.";
            _links.Changed();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _state.Text = "Движение не взято: " + ex.Message;
        }
    }

    private string FreeName(string name)
    {
        if (_motions.All(l => l.Motion.Name != name))
            return name;
        for (int i = 2; ; i++)
            if (_motions.All(l => l.Motion.Name != $"{name} {i}"))
                return $"{name} {i}";
    }

    // ---------------------------------------------------------------- editing

    /// <summary>One change of the chosen movement: made and written.</summary>
    public void Edit(Action<OwnMotion> change)
    {
        if (_motion is not { } l)
            return;
        var before = Text(l.Motion);
        change(l.Motion);
        if (Text(l.Motion) == before)
            return;
        _undo.Push(before);
        Save(l);
    }

    private static string Text(OwnMotion m) => JsonSerializer.Serialize(m, EckJson.Options);

    private void Save(LoadedMotion l)
    {
        try
        {
            var p = _ensureProject();
            MotionEdits.Save(p, l);
            int followed = MotionEdits.Named(p, l.Motion);
            _state.Text = MotionEdits.Problem(l) is { } bad ? "В игру так не пойдёт: " + bad + "."
                : $"Сохранено в проект: {MotionEdits.Folder}/{l.Motion.FileName}. В игре — после F5." + (followed > 0 ? " Блоки, которые его играют, зовут его так же." : "");
            _links.Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Не сохранилось: " + ex.Message;
            Log.Error("motions", "сохранение движения", ex);
        }
        FillList();
        ShowAll();
    }

    public void Undo()
    {
        if (_motion is not { } l || !_undo.TryPop(out var before))
            return;
        var back = new LoadedMotion(JsonSerializer.Deserialize<OwnMotion>(before, EckJson.Options)!, l.Clip);
        _motions[_motions.IndexOf(l)] = back;
        _motion = back;
        Save(back);
        _state.Text = "Отменено. " + _state.Text;
    }

    private void Delete()
    {
        if (_motion is not { } l || _project() is not { } p)
            return;
        var users = _links.Users(l.Motion.Id);
        MotionEdits.Remove(p, l.Motion);
        _motion = null;
        Refresh();
        _state.Text = $"«{l.Motion.Name}» убрано из проекта (файлы — в backups)." + (users.Length > 0 ? $" Его играют {users}: выберите там другое." : "");
        _links.Changed();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Handled || e.Source is TextBox)
        {
            base.OnKeyDown(e);
            return;
        }
        if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
            Undo();
        else if (e.Key == Key.Space)
            _play.IsChecked = _play.IsChecked != true;
        else
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
    }

    // ---------------------------------------------------------------- showing

    private void FillList()
    {
        _sync = true;
        _list.ItemsSource = _motions.Select(l => (Control)Ui.Column(1, Ui.Text(l.Motion.Name, 13), Ui.Text(Short(l), 11, MotionEdits.Problem(l) != null ? Ui.Bad : Ui.Dim))).ToList();
        _list.SelectedIndex = _motion == null ? -1 : _motions.FindIndex(l => l.Motion.Id == _motion.Motion.Id);
        _sync = false;
    }

    private static string Short(LoadedMotion l) => MotionEdits.Problem(l) ??
        $"{(l.Motion.Last - l.Motion.First) / l.Clip.Fps / Math.Max(0.1f, l.Motion.Rate):0.0} с, {(l.Motion.Lies ? "из положения лёжа" : l.Motion.Strikes.Count > 1 ? $"связка: ударов {l.Motion.Strikes.Count}" : l.Motion.Strike > 0 ? "бьёт " + OwnMotion.Limbs.First(x => x.Bone == l.Motion.Strike).Title : "стоя")}";

    private void ShowFrame()
    {
        if (_motion is not { } l)
        {
            _frame.Text = "";
            return;
        }
        int at = Math.Clamp((int)MathF.Round(_view.At) + 1, 1, l.Clip.Frames.Count);
        _sync = true;
        _slider.Value = at;
        _sync = false;
        _frame.Text = $"кадр {at} из {l.Clip.Frames.Count}";
    }

    private void ShowAll()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        _sync = true;
        _slider.Maximum = _motion?.Clip.Frames.Count ?? 2;
        _slider.IsEnabled = _play.IsEnabled = _motion != null;
        _sync = false;
        _view.Show(_motion);
        _empty.Text = _motion != null ? "" : "Возьмите движение из файла: сделанное в Блендере или скачанное с Mixamo (FBX). Файл можно бросить сюда мышью.\n\nСкелет — как у Mixamo, Rigify, Unreal или как у тел игры: их движения отдаёт в Блендер «Файлы → humanoid.rsq → экспорт».";
        ShowFrame();
        _panel.Children.Clear();
        if (_motion is not { } l)
            return;
        var m = l.Motion;
        int n = l.Clip.Frames.Count;
        var name = new TextBox { MaxLength = MotionEdits.NameMax, Tag = "motion-name" };
        Fields.Committed(name, () => m.Name, text => Edit(x => x.Name = text.Trim().Length > 0 ? text.Trim() : x.Name));
        _panel.Children.Add(Ui.Text("Название", 12, Ui.Dim));
        _panel.Children.Add(name);

        var form = new Form();
        NumericUpDown Frame(string label, int value, int min, int max, string tip, string tag, Action<OwnMotion, int> set)
        {
            var box = Fields.Number(value, min, max, 1, v => Edit(x => set(x, (int)MathF.Round(v))));
            box.Tag = tag;
            var here = Ui.Button("здесь", () => Edit(x => set(x, Math.Clamp((int)MathF.Round(_view.At) + 1, min, max))), "Кадр, который сейчас показан");
            var row = new DockPanel();
            DockPanel.SetDock(here, Dock.Right);
            row.Children.Add(here);
            row.Children.Add(box);
            form.Row(label, row, tip);
            return box;
        }
        if (_actions.GetValueOrDefault(m.Id) is { Count: > 1 } actions)
            form.Row("Движение в файле", Fields.Choice(actions.Select(a => $"{a.Name} ({a.Frames})").ToList(), actions.ToList().FindIndex(a => a.Name == m.Action), k => _ = Again(actions[k].Name)),
                "В файле их несколько: взять другое").Tag = "motion-action";
        form.Row("Начинает", Fields.Choice(["стоя", "лёжа: когда сбили с ног"], m.Lies ? 1 : 0, k => Edit(x => x.Lies = k == 1)), "Комплект решил сам по первому кадру").Tag = "motion-lies";
        Frame("Играть с кадра", m.First, 1, n - 2, "Что до него, в игру не идёт: неподвижное начало только задерживает", "motion-first", (x, v) => x.First = v);
        Frame("по кадр", m.Last, 3, n, "Дальше его ведёт сама игра: плавно, из той позы, в которой он остался", "motion-last", (x, v) => x.Last = v);
        if (m.Lies)
            form.Row("Кончает", Fields.Choice(["на ногах", "лёжа: перекатился"], m.EndsLying ? 1 : 0, k => Edit(x => x.EndsLying = k == 1)), "Лёжа — игра потом поднимет его сама").Tag = "motion-ends";
        var rate = Fields.Number(MathF.Round(m.Rate * 100), 30, 300, 5, v => Edit(x => x.Rate = v / 100));
        rate.Tag = "motion-rate";
        form.Row("Быстрота, %", rate, "100 — как в файле. В игре удар кажется медленнее, чем в Блендере");
        var strikes = m.Strikes;
        for (int s = 0; s < Math.Max(1, strikes.Count); s++)
        {
            int k = s;
            var one = k < strikes.Count ? strikes[k] : new MotionStrike();
            string more = k == 0 ? "" : $"-{k + 1}";
            form.Row(k == 0 ? "Бьёт" : "Потом бьёт", Fields.Choice(OwnMotion.Limbs.Select(b => b.Title).ToList(), OwnMotion.Limbs.ToList().FindIndex(b => b.Bone == one.Bone), c => Edit(x => x.SetStrike(k, t =>
            {
                t.Bone = OwnMotion.Limbs[c].Bone;
                if (t.Bone > 0 && (t.From < x.First || t.To > x.Last || t.To <= t.From))
                    (t.From, t.To) = (x.First + (x.Last - x.First) / 3, x.First + (x.Last - x.First) * 2 / 3);
            }))), "Кого она заденет, для того в блоке «Своё движение» — путь «задел»").Tag = "motion-strike" + more;
            if (one.Bone <= 0)
                continue;
            Frame("Удар с кадра", one.From, 1, n, "С него нога или рука ранит; она оранжевая, пока бьёт", "motion-from" + more, (x, v) => x.SetStrike(k, t => (t.From, t.Moment) = (v, 0)));
            Frame("по кадр", one.To, 1, n, "Последний кадр удара", "motion-to" + more, (x, v) => x.SetStrike(k, t => (t.To, t.Moment) = (v, 0)));
            if (strikes.Count > 1)
            {
                var power = Fields.Number(MathF.Round(one.Power * 100), 0, 500, 10, v => Edit(x => x.SetStrike(k, t => t.Power = v / 100)));
                power.Tag = "motion-power" + more;
                form.Row("Его сила, %", power, "Сколько от «Урона» и «Толчка» способности приходится на этот удар связки");
            }
            form.Row("Сбивает с ног", Fields.Choice(["нога в голову — да", "никогда", "шатает; ослабевшего — да", "всегда", "подсекает ноги"], (int)one.Fells, c => Edit(x => x.SetStrike(k, t => t.Fells = (StrikeFells)c))),
                "Кого удар задел, для того это делает сам комплект — к тому, что стоит в блоках способности").Tag = "motion-fells" + more;
        }
        if (m.Strike > 0)
        {
            form.Row("Подступает", Fields.Choice(["поворачивается к врагу", "шагами, и вбок"], m.Aside ? 1 : 0, k => Edit(x => x.Aside = k == 1)), "Шагами — для удара с уходом в сторону: разворот в самом движении остаётся, каким вы его сделали").Tag = "motion-aside";
            if (strikes.Count < MotionEdits.MostStrikes)
            {
                var add = Ui.Button("＋ ещё удар", () => Edit(x => x.SetStrike(x.Strikes.Count, t =>
                {
                    int from = Math.Min(x.Strikes.Max(o => o.To) + 1, x.Last);
                    (t.Bone, t.From, t.To) = (x.Strike, from, x.Last);
                })), "Связка: каждый удар ранит сам, со своей силой");
                add.Tag = "motion-add-strike";
                form.Row("", add);
            }
        }
        else if (!m.Lies)
            form.Row("Удар ногой в голову", Fields.Choice(["попадает в него", "проходит над ним"], m.Evades ? 1 : 0, k => Edit(x => x.Evades = k == 1)), "Пока оно идёт. Для уклона: приседает, откидывается").Tag = "motion-evades";
        _panel.Children.Add(form);
        if (MotionEdits.Problem(l) is { } bad)
            _panel.Children.Add(Ui.Text("В игру так не пойдёт: " + bad + ".", 12, Ui.Bad));
        else if (m.Strike > 0)
        {
            var cut = MotionCut.Of(l.Clip, m, _body).Strikes[0];
            _panel.Children.Add(Ui.Text($"Удар проходит перед ним в {cut.Reach / 100:0.0} м, на высоте {cut.High / 100:0.0} м. В игре он сам подступит к врагу, довернётся к нему и опустит удар до его роста.", 12, Ui.Dim));
        }

        var row2 = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        void Button(string text, Action click, string tip, bool enabled = true)
        {
            var b = Ui.Button(text, click, tip);
            b.IsEnabled = enabled;
            b.Margin = new Thickness(0, 0, 6, 4);
            row2.Children.Add(b);
        }
        Button("Сделать приём", () => _links.Technique(l), "Способность с этим движением: " + (m.Lies ? "сама срабатывает, когда персонажа сбили с ног" : m.Strike > 0 ? "по Alt + левой кнопке, с уроном и толчком" : "по клавише на панели сил"));
        Button("Прочитать файл заново", () => _ = Again(), $"Вы поправили его в Блендере: {m.Source}", File.Exists(m.Source));
        Button("Удалить", Delete, "Убрать из проекта (файлы останутся в backups)");
        _panel.Children.Add(row2);
        if (_links.Users(m.Id) is { Length: > 0 } users)
            _panel.Children.Add(Ui.Text("Его играют: " + users, 12, Ui.Dim));
        if (m.Source.Length > 0)
            _panel.Children.Add(Ui.Text("Взято из: " + m.Source, 11, Ui.Dim));
    }
}
