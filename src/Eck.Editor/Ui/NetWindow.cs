using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Net;
using Eck.Core.Projects;

namespace Eck.Editor.Ui;

/// <summary>
/// «Сеть (прототип)» (ТЗ §16): the kit's network prototype running live — an authoritative server and two clients
/// on a simulated network (latency, jitter, loss set here), drawn side by side, driven by bots or the keyboard — and
/// the network description of the open level (ids, kinds, state, sync and spawn rules, links as events), saved into
/// the project. Not connected to the game: that needs the kit's own code inside Exanima (ТЗ §14).
/// </summary>
public sealed class NetWindow : Window
{
    private readonly Func<(LevelDocument? Doc, LevelObjects.Globals? Globals)> _level;
    private readonly Func<EckProject> _ensureProject;
    private readonly Action<string> _report;
    private readonly NetCanvas _canvas = new();
    private readonly TextBlock _state = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _stats = Ui.Text("", 12);
    private readonly StackPanel _manifestPanel = new() { Spacing = 4 };
    private readonly NumericUpDown _latency, _jitter, _loss;
    private readonly CheckBox _predict, _interpolate, _lagCompensation, _keyboard;
    private readonly Button _pause;
    private readonly DispatcherTimer _timer;
    private readonly HashSet<Key> _keys = new();
    private NetSession _session;
    private bool _running = true;

    public NetWindow(Func<(LevelDocument? Doc, LevelObjects.Globals? Globals)> level, Func<EckProject> ensureProject, Action<string> report)
    {
        _level = level;
        _ensureProject = ensureProject;
        _report = report;
        Title = "Сеть (прототип)";
        Width = 1400;
        Height = 860;
        MinWidth = 1000;
        MinHeight = 600;
        Background = Ui.PanelBack;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _latency = Number(100, 0, 500, 10, "net-latency");
        _jitter = Number(20, 0, 200, 5, "net-jitter");
        _loss = Number(5, 0, 50, 1, "net-loss");
        _predict = new CheckBox { Content = "Предсказание своего", IsChecked = true, Tag = "net-predict" };
        _interpolate = new CheckBox { Content = "Интерполяция чужих", IsChecked = true, Tag = "net-interp" };
        _lagCompensation = new CheckBox { Content = "Компенсация задержки", IsChecked = true, Tag = "net-lagcomp" };
        _keyboard = new CheckBox { Content = "Игрок 1 — с клавиатуры (W A S D, Shift — бег, E — дверь, F — удар)", IsChecked = false, Tag = "net-keys" };
        ToolTip.SetTip(_lagCompensation, "Сервер проверяет удар по тому месту, где цель была на экране бьющего (откатывает время назад на его задержку). " +
                                         "Без неё удар по цели, которую игрок видел рядом, часто «мажет»: у сервера она уже ушла");
        ToolTip.SetTip(_predict, "Свой персонаж двигается сразу по нажатию, а не через время ответа сервера; сервер его поправляет, если не согласен");
        ToolTip.SetTip(_interpolate, "Чужие персонажи показываются между двумя снимками сервера (с небольшой задержкой) — плавно, без рывков");
        foreach (var c in new[] { _predict, _interpolate, _lagCompensation, _keyboard })
            c.IsCheckedChanged += (_, _) => Apply();
        _pause = Ui.Button("Пауза", () => SetRunning(!_running), "Остановить и продолжить прогон");
        var restart = Ui.Button("Заново", Restart, "Новый прогон с этими условиями сети");
        var controls = new WrapPanel { Margin = new Thickness(10, 6) };
        void Add(Control c)
        {
            c.Margin = new Thickness(0, 0, 14, 4);
            c.VerticalAlignment = VerticalAlignment.Center;
            controls.Children.Add(c);
        }
        Add(Labeled("Задержка, мс", _latency));
        Add(Labeled("Разброс, мс", _jitter));
        Add(Labeled("Потери, %", _loss));
        Add(_predict);
        Add(_interpolate);
        Add(_lagCompensation);
        Add(_keyboard);
        Add(_pause);
        Add(restart);

        var intro = Ui.Text("Сетевой прототип комплекта: авторитетный сервер (он один решает, где кто, что с дверью, бочкой и существами) " +
                            "и два игрока на имитации сети. Игроки шлют только команды; свой персонаж предсказывают, чужих показывают " +
                            "между снимками сервера; события (дверь, попадание) приходят надёжно, по разу; удар сервер проверяет " +
                            "по тому, что игрок видел у себя. К игре не подключён: для этого нужен " +
                            "свой код внутри Exanima (ТЗ §14) — в игре нет сетевого кода вовсе.", 12, Ui.Dim);
        intro.TextWrapping = TextWrapping.Wrap;
        var protoTop = new StackPanel { Children = { new Border { Padding = new Thickness(10, 6, 10, 0), Child = intro }, controls } };
        var protoBottom = new Border { Padding = new Thickness(10, 4), Child = _stats };
        _stats.TextWrapping = TextWrapping.Wrap;
        var proto = new DockPanel();
        DockPanel.SetDock(protoTop, Dock.Top);
        DockPanel.SetDock(protoBottom, Dock.Bottom);
        proto.Children.Add(protoTop);
        proto.Children.Add(protoBottom);
        proto.Children.Add(_canvas);

        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Прототип", Content = proto },
                new TabItem { Header = "Сетевое описание уровня", Content = new ScrollViewer { Content = new Border { Padding = new Thickness(10), Child = _manifestPanel } } },
            },
        };
        var bottom = new Border { Background = Ui.BarBack, Padding = new Thickness(10, 6), Child = _state };
        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(tabs);
        Content = root;

        _session = NewSession();
        _canvas.Show(_session);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(1000.0 / NetServer.DefaultTickRate), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Start();
        // tunnel: the keys reach the prototype before a focused number box eats W, A, S, D
        AddHandler(KeyDownEvent, (_, e) => { if (_keyboard.IsChecked == true && Driving(e.Key)) { _keys.Add(e.Key); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (_keys.Remove(e.Key)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _keys.Clear();
        _canvas.PointerPressed += (_, _) => Focus();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _session.Dispose();
        };
        ShowManifest();
    }

    public NetSession Session => _session;
    public NetCanvas Canvas => _canvas;
    public NetManifest? Manifest { get; private set; }
    public string StateText => _state.Text ?? "";
    public string StatsText => _stats.Text ?? "";

    private static NumericUpDown Number(double value, double min, double max, double step, string tag) => new()
    {
        Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, Value = (decimal)value, FormatString = "0", Width = 130, Tag = tag,
    };

    private StackPanel Labeled(string label, NumericUpDown box)
    {
        box.ValueChanged += (_, _) => Apply();
        var row = Ui.Row(Ui.Text(label, 12), box);
        row.Spacing = 6;
        ((TextBlock)row.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private NetSession NewSession() => new(new NetRunOptions(
        LatencyMs: (double)(_latency.Value ?? 100), JitterMs: (double)(_jitter.Value ?? 20), Loss: (double)(_loss.Value ?? 5) / 100,
        Predict: _predict.IsChecked == true, Interpolate: _interpolate.IsChecked == true, Seed: Environment.TickCount));

    /// <summary>The settings into the running prototype (network at once; prediction and interpolation for both clients).</summary>
    private void Apply()
    {
        if (_session == null)
            return;
        _session.Network.LatencyMs = (double)(_latency.Value ?? 0);
        _session.Network.JitterMs = (double)(_jitter.Value ?? 0);
        _session.Network.Loss = (double)(_loss.Value ?? 0) / 100;
        foreach (var c in _session.Clients)
        {
            c.Predict = _predict.IsChecked == true;
            c.Interpolate = _interpolate.IsChecked == true;
        }
        _session.Server.LagCompensation = _lagCompensation.IsChecked == true;
        _session.Manual = _keyboard.IsChecked == true ? KeyboardInput : null;
        if (_keyboard.IsChecked == true)
            Focus();
    }

    private static bool Driving(Key k) => k is Key.W or Key.A or Key.S or Key.D or Key.E or Key.F or Key.LeftShift or Key.RightShift;

    private NetInput KeyboardInput()
    {
        sbyte forward = (sbyte)((_keys.Contains(Key.W) ? 127 : 0) - (_keys.Contains(Key.S) ? 127 : 0));
        sbyte turn = (sbyte)((_keys.Contains(Key.D) ? 127 : 0) - (_keys.Contains(Key.A) ? 127 : 0));
        byte buttons = (byte)((_keys.Contains(Key.LeftShift) || _keys.Contains(Key.RightShift) ? NetInput.Run : 0) | (_keys.Contains(Key.E) ? NetInput.Use : 0) |
                              (_keys.Contains(Key.F) ? NetInput.Attack : 0));
        return new NetInput(0, forward, 0, turn, buttons);
    }

    public void SetNetwork(double latencyMs, double jitterMs, double lossPercent)
    {
        _latency.Value = (decimal)latencyMs;
        _jitter.Value = (decimal)jitterMs;
        _loss.Value = (decimal)lossPercent;
        Apply();
    }

    public void SetRunning(bool on)
    {
        _running = on;
        _pause.Content = on ? "Пауза" : "Пуск";
    }

    public void Restart()
    {
        _session.Dispose();
        _session = NewSession();
        Apply();
        _canvas.Show(_session);
        UpdateStats();
    }

    /// <summary>Runs <paramref name="ticks"/> ticks at once (the self-test: seconds of play without waiting).</summary>
    public void StepTicks(int ticks)
    {
        for (int k = 0; k < ticks; k++)
            _session.Step();
        _canvas.InvalidateVisual();
        UpdateStats();
    }

    private void Tick()
    {
        if (!_running || !IsVisible)
            return;
        _session.Step();
        _canvas.InvalidateVisual();
        if (_session.Ticks % 10 == 0)
            UpdateStats();
    }

    private void UpdateStats()
    {
        var r = _session.Report();
        _stats.Text = $"Время {_session.Time:0} с. Чужой персонаж на экране отличается от сервера в тот же миг в среднем на {r.RemoteMean * 100:0.#} см " +
                      $"(наибольшее {r.RemoteMax * 100:0.#} см) и отстаёт от сервера «сейчас» на {r.RemoteLag * 100:0.#} см; исправлений своего — {r.Corrections}. " +
                      $"События: {r.ServerEvents} ({(r.EventsSame ? "у обоих те же" : "расходятся")}). " +
                      $"Попаданий на экранах игроков {r.BlowsSeen}, сервер засчитал {r.BlowsConfirmed}" + (r.BlowsUnexpected > 0 ? $", лишних {r.BlowsUnexpected}" : "") + ". " +
                      $"Пакетов {r.PacketsSent}, потеряно {r.PacketsLost}; " +
                      $"к игроку {r.DownBytesPerSecond / 1024:0.#} КБ/с, от игрока {r.UpBytesPerSecond / 1024:0.#} КБ/с.";
    }

    // --- the network description of the open level

    public void ShowManifest()
    {
        _manifestPanel.Children.Clear();
        _manifestPanel.Children.Add(Ui.Title("Сетевое описание уровня (ТЗ §16.4)"));
        var (doc, globals) = _level();
        if (doc == null || globals == null)
        {
            Manifest = null;
            _manifestPanel.Children.Add(Ui.Text("Откройте уровень игры (Файл → Открыть уровень игры…) — здесь появится его сетевое описание.", 12, Ui.Dim));
            return;
        }
        try
        {
            Manifest = NetManifest.Build(doc, globals);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or KeyNotFoundException)
        {
            _manifestPanel.Children.Add(Ui.Text("Описание не построено: " + ex.Message, 12, Ui.Bad));
            return;
        }
        var m = Manifest;
        var note = Ui.Text(m.Note + " Каждой записи — тип, что должно совпадать у всех, кто им владеет и как идут изменения, когда " +
                           "появляется и исчезает. Связи механизмов — сетевые события.", 12, Ui.Dim);
        note.TextWrapping = TextWrapping.Wrap;
        _manifestPanel.Children.Add(note);
        _manifestPanel.Children.Add(Ui.Text($"{m.Level}: " + string.Join(", ", m.Counts().OrderBy(c => c.Key).Select(c => $"{NetManifest.KindText(c.Key)} — {c.Value}")) +
                                            $"; событий связей — {m.Events.Count}. Игроки (до 4) — тип «игрок», 0x01000000 + место.", 12));
        var save = Ui.Button("Сохранить в проект", () => SaveManifest(), $"Файл {NetManifest.FileFor(doc.Source)} в папке проекта (игра его не читает)");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        _manifestPanel.Children.Add(save);
        foreach (var kind in m.Entries.Select(e => e.Kind).Distinct().OrderBy(k => k))
        {
            var (state, sync, spawn) = NetManifest.Rules(kind);
            var group = m.Entries.Where(e => e.Kind == kind).ToList();
            var head = Ui.Text($"{NetManifest.KindText(kind)} — {group.Count}", 13, Ui.Accent, FontWeight.SemiBold);
            head.Margin = new Thickness(0, 8, 0, 0);
            _manifestPanel.Children.Add(head);
            var rules = Ui.Text($"Состояние: {state}. Синхронизация: {sync}. Появление: {spawn}.", 12);
            rules.TextWrapping = TextWrapping.Wrap;
            _manifestPanel.Children.Add(rules);
            var names = Ui.Text(string.Join("; ", group.Take(40).Select(e => $"{e.Id} {e.Name}")) + (group.Count > 40 ? $"; … ещё {group.Count - 40}" : ""), 11, Ui.Dim);
            names.TextWrapping = TextWrapping.Wrap;
            _manifestPanel.Children.Add(names);
        }
        if (m.Events.Count > 0)
        {
            var head = Ui.Text($"События связей — {m.Events.Count}", 13, Ui.Accent, FontWeight.SemiBold);
            head.Margin = new Thickness(0, 8, 0, 0);
            _manifestPanel.Children.Add(head);
            var list = Ui.Text(string.Join("\n", m.Events.Take(60).Select(e => $"0x{e.From:X8} {e.FromName} → 0x{e.To:X8} {e.ToName} ({e.Field})")) +
                               (m.Events.Count > 60 ? $"\n… ещё {m.Events.Count - 60}" : ""), 11, Ui.Dim);
            _manifestPanel.Children.Add(list);
        }
    }

    public string? SaveManifest()
    {
        var (doc, _) = _level();
        if (Manifest == null || doc == null)
            return null;
        try
        {
            var file = Manifest.Save(_ensureProject(), doc.Source);
            _state.Text = $"Сетевое описание сохранено: {file}";
            _report(_state.Text);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _state.Text = "Не сохранено: " + ex.Message;
            Log.Warn("net", _state.Text);
            return null;
        }
    }
}
