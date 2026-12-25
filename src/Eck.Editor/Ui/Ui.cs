using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Eck.Editor.Ui;

/// <summary>Small helpers so that panels read like a description of the screen.</summary>
public static class Ui
{
    public static IBrush Accent { get; private set; } = new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x4A));
    public static IBrush Dim { get; private set; } = new SolidColorBrush(Color.FromRgb(0x9A, 0x96, 0x90));
    public static IBrush Good { get; private set; } = new SolidColorBrush(Color.FromRgb(0x7C, 0xC4, 0x7A));
    public static IBrush Bad { get; private set; } = new SolidColorBrush(Color.FromRgb(0xE0, 0x6A, 0x5A));
    public static IBrush PanelBack { get; private set; } = new SolidColorBrush(Color.FromRgb(0x1E, 0x1D, 0x1C));
    public static IBrush BarBack { get; private set; } = new SolidColorBrush(Color.FromRgb(0x26, 0x24, 0x22));
    public static IBrush Overlay { get; private set; } = new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x0F, 0x0E));
    /// <summary>The frame of a chosen thing, its back, and the back of a picture.</summary>
    public static IBrush Chosen { get; private set; } = new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x4A));
    public static IBrush ChosenBack { get; private set; } = new SolidColorBrush(Color.FromArgb(0x50, 0xE8, 0xA8, 0x4A));
    public static IBrush TileBack { get; private set; } = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
    /// <summary>Usual text.</summary>
    public static IBrush Fore { get; private set; } = Brushes.Gainsboro;

    /// <summary>The colours of the game's windows (<see cref="GameLook"/>), set once before the main window is made.</summary>
    internal static void UseGamePalette()
    {
        Accent = new SolidColorBrush(GameLook.Gold);
        Dim = new SolidColorBrush(GameLook.InkDim);
        Good = new SolidColorBrush(Color.Parse("#8DB27A"));
        Bad = new SolidColorBrush(Color.Parse("#D2694F"));
        // panels sit in the game's see-through windows (GameWindow gives the dark back)
        PanelBack = Brushes.Transparent;
        BarBack = new SolidColorBrush(GameLook.Back);
        Overlay = new SolidColorBrush(GameLook.WindowBack);
        Fore = new SolidColorBrush(GameLook.Ink);
        Chosen = new SolidColorBrush(GameLook.ChosenEdge);
        ChosenBack = GameLook.ChosenBar();
        TileBack = new SolidColorBrush(Color.FromArgb(0x70, 0x04, 0x04, 0x05));
    }

    public static TextBlock Text(string text, double size = 13, IBrush? color = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text,
        FontSize = GameLook.Size(size),
        Foreground = color ?? Fore,
        // the game's pixel font has one face: emphasis is colour, as in the game
        FontWeight = GameLook.Font != null ? FontWeight.Normal : weight,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Title(string text) => Text(text, 15, Accent, FontWeight.SemiBold);

    public static Button Button(string text, Action click, string? tip = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(2, 0), MinHeight = Height };
        if (!GameLook.On)
            b.Padding = new Thickness(10, 4);
        b.Click += (_, _) => click();
        if (tip != null)
            ToolTip.SetTip(b, tip);
        return b;
    }

    /// <summary>The lowest a button is: with the game's frame it needs room for its corners.</summary>
    private static double Height => GameLook.On ? GameLook.ButtonHeight : 0;

    /// <summary>A button that stays pressed. <paramref name="flat"/> — a word among others to choose from, without a frame.</summary>
    public static Avalonia.Controls.Primitives.ToggleButton Toggle(string text, bool flat = false, string? tip = null)
    {
        var b = new Avalonia.Controls.Primitives.ToggleButton { Content = text, MinHeight = flat ? 0 : Height };
        if (flat)
            b.Classes.Add("flat");
        if (flat || !GameLook.On)
            b.Padding = new Thickness(9, 3);
        if (tip != null)
            ToolTip.SetTip(b, tip);
        return b;
    }

    public static MenuItem Item(string header, Action click, string? gesture = null)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => click();
        if (gesture != null)
            m.InputGesture = KeyGesture.Parse(gesture);
        return m;
    }

    /// <summary>The kit's sign (0.9.50): of the program, its windows and the task bar.</summary>
    public static WindowIcon? Icon => _icon ??= LoadIcon();

    private static WindowIcon? _icon;

    private static WindowIcon? LoadIcon()
    {
        try
        {
            using var s = Avalonia.Platform.AssetLoader.Open(new Uri("avares://ExanimaCreationKit/Assets/icon.ico"));
            return new WindowIcon(s);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            Eck.Core.Diagnostics.Log.Warn("look", "Значок программы не прочитан: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Every dialog of the editor is shown through here. In the game's look it is dressed as a game window
    /// (<see cref="GameLook.Dress"/>). A window of a self-test run stays out of the user's way: it is not activated (the
    /// keyboard stays with whatever the user is doing) and has no taskbar button.
    /// </summary>
    public static T Quiet<T>(T window) where T : Window
    {
        window.Icon ??= Icon;
        // in the game's look a dialog is one of the game's windows: see-through, framed, the cross closes it
        GameLook.Dress(window);
        if (Eck.Editor.App.Program.SelfTestDir != null)
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            // the self-test's windows never come onto the user's screen (Avalonia would put them back on one)
            Eck.Editor.App.OffScreen.Keep(window);
        }
        return window;
    }

    /// <summary>A menu item with a key hint that is not a key gesture Avalonia can parse ("Num 7", "Shift + `").</summary>
    public static MenuItem Hinted(string header, string hint, Action click)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 250 };
        grid.Children.Add(new TextBlock { Text = header });
        grid.Children.Add(new TextBlock { Text = hint, Foreground = Dim, Margin = new Thickness(24, 0, 0, 0), [Grid.ColumnProperty] = 1 });
        var m = new MenuItem { Header = grid };
        m.Click += (_, _) => click();
        return m;
    }

    public static MenuItem Check(string header, bool value, Action<bool> changed)
    {
        if (!GameLook.On)
        {
            var plain = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = value };
            plain.Click += (_, _) => changed(plain.IsChecked);
            return plain;
        }
        // the game's mark: a diamond, a star in it when on
        var m = new MenuItem { Header = header, IsChecked = value };
        m.Icon = new DiamondMark
        {
            Stroke = new SolidColorBrush(GameLook.Line), Fill = new SolidColorBrush(GameLook.InkBright),
            [!DiamondMark.IsCheckedProperty] = m[!MenuItem.IsCheckedProperty],
        };
        m.Click += (_, _) =>
        {
            m.IsChecked = !m.IsChecked;
            changed(m.IsChecked);
        };
        return m;
    }

    public static MenuItem Menu(string header, params Control[] items)
    {
        var m = new MenuItem { Header = header };
        foreach (var i in items)
            m.Items.Add(i);
        return m;
    }

    public static StackPanel Row(params Control[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in children)
        {
            // a label stands level with the field or the button next to it
            if (c is TextBlock { VerticalAlignment: VerticalAlignment.Stretch })
                c.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(c);
        }
        return p;
    }

    public static StackPanel Column(double spacing, params Control[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

    public static Border Panel(Control content, Thickness? padding = null) => new()
    {
        Background = PanelBack,
        Padding = padding ?? new Thickness(8),
        Child = content,
    };

    public static Separator Separator() => new();
}
