using Avalonia;
using Avalonia.Controls;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.Levels;

using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// The sky and the weather over the open level (0.9.69, the user's point 53): the view shows what the project keeps for it (<c>levels/sky.json</c>), the window «Небо и погода» changes it.
/// </summary>
public sealed partial class MainWindow
{
    private SkyWindow? _skyWindow;
    private (GameData Of, LevelSkyLight? Light)? _dayColours;

    /// <summary>The colours of the day, out of the exe of the open game; null — no game, or another version of it.</summary>
    internal LevelSkyLight? DayColours()
    {
        if (_game is not { } game)
            return null;
        if (_dayColours is { } known && ReferenceEquals(known.Of, game))
            return known.Light;
        LevelSkyLight? light = null;
        try
        {
            light = LevelSkyLight.Read(File.ReadAllBytes(Path.Combine(game.Install.Directory, GameInstall.ExeName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("level", "Цвета неба не прочитаны из игры: " + ex.Message);
        }
        _dayColours = (game, light);
        return light;
    }

    /// <summary>Whose sky the view shows; null — nothing that can have one is open.</summary>
    private AssetPath? SkyLevel => _doc?.Source;

    /// <summary>The sky the project keeps for the open level; null — none.</summary>
    public LevelSky? OpenSky() => SkyLevel is { } level ? LevelSkies.Find(_project, level) : null;

    /// <summary>The view takes the sky of the open level (another level, another project, another version of the project).</summary>
    private void ApplySky()
    {
        // (an open arena of the game has a sky of its own, another each time: a clear day stands for it)
        SeeSky(OpenSky() ?? (_level?.Path is { } level && LevelSkies.HasItsOwn(level) ? LevelSky.Presets[0].Sky : null));
        _skyWindow?.Refresh();
    }

    private void SeeSky(LevelSky? sky)
    {
        _world.SetSky(sky, sky == null ? null : DayColours()?.At(sky));
        _view.Redraw();
    }

    private void KeepSky(LevelSky? sky)
    {
        if (SkyLevel is not { } level)
            return;
        try
        {
            LevelSkies.Keep(EnsureProject(), level, sky);
            _status.Text = $"{LevelSubject(_doc!)}: {(sky == null ? "без неба, как в игре" : sky.Describe())}. В игру — по F5.";
            Log.Info("level", $"{level}: небо — {sky?.Describe() ?? "нет"}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("level", "Небо не сохранено", ex);
            _status.Text = "Небо не сохранено: " + ex.Message;
        }
        UpdateEditUi();
        _ruleWindow?.Refresh();
        if (_selectedEntry == null && _selected == null)
            ShowProperties(null);
    }

    /// <summary>Opens (or brings forward) the window «Небо и погода» («Сцена → Небо и погода…»).</summary>
    public SkyWindow ShowSky()
    {
        if (_skyWindow is { IsVisible: true })
        {
            _skyWindow.Activate();
            return _skyWindow;
        }
        var w = _skyWindow = new SkyWindow(new SkyWindowLinks(SkyOfWindow, SeeSky, KeepSky, DayColours, SkyNote, PlayNow));
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        // over the panel of the properties: the level stays in sight while the sliders move
        double scale = DesktopScaling;
        var at = Position + new PixelVector((int)(Math.Max(0, Bounds.Width - w.Width - 14) * scale), (int)(96 * scale));
        w.Position = Program.SelfTestDir != null ? new PixelPoint(-20000, -20000) : at;
        w.Height = Math.Min(w.Height, Math.Max(w.MinHeight, Bounds.Height - 130));
        Ui.Quiet(w);
        w.Closed += (_, _) => _skyWindow = null;
        w.Show(this);
        return w;
    }

    private (string Title, LevelSky? Sky, string? Not) SkyOfWindow() =>
        _game == null ? ("Игра не открыта", null, "Цвета неба берутся из файлов игры.")
        : SkyLevel == null ? ("Откройте уровень", null, FacilityOpen ? "Тестовый уровень только для просмотра: небо ему не задать." : "Небо задаётся уровню, который открыт в 3D-виде: «Сцена → Стартовая комната» или «Открыть уровень игры».")
        : DayColours() == null ? (LevelSubject(_doc!), OpenSky(), "Небо работает только с версией игры 0.9.5.2g, а у вас другая: и модуль, и эти картинки берут его из её программы.")
        : (LevelSubject(_doc!), OpenSky(), null);

    /// <summary>What is to be known about the sky of the open level.</summary>
    private string SkyNote()
    {
        var level = SkyLevel!.Value;
        string own = LevelSkies.HasItsOwn(level) ? "У этой арены в игре небо своё: час и погода каждый раз случайные (в редакторе показан ясный день). Выбранное здесь заменит его, если запускать её отсюда. " : "";
        string where = LevelSkies.IsOfTheStory(level) ? "Хранится в проекте само; в игре — по F5 и в моде. " : "Хранится в проекте само; в игре — по F5, если запускать эту сцену: в сюжете этой карты нет. ";
        return own + where + "Камера игры смотрит вниз: свет, тени, дождь и туман она видит, само небо — нет. Менять погоду и час посреди игры — блоки «Погода» и «Время суток» в событиях и способностях.";
    }

    /// <summary>With nothing chosen the panel of the properties says what sky the level has.</summary>
    private void AddSkyLine()
    {
        if (SkyLevel == null || _game == null)
            return;
        var sky = OpenSky();
        _properties.Children.Add(Ui.Text(sky == null ? "Неба у уровня нет." : "Небо: " + sky.Describe(), 13));
        var open = Ui.Button("Небо и погода…", () => ShowSky(), "Солнце, луна, облака, дождь, туман — над всем уровнем");
        open.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        open.Tag = "sky";
        _properties.Children.Add(open);
    }
}
