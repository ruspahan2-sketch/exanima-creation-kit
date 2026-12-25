using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Расы» (spec §6, 0.9.44): every race of the game with its characteristics — speeds, health, strength, mass, balance
/// (<see cref="RaceStats"/>) — as bars against the human's, each changed in its field. A change goes into the project at
/// once (<c>characters/races.json</c>) and from there into the test copy (F5) and the mod.
/// </summary>
public sealed class RacesWindow : Window
{
    private readonly Func<EckProject?> _project;
    private readonly Func<EckProject> _ensureProject;
    private readonly Func<int, int> _inLevel;
    private readonly Action<string> _report;
    private readonly IReadOnlyList<RaceNumbers> _races;
    private readonly RaceNumbers _human;
    private readonly StackPanel _list = new() { Spacing = 1 };
    private readonly StackPanel _fields = new() { Spacing = 3 };
    private readonly TextBlock _title = Ui.Title("");
    private readonly TextBlock _about = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly Dictionary<string, RaceBar> _bars = new();
    private RaceEditSet _set = new();
    private RaceNumbers _race;
    private bool _sync;

    /// <param name="inLevel">How many creatures of a race the open level has.</param>
    public RacesWindow(GameData game, Func<EckProject?> project, Func<EckProject> ensureProject, Func<int, int> inLevel, Action<string> report)
    {
        _project = project;
        _ensureProject = ensureProject;
        _inLevel = inLevel;
        _report = report;
        _races = RaceStats.Read(game.Read(RaceStats.Target));
        _human = _races.First(r => r.Id == RaceStats.Human);
        _race = _human;
        Title = "Расы";
        Width = 1240;
        Height = 860;
        MinWidth = 1040;
        MinHeight = 560;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var intro = Ui.Text("Скорость, здоровье, сила и устойчивость в Exanima — у расы целиком: правка действует на всех её существ во всех " +
                            "уровнях. Она сразу в проекте, в игру попадает по F5 и с модом. Что делает число — прочитано в коде игры, в самой " +
                            "игре ещё не измерялось.", 12, Ui.Dim);
        var left = new Border
        {
            Width = 280,
            Background = Ui.BarBack,
            Child = new ScrollViewer { Content = new Border { Padding = new Thickness(6), Child = _list } },
        };
        var legend = new RaceBar { Width = 150, Height = 14, Value = 0.7f, Mark = 0.45f, Max = 1 };
        var changedLegend = new RaceBar { Width = 60, Height = 14, Value = 0.8f, Mark = -1, Max = 1, Changed = true };
        var legends = Ui.Row(legend, Ui.Text("эта раса, светлая черта — человек", 12, Ui.Dim), new Border { Width = 18 }, changedLegend, Ui.Text("изменено вами", 12, Ui.Dim));
        legends.Margin = new Thickness(0, 4, 0, 6);
        var head = Ui.Column(2, _title, _about, legends);
        var back = Ui.Row(Ui.Button("Как в игре", () => Reset(false), "Вернуть все числа этой расы"),
                          Ui.Button("Все расы как в игре", () => Reset(true), "Вернуть числа всех рас (файл characters/races.json убирается, копия — в backups)"));
        back.Margin = new Thickness(0, 8, 0, 0);
        var right = new ScrollViewer { Content = new Border { Padding = new Thickness(14, 8), Child = Ui.Column(4, head, _fields, back) } };

        var root = new DockPanel();
        var top = new Border { Padding = new Thickness(10, 8), Child = intro };
        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = _state };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;
        Refresh();
    }

    public IReadOnlyList<RaceNumbers> Races => _races;
    public RaceNumbers Chosen => _race;
    public RaceEditSet Edits => _set;
    public string StateText => _state.Text ?? "";

    /// <summary>The bars of the chosen race, by field (the self-test).</summary>
    public IReadOnlyDictionary<string, RaceBar> Bars => _bars;

    /// <summary>The project's races again (another project, an archive restored).</summary>
    public void Refresh()
    {
        _set = new RaceEditSet();
        _state.Text = "";
        if (_project() is { } p)
        {
            try
            {
                _set = RaceStats.Load(p);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                _state.Text = $"{RaceStats.File} не прочитан: {ex.Message}";
            }
        }
        BuildList();
        BuildFields();
        if (string.IsNullOrEmpty(_state.Text))
            _state.Text = $"В проекте: {RaceStats.Describe(_set)}.";
    }

    /// <summary>Shows a race (an unknown one — keeps the shown).</summary>
    public void Choose(int race)
    {
        _race = _races.FirstOrDefault(r => r.Id == race) ?? _race;
        BuildList();
        BuildFields();
    }

    /// <summary>Takes a number of the chosen race into the project at once (null — the game's); false when it was not taken.</summary>
    public bool SetNumber(string key, float? value)
    {
        try
        {
            if (!_set.Set(_race, key, value))
                return true;
            // nothing to write into a project that does not exist when the change only takes one back
            RaceStats.Save(_set.IsEmpty && _project() is { } own ? own : _ensureProject(), _set);
            var field = RaceStats.Find(key)!;
            float now = _set.Get(_race.Id, key) ?? _race[key];
            _state.Text = $"{_race.Title}: {field.Title.ToLower(CultureInfo.CurrentCulture)} {field.Show(now)} (в игре {field.Show(_race[key])}) — в проекте, попадёт в игру по F5 и с модом.";
            _report(_state.Text);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Число не взято: " + ex.Message;
            Log.Warn("races", _state.Text);
            BuildFields();
            return false;
        }
        BuildList();
        BuildFields();
        return true;
    }

    private void Reset(bool all)
    {
        if (all ? _set.IsEmpty : !_set.Reset(_race.Id))
            return;
        if (all)
            _set = new RaceEditSet();
        if (_project() is { } p)
            RaceStats.Save(p, _set);
        _state.Text = all ? "Все расы — как в игре." : $"{_race.Title} — как в игре.";
        _report(_state.Text);
        BuildList();
        BuildFields();
    }

    private void BuildList()
    {
        _list.Children.Clear();
        foreach (var race in _races)
        {
            int id = race.Id;
            var changed = RaceStats.Fields.Where(f => _set.Get(id, f.Key) != null).Select(f => f.Title.ToLower(CultureInfo.CurrentCulture)).ToList();
            int here = _inLevel(id);
            var name = Ui.Text(race.Title, 13, id == _race.Id ? Ui.Accent : null);
            var lines = Ui.Column(0, name);
            if (here > 0)
                lines.Children.Add(Ui.Text($"в этом уровне: {here}", 12, Ui.Dim));
            if (changed.Count > 0)
                lines.Children.Add(Ui.Text("изменено: " + string.Join(", ", changed), 12, RaceBar.ChangedBrush));
            var row = new Border
            {
                Padding = new Thickness(8, 4),
                Background = id == _race.Id ? GameLook.ChosenBar() : Brushes.Transparent,
                Child = lines,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            };
            row.PointerPressed += (_, _) => Dispatcher.UIThread.Post(() => Choose(id));
            _list.Children.Add(row);
        }
    }

    private void BuildFields()
    {
        _sync = true;
        _title.Text = _race.Title;
        _about.Text = (_race.Id == RaceStats.Human
            ? "Ваш персонаж — тоже человек: эти числа действуют и на него. "
            : "") + (_inLevel(_race.Id) is > 0 and var n ? $"В открытом уровне таких существ: {n}." : "В открытом уровне таких существ нет.");
        _fields.Children.Clear();
        _bars.Clear();
        foreach (var f in RaceStats.Fields)
        {
            float game = _race[f.Key], now = _set.Get(_race.Id, f.Key) ?? game;
            bool changed = _set.Get(_race.Id, f.Key) != null;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("204,130,226,*"), MinHeight = 40 };
            var label = Ui.Text(f.Unit is "" or "×" ? f.Title : $"{f.Title}, {f.Unit}", 13, changed ? RaceBar.ChangedBrush : null);
            label.VerticalAlignment = VerticalAlignment.Center;
            var box = new NumericUpDown
            {
                Minimum = (decimal)f.Min, Maximum = (decimal)f.Max, Increment = (decimal)f.Step, Value = Math.Round((decimal)now, 2), FormatString = "0.##",
                Tag = "race-" + f.Key, VerticalAlignment = VerticalAlignment.Center,
            };
            box.ValueChanged += (_, _) =>
            {
                if (_sync || box.Value is not { } v)
                    return;
                Dispatcher.UIThread.Post(() => SetNumber(f.Key, (float)v));
            };
            var bar = new RaceBar { Height = 16, Value = now, Mark = _human[f.Key], Max = MathF.Max(_races.Max(r => r[f.Key]), now), Changed = changed };
            _bars[f.Key] = bar;
            string kmh = f.Pace > 0 ? $" ({now * 3.6f:0.#} км/ч)" : "";
            var under = Ui.Text((changed ? $"в игре {f.Show(game)}" : $"{f.Show(now)}") + kmh, 12, Ui.Dim);
            var middle = Ui.Column(1, bar, under);
            middle.Margin = new Thickness(14, 0);
            middle.VerticalAlignment = VerticalAlignment.Center;
            var help = Ui.Text(f.Help, 12, Ui.Dim);
            help.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(box, 1);
            Grid.SetColumn(middle, 2);
            Grid.SetColumn(help, 3);
            grid.Children.Add(label);
            grid.Children.Add(box);
            grid.Children.Add(middle);
            grid.Children.Add(help);
            _fields.Children.Add(grid);
        }
        _sync = false;
    }
}

/// <summary>A number as a bar from 0 to the greatest among the races; a light mark — the human's.</summary>
public sealed class RaceBar : Control
{
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(0x60, 0x50, 0x58, 0x60));
    private static readonly IBrush Own = new SolidColorBrush(Color.FromRgb(0x5E, 0x9C, 0xA8));
    public static readonly IBrush ChangedBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0x9A, 0x3C));
    private static readonly IBrush MarkBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));

    public float Value { get; init; }
    public float Max { get; init; } = 1;
    /// <summary>The human's number (below 0 — no mark).</summary>
    public float Mark { get; init; } = -1;
    public bool Changed { get; init; }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height, max = Math.Max(Max, 1e-6);
        g.FillRectangle(Track, new Rect(0, h * 0.2, w, h * 0.6));
        g.FillRectangle(Changed ? ChangedBrush : Own, new Rect(0, h * 0.2, Math.Clamp(Value / max, 0, 1) * w, h * 0.6));
        if (Mark >= 0)
            g.FillRectangle(MarkBrush, new Rect(Math.Clamp(Mark / max * w - 1, 0, w - 2), 0, 2, h));
    }
}
