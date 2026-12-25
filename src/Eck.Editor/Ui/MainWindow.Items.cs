using System.Buffers.Binary;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The «Предметы» tab (0.9.0): the game's items (objdb.rdb) with a search; the chosen item's numbers — value, weapon
/// and apparel stats — changed into the project (items/items.json, saved at once); F5 gives the test copy a changed
/// objdb.rdb. A change is to the game's item: every such item in every level, chest and hand.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A row of the items list.</summary>
    public sealed record ItemRow(ItemEntry Entry, bool Changed, string? Own = null)
    {
        public override string ToString() =>
            $"{(Entry.Id >= ItemEdits.FirstOwn ? "★ " : Changed ? "● " : "")}{Own ?? Entry.Title}  ·  {Entry.Kind}  ·  G{Entry.Id}" +
            (Entry.Template != null && !string.Equals(Entry.Template, Entry.Title, StringComparison.OrdinalIgnoreCase) ? $"  «{Entry.Template}»" : "");
    }

    private readonly StackPanel _itemPanel = new() { Spacing = 6 };
    private Control? _itemPanelHost;
    private List<ItemEntry>? _itemEntries;
    private LevelObjects.Globals? _itemGlobals;
    private ItemEdits? _itemEdits;
    private EckProject? _itemEditsOf;
    private uint _itemShown;
    private bool _itemsLoading;

    public IReadOnlyList<ItemEntry>? ItemEntries => _itemEntries;
    public uint ShownItem => _itemShown;
    public StackPanel ItemPanel => _itemPanel;

    private Control ItemPanelHost()
    {
        var host = new DockPanel { Background = Ui.PanelBack };
        _stage = new ModelStage(_library) { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(_stage, Dock.Top);
        host.Children.Add(_stage);
        host.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(8, 0, 8, 8), Child = _itemPanel } });
        _itemPanel.Children.Add(Ui.Text("Выберите плитку слева: здесь она покрутится в материалах игры.", 12, Ui.Dim));
        return host;
    }

    /// <summary>Opens the library at a section (null — as it was left).</summary>
    public void ShowLibrary(string? section = null)
    {
        _leftTabs.SelectedItem = _itemsTab;
        _rightShows = RightSide.Library;
        UpdateRightPanel();
        if (section != null)
            _palette.Open(section);
    }

    /// <summary>Opens the library at the game's items; with an id — that item chosen.</summary>
    public void ShowItems(uint? id = null)
    {
        ShowLibrary(ItemsSection);
        if (id is { } wanted)
        {
            if (_itemEntries == null)
                _pendingItem = wanted;
            else if (_itemEntries.Any(e => e.Id == wanted))
                ShowItem(wanted);
        }
    }

    private uint? _pendingItem;

    /// <summary>Reads the game's items once (in the background) when the tab is first shown.</summary>
    private async void EnsureItems()
    {
        if (_itemEntries != null || _itemsLoading || _game is not { } game)
        {
            return;
        }
        _itemsLoading = true;
        try
        {
            var (globals, list) = await Task.Run(() =>
            {
                var g = _globals ?? LevelObjects.Globals.Load(game);
                return (g, ItemCatalog.List(g));
            });
            _itemGlobals = globals;
            _itemEntries = list;
            Log.Info("items", $"Предметы игры: {list.Count} (оружие {list.Count(e => e.Kind == "оружие")}, одежда {list.Count(e => e.Kind == "одежда")})");
            RefreshPalette(items: true);
            if (_pendingItem is { } id)
            {
                _pendingItem = null;
                ShowItem(id);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            _status.Text = "Предметы не прочитаны: " + ex.Message;
            Log.Error("items", "Предметы не прочитаны", ex);
        }
        finally
        {
            _itemsLoading = false;
        }
    }

    /// <summary>The project's item changes (read again when the project changed).</summary>
    private ItemEdits? CurrentItemEdits()
    {
        if (_project is not { } project)
            return null;
        if (_itemEdits == null || !ReferenceEquals(_itemEditsOf, project))
        {
            try
            {
                _itemEdits = ItemEdits.Load(project);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                Log.Error("items", $"Правки предметов проекта не прочитаны ({ItemEdits.RelativePath})", ex);
                _itemEdits = new ItemEdits();
            }
            _itemEditsOf = project;
        }
        return _itemEdits;
    }

    /// <summary>The chosen item's numbers in the right panel.</summary>
    private void ShowItem(uint id)
    {
        _itemShown = id;
        _itemPanel.Children.Clear();
        if (_itemGlobals is not { } globals || globals.Database.Record(id) is not { } record)
            return;
        var db = globals.Database;
        var edits = CurrentItemEdits();
        string title = ItemCatalog.Title(globals, id);
        _itemPanel.Children.Add(Ui.Text(edits?.TitleOf(id) ?? title, 16, Ui.Accent, FontWeight.SemiBold));
        _itemPanel.Children.Add(Ui.Text($"G{id} · {ItemStats.KindOf(record)} · шаблон «{db.Name(id)}» · модель {db.Model(id) ?? "—"}", 12, Ui.Dim));
        var own = edits?.OwnOf(id);
        if (_game is { } shown)
            _stage?.Show(library => StageScene.Item(library, shown, db, id), "Модели нет");
        var put = Ui.Button("＋ Положить в уровень", () => AddItemToLevel(id),
            "Положить этот предмет в открытый уровень — на пол в середине вида; дальше G — двигать, R — повернуть");
        put.HorizontalAlignment = HorizontalAlignment.Left;
        put.IsEnabled = _doc != null;
        put.Margin = new Thickness(0, 0, 6, 4);
        var make = Ui.Button("＋ Свой предмет из этого", () => Later(() => AddOwnItem(id)),
            "Новый предмет — копия этого под своим именем: описание, числа, вид, тип и модель меняются только у него, предмет игры остаётся прежним");
        make.Tag = "own-item-new";
        make.Margin = new Thickness(0, 0, 6, 4);
        var buttons = new WrapPanel();
        buttons.Children.Add(put);
        buttons.Children.Add(make);
        var blender = BlenderButton(() => StageToBlender(edits?.TitleOf(id) ?? title));
        blender.Margin = new Thickness(0, 0, 6, 4);
        buttons.Children.Add(blender);
        if (ItemBodyPath(id, globals) is { } lying)
        {
            var physics = Ui.Button("Физика…", () => ShowPhysics(lying), "Как вещь лежит и падает: масса, центр масс, материал её модели («Физика предметов»)");
            physics.Tag = "item-physics";
            physics.Margin = new Thickness(0, 0, 6, 4);
            buttons.Children.Add(physics);
        }
        if (own != null)
        {
            var remove = Ui.Button("Удалить свой предмет", () => Later(() => RemoveOwnItem(id)), "Когда в уровнях проекта его больше нет");
            remove.Tag = "own-item-remove";
            remove.Margin = new Thickness(0, 0, 0, 4);
            buttons.Children.Add(remove);
        }
        _itemPanel.Children.Add(buttons);
        if (_doc == null)
            _itemPanel.Children.Add(Ui.Text("Положить можно в стартовую комнату или уровень игры (Файл → Открыть уровень игры); этот вид не правится.", 11, Ui.Dim));
        if (own?.Look == null && FactoryRecipe.EntryOf(db.Model(id)) != null)
            _itemPanel.Children.Add(Ui.Text("Игра собирает это оружие из деталей, выбирая каждую наугад; в уровне редактор покажет один из вариантов.", 11, Ui.Dim));
        if (edits == null)
        {
            _itemPanel.Children.Add(Ui.Text("Проекта нет — правку некуда сохранить (Файл → Проект).", 12, Ui.Bad));
            return;
        }
        _itemPanel.Children.Add(Ui.Text(own != null
            ? $"Ваш предмет, сделан из «{ItemCatalog.Title(globals, own.From)}» (G{own.From}). Он есть в списках рядом с предметами игры: кладите его в уровень, в сундук, в руки существу. В игру идёт по F5 и в мод."
            : "Правка меняет этот предмет во всей игре: в каждом уровне, сундуке и в руках существ. " +
              "Сохраняется в проект сразу (items/items.json), в игру идёт по F5; файлы игры не меняются.", 12, Ui.Dim));
        if (ItemStats.KindOf(record) == "предмет" || edits.FoodOf(id) != null)
            AddFoodControls(id, edits);
        // an own item's texts are its own; what the source has is what ↺ gives back
        string source = own != null ? ItemCatalog.Title(globals, own.From) : title;
        AddItemTexts(id, source, ItemCatalog.Description(globals, own?.From ?? id), edits);
        if (own != null)
            AddOwnItemControls(id, own, edits, globals, title);
        string? group = null;
        foreach (var stat in ItemStats.Of(record).Where(s => !s.IsBodyPart))
        {
            if (stat.Group != group)
            {
                group = stat.Group;
                _itemPanel.Children.Add(Ui.Text(group, 14, Ui.Accent, FontWeight.SemiBold));
            }
            _itemPanel.Children.Add(StatRow(id, title, stat, ItemStats.ReadShown(record, stat)!.Value, edits));
            if (stat.Key == "weight" && ItemStats.IsFactoryMade(record))
                _itemPanel.Children.Add(Ui.Text("Оружие собирается из деталей (модель «@…»): урон, вес и баланс здесь — основа; игра прибавит бонусы " +
                                                "деталей и умножит урон на качество, поэтому в игре числа другие.", 11, Ui.Dim));
        }
        AddBodyCovers(id, title, record, edits);
        if (own == null && edits.Has(id))
        {
            _itemPanel.Children.Add(Ui.Button("Вернуть предмет как в игре", () =>
            {
                edits.Reset(id);
                SaveItemEdits(edits, $"«{title}» — как в игре");
                ShowItem(id);
            }, "Убрать все правки этого предмета из проекта"));
        }
        _itemPanel.Children.Add(Ui.Text("Проверено в игре: окно предмета показывает своё название, описание и полоски своих чисел. " +
                                        "Как числа действуют в бою, не измерялось (docs/ITEMS.md).", 11, Ui.Dim));
        // the library shows where it is: the filters that hide it are let go
        if (_leftTabs.SelectedItem == _itemsTab && _palette.Section.Title == ItemsSection && _palette.Current?.Key != $"item|{id}" && !_palette.Choose($"item|{id}"))
        {
            _palette.GroupIndex = 0;
            _palette.SearchText = "";
            _palette.Choose($"item|{id}");
        }
    }

    /// <summary>One number: the field, the game's number and the project's change (↺ — back to the game's).</summary>
    private Control StatRow(uint id, string title, ItemStat stat, int game, ItemEdits edits)
    {
        int? mine = edits.Get(id, stat.Key);
        string Show(int v) => stat.Kind == ItemStatKind.Choice && stat.Choices is { } c && v >= 0 && v < c.Count ? c[v] : v.ToString("N0", Ru);
        void Change(int v)
        {
            int? value = v == game ? null : v;
            if (edits.Get(id, stat.Key) == value)
                return;
            edits.Set(id, title, stat.Key, value);
            int now = edits.Get(id, stat.Key) ?? game;
            SaveItemEdits(edits, $"«{title}»: {stat.Label} = {Show(now)}" + (now != v ? $" (игра хранит {Show(now)} вместо {Show(v)})" : "") +
                                 (value == null ? " — как в игре" : $" (в игре {Show(game)})"));
            Later(() => ShowItem(id));
        }
        Control field;
        if (stat.Kind == ItemStatKind.Choice && stat.Choices is { } choices && game >= 0 && game < choices.Count)
        {
            var list = new ComboBox { ItemsSource = choices, SelectedIndex = mine ?? game, Width = 170, Tag = stat.Key };
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0)
                    Later(() => Change(list.SelectedIndex));
            };
            field = list;
        }
        else
        {
            var box = new TextBox
            {
                Text = (mine ?? game).ToString(CultureInfo.InvariantCulture),
                Width = stat.Kind == ItemStatKind.Money ? 96 : 76,
                HorizontalContentAlignment = HorizontalAlignment.Right,
                Tag = stat.Key,
            };
            void Apply()
            {
                var text = (box.Text ?? "").Replace(" ", "").Replace("\u00A0", "").Trim();
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < stat.Min || v > stat.Max)
                {
                    _status.Text = $"{stat.Label}: нужно целое число {stat.Min.ToString("N0", Ru)}…{stat.Max.ToString("N0", Ru)}";
                    box.Text = (edits.Get(id, stat.Key) ?? game).ToString(CultureInfo.InvariantCulture);
                    return;
                }
                Change(v);
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Apply();
                    e.Handled = true;
                }
            };
            box.LostFocus += (_, _) => Apply();
            field = box;
        }
        if (mine != null && field is TemplatedControl changed)
            changed.Foreground = Ui.Accent; // changed in the project; else the theme's colour
        ToolTip.SetTip(field, $"{stat.Tip}. Диапазон {stat.Min.ToString("N0", Ru)}…{stat.Max.ToString("N0", Ru)}; " +
                              (stat.Kind == ItemStatKind.Choice ? "выбор пишется в проект сразу." : "Enter — записать в проект."));
        var label = Ui.Text(stat.Label, 12);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        ToolTip.SetTip(label, stat.Tip);
        var gameText = Ui.Text(mine != null ? $"в игре {(stat.Kind == ItemStatKind.Choice ? game : Show(game))}" : "как в игре", 11, Ui.Dim);
        gameText.VerticalAlignment = VerticalAlignment.Center;
        var reset = new Button { Content = "↺", Padding = new Thickness(6, 0), IsVisible = mine != null, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(reset, $"Вернуть как в игре: {Show(game)}");
        reset.Click += (_, _) => Later(() =>
        {
            if (edits.Set(id, title, stat.Key, null))
                SaveItemEdits(edits, $"«{title}»: {stat.Label} — как в игре ({Show(game)})");
            ShowItem(id);
        });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(0, 1) };
        Grid.SetColumn(field, 1);
        Grid.SetColumn(gameText, 2);
        Grid.SetColumn(reset, 3);
        gameText.Margin = new Thickness(6, 0, 4, 0);
        grid.Children.Add(label);
        grid.Children.Add(field);
        grid.Children.Add(gameText);
        grid.Children.Add(reset);
        return grid;
    }

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>The item's name and description: the game's, or the project's own (objstrings.rdb rows added at F5).</summary>
    private void AddItemTexts(uint id, string title, string? gameText, ItemEdits edits)
    {
        _itemPanel.Children.Add(Ui.Text("Название и описание", 14, Ui.Accent, FontWeight.SemiBold));
        _itemPanel.Children.Add(TextRow(id, title, "Название в игре", title, edits.TitleOf(id), false, edits));
        _itemPanel.Children.Add(TextRow(id, title, "Описание", gameText ?? "", edits.DescriptionOf(id), true, edits));
        _itemPanel.Children.Add(Ui.Text("Как игра достраивает описание (по её коду, подсказка предмета): со строчной буквы — это имя вещи, игра добавит " +
                                        "«A»/«An» и слова качества и состояния («falchion» → «A … falchion in great condition»); предложение с « [sq]» " +
                                        "в конце получит «It is …» о качестве и состоянии, с « [sc]» — только о состоянии; " + GameText.QualityToken +
                                        " — место слов качества («A pair of " + GameText.QualityToken + " plate greaves.»).", 11, Ui.Dim));
        if (GameText.HasRussian((edits.TitleOf(id) ?? "") + (edits.DescriptionOf(id) ?? "")) && _game is { } game && Eck.Core.Fonts.RussianLetters.Problem(game) is { } dark)
            _itemPanel.Children.Add(Ui.Text(dark, 11, Ui.Accent));
        if (_globals?.Database is { } db && db.Part(id, RdbPart.Weapon) == null && db.Part(id, RdbPart.Apparel) == null && GameText.RatingMark(edits.DescriptionOf(id)) is { } mark)
        {
            var stays = Ui.Text($"Качество и состояние есть только у оружия и одежды: метку « {mark}» у этой вещи игра не поймёт и покажет от неё «]» (проверено в игре). Уберите её.", 11, Ui.Bad);
            stays.Tag = "description-mark";
            _itemPanel.Children.Add(stays);
        }
    }

    /// <summary>A text field of the item (name — one line, description — several), the game's text when unchanged, ↺ — back to it.</summary>
    private Control TextRow(uint id, string title, string label, string game, string? mine, bool lines, ItemEdits edits)
    {
        var box = new TextBox
        {
            Text = mine ?? game,
            AcceptsReturn = lines,
            TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = lines ? 72 : 0,
            MaxLength = lines ? ItemEdits.DescriptionMax + 200 : ItemEdits.TitleMax + 20,
            Tag = lines ? "description" : "title",
        };
        if (mine != null)
            box.Foreground = Ui.Accent;
        void Apply()
        {
            string text = box.Text ?? "";
            string? value = string.IsNullOrWhiteSpace(text) || GameText.Normalize(text) == GameText.Normalize(game) ? null : text;
            try
            {
                bool changed = lines ? edits.SetDescription(id, title, value) : edits.SetTitle(id, title, value);
                if (!changed)
                    return;
            }
            catch (ArgumentException ex)
            {
                _status.Text = $"{label}: {ex.Message} — не записано";
                return;
            }
            SaveItemEdits(edits, value == null ? $"«{title}»: {label.ToLowerInvariant()} — как в игре" : $"«{title}»: {label.ToLowerInvariant()} — свой текст");
            Later(() =>
            {
                FollowOwnItems();
                ShowItem(id);
            });
        }
        // tunnel: a box taking Enter as a new line would handle Ctrl+Enter itself before a bubbling handler
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && (!lines || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
            {
                Apply();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        box.LostFocus += (_, _) => Apply();
        ToolTip.SetTip(box, lines
            ? $"Описание в подсказке предмета: до {ItemEdits.DescriptionMax} знаков, Enter — новая строка, Ctrl+Enter или уход из поля — записать в проект; пусто — как в игре"
            : $"Название предмета: одна строка до {ItemEdits.TitleMax} знаков, Enter — записать в проект; пусто — как в игре");
        var head = Ui.Text(label + (mine != null ? " — свой" : ""), 12);
        var reset = new Button { Content = "↺", Padding = new Thickness(6, 0), IsVisible = mine != null, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(reset, game.Length > 0 ? "Вернуть как в игре: " + (game.Length > 80 ? game[..80] + "…" : game) : "Убрать свой текст (в игре его нет)");
        reset.Click += (_, _) => Later(() =>
        {
            bool changed = lines ? edits.SetDescription(id, title, null) : edits.SetTitle(id, title, null);
            if (changed)
                SaveItemEdits(edits, $"«{title}»: {label.ToLowerInvariant()} — как в игре");
            FollowOwnItems();
            ShowItem(id);
        });
        var top = new DockPanel();
        DockPanel.SetDock(reset, Dock.Right);
        top.Children.Add(reset);
        top.Children.Add(head);
        return Ui.Column(2, top, box);
    }

    private void SaveItemEdits(ItemEdits edits, string what)
    {
        if (_project is not { } project)
            return;
        try
        {
            edits.Save(project);
            _status.Text = $"{what}. В проекте правок предметов: {edits.Count}; в игру — по F5.";
            Log.Info("items", what);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("items", "Правка предмета не сохранена", ex);
            _status.Text = "Правка предмета не сохранена: " + ex.Message;
        }
        RefreshPalette(items: true);
    }

    /// <summary>
    /// In a level object's properties: which game item it is and a way to its numbers. A level copy linked to a game
    /// item (base +20) takes that item's numbers at load (FUN_100101d90), so the change goes to the game's item.
    /// </summary>
    private void AddItemLink(LevelObject o, byte[] record)
    {
        if (TemplateRecord.Part(record, RdbPart.Item) == null || _globals is not { } globals)
            return;
        uint id;
        if (!o.Instance.UsesLevelTemplate)
            id = o.Instance.TemplateId;
        else if (TemplateRecord.Part(record, RdbPart.Base) is { Length: >= 24 } b && BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) is var source and not 0)
            id = source;
        else
            return; // a level template of its own: its numbers are the level's
        if (!globals.Database.Contains(id) || !ItemStats.Of(globals.Database.Record(id)!).Any())
            return;
        _properties.Children.Add(Ui.Text("Предмет игры", 14, Ui.Accent, FontWeight.SemiBold));
        var edits = CurrentItemEdits();
        _properties.Children.Add(Ui.Text($"{ItemCatalog.Title(globals, id)} (G{id})" + (edits?.Has(id) == true ? " — изменён в проекте" : ""), 12));
        _properties.Children.Add(Ui.Button("Свойства предмета…", () => ShowItems(id),
            "Цена, вес, урон, защита — во вкладке «Предметы»; правка меняет предмет во всей игре"));
    }
}
