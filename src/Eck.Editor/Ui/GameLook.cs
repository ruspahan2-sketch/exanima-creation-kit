using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Eck.Core.Diagnostics;
using Eck.Core.Fonts;
using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rpk;
using Eck.Core.Game;
using Eck.Core.IO;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// The editor dressed like the game's own windows (0.9.7; 0.9.9 — the game's windows themselves): the game's text font,
/// the cold greys of the windows the game shows over its scene (inventory, manual, settings, error boxes — measured on
/// 0.9.5.2g, <c>work/ingame/ui01</c>), their see-through dark back, the frames, buttons, diamonds and close cross of the
/// game's skin (<see cref="GameSkin"/>, <see cref="GameWindow"/>) and the game's title. Everything is read from the game
/// on this computer at start — nothing of the game ships with the kit. The font is the community Russian translation's
/// (Windows-1251 letters in the game's exe); the Steam game's own font has no Russian letters, so without the
/// translation, or when the user wants it, the kit's smooth font (Tenor Sans, open licence, close to the game's English
/// letters) takes its place. From 0.9.50 the frames are those of the game at 1920 × 1080, the chosen line is the game's
/// bronze bar and what the pointer is over turns orange.
/// </summary>
public static class GameLook
{
    public const string FamilyName = "Exanima ECK";
    public static readonly Uri FontKey = new("fonts:eck");
    /// <summary>Text size at which one pixel of the game's 8 × 16 font is one screen pixel; the smooth font reads as large at 14.</summary>
    public static double TextSize => Pixel ? 13 : 14;
    /// <summary>The font is the translation's: whole pixels, one size.</summary>
    public static bool Pixel { get; private set; } = true;
    private const string SmoothName = "Tenor Sans";

    public static bool On { get; private set; }
    public static FontFamily? Font { get; private set; }
    /// <summary>Where the font came from or why there is none (shown in the menu and the log).</summary>
    public static string FontNote { get; private set; } = "Оформление игры выключено";
    public static Bitmap? Logo { get; private set; }
    public static Bitmap? Curl { get; private set; }
    /// <summary>Pieces of the game's window skin as with 1920 × 1080 (null without the game).</summary>
    public static GameSkin? Skin { get; private set; }
    /// <summary>The same as with 1280 × 720: for low buttons.</summary>
    public static GameSkin? SmallSkin { get; private set; }

    // the cold greys of the game's windows over the scene (their lines and text are neutral grey; a touch of blue here,
    // a little brighter than the game's dim text so that the editor's small print reads)
    public static readonly Color Ink = Color.Parse("#B4B9C0");
    public static readonly Color InkBright = Color.Parse("#E4E8ED");
    public static readonly Color InkDim = Color.Parse("#7E848C");
    public static readonly Color Title = Color.Parse("#D5DBE2");
    public static readonly Color Line = Color.Parse("#98A0AA");
    /// <summary>Plain frame lines are drawn at this opacity: the skin's strokes come out of the shrunk texture at about it.</summary>
    public const double LineAlpha = 0.85;
    public static readonly Color LineDim = Color.Parse("#4A5058");
    public static readonly Color Bronze = Color.Parse("#A8662C");
    public static readonly Color BronzeDeep = Color.Parse("#4A2810");
    public static readonly Color Back = Color.Parse("#0A0B0D");
    public static readonly Color Panel = Color.Parse("#101216");
    public static readonly Color Field = Color.FromArgb(0xD0, 0x06, 0x07, 0x09);
    public static readonly Color Hover = Color.FromArgb(0x50, 0x4A, 0x2A, 0x10);
    /// <summary>What the pointer is over (the game's buttons, slider marks): orange.</summary>
    public static readonly Color Hot = Color.Parse("#F0A848");
    /// <summary>A heading inside a window (the game's manual): old gold.</summary>
    public static readonly Color Gold = Color.Parse("#C9AE6A");
    /// <summary>The back of a game window: the game darkens the scene behind its windows to a third (measured: 0.327–0.335).</summary>
    public static readonly Color WindowBack = Color.FromArgb(0xAA, 0x00, 0x01, 0x03);

    /// <summary>Where a font made from the translation is kept, so the translation's folder may go.</summary>
    public static string FontCacheFile => Path.Combine(AppPaths.DataDir, "fonts", "exanima-font.ttf");

    /// <summary>The bar of the chosen line, as in the game's manual window: dark bronze, darker towards the right.</summary>
    public static IBrush ChosenBar() => Along((0xC8, 0x5A, 0x2E, 0x0E, 0), (0xD0, 0x6A, 0x38, 0x12, 0.45), (0xA0, 0x38, 0x1C, 0x08, 1));

    /// <summary>The lines over and under that bar: they glow in the middle and fade at the ends.</summary>
    public static IBrush ChosenGlow() => Along((0xA0, 0x8A, 0x44, 0x16, 0), (0xFF, 0xE8, 0x8A, 0x34, 0.45), (0x70, 0x6A, 0x34, 0x10, 1));

    private static IBrush Along(params (byte A, byte R, byte G, byte B, double At)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative) };
        foreach (var (a, r, g, bl, at) in stops)
            b.GradientStops.Add(new GradientStop(Color.FromArgb(a, r, g, bl), at));
        return b;
    }

    /// <summary>Border of a field being typed in and of what is chosen among pictures.</summary>
    public static readonly Color ChosenEdge = Color.Parse("#C27A34");

    /// <summary>Text size in the game's look: the pixel font has one size (and its double for big titles), the smooth one is a little larger than asked.</summary>
    public static double Size(double asked) => !On || Font == null ? asked : !Pixel ? Math.Round(asked * 1.08) : asked >= 20 ? TextSize * 2 : TextSize;

    /// <summary>Called once before the main window is made.</summary>
    public static void Apply(Application app, KitSettings settings)
    {
        On = settings.GameLook;
        if (!On)
            return;
        var gameDir = GameDirectory(settings);
        try
        {
            LoadFont(settings, gameDir);
        }
        catch (Exception e)
        {
            Font = null;
            FontNote = "Шрифт игры не подключился: " + e.Message;
            Log.Warn("look", FontNote);
        }
        try
        {
            LoadPictures(gameDir);
        }
        catch (Exception e) when (e is IOException or EckFormatException or ArgumentException)
        {
            Log.Warn("look", "Картинки оформления игры не прочитаны: " + e.Message);
        }
        Ui.UseGamePalette();
        if (Font != null && Pixel)
        {
            // one font size, as in the game: other sizes would blur the pixels of the letters
            TextElement.FontSizeProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) =>
            {
                if (e.NewValue is double v && Size(v) != v)
                    o.SetValue(TextElement.FontSizeProperty, Size(v));
            });
            // the letters are whole pixels, the game's own signs grey squares sized by their alpha: grey smoothing on whole
            // pixels, with no hinting to move the squares, gives both back as in the game and without the colour fringes of
            // ClearType (every window, menu and tip is a top level of its own; these options are not stylable, so they are
            // set when one gets its size)
            TopLevel.ClientSizeProperty.Changed.AddClassHandler<TopLevel>((t, _) =>
            {
                TextOptions.SetTextRenderingMode(t, TextRenderingMode.Antialias);
                TextOptions.SetTextHintingMode(t, TextHintingMode.None);
                TextOptions.SetBaselinePixelAlignment(t, BaselinePixelAlignment.Aligned);
            });
        }
        SetResources(app);
        app.Styles.Add(Styles());
        Log.Info("look", "Оформление как в игре: " + FontNote + (Curl != null ? ", рамки и заголовок — из Resource.rpk" : ""));
    }

    private static string? GameDirectory(KitSettings settings)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrEmpty(settings.GamePath))
            dirs.Add(settings.GamePath);
        if (Environment.GetEnvironmentVariable("ECK_GAME_DIR") is { Length: > 0 } env)
            dirs.Add(env);
        dirs.AddRange(SteamLocator.FindGameDirectories());
        return dirs.FirstOrDefault(d => File.Exists(Path.Combine(d, "Resource.rpk")));
    }

    // the translation's folder (settings or ECK_GAME_FONT_DIR), then the kept font, then the game itself if translated
    private static void LoadFont(KitSettings settings, string? gameDir)
    {
        if (settings.SmoothFont)
        {
            LoadSmooth("гладкий шрифт Tenor Sans (так выбрано в «Вид»)");
            return;
        }
        byte[]? ttf = null;
        var asked = Environment.GetEnvironmentVariable("ECK_GAME_FONT_DIR") is { Length: > 0 } env ? env : settings.GameFontFolder;
        if (!string.IsNullOrEmpty(asked))
        {
            var font = Directory.Exists(asked) ? GameFontSource.FromGameFolder(asked) : null;
            if (font is { HasCyrillic: true })
            {
                ttf = font.ToTrueType(FamilyName);
                FontNote = $"шрифт игры с русскими буквами из «{asked}»";
                Keep(ttf);
            }
            else
            {
                Log.Warn("look", font == null
                    ? $"В «{asked}» нет шрифта игры (Exanima.exe или Resource.rpk) — берётся сохранённый"
                    : $"В «{asked}» шрифт игры без русских букв (нет русификатора) — берётся сохранённый");
            }
        }
        if (ttf == null && File.Exists(FontCacheFile))
        {
            ttf = File.ReadAllBytes(FontCacheFile);
            FontNote = "шрифт игры с русскими буквами (сохранён в " + FontCacheFile + ")";
        }
        if (ttf == null && gameDir != null && GameFontSource.FromGameFolder(gameDir) is { } own)
        {
            if (own.HasCyrillic)
            {
                ttf = own.ToTrueType(FamilyName);
                FontNote = "шрифт игры с русскими буквами из папки игры";
            }
            else
            {
                FontNote = "у игры шрифт без русских букв — нужен русификатор («Вид → Шрифт игры из русификатора…»), пока гладкий шрифт Tenor Sans";
            }
        }
        if (ttf == null)
        {
            LoadSmooth(gameDir == null ? "игра не найдена — гладкий шрифт Tenor Sans" : FontNote);
            return;
        }
        Use(ttf, FamilyName);
    }

    /// <summary>The kit's own font: shipped inside the program (OFL, Assets/fonts).</summary>
    private static void LoadSmooth(string note)
    {
        Pixel = false;
        FontNote = note;
        using var s = AssetLoader.Open(new Uri("avares://ExanimaCreationKit/Assets/fonts/TenorSans-Regular.ttf"));
        using var m = new MemoryStream();
        s.CopyTo(m);
        Use(m.ToArray(), SmoothName);
    }

    private static void Use(byte[] ttf, string name)
    {
        var collection = new GameFontCollection();
        if (!collection.Add(ttf))
            throw new InvalidOperationException("Avalonia не приняла шрифт");
        FontManager.Current.AddFontCollection(collection);
        // "key#name": the family of this collection (a bare name would be looked up among the system fonts)
        var family = new FontFamily($"{FontKey}#{name}");
        if (!FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var found) || found.FamilyName != name)
            throw new InvalidOperationException("шрифт не находится по имени");
        Font = family;
    }

    private static void Keep(byte[] ttf)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FontCacheFile)!);
            File.WriteAllBytes(FontCacheFile, ttf);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("look", $"Шрифт не сохранён в {FontCacheFile}: {e.Message}");
        }
    }

    /// <summary>Checks a folder for the translated font: null when it is good, else why not (for the folder dialog).</summary>
    public static string? TryKeepFont(string folder)
    {
        var font = GameFontSource.FromGameFolder(folder);
        if (font == null)
            return "В папке нет шрифта игры: нужны Exanima.exe или Resource.rpk игры с русификатором.";
        if (!font.HasCyrillic)
            return "В этой папке шрифт игры без русских букв: русификатор туда не поставлен.";
        Keep(font.ToTrueType(FamilyName));
        return null;
    }

    private sealed class GameFontCollection : FontCollectionBase
    {
        public override Uri Key => FontKey;

        public bool Add(byte[] ttf) => TryAddGlyphTypeface(new MemoryStream(ttf), out _);

        // the pixel font has one face: no smeared synthetic bold or slanted italic
        public override bool TryCreateSyntheticGlyphTypeface(GlyphTypeface glyphTypeface, FontStyle style, FontWeight weight,
            FontStretch stretch, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out GlyphTypeface syntheticGlyphTypeface)
        {
            syntheticGlyphTypeface = glyphTypeface;
            return true;
        }
    }

    // ---- pictures of the game's skin ----

    private static void LoadPictures(string? gameDir)
    {
        if (gameDir == null)
            return;
        using var rpk = RpkArchive.Open(Path.Combine(gameDir, "Resource.rpk"));
        if (rpk.Find("guiskin.rfi") is { } skin)
        {
            var tex = RfiTexture.Parse(rpk.Read(skin));
            // the corner curl of the game's window frames (a double bar between two curls)
            Curl = Picture(tex, new PixelRect(4, 74, 66, 66), Line);
            Skin = GameSkin.From(tex, 2);
            SmallSkin = GameSkin.From(tex, 3);
            if (Skin == null)
                Log.Warn("look", $"guiskin.rfi {tex.Width}×{tex.Height} — не та картинка, что ожидалась: рамки окон рисуются линиями");
        }
        if (rpk.Find("maintitle01.rfi") is { } title)
        {
            var tex = RfiTexture.Parse(rpk.Read(title));
            Logo = Picture(tex, Visible(tex), null);
        }
    }

    /// <summary>A part of a game texture as a bitmap; an alpha-only one gets <paramref name="tint"/>.</summary>
    // the part of a picture that shows (the title has wide empty margins)
    private static PixelRect Visible(RfiTexture tex)
    {
        var rgba = RfiTexture.FlipRows(tex.DecodeRgba(), tex.Width, tex.Height);
        int x0 = tex.Width, y0 = tex.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < tex.Height; y++)
        {
            for (int x = 0; x < tex.Width; x++)
            {
                if (rgba[(y * tex.Width + x) * 4 + 3] < 24)
                    continue;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);
            }
        }
        return x1 < 0 ? new PixelRect(0, 0, tex.Width, tex.Height) : new PixelRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    private static Bitmap Picture(RfiTexture tex, PixelRect part, Color? tint)
    {
        var rgba = RfiTexture.FlipRows(tex.DecodeRgba(), tex.Width, tex.Height);
        var bmp = new WriteableBitmap(part.Size, new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        var row = new byte[part.Width * 4];
        for (int y = 0; y < part.Height; y++)
        {
            for (int x = 0; x < part.Width; x++)
            {
                int i = ((part.Y + y) * tex.Width + part.X + x) * 4, o = x * 4;
                if (tint is { } t)
                {
                    row[o] = t.R;
                    row[o + 1] = t.G;
                    row[o + 2] = t.B;
                }
                else
                {
                    row[o] = rgba[i];
                    row[o + 1] = rgba[i + 1];
                    row[o + 2] = rgba[i + 2];
                }
                row[o + 3] = rgba[i + 3];
            }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
        }
        return bmp;
    }

    // ---- theme ----

    private static void SetResources(Application app)
    {
        var res = app.Resources;
        if (Font != null)
            res["ContentControlThemeFontFamily"] = Font;
        res["ControlContentThemeFontSize"] = TextSize;
        res["TabItemHeaderFontSize"] = TextSize;
        res["ToolTipContentThemeFontSize"] = TextSize;
        res["ControlCornerRadius"] = new CornerRadius(0);
        res["OverlayCornerRadius"] = new CornerRadius(0);
        // rows as close as in the game's lists, fields as high as the buttons
        res["ListBoxItemPadding"] = new Thickness(10, 5, 10, 6);
        res["ComboBoxItemThemePadding"] = new Thickness(10, 5, 10, 6);
        res["ComboBoxMinHeight"] = ButtonHeight;
        res["ComboBoxPadding"] = new Thickness(10, 4, 0, 5);
        res["TextControlThemeMinHeight"] = ButtonHeight;
        res["TextControlThemePadding"] = new Thickness(9, 6, 6, 6);
        res["MenuFlyoutItemThemePadding"] = new Thickness(12, 6, 12, 7);
        res["MenuFlyoutPresenterThemePadding"] = new Thickness(4);
        res["MenuBarItemPadding"] = new Thickness(11, 7);
        res["ToolTipBorderThemePadding"] = new Thickness(10, 7, 10, 8);
        // the search of a long list is wider than the theme lets a flyout be
        res["FlyoutThemeMaxWidth"] = 900d;
        res["FlyoutContentThemePadding"] = new Thickness(8);

        void Set(string key, Color c, IBrush? brush = null)
        {
            // keep the type the theme has under that key: a colour stays a colour, a brush a brush
            if (app.TryGetResource(key, ThemeVariant.Dark, out var old) && old is Color)
                res[key] = c;
            else
                res[key] = brush ?? new SolidColorBrush(c);
        }

        Set("SystemAccentColor", Bronze);
        foreach (var k in new[] { "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3" })
            Set(k, Color.Parse("#D89A5A"));
        foreach (var k in new[] { "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            Set(k, BronzeDeep);
        Set("SystemControlBackgroundAltHighBrush", Back);
        Set("SystemControlForegroundBaseHighBrush", Ink);
        Set("SystemControlHighlightListLowBrush", Hover);
        Set("SystemControlHighlightListMediumBrush", Hover);
        foreach (var k in new[] { "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush", "SystemControlHighlightListAccentHighBrush" })
            Set(k, BronzeDeep, ChosenBar());

        Set("TextControlBackground", Field);
        Set("TextControlBackgroundPointerOver", Color.FromArgb(0xD8, 0x0C, 0x0E, 0x12));
        Set("TextControlBackgroundFocused", Field);
        Set("TextControlBorderBrush", LineDim);
        Set("TextControlBorderBrushPointerOver", Line);
        Set("TextControlBorderBrushFocused", ChosenEdge);
        Set("TextControlForeground", Ink);
        Set("TextControlForegroundPointerOver", Ink);
        Set("TextControlForegroundFocused", InkBright);
        Set("TextControlSelectionHighlightColor", Bronze);

        Set("ComboBoxBackground", Field);
        Set("ComboBoxBackgroundPointerOver", Color.FromArgb(0xD8, 0x0C, 0x0E, 0x12));
        Set("ComboBoxBackgroundPressed", BronzeDeep);
        Set("ComboBoxBorderBrush", LineDim);
        Set("ComboBoxBorderBrushPointerOver", Line);
        Set("ComboBoxBorderBrushPressed", ChosenEdge);
        Set("ComboBoxForeground", Ink);
        Set("ComboBoxDropDownGlyphForeground", Ink);
        Set("ComboBoxDropDownBackground", Panel);
        Set("ComboBoxDropDownBorderBrush", Line);
        Set("ComboBoxItemBackgroundPointerOver", Hover);
        Set("ComboBoxItemBackgroundSelected", BronzeDeep, ChosenBar());
        Set("ComboBoxItemBackgroundSelectedPointerOver", BronzeDeep, ChosenBar());
        Set("ComboBoxItemForegroundSelected", InkBright);

        // what opens at a button (icons, dyes, materials): dark, as the menus
        Set("FlyoutPresenterBackground", Panel);
        Set("FlyoutBorderThemeBrush", Line);
        Set("MenuFlyoutPresenterBackground", Panel);
        Set("MenuFlyoutPresenterBorderBrush", Line);
        Set("MenuFlyoutItemBackgroundPointerOver", BronzeDeep, ChosenBar());
        Set("MenuFlyoutItemBackgroundPressed", BronzeDeep, ChosenBar());
        Set("MenuFlyoutItemForeground", Ink);
        Set("MenuFlyoutItemForegroundPointerOver", InkBright);
        // the bar of the top menu: only the word lights up, as the game's own menu does it
        Set("MenuFlyoutItemForegroundPressed", InkBright);
        Set("MenuFlyoutItemKeyboardAcceleratorTextForeground", InkDim);
        Set("MenuFlyoutSubItemChevron", InkDim);

        Set("TabItemHeaderForegroundSelected", Title);
        Set("TabItemHeaderForegroundSelectedPointerOver", Title);
        Set("TabItemHeaderForegroundUnselected", InkDim);
        Set("TabItemHeaderForegroundUnselectedPointerOver", Ink);
        Set("TabItemHeaderSelectedPipeFill", ChosenEdge);

        Set("ToolTipBackground", Panel);
        Set("ToolTipBorderBrush", Line);
        Set("ToolTipForeground", Ink);

        Set("SliderTrackFill", LineDim);
        Set("SliderTrackFillPointerOver", Line);
        Set("SliderTrackValueFill", Bronze);
        Set("SliderTrackValueFillPointerOver", ChosenEdge);
        Set("SliderThumbBackground", Title);
        Set("SliderThumbBackgroundPointerOver", InkBright);

        Set("ScrollBarTrackFill", Field);
        Set("ScrollBarThumbFillPointerOver", Line);
        Set("ScrollBarPanningThumbBackground", LineDim);

        res[typeof(Button)] = ButtonTheme(typeof(Button), false);
        res[typeof(ToggleButton)] = ButtonTheme(typeof(ToggleButton), true);
        res[typeof(TabItem)] = TabTheme();
        res[typeof(Slider)] = SliderTheme();
        res[typeof(CheckBox)] = MarkTheme(typeof(CheckBox));
        res[typeof(RadioButton)] = MarkTheme(typeof(RadioButton));
    }

    private static Styles Styles()
    {
        var s = new Styles();
        var font = new Style(x => x.Is<TopLevel>());
        if (Font != null)
            font.Setters.Add(new Setter(TextElement.FontFamilyProperty, Font));
        font.Setters.Add(new Setter(TextElement.FontSizeProperty, TextSize));
        font.Setters.Add(new Setter(TextElement.ForegroundProperty, new SolidColorBrush(Ink)));
        s.Add(font);
        // rows as close as in the game's lists (the theme keeps these numbers to itself: its resources do not reach them)
        s.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 4, 10, 5)), new Setter(Layoutable.MinHeightProperty, 0.0) },
        });
        s.Add(new Style(x => x.OfType<ComboBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 4, 10, 5)), new Setter(Layoutable.MinHeightProperty, 0.0) },
        });
        // lists and tabs show the window's back through them (the game's windows are see-through)
        foreach (var t in new[] { typeof(ListBox), typeof(TreeView), typeof(TabControl), typeof(ScrollViewer), typeof(ItemsControl) })
            s.Add(new Style(x => x.OfType(t)) { Setters = { new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent) } });
        // the chosen line of a list: the bar of the game's manual window
        s.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, ChosenBar()),
                new Setter(ContentPresenter.BorderBrushProperty, ChosenGlow()),
                new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(0, 1)),
                new Setter(ContentPresenter.ForegroundProperty, new SolidColorBrush(InkBright)),
            },
        });
        s.Add(new Style(x => x.OfType<ListBoxItem>().Class(":pointerover").Not(y => y.Class(":selected")).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, new SolidColorBrush(Hover)) },
        });
        // menus and drop-down lists: a panel of the game — dark, a line round it and a fainter one inside
        foreach (var popup in new Func<Selector?, Selector>[]
                 {
                     x => x.OfType<MenuItem>().Template().OfType<Popup>().Child().OfType<Border>(),
                     x => x.OfType<ComboBox>().Template().OfType<Popup>().Child().OfType<Border>(),
                     x => x.OfType<ContextMenu>().Template().OfType<Border>(),
                     x => x.OfType<MenuFlyoutPresenter>().Template().OfType<Border>(),
                 })
            s.Add(new Style(popup)
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0xF4, 0x08, 0x08, 0x09))),
                    new Setter(Border.BorderBrushProperty, new SolidColorBrush(Line, 0.8)),
                    new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                    new Setter(Border.BoxShadowProperty, new BoxShadows(new BoxShadow { IsInset = true, Spread = 3, Color = Color.Parse("#0A0A0B") },
                        [new BoxShadow { IsInset = true, Spread = 4, Color = Color.FromArgb(0x60, Line.R, Line.G, Line.B) }])),
                },
            });
        // the words of the top menu light up without a bar
        s.Add(new Style(x => x.OfType<Menu>().Child().OfType<MenuItem>().Class(":pointerover")) { Setters = { new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Hot)) } });
        foreach (var state in new[] { ":pointerover", ":open", ":selected", ":pressed" })
            s.Add(new Style(x => x.OfType<Menu>().Child().OfType<MenuItem>().Class(state).Template().Name("PART_LayoutRoot"))
            {
                Setters = { new Setter(Border.BackgroundProperty, Brushes.Transparent) },
            });
        s.Add(new Style(x => x.OfType<Separator>())
        {
            Setters = { new Setter(Separator.BackgroundProperty, new SolidColorBrush(LineDim)) },
        });
        s.Add(new Style(x => x.OfType<GridSplitter>())
        {
            Setters = { new Setter(GridSplitter.BackgroundProperty, new SolidColorBrush(Back)) },
        });
        return s;
    }

    // Button and ToggleButton: the game's button frame (lines with the skin's notched corners); pressed and checked — the bar
    private static ControlTheme ButtonTheme(Type type, bool toggle)
    {
        var line = new SolidColorBrush(Line);
        var theme = new ControlTheme(type)
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0))),
                new Setter(TemplatedControl.BorderBrushProperty, line),
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Ink)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(14, 5)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ContentControl>((b, scope) => new ChamferFrame
                {
                    Name = "PART_Frame",
                    [!ChamferFrame.BackgroundProperty] = b[!TemplatedControl.BackgroundProperty],
                    [!ChamferFrame.BorderBrushProperty] = b[!TemplatedControl.BorderBrushProperty],
                    Child = new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        [!ContentPresenter.ContentProperty] = b[!ContentControl.ContentProperty],
                        [!ContentPresenter.ContentTemplateProperty] = b[!ContentControl.ContentTemplateProperty],
                        [!ContentPresenter.PaddingProperty] = b[!TemplatedControl.PaddingProperty],
                        [!ContentPresenter.HorizontalContentAlignmentProperty] = b[!ContentControl.HorizontalContentAlignmentProperty],
                        [!ContentPresenter.VerticalContentAlignmentProperty] = b[!ContentControl.VerticalContentAlignmentProperty],
                    }.RegisterInNameScope(scope),
                }.RegisterInNameScope(scope))),
            },
        };
        theme.Children.Add(new Style(x => x.Nesting().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(InkBright)),
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Hot)),
            },
        });
        theme.Children.Add(new Style(x => x.Nesting().Class(":pressed"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, ChosenBar()) },
        });
        if (toggle)
        {
            theme.Children.Add(new Style(x => x.Nesting().Class(":checked"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, ChosenBar()),
                    new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(InkBright)),
                    new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkBright)),
                },
            });
            // a word to choose among others (the sections of the library): no frame, the bar of a list when it is the one
            theme.Children.Add(new Style(x => x.Nesting().Class("flat"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BorderBrushProperty, null),
                    new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ContentControl>((b, scope) => new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        BorderThickness = new Thickness(0, 1),
                        [!ContentPresenter.BackgroundProperty] = b[!TemplatedControl.BackgroundProperty],
                        [!ContentPresenter.BorderBrushProperty] = b[!TemplatedControl.BorderBrushProperty],
                        [!ContentPresenter.ContentProperty] = b[!ContentControl.ContentProperty],
                        [!ContentPresenter.PaddingProperty] = b[!TemplatedControl.PaddingProperty],
                        [!ContentPresenter.HorizontalContentAlignmentProperty] = b[!ContentControl.HorizontalContentAlignmentProperty],
                        [!ContentPresenter.VerticalContentAlignmentProperty] = b[!ContentControl.VerticalContentAlignmentProperty],
                    }.RegisterInNameScope(scope))),
                },
            });
            theme.Children.Add(new Style(x => x.Nesting().Class("flat").Class(":pointerover")) { Setters = { new Setter(TemplatedControl.BorderBrushProperty, null) } });
            theme.Children.Add(new Style(x => x.Nesting().Class("flat").Class(":checked"))
            {
                Setters = { new Setter(TemplatedControl.BorderBrushProperty, ChosenGlow()), new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkBright)) },
            });
        }
        theme.Children.Add(new Style(x => x.Nesting().Class(":disabled"))
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkDim)),
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(LineDim)),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            },
        });
        return theme;
    }

    /// <summary>The lowest height at which a button has the frame of the game at 1080 lines whole.</summary>
    public const double ButtonHeight = ChamferFrame.Least;

    // a tab: the game's «SETTINGS | CONTROLS» — a button of its own, the open one bright
    private static ControlTheme TabTheme()
    {
        var theme = new ControlTheme(typeof(TabItem))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0))),
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(LineDim)),
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkDim)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 6)),
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 3, 6)),
                new Setter(Layoutable.MinHeightProperty, ButtonHeight + 2),
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<TabItem>((t, scope) => new ChamferFrame
                {
                    Name = "PART_LayoutRoot",
                    [!ChamferFrame.BackgroundProperty] = t[!TemplatedControl.BackgroundProperty],
                    [!ChamferFrame.BorderBrushProperty] = t[!TemplatedControl.BorderBrushProperty],
                    Child = new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        [!ContentPresenter.ContentProperty] = t[!HeaderedContentControl.HeaderProperty],
                        [!ContentPresenter.ContentTemplateProperty] = t[!HeaderedContentControl.HeaderTemplateProperty],
                        [!ContentPresenter.PaddingProperty] = t[!TemplatedControl.PaddingProperty],
                    }.RegisterInNameScope(scope),
                }.RegisterInNameScope(scope))),
            },
        };
        theme.Children.Add(new Style(x => x.Nesting().Class(":pointerover")) { Setters = { new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Hot)) } });
        theme.Children.Add(new Style(x => x.Nesting().Class(":selected"))
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkBright)),
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(InkBright)),
            },
        });
        return theme;
    }

    // the game's slider: a long hexagon, a diamond in it that turns orange under the pointer
    private static ControlTheme SliderTheme()
    {
        static ControlTheme Empty(Type t) => new(t)
        {
            Setters = { new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate((_, _) => new Border { Background = Brushes.Transparent })) },
        };
        var thumb = new ControlTheme(typeof(Thumb))
        {
            Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(InkBright)),
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Thumb>((t, _) => new Border
                {
                    Background = Brushes.Transparent,
                    Child = new DiamondMark { IsChecked = false, [!DiamondMark.StrokeProperty] = t[!TemplatedControl.BorderBrushProperty] },
                })),
            },
        };
        foreach (var state in new[] { ":pointerover", ":pressed" })
            thumb.Children.Add(new Style(x => x.Nesting().Class(state)) { Setters = { new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(Hot)) } });
        return new ControlTheme(typeof(Slider))
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Slider>((s, scope) =>
                {
                    var track = new Track
                    {
                        Name = "PART_Track",
                        Margin = new Thickness(8, 0),
                        DecreaseButton = new RepeatButton { Name = "PART_DecreaseButton", Focusable = false, Theme = Empty(typeof(RepeatButton)) }.RegisterInNameScope(scope),
                        IncreaseButton = new RepeatButton { Name = "PART_IncreaseButton", Focusable = false, Theme = Empty(typeof(RepeatButton)) }.RegisterInNameScope(scope),
                        Thumb = new Thumb { Theme = thumb, Focusable = false },
                        [!Track.MinimumProperty] = s[!RangeBase.MinimumProperty],
                        [!Track.MaximumProperty] = s[!RangeBase.MaximumProperty],
                        [!!Track.ValueProperty] = s[!!RangeBase.ValueProperty],
                        [!Track.OrientationProperty] = s[!Slider.OrientationProperty],
                    }.RegisterInNameScope(scope);
                    return new Avalonia.Controls.Panel { Height = 24, Children = { new SliderBar(), track } };
                })),
            },
        };
    }

    // CheckBox and RadioButton: the game's diamond, filled inside when on
    private static ControlTheme MarkTheme(Type type)
    {
        var theme = new ControlTheme(type)
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Ink)),
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(Line)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6, 0, 0, 0)),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ToggleButton>((b, scope) =>
                {
                    var grid = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                        [!Avalonia.Controls.Panel.BackgroundProperty] = b[!TemplatedControl.BackgroundProperty],
                    };
                    grid.Children.Add(new DiamondMark
                    {
                        Name = "PART_Mark",
                        VerticalAlignment = VerticalAlignment.Center,
                        [!DiamondMark.IsCheckedProperty] = b[!ToggleButton.IsCheckedProperty],
                        [!DiamondMark.StrokeProperty] = b[!TemplatedControl.BorderBrushProperty],
                        [!DiamondMark.FillProperty] = b[!TemplatedControl.ForegroundProperty],
                    }.RegisterInNameScope(scope));
                    grid.Children.Add(new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        [Grid.ColumnProperty] = 1,
                        [!ContentPresenter.ContentProperty] = b[!ContentControl.ContentProperty],
                        [!ContentPresenter.ContentTemplateProperty] = b[!ContentControl.ContentTemplateProperty],
                        [!ContentPresenter.PaddingProperty] = b[!TemplatedControl.PaddingProperty],
                        [!ContentPresenter.VerticalContentAlignmentProperty] = b[!ContentControl.VerticalContentAlignmentProperty],
                    }.RegisterInNameScope(scope));
                    return grid;
                })),
            },
        };
        theme.Children.Add(new Style(x => x.Nesting().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(Hot)),
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(Hot)),
            },
        });
        theme.Children.Add(new Style(x => x.Nesting().Class(":disabled"))
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, new SolidColorBrush(InkDim)),
                new Setter(TemplatedControl.BorderBrushProperty, new SolidColorBrush(LineDim)),
            },
        });
        return theme;
    }

    /// <summary>A window of the editor is about to be shown (the main window gives it the place it had in the project).</summary>
    public static Action<Window>? Dressing { get; set; }

    /// <summary>
    /// A dialog as one of the game's windows: no system frame, see-through, its content in a <see cref="GameWindow"/>
    /// titled as the dialog; the cross closes it, the title line moves it (pressed twice — the whole screen and back), any side or
    /// corner of the frame sizes it (when it may be sized). Once per window; nothing when the look is off. The main window keeps the system's frame.
    /// </summary>
    public static void Dress(Window window)
    {
        Dressing?.Invoke(window);
        if (!On || window is MainWindow || window.Content is not Control content || content is GameWindow)
            return;
        // the content leaves the window before it goes into the frame (a control has one parent)
        window.Content = null;
        bool sizes = window.CanResize && window.SizeToContent == SizeToContent.Manual;
        var frame = new GameWindow { Title = window.Title, Child = content, Sizes = sizes ? FrameSides.All : FrameSides.None };
        frame.CloseRequested += (_, _) => window.Close();
        frame.TitlePressed += (_, e) => window.BeginMoveDrag(e);
        frame.SizePressed += (_, sides, e) => window.BeginResizeDrag(EdgeOf(sides), e);
        if (sizes)
            frame.TitleDoublePressed += (_, _) => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        window.WindowDecorations = WindowDecorations.None;
        window.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        window.Background = Brushes.Transparent;
        window.Content = frame;
    }

    private static WindowEdge EdgeOf(FrameSides sides) => sides switch
    {
        FrameSides.Left => WindowEdge.West,
        FrameSides.Right => WindowEdge.East,
        FrameSides.Top => WindowEdge.North,
        FrameSides.Bottom => WindowEdge.South,
        FrameSides.Left | FrameSides.Top => WindowEdge.NorthWest,
        FrameSides.Right | FrameSides.Top => WindowEdge.NorthEast,
        FrameSides.Left | FrameSides.Bottom => WindowEdge.SouthWest,
        _ => WindowEdge.SouthEast,
    };

    /// <summary>A panel in the game's frame (or the panel itself when the look is off).</summary>
    public static Control Framed(Control content)
    {
        if (!On)
            return content;
        return new GameFrame { Background = new SolidColorBrush(Panel), Child = content };
    }

    /// <summary>The game's title picture for the tool bar (null without the game or with the look off).</summary>
    public static Control? TitlePicture(double height)
    {
        if (!On || Logo == null)
            return null;
        return new Image
        {
            Source = Logo,
            Height = height,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
    }
}
