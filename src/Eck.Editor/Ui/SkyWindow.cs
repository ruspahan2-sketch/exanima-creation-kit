using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Levels;
using Eck.Core.Models;

namespace Eck.Editor.Ui;

/// <summary>What the window of the sky asks of the main one.</summary>
/// <param name="Level">The open level in words, its sky (null — none), and why it can have none (null — it can).</param>
/// <param name="Show">The view shows this sky at once.</param>
/// <param name="Keep">The project keeps it for the level.</param>
/// <param name="Light">The colours of the day out of the game's exe; null — of another version of the game.</param>
/// <param name="Note">What is to be known about the sky of this level.</param>
/// <param name="Play">The game in this scene.</param>
public sealed record SkyWindowLinks(Func<(string Title, LevelSky? Sky, string? Not)> Level, Action<LevelSky?> Show, Action<LevelSky?> Keep, Func<LevelSkyLight?> Light, Func<string> Note, Action Play);

/// <summary>
/// «Небо и погода» (0.9.69, the user's point 53): ready skies to choose from and what they are made of — the hour, clouds, rain, fog, wind, whether the day goes on. The view changes while a slider
/// moves; the project keeps it by itself.
/// </summary>
public sealed class SkyWindow : Window
{
    private readonly SkyWindowLinks _links;
    private readonly TextBlock _level = Ui.Text("", 15, Ui.Accent, FontWeight.SemiBold), _says = Ui.Text("", 13), _note = Ui.Text("", 12, Ui.Dim);
    private readonly SkyPicture _picture = new() { Height = 120, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly UniformGrid _tiles = new() { Columns = 3 };
    private readonly StackPanel _numbers = new() { Spacing = 1 };
    private readonly CheckBox _open;
    private readonly List<Action> _follow = [];
    private readonly DispatcherTimer _keep = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly List<LevelSky?> _undo = [], _redo = [];
    private LevelSky? _sky, _kept;
    private bool _sync, _can;

    public SkyWindow(SkyWindowLinks links)
    {
        _links = links;
        Title = "Небо и погода";
        Width = 470;
        Height = 860;
        MinWidth = 400;
        MinHeight = 420;

        foreach (var (name, tip, sky) in LevelSky.Presets.Select(p => (p.Name, p.Tip, (LevelSky?)p.Sky)).Prepend(("Без неба", "Как в подземельях игры: темно, светят только лампы и факелы уровня", null)))
            _tiles.Children.Add(Tile(name, tip, sky));

        Number("hour", "Который час", "Где солнце или луна: от этого и свет, и тени", 0, 24, 0.25, s => s.Hour, (s, v) => s with { Hour = (float)v }, s => $"{(int)s.Hour}:{(int)MathF.Round(s.Hour * 60) % 60:00}{(s.IsNight ? ", ночь" : "")}");
        Number("turn", "Сторона солнца", "Поворачивает солнце и луну вокруг уровня — смотрите на тени", 0, 355, 5, s => s.Turn, (s, v) => s with { Turn = (float)v }, s => $"{s.Turn:0}°");
        Number("clouds", "Облака", "Чем больше, тем бледнее солнце и мягче тени", 0, 100, 5, s => s.Clouds * 100, (s, v) => s with { Clouds = (float)v / 100 }, s => $"{s.Clouds * 100:0} %");
        Number("rain", "Дождь", "Земля и вещи мокрые, капли, шум дождя; сильный — с молниями и громом", 0, 100, 5, s => s.Rain <= 0 ? 0 : (s.Rain - LevelSky.LeastRain) / (1 - LevelSky.LeastRain) * 100,
            (s, v) => s with { Rain = v < 1 ? 0 : LevelSky.LeastRain + (1 - LevelSky.LeastRain) * (float)v / 100 }, s => s.Rain <= 0 ? "нет" : s.Rain >= LevelSky.Thunder ? "гроза" : s.Rain < 0.5f ? "слабый" : "сильный");
        Number("fog", "Туман", "Дальше этого от камеры ничего не видно; сама камера — метрах в четырнадцати от героя", 0, 100, 2, s => Math.Log(s.Fog / LevelSky.NearFog) / Math.Log(LevelSky.FarFog / LevelSky.NearFog) * 100,
            (s, v) => s with { Fog = Round(LevelSky.NearFog * Math.Pow(LevelSky.FarFog / LevelSky.NearFog, v / 100)) }, s => $"видно на {s.Fog:0} м");
        Number("wind", "Ветер", "Как слышен ветер и как быстро идут облака", 0, 100, 5, s => s.Wind * 100, (s, v) => s with { Wind = (float)v / 100 }, s => $"{s.Wind * 100:0} %");
        Number("day", "Время идёт", "За сколько минут игры проходят целые сутки", 0, 120, 1, s => s.DayMinutes, (s, v) => s with { DayMinutes = (float)v }, s => s.DayMinutes <= 0 ? "нет, час стоит" : $"сутки за {s.DayMinutes.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU"))} мин");
        _open = new CheckBox { Content = Ui.Text("Звуки под открытым небом", 13), Tag = "sky-open", Margin = new Thickness(0, 6, 0, 0) };
        ToolTip.SetTip(_open, "Днём птицы, ночью сверчки, в бурю ветер — вместо гула подземелья, и без эха");
        _open.IsCheckedChanged += (_, _) =>
        {
            if (!_sync && _sky is { } s)
                Change(s with { OpenAir = _open.IsChecked == true });
        };
        _numbers.Children.Add(_open);

        var page = new StackPanel { Spacing = 7, Margin = new Thickness(12, 8, 12, 12) };
        page.Children.Add(_level);
        page.Children.Add(_picture);
        page.Children.Add(_says);
        page.Children.Add(_tiles);
        page.Children.Add(_numbers);
        page.Children.Add(_note);
        var play = Ui.Button("▶ В игру", () =>
        {
            KeepNow();
            _links.Play();
        }, "F5 — игра в этой сцене, с этим небом");
        play.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(play);
        Content = new ScrollViewer { Content = page };

        _keep.Tick += (_, _) => KeepNow();
        Closing += (_, _) => KeepNow();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Z || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
                return;
            Step(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Refresh();
    }

    /// <summary>Metres one says: to one near, to ten far away.</summary>
    private static float Round(double v) => (float)(v < 20 ? Math.Round(v) : v < 100 ? Math.Round(v / 5) * 5 : Math.Round(v / 10) * 10);

    // ---------------------------------------------------------------- for the self-test and the main window

    public LevelSky? Sky => _sky;
    public string Says => _says.Text ?? "";
    public string NoteText => _note.Text ?? "";
    public string LevelText => _level.Text ?? "";
    public SkyPicture Picture => _picture;
    public IEnumerable<Button> Tiles => _tiles.Children.OfType<Button>();
    /// <summary>What is changed goes into the project now, not in half a second.</summary>
    public void KeepNow()
    {
        _keep.Stop();
        if (Equals(_sky, _kept) || !_can)
            return;
        _undo.Add(_kept);
        _redo.Clear();
        _kept = _sky;
        _links.Keep(_sky);
    }

    /// <summary>Another level is open, or another project: the window shows its sky.</summary>
    public void Refresh()
    {
        var (title, sky, not) = _links.Level();
        _keep.Stop();
        // (the steps back were of another level, or something else has changed this one)
        if (!Equals(sky, _kept) || title != _level.Text)
        {
            _undo.Clear();
            _redo.Clear();
        }
        _level.Text = title;
        _can = not == null;
        _sky = _kept = sky;
        _tiles.IsEnabled = _can;
        _note.Text = not ?? _links.Note();
        Follow();
    }

    /// <summary>A step back, or forward again (Ctrl+Z, Ctrl+Shift+Z).</summary>
    public void Step(bool forward)
    {
        KeepNow();
        var (from, to) = forward ? (_redo, _undo) : (_undo, _redo);
        if (from.Count == 0 || !_can)
            return;
        to.Add(_kept);
        _sky = _kept = from[^1];
        from.RemoveAt(from.Count - 1);
        Follow();
        _links.Show(_sky);
        _links.Keep(_sky);
    }

    // ----------------------------------------------------------------

    /// <summary>A change: seen at once, kept when the hand stops.</summary>
    private void Change(LevelSky? sky)
    {
        _sky = sky?.Bounded();
        Follow();
        _links.Show(_sky);
        _keep.Stop();
        _keep.Start();
    }

    /// <summary>The fields say what the sky is.</summary>
    private void Follow()
    {
        _sync = true;
        try
        {
            _numbers.IsVisible = _sky != null;
            _says.Text = _sky?.Describe() ?? "Неба нет — подземелье, как в уровнях сюжета.";
            _picture.Show(_sky, _links.Light());
            _open.IsChecked = _sky?.OpenAir == true;
            foreach (var f in _follow)
                f();
        }
        finally
        {
            _sync = false;
        }
    }

    private Button Tile(string name, string tip, LevelSky? sky)
    {
        var picture = new SkyPicture { Height = 58 };
        picture.Show(sky, _links.Light());
        var label = Ui.Text(name, 12);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextWrapping = TextWrapping.NoWrap;
        var frame = new Border { BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = new StackPanel { Spacing = 2, Children = { picture, label } }, Padding = new Thickness(1) };
        var b = new Button
        {
            Content = frame, Padding = new Thickness(0), Margin = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Ui.TileBack, BorderThickness = new Thickness(0), Tag = "sky-tile:" + name,
        };
        b.Classes.Add("tile");
        ToolTip.SetTip(b, tip);
        // (a ready one says the hour and the weather: where the sun stands, whether the day goes on and what is heard stay)
        b.Click += (_, _) => Change(sky == null ? null : _sky is { } s ? sky with { Turn = s.Turn, DayMinutes = s.DayMinutes, OpenAir = s.OpenAir } : sky);
        _follow.Add(() =>
        {
            bool here = sky == null ? _sky == null : _sky is { } s && s with { Turn = sky.Turn, DayMinutes = sky.DayMinutes, OpenAir = sky.OpenAir } == sky;
            frame.BorderBrush = here ? Ui.Chosen : Brushes.Transparent;
            frame.Background = here ? Ui.ChosenBack : Brushes.Transparent;
        });
        return b;
    }

    private void Number(string tag, string title, string tip, double min, double max, double step, Func<LevelSky, double> get, Func<LevelSky, double, LevelSky> set, Func<LevelSky, string> words)
    {
        var label = Ui.Text(title, 13);
        var value = Ui.Text("", 13, Ui.Accent);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Tag = "sky-" + tag };
        foreach (var c in new Control[] { label, value, slider })
            ToolTip.SetTip(c, tip);
        slider.ValueChanged += (_, e) =>
        {
            if (!_sync && _sky is { } s)
                Change(set(s, e.NewValue));
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("122,*,124") };
        label.VerticalAlignment = value.VerticalAlignment = slider.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(label);
        row.Children.Add(slider);
        row.Children.Add(value);
        _numbers.Children.Add(row);
        _follow.Add(() =>
        {
            if (_sky is not { } s)
                return;
            // (the slider under the hand stays where the hand is)
            if (Math.Abs(slider.Value - get(s)) > step * 0.75)
                slider.Value = get(s);
            value.Text = words(s);
        });
    }
}

/// <summary>A small picture of a sky: the colours of the game at that hour, the sun or the moon, clouds, rain, fog.</summary>
public sealed class SkyPicture : Control
{
    private LevelSky? _sky;
    private SkyLight? _light;

    public LevelSky? Shown => _sky;

    public void Show(LevelSky? sky, LevelSkyLight? light)
    {
        _sky = sky;
        _light = sky == null ? null : light?.At(sky);
        InvalidateVisual();
    }

    private static Color Of(Vector3 linear, float alpha = 1) =>
        Color.FromArgb((byte)(Math.Clamp(alpha, 0, 1) * 255), (byte)(Srgb.FromLinear(linear.X) * 255), (byte)(Srgb.FromLinear(linear.Y) * 255), (byte)(Srgb.FromLinear(linear.Z) * 255));

    /// <summary>The same every time: the clouds and the drops of a picture do not jump about.</summary>
    private static float Dice(int n) => (float)(Math.Abs(Math.Sin(n * 127.1 + 11.7) * 43758.5453) % 1);

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height, edge = h * 0.74;
        if (w < 4 || h < 4)
            return;
        using var clip = context.PushClip(new Rect(0, 0, w, h));
        if (_sky is not { } sky)
        {
            // a dungeon: dark, a torch burns
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x0A)), new Rect(0, 0, w, h));
            var glow = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(0xC0, 0xE8, 0x8A, 0x3A), 0), new GradientStop(Color.FromArgb(0x30, 0xA0, 0x50, 0x20), 0.45), new GradientStop(Colors.Transparent, 1) } };
            context.DrawEllipse(glow, null, new Point(w / 2, h * 0.62), h * 0.85, h * 0.62);
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x90)), null, new Point(w / 2, h * 0.6), h * 0.035, h * 0.07);
            return;
        }
        // (the colours of another version of the game are not known: a grey day)
        var light = _light ?? new SkyLight(Vector3.UnitY, new Vector3(1.5f), new Vector3(0.1f), new Vector3(0.2f, 0.25f, 0.35f), new Vector3(0.3f), new Vector3(0.35f), sky.Fog, 0, sky.Rain);
        var far = (light.FogAway + light.FogTowards) / 2;
        var above = light.Above + light.Base * 0.15f;
        var air = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative) };
        for (int i = 0; i <= 6; i++)
            air.GradientStops.Add(new GradientStop(Of(Vector3.Lerp(far, above, 1 - MathF.Exp(-i / 6f * 2.6f))), i / 6.0));
        context.FillRectangle(air, new Rect(0, 0, w, edge + 1));

        bool night = sky.IsNight;
        float day = night ? (sky.Hour + 6) % 24 / 12 : (sky.Hour - 6) / 12;
        var at = new Point(w * (0.08 + 0.84 * Math.Clamp(day, 0, 1)), edge - (edge - h * 0.16) * Math.Sin(Math.Clamp(day, 0, 1) * Math.PI));
        float clear = 1 - Math.Clamp((sky.Clouds - 0.45f) / 0.55f, 0, 1);
        if (night)
            for (int i = 0; i < 40; i++)
                context.FillRectangle(new SolidColorBrush(Colors.White, (0.25 + 0.5 * Dice(i + 300)) * clear), new Rect(w * Dice(i), edge * 0.9 * Dice(i + 100), 1.2, 1.2));
        var sun = night ? new Vector3(0.75f, 0.8f, 0.9f) : Vector3.Min(light.Sun / Math.Max(0.2f, light.Sun.X), Vector3.One);
        double r = h * (night ? 0.055 : 0.075);
        var halo = new RadialGradientBrush { GradientStops = { new GradientStop(Of(sun, night ? 0.35f : 0.75f), 0), new GradientStop(Of(sun, night ? 0.08f : 0.22f), 0.35), new GradientStop(Of(sun, 0), 1) } };
        context.DrawEllipse(halo, null, at, r * (night ? 4 : 7), r * (night ? 4 : 7));
        context.DrawEllipse(new SolidColorBrush(Of(Vector3.Min(sun * 1.2f + new Vector3(0.1f), Vector3.One), 0.15f + 0.85f * clear)), null, at, r, r);

        float grey = (light.Sun.X + light.Sun.Y + light.Sun.Z) / 3 * 0.16f + (above.X + above.Y + above.Z) / 3;
        var cloud = Vector3.Lerp(far, new Vector3(grey), 0.6f) * (1.25f - sky.Clouds * 0.45f);
        int clouds = (int)MathF.Round(sky.Clouds * 16);
        for (int i = 0; i < clouds; i++)
        {
            double cx = w * Dice(i + 20), cy = edge * (0.1 + 0.55 * Dice(i + 40)), size = h * (0.16 + 0.16 * Dice(i + 60));
            var brush = new SolidColorBrush(Of(cloud * (0.85f + 0.3f * Dice(i + 80)), 0.5f + 0.35f * sky.Clouds));
            context.DrawEllipse(brush, null, new Point(cx, cy), size * 1.9, size * 0.5);
            context.DrawEllipse(brush, null, new Point(cx - size * 0.6, cy - size * 0.25), size * 0.8, size * 0.45);
            context.DrawEllipse(brush, null, new Point(cx + size * 0.5, cy - size * 0.32), size * 0.95, size * 0.5);
        }

        // the ground: stone in that light, lost in the fog far away
        var stone = new Vector3(0.24f, 0.23f, 0.21f) * (light.Sun * (light.Direction.Y * 0.5f) + light.Above * 1.2f + light.Base) * (1 - 0.35f * light.Wet);
        var ground = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        float haze = Math.Clamp(MathF.Log(LevelSky.FarFog / sky.Fog) / 4.6f, 0, 1);
        ground.GradientStops.Add(new GradientStop(Of(Vector3.Lerp(stone, far, 0.35f + 0.65f * haze)), 0));
        ground.GradientStops.Add(new GradientStop(Of(Vector3.Lerp(stone, far, haze * 0.7f)), 1));
        context.FillRectangle(ground, new Rect(0, edge, w, h - edge));
        if (haze > 0.3f)
        {
            var mist = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative) };
            mist.GradientStops.Add(new GradientStop(Of(far, haze), 0));
            mist.GradientStops.Add(new GradientStop(Of(far, haze * 0.25f), 1));
            context.FillRectangle(mist, new Rect(0, 0, w, edge + 1));
        }
        if (sky.Rain >= LevelSky.Thunder)
        {
            double x = w * 0.68;
            var bolt = new StreamGeometry();
            using (var g = bolt.Open())
            {
                g.BeginFigure(new Point(x, h * 0.12), false);
                foreach (var (dx, y) in new[] { (-0.05, 0.3), (0.02, 0.33), (-0.06, 0.52), (0.01, 0.54), (-0.05, 0.74) })
                    g.LineTo(new Point(x + dx * h * 2.2, y * h));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF2, 0xFF)), Math.Max(1.4, h * 0.02)), bolt);
        }
        if (sky.Rain > 0)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xD0, 0xD8, 0xE4)), 1);
            for (int i = 0; i < sky.Rain * w * 0.45; i++)
            {
                double x = w * 1.1 * Dice(i + 500), y = h * Dice(i + 900), len = h * 0.11;
                context.DrawLine(pen, new Point(x, y), new Point(x - len * 0.35 * sky.Wind, y + len));
            }
        }
    }
}
