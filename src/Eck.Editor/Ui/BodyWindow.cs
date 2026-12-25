using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Eck.Core.Characters;
using Eck.Core.Items;

namespace Eck.Editor.Ui;

/// <summary>Food of the project as the window shows it.</summary>
public sealed record FoodRow(uint Id, string Title, ItemFood Food);

/// <summary>What the window of the body asks of the main one.</summary>
/// <param name="Changed">The rules are to be kept in the project.</param>
/// <param name="Picture">Draws a man of a build: the answer comes later, in the thread of the windows; what it gives back takes the request back.</param>
/// <param name="Foods">What can be eaten in the project.</param>
/// <param name="SetFood">Makes a thing food, other food, or no food (null).</param>
/// <param name="AddFood">Makes an item of the project's own like the template.</param>
/// <param name="OpenFood">Shows a thing in the library.</param>
/// <param name="Things">Every thing that can be made food, for the list with a search.</param>
public sealed record BodyWindowLinks(Action<BodyRules> Changed, Func<BodyBuild, Action<Bitmap?>, Action> Picture, Func<IReadOnlyList<FoodRow>> Foods, Action<uint, ItemFood?> SetFood,
    Action<FoodTemplate> AddFood, Action<uint> OpenFood, Func<IReadOnlyList<(uint Id, string Title)>> Things);

/// <summary>
/// «Тело героя и еда» (0.9.64, the user's points 37, 39, 40): whether the body of the player's character grows in the project's game, with what it begins, how soon it changes;
/// the four bodies between which he goes, as they look and with what each can do; what can be eaten. Every change is in the project at once.
/// </summary>
public sealed class BodyWindow : Window
{
    private readonly BodyRules _rules;
    private readonly BodyWindowLinks _links;
    private readonly StackPanel _foods = new() { Spacing = 3 };
    private readonly List<Action> _asked = [];
    private readonly RadioButton _vanilla, _grows;
    private readonly ComboBox _begins, _pace;

    /// <summary>How long it takes, about: seen by the numbers of the module (an hour of play is some three kilometres and a hundred blows in fights).</summary>
    private static string Long(BodyPace pace) => pace switch
    {
        BodyPace.Slow => "От хилого до сильного — около двадцати часов игры.",
        BodyPace.Quick => "От хилого до сильного — около двух часов игры.",
        _ => "От хилого до сильного — около восьми часов игры.",
    };

    public BodyWindow(BodyRules rules, BodyWindowLinks links)
    {
        _rules = rules;
        _links = links;
        Title = "Тело героя и еда";
        Width = 980;
        Height = 860;
        MinWidth = 820;
        MinHeight = 480;

        _vanilla = new RadioButton { GroupName = "body-of-two", Content = Ui.Text(BodyRules.AsInGame, 14, weight: FontWeight.SemiBold), IsChecked = !rules.Grows, Tag = "body-vanilla" };
        ToolTip.SetTip(_vanilla, "Тело, сумка и силы героя — как в самой игре; еда — обычные вещи");
        _grows = new RadioButton { GroupName = "body-of-two", Content = Ui.Text(BodyRules.Ours, 14, weight: FontWeight.SemiBold), IsChecked = rules.Grows, Tag = "body-ours" };
        ToolTip.SetTip(_grows, "Мускулы — от боёв и движения, жир — от еды и питья, новая сумка. Действует в игре по F5 и в моде (галочка при сборке)");
        var long_ = Ui.Text(Long(rules.Pace), 12, Ui.Dim);
        var form = new Form { Margin = new Thickness(26, 4, 0, 0), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
        _begins = Fields.Choice(["Хилым", "Таким, каким его сделали"], (int)rules.Begins, k => Change(() => rules.Begins = (BodyBeginning)k));
        _begins.Tag = "body-begins";
        _pace = Fields.Choice(["Медленно", "Обычно", "Быстро"], (int)rules.Pace, k => Change(() => rules.Pace = (BodyPace)k));
        _pace.Tag = "body-pace";
        form.Row("Герой начинает", _begins, "Хилым — каким бы ни сделали его тело в «Персонаж (вы)» или в окне игры. Таким, каким его сделали, — с полнотой и мускулами оттуда");
        form.Row("Тело меняется", _pace, "Каждый удар, приём и каждый пройденный метр прибавляют мускулов — первые приходят быстрее последних — и понемногу сжигают жир");
        form.Children.Add(long_);
        Grid.SetRow(long_, form.RowDefinitions.Count);
        Grid.SetColumn(long_, 1);
        form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Change(Action set)
        {
            set();
            form.IsEnabled = rules.Grows;
            long_.Text = Long(rules.Pace);
            links.Changed(rules);
        }
        form.IsEnabled = rules.Grows;
        _grows.IsCheckedChanged += (_, _) => Change(() => rules.Grows = _grows.IsChecked == true);

        var page = new StackPanel { Spacing = 8, Margin = new Thickness(14, 10, 14, 14) };
        page.Children.Add(Ui.Row(_vanilla, _grows));
        page.Children.Add(form);
        page.Children.Add(Ui.Text("В игре это видно в новой сумке (I): герой, под ним квадрат «Телосложение» со звёздочкой, справа — вещи. По F5 звёздочку можно двигать мышью: сразу увидеть себя любым.", 12, Ui.Dim));
        page.Children.Add(Ui.Title("Четыре тела"));
        page.Children.Add(Ui.Text("Герой всегда где-то между ними: чем ближе к одному, тем больше может то, что может оно. Числа — во сколько раз больше, чем у обычного человека игры.", 12, Ui.Dim));
        page.Children.Add(Bodies());
        page.Children.Add(Ui.Title("Еда и питьё"));
        page.Children.Add(Ui.Text("Съесть вещь из сумки: двойной щелчок или перетащить на себя. Любая вещь игры и проекта может стать едой, и своя модель тоже: «Предметы → ＋ Свой предмет из этого», затем «Модель».", 12, Ui.Dim));
        page.Children.Add(_foods);
        page.Children.Add(Adding());
        Content = new ScrollViewer { Content = page };
        RefreshFoods();
        Closed += (_, _) => _asked.ForEach(a => a());
    }

    private Control Bodies()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*"), Margin = new Thickness(0, 2, 0, 6) };
        void Put(Control c, int row, int column)
        {
            while (grid.RowDefinitions.Count <= row)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            grid.Children.Add(c);
        }
        (string Label, Func<BodyPowers, string> Value, string Tip)[] rows =
        [
            ("Здоровье", p => Times(p.Health), "Сколько ран выдержит"),
            ("Шаг и бег", p => Times(p.Speed), "Скорость ходьбы, бега и рывка"),
            ("Быстрота ударов", p => Times(p.Tempo), "Как быстро идут замахи"),
            ("Сила", p => Times(p.Strength), "Сила рук и ног: удар, стойка"),
            ("Равновесие", p => p.Balance.ToString("+0.##;−0.##;0"), "Больше — труднее сбить с ног; у обычного человека 0"),
            ("Тяжесть доспехов", p => Times(p.Burden), "Как сильно их вес мешает двигаться («Нагрузка» в сумке): меньше — легче"),
            ("Унесёт всего", p => p.Carries.ToString(), "Вес надетого и сумки вместе: меч 20–40, щит 30, нагрудник 40. Обычный человек игры — 400"),
            ("Самая тяжёлая вещь", p => p.OneThing.ToString(), "Тяжелее этого вещь в сумку не ляжет. Обычный человек игры — 50"),
            ("Поднимет", p => $"{p.Lifts} кг", "Самая тяжёлая вещь уровня, которую он возьмёт мышью: табурет 5 кг, скамья 20, сундук 50. Обычный человек игры — 12 кг"),
        ];
        for (int c = 0; c < BodyTypes.All.Count; c++)
        {
            var type = BodyTypes.All[c];
            var image = new Image { Width = 150, Height = 150, Stretch = Stretch.Uniform, Tag = "body-picture:" + type.Kind };
            _asked.Add(_links.Picture(BodyBuild.Plain with { Fat = type.Fat, Soft = type.Soft }, b => image.Source = b));
            var card = new Border { Background = Ui.TileBack, Child = image, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 4, 2) };
            ToolTip.SetTip(card, type.Hint);
            Put(card, 0, c + 1);
            var name = Ui.Text(type.Title, 15, Ui.Accent, FontWeight.SemiBold);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            Put(name, 1, c + 1);
            var hint = Ui.Text(type.Hint, 12, Ui.Dim);
            hint.TextAlignment = TextAlignment.Center;
            hint.Margin = new Thickness(6, 0, 6, 6);
            Put(hint, 2, c + 1);
        }
        for (int r = 0; r < rows.Length; r++)
        {
            var label = Ui.Text(rows[r].Label, 13);
            label.Margin = new Thickness(0, 2, 12, 2);
            ToolTip.SetTip(label, rows[r].Tip);
            Put(label, r + 3, 0);
            for (int c = 0; c < BodyTypes.All.Count; c++)
            {
                var value = Ui.Text(rows[r].Value(BodyTypes.All[c].Powers), 13);
                value.HorizontalAlignment = HorizontalAlignment.Center;
                value.Margin = new Thickness(0, 2);
                ToolTip.SetTip(value, rows[r].Tip);
                Put(value, r + 3, c + 1);
            }
        }
        return grid;
    }

    private static string Times(float v) => "×" + v.ToString("0.##");

    // ---------------------------------------------------------------- food

    /// <summary>The list of food again: a thing has become food, or is it no more.</summary>
    public void RefreshFoods()
    {
        _foods.Children.Clear();
        var foods = _links.Foods();
        if (foods.Count == 0)
            _foods.Children.Add(Ui.Text("Пока ничего: в самой игре есть кружки, миски и мешки припасов, но съесть их нельзя.", 13));
        foreach (var f in foods)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,130,Auto,Auto,Auto,Auto"), Tag = f.Id };
            var name = Ui.Text(f.Title, 13);
            name.VerticalAlignment = VerticalAlignment.Center;
            var kind = Fields.Choice(["Еда", "Питьё"], f.Food.Drink ? 1 : 0, k => _links.SetFood(f.Id, new ItemFood { Fat = f.Food.Fat, Drink = k == 1 }));
            kind.Tag = "food-kind";
            var fat = Fields.Number(f.Food.Fat, 0, ItemFood.MostFat, 1, v => _links.SetFood(f.Id, new ItemFood { Fat = v, Drink = f.Food.Drink }));
            fat.Width = 110;
            fat.Tag = "food-fat";
            ToolTip.SetTip(fat, "Сколько жира даёт: % всего пути от худого до толстого. Кружка пива — 6");
            var words = Ui.Text("жира, %", 12, Ui.Dim);
            words.VerticalAlignment = VerticalAlignment.Center;
            words.Margin = new Thickness(10, 0, 6, 0);
            var open = Ui.Button("Открыть", () => _links.OpenFood(f.Id), "Показать в библиотеке: название, описание, модель; положить в уровень");
            var away = Ui.Button("✕", () => _links.SetFood(f.Id, null), "Больше не еда (сама вещь остаётся)");
            open.Margin = new Thickness(8, 0, 4, 0);
            Control[] cells = [name, kind, words, fat, open, away];
            for (int i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                row.Children.Add(cells[i]);
            }
            _foods.Children.Add(row);
        }
    }

    private Control Adding()
    {
        var ready = Ui.Button("＋ Готовое ▾", () => { }, "Свой предмет проекта из вещи игры: с названием, описанием и сытностью. Всё потом меняется");
        var menu = new MenuFlyout();
        foreach (var t in FoodTemplate.All)
            menu.Items.Add(Ui.Item($"{t.Title} — жира {t.Fat:0.#} %", () => _links.AddFood(t)));
        ready.Flyout = menu;
        ready.Tag = "food-ready";
        var things = _links.Things();
        var any = new ComboBox { PlaceholderText = "＋ любую вещь…", Width = 320, MaxDropDownHeight = 420, ItemsSource = things.Select(t => t.Title).ToList(), Tag = "food-any" };
        ToolTip.SetTip(any, "Сделать едой любую вещь игры или проекта: она станет ею везде");
        any.SelectionChanged += (_, _) =>
        {
            if (any.SelectedIndex < 0)
                return;
            uint id = things[any.SelectedIndex].Id;
            any.SelectedIndex = -1;
            _links.SetFood(id, new ItemFood());
        };
        var row = Ui.Row(ready, any);
        row.Spacing = 8;
        return row;
    }
}
