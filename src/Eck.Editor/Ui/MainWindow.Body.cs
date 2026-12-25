using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Внешность» of a chosen creature (spec §6.1, 0.9.45): sex, height, fat, muscles, age, skin colour and rot, hair and
/// beard — the numbers of its record the game builds the body from (<see cref="BodyBuild"/>, <see cref="SkinTone"/>,
/// <see cref="HairLook"/>). Only for the races drawn as a skin (humans; ancients without sexes, rot and hair). The view
/// shows the body at once.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The height of the skin file's body (heel to crown), cm.</summary>
    public const float PlainHeightCm = 179.5f;

    public static float HeightCm(float height) => PlainHeightCm - height * BodyBuild.HeightCm;

    private void AddBodyControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, byte[] record)
    {
        if (_game is not { } game || CharacterLook.Read(record) is not { } look || BodyBuild.Read(record) is not { } build ||
            RaceTable.Load(game).GetValueOrDefault(look.RaceId) is not { } race)
            return;
        var skin = race.BodyPath with { Entry = race.BodyPath.Entry.Replace("base.rfc", "morph.rfc", StringComparison.OrdinalIgnoreCase) };
        if (game.FindEntry(skin) == null)
            return;
        var title = Ui.Text("Внешность", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 6, 0, 2);
        _properties.Children.Add(title);

        void Change(Func<BodyBuild, BodyBuild> edit, string text)
        {
            var now = doc.CharacterOf(creature)!;
            doc.SetCharacter(creature, edit(BodyBuild.Read(now)!.Value).Write(now), $"{text} «{marker.Title}»");
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 4) };
        void Row(string label, Control field, string tip)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(field, tip);
            ToolTip.SetTip(text, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }
        NumericUpDown Number(float value, float min, float max, float step, string tag, Action<float> set)
        {
            var box = new NumericUpDown
            {
                Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, Value = Math.Round((decimal)value), FormatString = "0", Tag = tag,
                Margin = new Thickness(8, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            box.ValueChanged += (_, _) =>
            {
                if (box.Value is { } v)
                    Later(() => set((float)v));
            };
            return box;
        }

        if (race.HasSexes)
        {
            var sex = Choice(["Мужчина", "Женщина"], build.Female ? 1 : 0, k => Change(b => b with { Female = k == 1 }, k == 1 ? "Женщина" : "Мужчина"));
            sex.Tag = "body-sex";
            Row("Пол", sex, "Тело, кожа и голос: игра берёт женские (бит 0 поля записи +0x54)");
        }
        Row("Рост, см", Number(HeightCm(build.Height), HeightCm(1), HeightCm(-1), 1, "body-height", v => Change(b => b with { Height = (PlainHeightCm - v) / BodyBuild.HeightCm }, $"Рост {v:0} см")),
            $"От {HeightCm(1):0} до {HeightCm(-1):0} см (в игре так же: число записи −1…1). Высокий немного сильнее и тяжелее, низкий — слабее (до 5 %)");
        // one of the four at once (0.9.64), then each number by itself
        if (race.IsHuman)
        {
            var types = BodyTypes.All;
            var type = Choice(["— своё —", .. types.Select(t => t.Title)], BodyTypes.Exactly(build) is { } exact ? (int)exact.Kind + 1 : 0, k =>
            {
                if (k > 0)
                    SetBodyType(marker, creature, doc, types[k - 1]);
            });
            type.Tag = "body-type";
            Row("Телосложение", type, string.Join("\n", types.Select(t => $"{t.Title}: {t.Hint.ToLower(System.Globalization.CultureInfo.CurrentCulture)}")) +
                (doc.IsHero(creature) ? "" : "\n\nСуществу даёт и вид, и числа: здоровье, скорость, быстроту ударов, силу, равновесие («Особые числа»)"));
        }
        Row("Полнота, %", Number(build.Fat * 100, 0, 100, 10, "body-fat", v => Change(b => b with { Fat = v / 100 }, $"Полнота {v:0} %")),
            "0 — худой, 50 — средний, 100 — толстый");
        Row("Мускулы, %", Number((1 - build.Soft) * 100, 0, 100, 10, "body-muscle", v => Change(b => b with { Soft = 1 - v / 100 }, $"Мускулы {v:0} %")),
            "0 — без мускулов, 100 — сильное тело. Только вид: числа даёт «Телосложение» или «Особые числа», герою — развитие тела");
        Row("Возраст, %", Number(build.Age * 100, 0, 100, 10, "body-age", v => Change(b => b with { Age = v / 100 }, $"Возраст {v:0} %")),
            "Дряблый живот и тонкие руки: 0 — молодой, 100 — старый");
        if (race.CanDecompose)
            Row("Разложение, %", Number(build.Decay * 100, 0, 100, 10, "body-decay", v => Change(b => b with { Decay = v / 100 }, $"Разложение {v:0} %")),
                "0 — живая кожа, 100 — труп. Влияет и на бой: гниющий слабее бьётся, медленнее разгоняется и говорит голосом нежити");
        _properties.Children.Add(grid);
        if (doc.IsHero(creature) && race.IsHuman)
            AddHeroBodyRules();

        // the skin's colours as the game mixes them: a row — a tint, a column — how light
        if (race.IsHuman)
        {
            _properties.Children.Add(Ui.Text("Цвет кожи", 12));
            var palette = new StackPanel { Spacing = 2, Margin = new Thickness(8, 2, 0, 6), Tag = "skin-palette" };
            const int columns = 7, rows = 3;
            float tone = look.Tone / 65535f, shade = look.Shade / 65535f;
            for (int y = 0; y < rows; y++)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                for (int x = 0; x < columns; x++)
                {
                    float s = x / (columns - 1f), t = y / (rows - 1f);
                    var c = SkinTone.Colour(t, s);
                    bool chosen = MathF.Abs(s - shade) <= 0.5f / (columns - 1) && MathF.Abs(t - tone) <= 0.5f / (rows - 1);
                    var swatch = new Border
                    {
                        Width = 30, Height = 20, Background = new SolidColorBrush(SkinSwatch(game, build.Female, c)), BorderThickness = new Thickness(chosen ? 2 : 1),
                        BorderBrush = chosen ? Ui.Accent : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)),
                        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand), Tag = (t, s),
                    };
                    swatch.PointerPressed += (_, _) => Later(() => SetSkinTone(marker, creature, doc, t, s));
                    line.Children.Add(swatch);
                }
                palette.Children.Add(line);
            }
            ToolTip.SetTip(palette, "Щёлкните цвет: два числа записи, из которых игра смешивает кожу");
            _properties.Children.Add(palette);
        }
        if (race.HasHair)
            AddHairControls(marker, creature, doc, look, race, game);
        var random = Ui.Button("Случайная внешность", () => Later(() => RandomBody(marker, creature, doc)),
                               "Рост, полнота, мускулы, возраст, цвет кожи, причёска и борода наугад — как разные люди в уровнях игры. Ctrl+Z вернёт");
        random.HorizontalAlignment = HorizontalAlignment.Left;
        random.Margin = new Thickness(0, 0, 0, 4);
        _properties.Children.Add(random);
        if (creature.HasPose)
            _properties.Children.Add(Ui.Text("Тело лежит: его кости записаны для прежнего роста, после правки суставы в игре подтянет физика.", 12, Ui.Dim));
    }

    /// <summary>What the styles of CharExt.rpk look like, by their order there (1…12; named by the kit from its pictures).</summary>
    public static readonly string[] HairNames =
    [
        "До плеч", "Длинные распущенные", "Низкий хвост", "Высокий хвост", "До плеч, верх собран", "До шеи, с чёлкой",
        "Под горшок", "Короткие, рваная чёлка", "Короткие, косой пробор", "Короткие, шапкой", "Короткие, назад", "Короткие, набок",
    ];

    /// <summary>What the beards bearda01…06 look like.</summary>
    public static readonly string[] BeardNames = ["Полная борода", "Борода по скулам", "Круглая борода", "Эспаньолка с усами", "Бакенбарды с усами", "Усы"];

    private void AddHairControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, CharacterLook look, RaceInfo race,
        Eck.Core.Assets.GameData game)
    {
        var hair = look.Hair;
        var styles = HairLook.Styles(game);
        void Change(Func<HairLook, HairLook> edit, string text)
        {
            var now = doc.CharacterOf(creature)!;
            doc.SetCharacter(creature, edit(HairLook.Read(now)!).Write(now), $"{text} «{marker.Title}»");
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 4) };
        void Row(string label, Control field, string tag, string tip)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            field.Tag = tag;
            ToolTip.SetTip(field, tip);
            ToolTip.SetTip(text, tip);
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(text);
            grid.Children.Add(field);
        }
        string Style(int k) => k <= HairNames.Length ? HairNames[k - 1] : styles[k - 1];
        Row("Причёска", Choice(["Нет", .. styles.Select((_, i) => Style(i + 1))], Math.Clamp(hair.Style, 0, styles.Count),
                k => Change(h => h with { Style = k }, k == 0 ? "Без волос" : $"Причёска «{Style(k)}»")), "body-hair",
            "Причёски игры (CharExt.rpk). Под шлемом игра сама берёт вариант покороче");
        if (hair.Style > 0)
            Row("Волосы", Choice(["Прямые", "Вьющиеся"], hair.Curly ? 1 : 0, k => Change(h => h with { Curly = k == 1 }, k == 1 ? "Вьющиеся волосы" : "Прямые волосы")),
                "body-curly", "Рисунок прядей");
        if (race.HasBeard && !look.Female)
            Row("Борода", Choice(["Нет", .. BeardNames], Math.Clamp(hair.Beard, 0, HairLook.Beards), k => Change(h => h with { Beard = k }, k == 0 ? "Без бороды" : BeardNames[k - 1])),
                "body-beard", "Нарисована на коже, как в игре; цвет — от волос");
        bool coloured = hair.Style > 0 || (hair.Beard > 0 && !look.Female);
        if (coloured)
        {
            var grey = new NumericUpDown
            {
                Minimum = 0, Maximum = 100, Increment = 10, Value = (decimal)Math.Round(hair.Grey / 2.55), FormatString = "0",
                Margin = new Thickness(8, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            grey.ValueChanged += (_, _) =>
            {
                if (grey.Value is { } v)
                    Later(() => Change(h => h with { Grey = (byte)Math.Round((double)v * 2.55) }, $"Седина {v:0} %"));
            };
            Row("Седина, %", grey, "body-grey", "0 — без седины, 100 — седые");
        }
        _properties.Children.Add(grid);
        if (!coloured)
            return;
        _properties.Children.Add(Ui.Text("Цвет волос", 12));
        // the hair's colours as the game mixes them: a row — a shade, a column — how light
        var palette = new StackPanel { Spacing = 2, Margin = new Thickness(8, 2, 0, 6), Tag = "hair-palette" };
        const int columns = 7;
        byte[] hues = [0, 85, 170];
        foreach (byte hue in hues)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            for (int x = 0; x < columns; x++)
            {
                byte light = (byte)MathF.Round(255f * x / (columns - 1));
                var c = Vector3.Clamp((hair with { Hue = hue, Light = light }).Colours().Diffuse, Vector3.Zero, Vector3.One) * 255;
                // the hue goes round: 255 is the first shade again
                int away = Math.Min(Math.Abs(hair.Hue - hue), Math.Abs(hair.Hue - hue - 255));
                bool chosen = away <= 42 && Math.Abs(hair.Light - light) <= 21;
                var swatch = new Border
                {
                    Width = 30, Height = 20, Background = new SolidColorBrush(Color.FromRgb((byte)c.X, (byte)c.Y, (byte)c.Z)), BorderThickness = new Thickness(chosen ? 2 : 1),
                    BorderBrush = chosen ? Ui.Accent : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)),
                    Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand), Tag = (hue, light),
                };
                swatch.PointerPressed += (_, _) => Later(() => Change(h => h with { Hue = hue, Light = light }, "Цвет волос"));
                line.Children.Add(swatch);
            }
            palette.Children.Add(line);
        }
        ToolTip.SetTip(palette, "Щёлкните цвет: каштановые, русые и рыжие, слева тёмные, справа светлые");
        _properties.Children.Add(palette);
    }

    private readonly Dictionary<bool, Vector3> _skinMiddle = new();

    /// <summary>
    /// What a skin colour looks like: the game multiplies the skin's texture by it, so its middle colour by it — brighter
    /// than that product, as the body is seen under a light.
    /// </summary>
    private Color SkinSwatch(Eck.Core.Assets.GameData game, bool female, Vector3 colour)
    {
        if (!_skinMiddle.TryGetValue(female, out var middle))
        {
            try
            {
                var picture = SkinSources.Load(game, female, 16, rot: false).Diffuse;
                for (int i = 0; i < picture.Width * picture.Height; i++)
                    middle += new Vector3(picture.Rgba[4 * i], picture.Rgba[4 * i + 1], picture.Rgba[4 * i + 2]);
                middle /= picture.Width * picture.Height * 255f;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or Eck.Core.IO.EckFormatException)
            {
                middle = new Vector3(0.7f, 0.6f, 0.52f);
            }
            _skinMiddle[female] = middle;
        }
        var c = Vector3.Clamp(colour * middle * 1.7f, Vector3.Zero, Vector3.One) * 255;
        return Color.FromRgb((byte)c.X, (byte)c.Y, (byte)c.Z);
    }

    private static void SetSkinTone(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, float tone, float shade) =>
        doc.SetCharacter(creature, CharacterLook.WithTone(doc.CharacterOf(creature)!, tone, shade), $"Цвет кожи «{marker.Title}»");

    /// <summary>A body and a skin colour at random, as the people of the game's levels differ (one edit).</summary>
    public void RandomBody(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, int? seed = null)
    {
        var r = seed is { } s ? new Random(s) : new Random();
        var record = doc.CharacterOf(creature)!;
        float Around(float middle, float spread, float min) => Math.Clamp(middle + (float)(r.NextDouble() + r.NextDouble() - 1) * spread, min, 1);
        var build = BodyBuild.Read(record)!.Value with
        {
            Fat = Around(0.55f, 0.55f, 0), Soft = Around(0.4f, 0.6f, 0), Height = Around(0, 1, -1), Age = (float)r.NextDouble(),
        };
        var changed = CharacterLook.WithTone(build.Write(record), (float)r.NextDouble(), (float)r.NextDouble());
        // hair as the levels' people have it: a few men bald, a beard on some, grey with the years
        var race = _game is { } game ? RaceTable.Load(game).GetValueOrDefault(CharacterLook.Read(record)!.RaceId) : null;
        if (race?.HasHair == true)
        {
            int styles = HairLook.Styles(_game!).Count;
            bool bald = !build.Female && r.NextDouble() < 0.2, bearded = !build.Female && race.HasBeard && r.NextDouble() < 0.45;
            changed = new HairLook(bald ? 0 : 1 + r.Next(styles), r.Next(2) == 1, (byte)r.Next(256), (byte)r.Next(256),
                (byte)(build.Age > 0.5f ? (build.Age - 0.5f) * 2 * 255 * r.NextDouble() : 0), bearded ? 1 + r.Next(HairLook.Beards) : 0).Write(changed);
        }
        doc.SetCharacter(creature, changed, $"Случайная внешность «{marker.Title}»");
    }
}
