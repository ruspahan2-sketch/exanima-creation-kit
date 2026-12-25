using System.Text;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Eck.Core.Rules;

namespace Eck.Editor.App;

/// <summary>
/// The body of the player's character that grows, food, the four bodies (0.9.64, the user's points 37, 39, 40): the window, food ready made and any thing as food, one of the four for a
/// creature and for the character, what F5 and the mod get. In a project of its own.
/// </summary>
public sealed partial class SelfTest
{
    private async Task BodyGrowthChecks()
    {
        if (_window.Game is not { } game)
        {
            Check("тело героя и еда", false, "игра не открыта");
            return;
        }
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Тело"), "Тело", game.Install);
        _window.UseProject(project);
        _window.ShowItems();
        await Until(() => _window.ItemEntries != null, 60);
        if (_window.ShowBody() is not { } w)
        {
            Check("тело героя и еда", false, "окно не открылось");
            return;
        }
        await Frames(4);
        T? Of<T>(Control from, string tag) where T : Control => from.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        var file = project.ScenePath(BodyRules.RelativePath);
        List<Image> Pictures() => w.GetLogicalDescendants().OfType<Image>().Where(i => i.Tag is string t && t.StartsWith("body-picture:", StringComparison.Ordinal)).ToList();
        await Until(() => Pictures().Count(i => i.Source != null) == 4, 60);
        await Frames(4);
        PlainShot(w, "window_body.png");
        var texts = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Check("«Тело героя и еда»: четыре тела с картинками и числами; без файла — как в игре, наше начинало бы хилым",
            Pictures().Count(i => i.Source != null) == 4 && BodyTypes.All.All(t => texts.Contains(t.Title)) && texts.Contains("60 кг") && texts.Contains("×0,65") &&
            Of<RadioButton>(w, "body-vanilla")?.IsChecked == true && Of<RadioButton>(w, "body-ours")?.IsChecked == false && Of<ComboBox>(w, "body-begins")?.SelectedIndex == 0 && Of<ComboBox>(w, "body-pace")?.SelectedIndex == 1 && !File.Exists(file),
            $"картинок {Pictures().Count(i => i.Source != null)}, файл {File.Exists(file)}");

        // the rules are kept at once
        Of<RadioButton>(w, "body-ours")!.IsChecked = true;
        await Until(() => BodyRules.Load(project).Grows, 5);
        Of<ComboBox>(w, "body-pace")!.SelectedIndex = 2;
        await Until(() => BodyRules.Load(project).Pace == BodyPace.Quick, 5);
        Of<ComboBox>(w, "body-begins")!.SelectedIndex = 1;
        await Until(() => BodyRules.Load(project).Begins == BodyBeginning.AsMade, 5);
        var rules = BodyRules.Load(project);
        Check("«Быстро» и «Таким, каким его сделали» — в проекте сразу", rules is { Grows: true, Pace: BodyPace.Quick, Begins: BodyBeginning.AsMade } && File.Exists(file), rules.Describe());

        // food ready made: an item of the project's own; then any thing of the game
        var beer = _window.AddFood(FoodTemplate.All[0]);
        await Frames(3);
        var any = Of<ComboBox>(w, "food-any")!;
        var names = ((IEnumerable<string>)any.ItemsSource!).ToList();
        int bowl = names.FindIndex(n => n.Contains("Bowl"));
        any.SelectedIndex = bowl;
        await Until(() => ItemEdits.Load(project).FoodCount == 2, 5);
        await Frames(3);
        var items = ItemEdits.Load(project);
        var rows = w.GetLogicalDescendants().OfType<Grid>().Where(g => g.Tag is uint).ToList();
        PlainShot(w, "window_body_food.png");
        Check("«Готовое → Кружка пива» — свой предмет, миска игры — тоже еда; обе в списке окна",
            beer != null && items.FoodOf(beer.Id) is { Drink: true, Fat: 6 } && items.TitleOf(beer.Id) == "Кружка пива" && bowl >= 0 && rows.Count == 2 && rows.Any(r => Equals(r.Tag, beer.Id)) && items.Format == ItemEdits.CurrentFormat,
            $"еды {items.FoodCount}, строк {rows.Count}, вещей в списке {names.Count}");

        // the same among the numbers of the thing in the library
        _window.ShowItems(beer?.Id ?? 0);
        await Frames(4);
        var kind = Of<ComboBox>(_window.ItemPanel, "item-food");
        var fat = Of<NumericUpDown>(_window.ItemPanel, "item-food-fat");
        bool shown = kind?.SelectedIndex == 2 && fat?.Value == 6;
        await WindowShot("item_food.png");
        if (kind != null)
            kind.SelectedIndex = 1;
        await Until(() => ItemEdits.Load(project).FoodOf(beer!.Id)?.Drink == false, 5);
        await Frames(3);
        Check("в библиотеке у вещи — «Еда и питьё»: было питьё, стало едой, окно следом",
            shown && ItemEdits.Load(project).FoodOf(beer!.Id) is { Drink: false, Fat: 6 } && w.GetLogicalDescendants().OfType<Grid>().First(g => Equals(g.Tag, beer.Id)).GetLogicalDescendants().OfType<ComboBox>().First().SelectedIndex == 0,
            $"в панели {kind?.SelectedIndex}, жира {fat?.Value}");

        // the four for a creature: the look and the numbers; for the player's character — the look alone
        _window.NewStartRoom();
        await WaitLevel(90);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        var doc = _window.Document!;
        var man = _window.OpenedLevel!.Markers.FirstOrDefault(m => m.Look?.RaceId == 1 && m.Record is { } r && !doc.IsHero(r));
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : [])).FirstOrDefault(c => Equals(c.Tag, tag));
        if (man?.Record is not { } creature)
            Check("телосложение существа", false, "в комнате нет человека");
        else
        {
            _window.SetSelection([man]);
            await Frames(4);
            Field<ComboBox>("body-type")!.SelectedIndex = 1 + (int)BodyKind.Large;
            await Until(() => BodyTypes.Exactly(BodyBuild.Read(doc.CharacterOf(creature)!)!.Value)?.Kind == BodyKind.Large, 10);
            await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
            await Frames(6);
            uint number = RuleEdits.NumberOf(creature);
            var being = RuleEdits.LoadAll(project).SelectMany(s => s.Rules).FirstOrDefault(r => r.IsBeing);
            var p = BodyTypes.Of(BodyKind.Large).Powers;
            await WindowShot("creature_large.png");
            Check("«Телосложение: Крупный» — существо и выглядит так, и числа его такие",
                number != 0 && being != null && being["health"] == p.Health && being["strength"] == p.Strength && being["balance"] == p.Balance && being["tempo"] == p.Tempo && Field<ComboBox>("body-type")?.SelectedIndex == 4,
                being == null ? "особых чисел нет" : $"{RuleEvents.Different(being)}; в списке {Field<ComboBox>("body-type")?.SelectedIndex}");
        }
        _window.SelectCharacter();
        await Frames(4);
        int before = RuleEdits.LoadAll(project).Sum(s => s.Rules.Count);
        Field<ComboBox>("body-type")!.SelectedIndex = 1 + (int)BodyKind.Strong;
        await Until(() => _window.PlayerHero is { } h && BodyTypes.Exactly(BodyBuild.Read(h.Record)!.Value)?.Kind == BodyKind.Strong, 10);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(4);
        await WindowShot("hero_strong.png");
        var said = Field<TextBlock>("hero-body-rules")?.Text ?? "";
        Check("у героя — «Сильный» и слова, что с этим телом он и начнёт; чисел ему не надо: они от тела", _window.PlayerHero != null && said.Contains("с этим телом") && RuleEdits.LoadAll(project).Sum(s => s.Rules.Count) == before, said);

        // what the module of the game gets, what a mod gets
        var globals = LevelObjects.Globals.Load(game);
        items = ItemEdits.Load(project);
        var foods = BodyRules.Foods(items, Hero.ThingsOf(game, ItemEdits.Build(game, project)), id => ItemCatalog.Title(globals, id));
        var lines = Encoding.GetEncoding(1251).GetString(rules.ForGame(foods, trial: true)!).Split('\n');
        project.ModBody = true;
        var content = ModBuilder.Collect(game, project);
        Check("в игру: быстро, начало как сделан, две еды, звёздочка ходит за мышью; в мод — тоже, но звёздочка стоит",
            lines.Contains("grow 1 4 2") && !lines.Any(l => l.StartsWith("start", StringComparison.Ordinal)) && lines.Contains("trial 1") && lines.Any(l => l == $"food {beer!.Id:x} 0.06 0 Кружка пива") && lines.Count(l => l.StartsWith("food ", StringComparison.Ordinal)) == 2 &&
            content.Body is { Pace: BodyPace.Quick } && Encoding.GetEncoding(1251).GetString(content.Body.ForGame()!).Contains("trial 0"),
            string.Join("; ", lines.Where(l => l.StartsWith("grow") || l.StartsWith("food"))));

        // off: all of it is the game's own
        Of<RadioButton>(w, "body-vanilla")!.IsChecked = true;
        await Until(() => !BodyRules.Load(project).Grows, 5);
        await Frames(2);
        Check("«Как в игре (ваниль)» — в игру не идёт ничего", BodyRules.With(null, BodyRules.Load(project), foods) == null && ModBuilder.Collect(game, project).Body == null, BodyRules.Load(project).Describe());
        w.Close();

        // (the numbers of a creature are in the project at once, the creature itself with the level: nobody has saved it, so they go when the level is opened anew - the user's point 87)
        int beings = RuleEdits.LoadAll(project).Sum(s => s.Rules.Count(r => r.IsBeing));
        _window.NewStartRoom();
        await WaitLevel(90);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        int left = RuleEdits.LoadAll(project).Sum(s => s.Rules.Count(r => r.IsBeing));
        Check("существо с особыми числами не сохранено с уровнем — уровень открыт заново, и чисел в проекте нет", beings > 0 && left == 0 && _window.Document is { Dirty: false }, $"было {beings}, осталось {left}");
    }
}
