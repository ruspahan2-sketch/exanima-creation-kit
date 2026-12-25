using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The level's own lights ("Omni Light" nodes, chunk 0x3D000000) as objects of the level: a mark over the scene in the
/// light's colour, chosen by a click on it or in the list («Свет»), moved like other objects (G, a drag, the gizmo's
/// arrows), copied (Shift+D), removed (Del), added («Правка → Добавить свет»); colour, intensity and range in the
/// properties. Lights the game adds by itself (burning torches) are not these.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A new light hangs this high over the point in the middle of the view (the game's room lights: 2.6–4.3 m).</summary>
    public const float NewLightHeight = 300f;
    /// <summary>A click this near a light's mark (pixels) chooses the light.</summary>
    private const double LightPickPixels = 14;
    private bool _showLights = true;

    /// <summary>Colours to pick with one click: the game's usual warm room light first.</summary>
    private static readonly (string Name, Vector3 Srgb)[] LightPresets =
    [
        ("тёплый (как почти весь свет уровней игры)", LevelLight.DefaultSrgb),
        ("огонь", new Vector3(1f, 0.73f, 0.41f)),
        ("белый", Vector3.One),
        ("холодный", new Vector3(0.9f, 0.94f, 1f)),
        ("красный", new Vector3(1f, 0.15f, 0.1f)),
        ("зелёный", new Vector3(0.3f, 1f, 0.35f)),
        ("синий", new Vector3(0.15f, 0.35f, 1f)),
    ];

    /// <summary>The trigger frames and the light marks anew (the chosen one bright).</summary>
    private void DrawMarks()
    {
        if (_level == null)
        {
            // a free scene has no triggers or lights of a level: only the physics marks
            _world.Lines.Clear();
            DrawGrid();
            DrawPhysics();
            _world.Touch();
            return;
        }
        // the chosen bright: the active one (a trigger only when it has no model of its own) and the rest of a selection of many
        LevelView.DrawTriggers(_world, _level, o => (_selected == null && ReferenceEquals(o, _selectedEntry)) || _group.Contains(o), _showTriggers,
            HiddenByGroup);
        LevelView.DrawLights(_world, _level, o => ReferenceEquals(o, _selectedEntry) || _group.Contains(o), _showLights, HiddenByGroup);
        DrawTies();
        DrawGrid();
        DrawPhysics();
        _world.Touch();
    }

    private void SetLightMarks(bool visible)
    {
        _showLights = visible;
        DrawMarks();
        _view.Redraw();
    }

    /// <summary>The light whose mark is under a point of the view (the nearest within a few pixels); null — none.</summary>
    public RfcNode? LightAt(Point p)
    {
        if (_level == null || !_showLights)
            return null;
        var nodes = _level.File.Nodes.ToList();
        RfcNode? best = null;
        double bestDistance = LightPickPixels;
        foreach (var n in LevelView.LightsOf(_level))
        {
            if (HiddenByGroup(n) || LevelLight.TryRead(n, nodes) is not { } light || _view.ToScreen(light.Position) is not { } s)
                continue;
            double d = Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = n;
            }
        }
        return best;
    }

    /// <summary>A click on a light's mark chooses the light (the models behind it are not picked).</summary>
    private bool PickLight(Point p, KeyModifiers mods)
    {
        if (LightAt(p) is not { } light)
            return false;
        if (mods.HasFlag(KeyModifiers.Shift))
            ToggleSelect(light);
        else
            SelectEntry(light, fromList: false);
        return true;
    }

    /// <summary>
    /// A new light of the level (<see cref="LevelDocument.AddLight"/>: round, warm, as the game's room lights), 3 m over
    /// <paramref name="floor"/> (null: the surface in the middle of the view); chosen. <paramref name="srgb"/>,
    /// <paramref name="intensity"/>, <paramref name="range"/> — a light of the library's other than the usual one.
    /// </summary>
    public RfcNode? AddLight(Vector3? floor = null, Vector3? srgb = null, float intensity = LevelLight.DefaultIntensity, float range = LevelLight.DefaultRange)
    {
        if (_doc is not { } doc)
        {
            _status.Text = NotEditableText(null);
            return null;
        }
        _view.EndTool(false);
        var at = (floor ?? DropPoint()) + new Vector3(0, NewLightHeight, 0);
        var light = doc.AddLight(at, srgb, intensity, range);
        SelectRecord(light);
        _status.Text = $"Добавлен свет «{NameOfRecord(light)}»: сила {intensity:0.#}, дальность {range / 100:0.#} м, на 3 м над " +
                       $"{(floor == null ? "точкой в центре вида" : "полом")}. Цвет, сила и дальность — в свойствах справа; " +
                       "G — двигать, Shift+D — копия, Ctrl+Z — отменить.";
        Log.Info("level", $"{doc.Source}: добавлен свет в ({at.X:0}, {at.Y:0}, {at.Z:0})");
        return light;
    }

    /// <summary>What the list and the edits call a light: «Свет 3» (its number among the level's lights).</summary>
    private string LightName(RfcNode n)
    {
        int k = _level != null ? LevelView.LightsOf(_level).IndexOf(n) : -1;
        return k >= 0 ? $"Свет {k + 1}" : "Свет";
    }

    /// <summary>The light of the view follows its node (place, colour, intensity, range); the marks too.</summary>
    private void SyncLight(RfcNode node)
    {
        if (_doc == null)
            return;
        var nodes = _doc.File.Nodes.ToList();
        var shown = _world.Lights.FirstOrDefault(l => ReferenceEquals(l.Tag, node));
        if (shown != null)
            WorldBuilder.SyncLevelLight(shown, node, nodes);
        else if (_doc.Contains(node))
            _builder?.AddLevelLight(node, nodes);
        if (_rows.TryGetValue(node, out var row))
        {
            row.Text = LightText(node);
            row.Mark = LightMark(node);
            RedrawRow(row);
        }
        DrawMarks();
        _world.Touch();
        _view.Redraw();
    }

    /// <summary>The list's row of a light: its name, intensity and range; before it a square of its colour.</summary>
    private string LightText(RfcNode n)
    {
        var light = LevelLight.TryRead(n, _level?.File.Nodes.ToList());
        return LightName(n) + (light != null ? $" — сила {light.Intensity:0.##}, {light.Range / 100:0.#} м" : "") +
               (light?.Shape != LevelLight.RoundShape ? ", вниз" : "") + (_doc?.Contains(n) == false && _doc != null ? " (не правится)" : "");
    }

    private IBrush LightMark(RfcNode n)
    {
        var c = LevelView.LightMarkColour(n, _level?.File.Nodes.ToList());
        return Brush(c.X, c.Y, c.Z);
    }

    private static SolidColorBrush Brush(float r, float g, float b) =>
        new(Color.FromRgb((byte)Math.Clamp(r * 255 + 0.5f, 0, 255), (byte)Math.Clamp(g * 255 + 0.5f, 0, 255), (byte)Math.Clamp(b * 255 + 0.5f, 0, 255)));

    public static string Hex(Vector3 srgb) =>
        $"#{(int)Math.Clamp(srgb.X * 255 + 0.5f, 0, 255):X2}{(int)Math.Clamp(srgb.Y * 255 + 0.5f, 0, 255):X2}{(int)Math.Clamp(srgb.Z * 255 + 0.5f, 0, 255):X2}";

    /// <summary>A colour typed in: «#FFE6CC», «FFE6CC» or three numbers 0–255; null — not a colour.</summary>
    public static Vector3? ParseColour(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.StartsWith('#'))
            t = t[1..];
        if (t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
        var parts = t.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 && parts.All(p => int.TryParse(p, out int v) && v is >= 0 and <= 255))
            return new Vector3(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2])) / 255f;
        return null;
    }

    /// <summary>What the properties say about a light (also of a level shown only).</summary>
    private void AddLightDetails(RfcNode n)
    {
        var nodes = _level?.File.Nodes.ToList();
        if (LevelLight.TryRead(n, nodes) is not { } light)
            return;
        var (srgb, _, _) = n.Ref == 0 && n.TypeData.Length >= LevelLight.RoundDataSize ? LevelLight.ValuesOf(n) : (Vector3.One, 0f, 0f);
        void Line(string text, IBrush? colour = null) => _properties.Children.Add(Ui.Text(text, 12, colour));
        Line($"{LightName(n)}: источник света уровня (узел «{n.Name.Text}»). Факелы светят сами — это не они.");
        Line($"Цвет {Hex(srgb)}, сила {light.Intensity:0.##}, дальность {light.Range / 100:0.#} м; " +
             (light.Shape == LevelLight.RoundShape ? "светит во все стороны" : "светит вниз, в стороны слабее, вверх — нет") +
             $"; тени — {(light.CastsShadows ? "да" : "нет")}; доля в рассеянном свете {light.GiFactor:0.##}.");
        var p = light.Position;
        Line($"Точка: x {p.X:F0}, y {p.Y:F0}, z {p.Z:F0} (см)", Ui.Dim);
        if (n.Ref != 0)
            Line("Данные этого света общие с другим узлом уровня (ссылка) — он не правится.", Ui.Dim);
    }

    /// <summary>Colour, intensity and range of a light of the open level, each change one edit.</summary>
    private void AddLightControls(RfcNode light)
    {
        var (srgb, intensity, range) = LevelLight.ValuesOf(light);
        _properties.Children.Add(Ui.Text("Свет", 14, Ui.Accent, FontWeight.SemiBold));
        var swatches = new WrapPanel();
        foreach (var (name, colour) in LightPresets)
        {
            var b = new Button
            {
                Width = 26,
                Height = 22,
                Margin = new Thickness(0, 0, 4, 4),
                Background = Brush(colour.X, colour.Y, colour.Z),
                BorderBrush = Vector3.Distance(colour, srgb) < 0.01f ? Brushes.White : Brushes.Transparent,
                BorderThickness = new Thickness(2),
            };
            ToolTip.SetTip(b, name);
            var c = colour;
            b.Click += (_, _) => SetLightValues(light, c, null, null, "Цвет света");
            swatches.Children.Add(b);
        }
        var hex = Field(Hex(srgb), "Цвет: #RRGGBB или три числа 0–255, Enter — взять", text =>
        {
            if (ParseColour(text) is { } c)
                SetLightValues(light, c, null, null, "Цвет света");
            else
                _status.Text = "Цвет пишется как #FFE6CC или «255 230 204».";
        });
        var strength = Field(intensity.ToString("0.##", CultureInfo.InvariantCulture),
            "Сила: обычный свет комнат игры — 1–3, над началом сюжета — 60. Enter — взять", text =>
            {
                if (Number(text) is { } v && v is >= 0 and <= 1000)
                    SetLightValues(light, null, v, null, "Сила света");
                else
                    _status.Text = "Сила света — число от 0 до 1000.";
            });
        var reach = Field((range / 100).ToString("0.##", CultureInfo.InvariantCulture),
            "Дальность в метрах: на ней свет гаснет совсем (в уровнях игры 6–20 м). Enter — взять", text =>
            {
                if (Number(text) is { } v && v is > 0.1f and <= 200)
                    SetLightValues(light, null, null, v * 100, "Дальность света");
                else
                    _status.Text = "Дальность — от 0,1 до 200 м.";
            });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
        void Put(int row, string label, Control c)
        {
            var l = Ui.Text(label, 12);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(l, row);
            Grid.SetRow(c, row);
            Grid.SetColumn(c, 1);
            grid.Children.Add(l);
            grid.Children.Add(c);
        }
        Put(0, "Цвет", swatches);
        Put(1, "", hex);
        Put(2, "Сила", strength);
        Put(3, "Дальность, м", reach);
        _properties.Children.Add(grid);

        static float? Number(string? text) =>
            float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v : null;
    }

    private TextBox Field(string text, string tip, Action<string?> apply)
    {
        var box = new TextBox { Text = text, MinWidth = 100, Margin = new Thickness(8, 1, 0, 1) };
        ToolTip.SetTip(box, tip);
        string shown = text;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                shown = box.Text ?? "";
                apply(box.Text);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = shown;
                _view.Focus();
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (box.Text != shown)
            {
                shown = box.Text ?? "";
                apply(box.Text);
            }
        };
        return box;
    }

    /// <summary>A light takes a colour, intensity or range (null — as it is) as one edit.</summary>
    public void SetLightValues(RfcNode light, Vector3? srgb, float? intensity, float? range, string verb = "Свет")
    {
        if (_doc is not { } doc || !doc.Contains(light))
            return;
        var (c, i, r) = LevelLight.ValuesOf(light);
        try
        {
            doc.SetLight(light, srgb ?? c, intensity ?? i, range ?? r, $"{verb} «{NameOfRecord(light)}»");
            _status.Text = $"{verb}: «{NameOfRecord(light)}». Ctrl+Z — отменить, F5 — посмотреть в игре.";
        }
        catch (ArgumentException ex)
        {
            _status.Text = ex.Message;
        }
    }
}
