using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// «Торговля» (0.9.72, the user's points 60 and 62): a creature that trades — what it sells, for how much, how often its things change. The project keeps it at once
/// (<c>trade/traders.json</c>), Ctrl+Z takes it back with the edits of the level; the creature's number there follows every edit that gives it a record of its own.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The traders of the open level by their creatures; one deleted stays here, so that Ctrl+Z brings him back with his trade.</summary>
    private readonly Dictionary<RfcCreature, Trader> _traders = new();
    /// <summary>What the project's file has for this level: by the creatures' numbers.</summary>
    private Dictionary<uint, Trader> _tradersKept = new();
    private (EckProject? Project, LevelDocument? Doc) _tradersFor;
    /// <summary>What the player's character has in his purse when a new story begins (the project's file has it too).</summary>
    private int _startMoney = TradeFile.UsualStart;

    private Dictionary<RfcCreature, Trader> Traders()
    {
        if (ReferenceEquals(_tradersFor.Doc, _doc) && ReferenceEquals(_tradersFor.Project, _project))
            return _traders;
        ForgetTraders();
        _tradersFor = (_project, _doc);
        var file = TradeEdits.Load(_project);
        _startMoney = file.Start;
        if (_doc is { } doc && file.Levels.FirstOrDefault(l => SameLevel(l.Level, doc)) is { } here)
        {
            var kept = here.Traders.ToDictionary(t => t.Number);
            foreach (var c in doc.Creatures)
                if (kept.TryGetValue(RuleEdits.NumberOf(c), out var t))
                    _tradersKept[t.Number] = _traders[c] = t;
        }
        return _traders;
    }

    /// <summary>Another level, another project, another version of it: the file is read again.</summary>
    private void ForgetTraders()
    {
        _traders.Clear();
        _tradersKept = new Dictionary<uint, Trader>();
        _tradersFor = default;
    }

    /// <summary>How a creature of the open level trades; null — it does not.</summary>
    public Trader? TraderOf(RfcCreature c) => Traders().GetValueOrDefault(c);

    /// <summary>
    /// After an edit of the level or its undo: the project's file gets the numbers the traders have now. One deleted goes out of it, a copy of one (it comes with his number) trades as he does.
    /// </summary>
    private void FollowTraders(bool changed = false)
    {
        if (_doc is not { } doc || Traders().Count == 0 && !changed || _project is not { } project)
            return;
        var now = new Dictionary<uint, Trader>();
        foreach (var c in doc.Creatures)
        {
            uint number = RuleEdits.NumberOf(c);
            if (!_traders.TryGetValue(c, out var trader))
            {
                if (!_tradersKept.TryGetValue(number, out trader))
                    continue;
                // (a copy was never known by the numbers of the one it is made of)
                _traders[c] = trader = trader.With(t => t.Was = null);
            }
            else if (number != 0 && trader.Number != number)
                _traders[c] = trader = trader.Under(number);
            if (number != 0)
                now.TryAdd(number, trader);
        }
        if (!changed && now.Count == _tradersKept.Count && now.All(n => _tradersKept.TryGetValue(n.Key, out var kept) && ReferenceEquals(kept, n.Value)))
            return;
        _tradersKept = now;
        try
        {
            TradeEdits.KeepLevel(project, doc.Source, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("trade", "Торговцы не сохранены", ex);
            _status.Text = "Торговцы не сохранены в проект: " + ex.Message;
        }
    }

    private void PutTrader(RfcCreature c, Trader? trader)
    {
        if (_doc is not { } doc)
            return;
        uint number = RuleEdits.NumberOf(c);
        Traders();
        // (what he was known by before goes with him; they are one to the game who have one number)
        var known = _traders.GetValueOrDefault(c);
        var next = trader?.With(t => (t.Creature, t.Was) = known == null ? (number.ToString("X8", CultureInfo.InvariantCulture), null) : (known.Creature, known.Was));
        foreach (var same in doc.Creatures.Where(x => RuleEdits.NumberOf(x) == number).Append(c).ToList())
            if (next == null)
                _traders.Remove(same);
            else
                _traders[same] = next;
        if (trader == null)
            _tradersKept.Remove(number);
        FollowTraders(changed: true);
    }

    /// <summary>
    /// The creature trades like this from now on; null — it does not any more. One that begins to trade keeps the peace and stays where it stands, or nobody could trade with it
    /// (<see cref="TradeEdits.Calm"/>), and has a record of its own, by which the game knows it. One step of the undo.
    /// </summary>
    public void SetTrader(RfcCreature c, Trader? next, string text)
    {
        if (_doc is not { } doc || !doc.Contains(c) || doc.CharacterOf(c) is not { } record || TraderOf(c) == null && next == null)
            return;
        EnsureProject();
        var was = TraderOf(c);
        bool calmed = false;
        try
        {
            ManyEdits(doc, text, () =>
            {
                if (was == null)
                {
                    if (GameRoles() is { } roles && TradeEdits.Calm(roles, record) is var calm && !ReferenceEquals(calm, record))
                    {
                        calmed = true;
                        doc.SetCharacter(c, calm, text);
                    }
                    doc.OwnTemplate(c, text);
                }
                doc.Beside(text, undo => PutTrader(c, undo ? was : next));
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _status.Text = "Торговать не сможет: " + ex.Message;
            return;
        }
        _status.Text = next == null ? $"«{NameOfRecord(c)}» больше не торгует. Ctrl + Z — вернуть."
            : was == null ? $"«{NameOfRecord(c)}» {next.Describe()}.{(calmed ? " Теперь он никого не трогает и стоит на месте." : "")} В игре — двойной щелчок по нему: F5."
            : $"{text.TrimEnd('.')}. В игре — F5.";
    }

    // ---------------------------------------------------------------- the properties

    private void AddTradeControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, LevelObjects.Globals globals)
    {
        // (a lying body is dead)
        if (creature.HasPose || RuleEdits.NumberOf(creature) == 0)
            return;
        var trader = TraderOf(creature);
        var title = Ui.Text("Торговля", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 0);
        _properties.Children.Add(title);
        var on = new CheckBox { Content = Ui.Text("Торгует", 13), IsChecked = trader != null, Tag = "trade-on" };
        ToolTip.SetTip(on, "Игрок покупает и продаёт у него вещи в окне лавки, какое в игре есть у арены. Открывает его двойной щелчок по торговцу или клавиша T рядом с ним");
        on.IsCheckedChanged += (_, _) =>
        {
            bool trades = on.IsChecked == true;
            if (trades != (trader != null))
                Later(() => SetTrader(creature, trades ? new Trader { Name = "Торговец" } : null, trades ? $"«{marker.Title}» торгует" : $"«{marker.Title}» больше не торгует"));
        };
        _properties.Children.Add(on);
        if (trader == null)
            return;

        void Change(string text, Action<Trader> change)
        {
            // (from what he is now: a field left by a click at another one counts first)
            if (TraderOf(creature) is { } now)
                SetTrader(creature, now.With(change), $"Торговля «{marker.Title}»: {text}");
        }
        if (GameRoles() is { } roles && TradeEdits.WhyNot(roles, doc.CharacterOf(creature)!) is { } why)
        {
            var bad = Ui.Text($"Торговать с ним не выйдет: {why}.", 12, Ui.Bad);
            bad.Tag = "trade-why";
            _properties.Children.Add(bad);
            var calm = Ui.Button("Сделать мирным", () => Later(() => doc.SetCharacter(creature, TradeEdits.Calm(roles, doc.CharacterOf(creature)!), $"«{marker.Title}» — мирный торговец")),
                "Никого не трогает и стоит на месте. Если его ударят — ответит");
            calm.Tag = "trade-calm";
            calm.HorizontalAlignment = HorizontalAlignment.Left;
            _properties.Children.Add(calm);
        }

        var called = new Form { Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxLength = Trader.NameMax, PlaceholderText = marker.Title, Tag = "trade-name" };
        Fields.Committed(name, () => TraderOf(creature)?.Name ?? "", text => Later(() => Change($"имя «{text.Trim()}»", t => t.Name = text)));
        called.Row("Имя", name, "Стоит над его головой и на окне лавки. Пусто — имя существа");
        _properties.Children.Add(called);

        _properties.Children.Add(Ui.Text("Продаёт:", 12));
        var goods = new StackPanel { Margin = new Thickness(8, 0, 0, 2) };
        foreach (var (of, words, help) in TradeEdits.GoodsNames)
        {
            var box = new CheckBox { Content = Ui.Text(words, 12), IsChecked = trader.Goods.HasFlag(of), Tag = "trade-goods:" + of };
            ToolTip.SetTip(box, help);
            box.IsCheckedChanged += (_, _) =>
            {
                bool sells = box.IsChecked == true;
                Later(() => Change($"{words.ToLowerInvariant()} — {(sells ? "продаёт" : "нет")}", t => t.Goods = sells ? t.Goods | of : t.Goods & ~of));
            };
            goods.Children.Add(box);
        }
        _properties.Children.Add(goods);
        var form = new Form { Margin = new Thickness(0, 2, 0, 2) };
        ComboBox List(string tag, IReadOnlyList<string> names, int chosen, Action<int> pick)
        {
            var box = Fields.Choice(names, chosen, pick);
            box.Tag = tag;
            return box;
        }
        form.Row("Качество", List("trade-rank", TradeEdits.RankNames, (int)trader.Rank, k => Change($"вещи — {TradeEdits.RankNames[k].ToLowerInvariant()}", t => t.Rank = (GoodsRank)k)),
            "Простые — крестьянские и стражи, лучшие — латы и работа мастеров. Ранг есть у каждой вещи игры");
        form.Row("Вещей сразу", List("trade-amount", TradeEdits.AmountNames, (int)trader.Amount, k => Change($"вещей — {TradeEdits.AmountNames[k].ToLowerInvariant()}", t => t.Amount = (GoodsAmount)k)), "Сколько вещей лежит у него одновременно. В лавке игры — 18–20");

        NumericUpDown Number(string tag, float value, float min, float max, float step, Action<float> set)
        {
            var box = Fields.Number(value, min, max, step, set);
            box.Tag = tag;
            box.Width = NumberWidth;
            return box;
        }
        form.Row("Просит, %", Number("trade-asks", MathF.Round(trader.Asks * 100), Trader.LeastPart * 100, Trader.MostPart * 100, 10, v => Change($"просит {v:0} % цены", t => t.Asks = v / 100)),
            "Доля цены, какая у вещи в игре: 100 — как в лавке игры, 150 — в полтора раза дороже");
        form.Row("Даёт, %", Number("trade-gives", MathF.Round(trader.Gives * 100), Trader.LeastPart * 100, Trader.MostPart * 100, 5, v => Change($"даёт {v:0} % цены", t => t.Gives = v / 100)),
            "Сколько от цены вещи он платит игроку. 25 — как в лавке игры");
        form.Row("Денег, сер.", Money("trade-purse", trader.Purse, v => Change(v == 0 ? "денег сколько угодно" : $"денег {TradeEdits.Money(v)}", t => t.Purse = v), "сколько угодно"),
            "Его кошелёк в серебре: 12 серебряных — золотой. На большее он у игрока не купит; потраченное возвращается к нему с новым товаром. 0 — платит за всё");
        _properties.Children.Add(form);
        var change = Ui.Row(Ui.Text("Завоз раз в", 12), Number("trade-minutes", trader.Minutes, 0, Trader.MostMinutes, 5, v => Change(v == 0 ? "товар не меняется" : $"товар меняется раз в {v:0} мин", t => t.Minutes = (int)v)),
            Ui.Text(trader.Minutes == 0 ? "— никогда" : "мин", 12));
        ToolTip.SetTip(change, "Минуты игры: часть вещей уходит, приходят другие — как в лавке игры. 0 — товар не меняется");
        _properties.Children.Add(change);

        AddTradeAlways(trader, doc, globals, Change);
        AddTradeSample(trader, doc, globals, (int)RuleEdits.NumberOf(creature));
        AddStartMoney();
        AddTradeWay(marker, creature, doc);
    }

    private const double NumberWidth = 116;

    /// <summary>What the lists say of a thing: its Russian word, its picture.</summary>
    private PickRow TradeThing(uint id, LevelDocument doc, LevelObjects.Globals globals) =>
        ThingRow(LevelObjects.DescribeRef(id, doc.File, globals), 0, globals) is var row && TradeEdits.NameOf(id) is { } name ? row with { Title = name } : row;

    /// <summary>A number of silver coins; what makes a gold one is said beside it.</summary>
    private static StackPanel Money(string tag, int coppers, Action<int> set, string nothing)
    {
        var box = Fields.Number(coppers / (float)TradeEdits.Silver, 0, Trader.MostPurse / TradeEdits.Silver, 5, v => set((int)MathF.Round(v * TradeEdits.Silver)));
        (box.Tag, box.Width) = (tag, NumberWidth);
        return Ui.Row(box, Ui.Text(coppers == 0 ? nothing : coppers >= TradeEdits.Gold ? $"= {TradeEdits.Money(coppers)}" : "", 12, Ui.Dim));
    }

    /// <summary>«Деньги игрока»: at a trader and at the player's character himself.</summary>
    private void AddStartMoney()
    {
        Traders();
        var purse = new Form { Margin = new Thickness(0, 4, 0, 2) };
        purse.Row("У игрока, сер.", Money("trade-start", _startMoney, KeepStartMoney, "ничего"),
            "Деньги персонажа, когда игра начинается: одни на весь проект, 12 серебряных — золотой. Дальше он зарабатывает сам — продаёт найденное");
        _properties.Children.Add(purse);
    }

    /// <summary>«Всегда есть»: things that lie at him whatever comes and goes.</summary>
    private void AddTradeAlways(Trader trader, LevelDocument doc, LevelObjects.Globals globals, Action<string, Action<Trader>> change)
    {
        var mine = trader.Always ?? [];
        var head = Ui.Text(mine.Count == 0 ? "Всегда есть: только то, что выше" : "Всегда есть:", 12);
        ToolTip.SetTip(head, "Свои вещи этого торговца: они лежат у него при любой смене товара, распроданное появляется снова");
        _properties.Children.Add(head);
        foreach (var thing in mine)
        {
            var row = TradeThing(thing.Item, doc, globals);
            var off = Ui.Button("✕", () => Later(() => change($"без «{row.Title}»", t => t.Always?.RemoveAll(a => a.Item == thing.Item))), "Больше не держит");
            off.Padding = new Thickness(6, 0);
            var count = Fields.Number(thing.Count, 1, Trader.MostOfOne, 1, v => change($"«{row.Title}» — {v:0}", t => t.Always?.FindAll(a => a.Item == thing.Item).ForEach(a => a.Count = (int)v)));
            count.Width = 92;
            count.Tag = $"trade-always:{thing.Item}";
            var what = Ui.Text(row.Title, 12);
            what.VerticalAlignment = VerticalAlignment.Center;
            what.Margin = new Thickness(6, 0, 0, 0);
            ToolTip.SetTip(what, $"{row.Title}\nпродаст за {TradeEdits.Money(Price(trader.Asks, globals, thing.Item))}");
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(8, 1, 0, 1), Children = { off, count, what } };
            Grid.SetColumn(count, 1);
            Grid.SetColumn(what, 2);
            _properties.Children.Add(line);
        }
        if (mine.Count >= Trader.MostAlways)
            return;
        // (a thing the game cannot draw cannot lie there; a table is not a thing)
        if (!ReferenceEquals(_tradeThingsOf, globals))
            (_tradeThings, _tradeThingsOf) = (LevelObjects.ContainerItems(globals, int.MaxValue, used: true).Where(t => !t.IsTable && (t.Ref & 0xC0000000) == 0 && CanBeHeld(t)).ToList(), globals);
        var things = _tradeThings.Where(t => mine.All(a => a.Item != t.Ref)).ToList();
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420, PlaceholderText = "＋ всегда держит…", ItemsSource = things.Select(t => t.Label).ToList(), Margin = new Thickness(8, 2, 0, 4), Tag = "trade-always-add",
        };
        SearchList.SetView(add, ThingsView(things, globals));
        ToolTip.SetTip(add, "Любая вещь игры и свои предметы проекта");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex < 0)
                return;
            var thing = things[add.SelectedIndex];
            Later(() => change($"всегда есть «{thing.Title ?? thing.Name}»", t => (t.Always ??= []).Add(new TraderThing { Item = thing.Ref })));
        };
        _properties.Children.Add(add);
    }

    private List<LevelObjects.ItemTemplate> _tradeThings = [];
    private LevelObjects.Globals? _tradeThingsOf;

    private static int Price(float part, LevelObjects.Globals globals, uint thing) =>
        TradeEdits.PriceOf(globals.Database, thing) is > 0 and var price ? thing == TradeEdits.Coin ? price : Math.Max(1, (int)MathF.Floor(price * part + 0.5f)) : 0;

    /// <summary>What may lie before the player: pictures of the things, their prices over them.</summary>
    private void AddTradeSample(Trader trader, LevelDocument doc, LevelObjects.Globals globals, int seed)
    {
        var things = TradeEdits.Sample(globals.Database, trader, TradeEdits.Food(_project), seed);
        if (things.Count == 0)
        {
            var nothing = Ui.Text("Продавать ему нечего: отметьте, чем он торгует, или добавьте вещи, которые он держит всегда.", 12, Ui.Bad);
            nothing.Tag = "trade-nothing";
            _properties.Children.Add(nothing);
            return;
        }
        _properties.Children.Add(Ui.Text($"Например, {things.Count} вещей:", 12, Ui.Dim));
        var row = new WrapPanel { Tag = "trade-sample", Margin = new Thickness(0, 1, 0, 2) };
        foreach (var same in things.GroupBy(t => t).Take(33))
        {
            var line = TradeThing(same.Key, doc, globals);
            var image = new ThingPicture(line.Picture) { Width = 40, Height = 40 };
            var tile = new Border { Background = Ui.TileBack, Margin = new Thickness(0, 0, 3, 3), Child = image };
            int asks = Price(trader.Asks, globals, same.Key), gives = Price(trader.Gives, globals, same.Key);
            ToolTip.SetTip(tile, $"{line.Title}{(same.Count() > 1 ? $" ×{same.Count()}" : "")}\nпродаст за {TradeEdits.Money(asks)}, купит за {TradeEdits.Money(gives)}");
            row.Children.Add(tile);
        }
        _properties.Children.Add(row);
    }

    /// <summary>How the trade begins in the game: at once, or by a phrase of his talk; and a ready talk for one who is silent.</summary>
    private void AddTradeWay(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc)
    {
        var talk = CharacterRecord.Roles(doc.CharacterOf(creature)!) is { } list && TalkEdits.TalkOf(list) is > 0 and var id ? ProjectTalks().FirstOrDefault(t => t.Id == id) : null;
        if (talk != null && TradeEdits.Opens(talk))
        {
            _properties.Children.Add(Ui.Text($"В игре: двойной щелчок или T рядом с ним — разговор «{talk.Name}», торговлю открывает его фраза.", 12, Ui.Dim));
            return;
        }
        _properties.Children.Add(Ui.Text(talk == null ? "В игре: двойной щелчок по нему или T рядом с ним."
            : $"В игре: двойной щелчок по нему. T — разговор «{talk.Name}»: чтобы торговать и оттуда, дайте одной из его фраз действие «Открывает торговлю».", 12, Ui.Dim));
        if (talk != null || GameRoles() is not { } roles || CharacterRecord.Roles(doc.CharacterOf(creature)!) is not { } known || known.Any(e => !roles.Has(e.Id)))
            return;
        var give = Ui.Button("＋ Разговор торговца", () => Later(() =>
        {
            if (ShowTalks() is { } window && window.New(TalkTemplates.All.First(t => t.Key == "trader")) is { } made)
            {
                SetTalk(marker, creature, doc, made.Id);
                window.ShowUsers();
            }
        }), "Здоровается, отвечает, а торговлю открывает фразой «Покажи товар». Слова можно поменять");
        give.Tag = "trade-talk";
        give.HorizontalAlignment = HorizontalAlignment.Left;
        give.Margin = new Thickness(0, 2, 0, 4);
        _properties.Children.Add(give);
    }

    private void KeepStartMoney(int coppers)
    {
        try
        {
            var project = EnsureProject();
            Traders();
            TradeEdits.KeepStart(project, coppers);
            _startMoney = coppers;
            _status.Text = $"У персонажа в начале игры: {TradeEdits.Money(coppers)}. В игре — F5.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "Деньги персонажа не сохранены: " + ex.Message;
        }
        RefreshSelectionPanel();
    }

    // ---------------------------------------------------------------- the library

    private PaletteTile TraderTile()
    {
        Task<StageScene?> Scene(ModelLibrary library) => StageScene.Body(library, _ => TradeEdits.Look, g => Outfit.Of(g, TradeEdits.Wears, null));
        return new PaletteTile
        {
            Key = "race|trader", Title = "Торговец", Note = "человек, который покупает и продаёт", Words = "торговец купец лавка магазин продавец trader merchant shop", Scene = Scene, Picture = Pictured("trader|2", Scene, keep: true),
            Turn = _ => FaceCamera(), Tip = "Мирный, стоит на месте, торгует всем понемногу. Что он продаёт, почём и как часто меняется товар — справа, в «Торговле»", Put = at => AddTrader(at),
        };
    }

    /// <summary>A creature made of another one's record does not trade, whoever that was.</summary>
    private void LoseTrade(RfcCreature made)
    {
        if (_traders.Remove(made))
            FollowTraders(changed: true);
    }

    /// <summary>A trader out of the library: one edit. Returns why not.</summary>
    public string? AddTrader(Vector3? at = null)
    {
        if (_doc is not { CreaturesEditable: true } doc)
            return NotEditableText(null);
        if (GameRoles() is not { } roles)
            return "Роли игры не прочитаны: торговца не сделать мирным.";
        const string text = "Добавить «Торговец»";
        string? why = null;
        ManyEdits(doc, text, () =>
        {
            why = AddRace(RaceStats.Human, "Торговец (Trader)", at);
            if (why != null || SelectedRecord is not RfcCreature made)
                return;
            doc.SetCharacter(made, TradeEdits.Ready(roles, doc.CharacterOf(made)!), text);
            SetTrader(made, new Trader { Name = "Торговец" }, text);
        });
        // (the many edits inside have put the panel together for the bare man)
        RefreshSelectionPanel();
        return why;
    }
}

/// <summary>A small picture of a thing: asked for when it is on the screen, the request goes with it.</summary>
public sealed class ThingPicture : Image
{
    private readonly Func<Action<Bitmap?>, Action>? _ask;
    private Action? _forget;

    public ThingPicture(Func<Action<Bitmap?>, Action>? ask)
    {
        _ask = ask;
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Source == null)
            _forget = _ask?.Invoke(b => Source = b);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _forget?.Invoke();
        _forget = null;
    }
}
