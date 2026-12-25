using System.Numerics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Traders (0.9.72, the user's points 60 and 62): «Торгует» of a creature, what he sells and for how much — in the project at once, one step back; his number followed through edits, a copy, a removal, another
/// opening of the level; the trader of the library, the ready talk, the file the module gets.
/// </summary>
public sealed partial class SelfTest
{
    private async Task TradeChecks()
    {
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Торговля"), "Торговля", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        if (_window.Document is not { } doc || _window.Project is not { } project || _window.Game is not { } game)
        {
            Check("торговля: раздел в свойствах существа", false, "нет уровня или проекта");
            return;
        }
        IEnumerable<T> All<T>() where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : []));
        T? Field<T>(string tag) where T : Control => All<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        async Task Show(string tag)
        {
            Field<Control>(tag)?.BringIntoView();
            await Frames(4);
        }
        async Task Turn(string tag, bool on)
        {
            if (Field<CheckBox>(tag) is { } box)
                box.IsChecked = on;
            await Frames(4);
        }
        async Task Type(string tag, decimal value)
        {
            if (Field<NumericUpDown>(tag) is { } box)
            {
                box.Focus();
                box.Value = value;
                _window.View.Focus();
            }
            await Frames(4);
        }
        async Task Pick(string tag, int k)
        {
            if (Field<ComboBox>(tag) is { } box)
                box.SelectedIndex = k;
            await Frames(4);
        }
        var level = doc.Source;
        var here = StoryStart.Player with { Y = 0 };
        IReadOnlyList<Trader> Kept() => TradeEdits.Of(project, level);
        string Say() => string.Join("; ", Kept().Select(t => $"{t.Creature} «{t.Name}» {t.Describe()}, просит {t.Asks:0.##}, даёт {t.Gives:0.##}, денег {t.Purse}")) is { Length: > 0 } s ? s : "никого";

        // 1. a fighter of the arenas taught to trade: the check box, peace, his number in the project
        var why = _window.AddRace(RaceStats.Human, "Человек (Human)", here + new Vector3(-190, 0, 60));
        var man = doc.Creatures.Last();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0 && Field<CheckBox>("trade-on") != null, 30);
        var roles = TalkEdits.Roles(game, project);
        bool foe = TradeEdits.WhyNot(roles, doc.CharacterOf(man)!) != null, plain = Field<CheckBox>("trade-on") is { IsChecked: false } && Field<ComboBox>("trade-rank") == null;
        int steps = doc.Edits;
        await Turn("trade-on", true);
        await Until(() => Kept().Count == 1, 10);
        // (the pictures of the things come one after another)
        int Seen() => Field<WrapPanel>("trade-sample")?.GetVisualDescendants().OfType<ThingPicture>().Count(p => p.Source != null) ?? 0;
        await Show("trade-talk");
        await Show("trade-on");
        await Until(() => Seen() >= (Field<WrapPanel>("trade-sample")?.Children.Count ?? 1), 40);
        await WindowShot("window_trade.png");
        var one = Kept().SingleOrDefault();
        Check("«Торгует» у бойца арены: он теперь мирный и стоит на месте, торговец в проекте под номером существа, одним шагом",
            why == null && foe && plain && one != null && one.Number == RuleEdits.NumberOf(man) && TradeEdits.WhyNot(roles, doc.CharacterOf(man)!) == null && _window.TieOf(man)?.Tie == PlayerTie.Neutral && doc.Edits == steps + 1,
            $"был врагом {foe}; {Say()}; {_window.StatusText}");
        int pictures = Field<WrapPanel>("trade-sample")?.Children.Count ?? 0;
        Check("видно, что у него может лежать: картинки вещей, под ними цены", pictures >= 10 && Seen() >= 6 && ToolTip.GetTip((Field<WrapPanel>("trade-sample")!.Children[0])) is string price && price.Contains("продаст за"),
            $"вещей {pictures}, картинок уже {Seen()}; «{(ToolTip.GetTip(Field<WrapPanel>("trade-sample")!.Children[0]) as string)?.Replace("\n", " — ")}»");

        // 2. what he sells: only good weapons, dearer, more often; the thing he always has; one Ctrl+Z — one step
        foreach (var g in new[] { Goods.Armour, Goods.Clothes, Goods.Shields, Goods.Supplies })
            await Turn("trade-goods:" + g, false);
        await Pick("trade-rank", (int)GoodsRank.Good);
        await Pick("trade-amount", (int)GoodsAmount.Few);
        await Type("trade-asks", 150);
        await Type("trade-minutes", 5);
        await Type("trade-purse", 24);
        var add = Field<ComboBox>("trade-always-add");
        int salve = (add?.ItemsSource as IEnumerable<string>)?.ToList().FindIndex(s => s.EndsWith("(G18)", StringComparison.Ordinal)) ?? -1;
        await Pick("trade-always-add", salve);
        await Until(() => Kept().SingleOrDefault()?.Always is { Count: 1 }, 5);
        await Type("trade-always:18", 3);
        var smith = Kept().SingleOrDefault();
        bool sold = smith is { Goods: Goods.OneHanded | Goods.TwoHanded, Rank: GoodsRank.Good, Amount: GoodsAmount.Few, Asks: 1.5f, Minutes: 5, Purse: 288, Always: [{ Item: 18, Count: 3 }] };
        await Show("trade-talk");
        await Show("trade-on");
        await Until(() => Seen() >= (Field<WrapPanel>("trade-sample")?.Children.Count ?? 1), 40);
        await WindowShot("window_trade_smith.png");
        int edits = doc.Edits;
        doc.Undo();
        await Frames(3);
        bool back = Kept().SingleOrDefault()?.Always is [{ Count: 1 }] && doc.Edits == edits - 1;
        doc.Redo();
        await Frames(3);
        Check("что продаёт, качество, сколько, цены, деньги, смена товара, «всегда есть» — сразу в проекте, Ctrl+Z — по одному", sold && salve >= 0 && back && Kept().Single().Always is [{ Count: 3 }], $"{Say()}; в списке вещей {salve}");

        // 3. the player's money: here and at the character himself, one for the project
        await Type("trade-start", 10);
        bool rich = TradeEdits.Load(project).Start == 120;
        _window.SelectCharacter();
        await Frames(4);
        bool his = Field<NumericUpDown>("trade-start") is { Value: 10 } && Field<CheckBox>("trade-on") == null;
        Check("«Деньги игрока» — у торговца и у персонажа, одни на проект", rich && his, $"в проекте {TradeEdits.Money(TradeEdits.Load(project).Start)}; у персонажа {Field<NumericUpDown>("trade-start")?.Value}");

        // 4. a copy trades too, one deleted does not; the level saved and open again: found by his number, followed through an edit that gives him another
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, man)));
        await Frames(3);
        var twin = (Eck.Core.Levels.RfcCreature)doc.Duplicate(man, Matrix4x4.CreateTranslation(here + new Vector3(190, 0, 60)));
        await Frames(3);
        bool two = Kept().Count == 2 && Kept().Any(t => t.Number == RuleEdits.NumberOf(twin) && t.Asks == 1.5f) && RuleEdits.NumberOf(twin) != RuleEdits.NumberOf(man);
        doc.Remove(man);
        await Frames(3);
        bool gone = Kept().SingleOrDefault()?.Number == RuleEdits.NumberOf(twin);
        doc.Undo();
        await Frames(2);
        bool again = Kept().Count == 2;
        doc.Undo();
        await Frames(2);
        Check("копия торговца тоже торгует, удалённый — нет; Ctrl+Z возвращает его с торговлей", two && gone && again && Kept().SingleOrDefault()?.Number == RuleEdits.NumberOf(man), $"копия {two}, удалён {gone}, вернулся {again}; {Say()}");
        bool saved = _window.SaveLevel();
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        doc = _window.Document!;
        man = doc.Creatures.FirstOrDefault(c => _window.TraderOf(c) != null)!;
        uint was = man == null ? 0 : RuleEdits.NumberOf(man);
        if (man != null)
            doc.SetCharacter(man, CharacterRecord.WithWorn(doc.CharacterOf(man)!, [319, 249]), "Одеть торговца");
        await Frames(3);
        uint now = man == null ? 0 : RuleEdits.NumberOf(man);
        bool followed = saved && man != null && was != 0 && now != was && Kept().SingleOrDefault() is { } moved && moved.Number == now && moved.Before.SequenceEqual([was]);
        doc.Undo();
        await Frames(3);
        Check("уровень сохранён и открыт снова: торговец найден по номеру; одели — номер другой, торговля за ним; Ctrl+Z — прежний", followed && Kept().SingleOrDefault()?.Number == was, $"номер {was:X8} → {now:X8}; {Say()}");

        // 5. «Торговец» out of the library: a dressed peaceful man who trades, one step; a talk for him by one button
        _window.ShowLibrary(MainWindow.CreaturesSection);
        await Until(() => _window.Palette.Tiles.Any(t => t.Key == "race|trader"), 10);
        var tile = _window.Palette.Tiles.FirstOrDefault(t => t.Key == "race|trader");
        int before = doc.Edits;
        string? not = tile?.Put?.Invoke(here + new Vector3(170, 0, -110));
        await Until(() => (_window.Builder?.Pending ?? 1) == 0 && Field<Button>("trade-talk") != null, 30);
        var merchant = doc.Creatures.Last();
        bool dressed = CharacterRecord.Worn(doc.CharacterOf(merchant)!).Count == 5 && TradeEdits.WhyNot(roles, doc.CharacterOf(merchant)!) == null && _window.TraderOf(merchant) != null && doc.Edits == before + 1;
        _window.View.ToCharacterCamera(animate: false);
        _window.View.FrameSelection();
        await Frames(8);
        await WindowShot("window_trader.png");
        await Show("trade-talk");
        Field<Button>("trade-talk")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => TalkEdits.Load(project).Count == 1 && TalkEdits.TalkOf(CharacterRecord.Roles(doc.CharacterOf(merchant)!)!) != 0, 10);
        await Frames(4);
        var talk = TalkEdits.Load(project).SingleOrDefault();
        var talks = _window.ShowTalks();
        await Frames(6);
        if (talks != null)
            PlainShot(talks, "window_trade_talk.png");
        Check("«Торговец» в библиотеке: одетый, мирный, торгует, одним шагом; «＋ Разговор торговца» — его фраза открывает торговлю, замечаний нет",
            tile?.Picture != null && not == null && dressed && talk != null && TradeEdits.Opens(talk) && TalkEdits.Problems(talk, roles).Count == 0 && Field<Button>("trade-talk") == null,
            $"{not}; надето {CharacterRecord.Worn(doc.CharacterOf(merchant)!).Count}; разговор «{talk?.Name}»: {string.Join("; ", talk == null ? [] : TalkEdits.Problems(talk, roles).Select(p => p.Text))}");
        talks?.Close();

        // 6. what the game gets: the module's file of a copy, the mod
        var built = new List<BuiltLevel> { new("Стартовая комната", StoryStart.Level, doc.Write(), doc.Instances.Count) { From = StartRoomLevel.ProjectSource } };
        var problems = new List<string>();
        var text = TradeEdits.ForCopy(game, project, built, problems) is { } bytes ? Encoding.GetEncoding(1251).GetString(bytes) : "";
        var lines = text.Split('\n').Where(l => l.StartsWith("trader ", StringComparison.Ordinal)).ToList();
        _window.SaveLevel();
        var mod = ModBuilder.Collect(game, project, startRoom: true);
        Check("в копию игры — eck_trade.txt: оба торговца, у одного торговля по фразе; в мод — тоже",
            lines.Count == 2 && lines.Count(l => l.Contains(" talks 1 ")) == 1 && lines.All(l => l.StartsWith("trader 2 id 8")) && text.Contains("\nstart 120\n") && text.Contains("\nalways 18 3\n") && problems.Count == 0 &&
            mod.Trade is { Levels: [{ Traders.Count: 2 }] }, $"{string.Join(" | ", lines)}; {string.Join("; ", problems)}; в моде {mod.Trade?.Levels.Sum(l => l.Traders.Count) ?? 0}");

        // 7. it is taken off with one click, and all of it goes back
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, merchant)));
        await Frames(3);
        await Turn("trade-on", false);
        await Until(() => Kept().Count == 1, 5);
        bool off = Kept().Count == 1 && Field<ComboBox>("trade-rank") == null;
        doc.Undo();
        await Frames(3);
        bool restored = Kept().Count == 2;
        Check("снятая галочка убирает торговца из проекта, Ctrl+Z возвращает", off && restored, Say());
        _window.Select(null);
        await Frames(2);
    }
}
