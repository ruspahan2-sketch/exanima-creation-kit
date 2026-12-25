using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Rules;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The body of the player's character that grows, food, and the four bodies a creature can be given (0.9.64, the user's points 37, 39, 40): the window «Тело героя и еда», what
/// the properties of a creature and of a thing have of it.
/// </summary>
public sealed partial class MainWindow
{
    private BodyWindow? _bodyWindow;

    /// <summary>How the body of the player's character lives in the open project.</summary>
    public BodyRules ProjectBody() => BodyRules.Load(_project);

    /// <summary>Opens (or brings forward) the window «Тело героя и еда»; null when the game is not open.</summary>
    public BodyWindow? ShowBody()
    {
        if (_game == null)
        {
            _status.Text = "Игра не открыта — тела и вещи берутся из её файлов.";
            return null;
        }
        EnsureItems();
        if (_bodyWindow is { IsVisible: true })
        {
            _bodyWindow.Activate();
            return _bodyWindow;
        }
        _bodyWindow = new BodyWindow(ProjectBody(), new BodyWindowLinks(KeepBody, BodyPicture, ProjectFoods, SetFood, t => AddFood(t), id => ShowItems(id), FoodThings));
        if (Program.SelfTestDir != null)
        {
            _bodyWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            _bodyWindow.Position = new PixelPoint(-20000, -20000);
        }
        Ui.Quiet(_bodyWindow);
        _bodyWindow.Closed += (_, _) => _bodyWindow = null;
        _bodyWindow.Show(this);
        return _bodyWindow;
    }

    private void KeepBody(BodyRules rules)
    {
        try
        {
            rules.Save(EnsureProject());
            _status.Text = $"Развитие тела: {rules.Describe()}. В игру — по F5.";
            Log.Info("body", rules.Describe());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("body", "Развитие тела не сохранено", ex);
            _status.Text = "Развитие тела не сохранено: " + ex.Message;
        }
        RefreshSelectionPanel();
    }

    /// <summary>A man of a build in his loincloth, as the library draws its people.</summary>
    private Action BodyPicture(BodyBuild build, Action<Bitmap?> done)
    {
        var look = CharacterLook.Plain with { Build = build };
        return Pictured($"body|{build.Key}", library => StageScene.Body(library, _ => look, Outfit.Start), keep: true)(done);
    }

    // ---------------------------------------------------------------- food

    private IReadOnlyList<FoodRow> ProjectFoods() =>
        CurrentItemEdits()?.Items.Where(i => i.Food != null).Select(i => new FoodRow(i.Id, i.Title ?? ThingName(i.Id) ?? i.Name ?? $"G{i.Id}", i.Food!)).ToList() ?? [];

    /// <summary>«Кружка (Tankard)»: a thing of the game by its Russian word, when the kit has one.</summary>
    private string? ThingName(uint id)
    {
        if (_itemGlobals is not { } globals)
            return null;
        string title = ItemCatalog.Title(globals, id);
        return Core.Language.GameWords.Kit.Russian(title) is { } word ? $"{word} ({title})" : title;
    }

    private IReadOnlyList<(uint Id, string Title)> FoodThings()
    {
        var edits = CurrentItemEdits();
        return (_itemEntries ?? []).Where(e => e.Kind == "предмет").Select(e => (e.Id, edits?.TitleOf(e.Id) is { } own ? "★ " + own : $"{ThingName(e.Id)} · {e.Template} · G{e.Id}"))
            .OrderBy(t => !t.Item2.StartsWith('★')).ThenBy(t => t.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public void SetFood(uint id, ItemFood? food)
    {
        EnsureProject();
        if (CurrentItemEdits() is not { } edits || _itemGlobals is not { } globals)
            return;
        string title = edits.TitleOf(id) ?? ItemCatalog.Title(globals, id);
        if (edits.SetFood(id, ItemCatalog.Title(globals, id), food))
            SaveItemEdits(edits, food == null ? $"«{title}» — больше не еда" : $"«{title}»: {(food.Drink ? "питьё" : "еда")}, жира +{food.Fat:0.#} %");
        _bodyWindow?.RefreshFoods();
        if (_itemShown == id && _rightShows == RightSide.Library)
            ShowItem(id);
    }

    /// <summary>Food ready made: an item of the project's own like the template; null — it cannot be made.</summary>
    public OwnItem? AddFood(FoodTemplate template)
    {
        if (_itemGlobals is not { } globals || _game == null)
        {
            _status.Text = "Предметы игры ещё читаются — повторите через секунду.";
            return null;
        }
        var project = EnsureProject();
        if (CurrentItemEdits() is not { } edits)
            return null;
        try
        {
            var own = template.Add(project, globals, edits);
            SaveItemEdits(edits, $"Свой предмет «{edits.TitleOf(own.Id)}» (G{own.Id})");
            FollowOwnItems();
            _bodyWindow?.RefreshFoods();
            return own;
        }
        catch (ArgumentException ex)
        {
            _status.Text = "Еда не сделана: " + ex.Message;
            return null;
        }
    }

    /// <summary>What a thing is as food, among its numbers in the library.</summary>
    private void AddFoodControls(uint id, ItemEdits edits)
    {
        _itemPanel.Children.Add(Ui.Text("Еда и питьё", 14, Ui.Accent, FontWeight.SemiBold));
        var food = edits.FoodOf(id);
        var form = new Form();
        var kind = Fields.Choice(["Нельзя съесть", "Еда", "Питьё"], food == null ? 0 : food.Drink ? 2 : 1,
            k => SetFood(id, k == 0 ? null : new ItemFood { Fat = food?.Fat ?? new ItemFood().Fat, Drink = k == 2 }));
        kind.Tag = "item-food";
        form.Row("Можно съесть", kind, "В игре: двойной щелчок по вещи в сумке или перетащить её на себя. Вещь исчезает, герой прибавляет в весе («Тело героя и еда»)");
        if (food != null)
        {
            var fat = Fields.Number(food.Fat, 0, ItemFood.MostFat, 1, v => SetFood(id, new ItemFood { Fat = v, Drink = food.Drink }));
            fat.Tag = "item-food-fat";
            form.Row("Жира, %", fat, "Сколько жира даёт: % всего пути от худого до толстого. Кружка пива — 6, мешок припасов — 25");
        }
        _itemPanel.Children.Add(form);
        if (food != null && !ProjectBody().Grows)
            _itemPanel.Children.Add(Ui.Text("Развитие тела в проекте выключено («Редакторы → Тело героя и еда…»): в игре это обычная вещь.", 12, Ui.Bad));
    }

    // ---------------------------------------------------------------- the body of a creature

    /// <summary>One of the four bodies: how he looks and — a creature — what he can do (its «Особые числа»). The player's character can what his body can by itself.</summary>
    public void SetBodyType(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, BodyType type)
    {
        var record = doc.CharacterOf(creature)!;
        var build = BodyBuild.Read(record)!.Value with { Fat = type.Fat, Soft = type.Soft };
        doc.SetCharacter(creature, build.Write(record), $"{type.Title} «{marker.Title}»");
        if (doc.IsHero(creature))
            return;
        var p = type.Powers;
        foreach (var (key, value) in new[] { ("health", p.Health), ("speed", p.Speed), ("tempo", p.Tempo), ("strength", p.Strength), ("balance", p.Balance) })
            SetBeing(creature, marker.Title, key, value);
        _status.Text = $"«{marker.Title}» — {type.Title.ToLower(System.Globalization.CultureInfo.CurrentCulture)}: здоровье ×{p.Health:0.##}, скорость ×{p.Speed:0.##}, сила ×{p.Strength:0.##}. Числа — ниже, «Особые числа»; действуют в игре (F5) и в моде.";
    }

    /// <summary>What becomes of the hero's body in the game, under what he is now.</summary>
    private void AddHeroBodyRules()
    {
        var rules = ProjectBody();
        var line = Ui.Text(!rules.Grows ? "В игре его тело не меняется." : rules.Begins == BodyBeginning.Frail
            ? "Игру он начинает хилым, какое бы тело ни было выбрано здесь: дальше оно растёт от боёв, движения и еды."
            : "Игру он начинает с этим телом: дальше оно растёт от боёв, движения и еды.", 12, rules is { Grows: true, Begins: BodyBeginning.Frail } ? Ui.Accent : Ui.Dim);
        line.Tag = "hero-body-rules";
        _properties.Children.Add(line);
        var open = Ui.Button("Тело героя и еда…", () => ShowBody(), "Растёт ли тело, с какого он начинает, что умеет каждое из четырёх тел, что можно съесть");
        open.Tag = "hero-body-open";
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 2, 0, 6);
        _properties.Children.Add(open);
    }
}
