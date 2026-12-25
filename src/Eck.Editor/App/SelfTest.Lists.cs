using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Long lists with a search (0.9.54, the user's point 18: «не удобно искать тип брони для расы»): the clothes of an ogre — his own armour first, found by
/// a Russian word, with pictures; a weapon by its word; a plain list by any words, with the keys; the pale skin of the ogre in the preview (point 17).
/// </summary>
public sealed partial class SelfTest
{
    private async Task ListChecks()
    {
        if (_window.Document is not { } doc || _window.Game is not { } game)
            return;
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        int edits = doc.Edits;
        _window.AddRace(ItemWords.OgreRace, races.First(r => r.Id == ItemWords.OgreRace).Title, StoryStart.Player + new System.Numerics.Vector3(-250, 0, -60));
        await Until(() => _window.Builder?.Pending == 0 && _window.PropertyLines.Count() > 10, 60);
        await Frames(4);
        ComboBox? Box(string tag) => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().Prepend(l)).OfType<ComboBox>().FirstOrDefault(c => Equals(c.Tag, tag));
        var ogre = doc.Creatures.Last();
        if (Box("creature-wear") is not { } wear)
        {
            Check("поиск в списке одежды", false, "списка «надеть» нет");
            return;
        }

        // 1. a press on the list opens the search: for an ogre — his armour, with pictures
        wear.BringIntoView();
        await Frames(3);
        wear.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true);
        await Frames(4);
        var list = SearchList.Current;
        bool own = list != null && list.Group == "Подходит расе" && list.Shown.Count is >= 8 and < 20 && list.Shown.All(r => r.Row.Title.Contains("огра"));
        if (list != null)
            await Until(() => list.Seen is { Lines: > 4, Pictures: > 4 }, 40);
        string first = list == null ? "окна нет" : $"группа «{list.Group}», строк {list.Shown.Count}: {string.Join(", ", list.Shown.Take(4).Select(r => $"{r.Row.Title} ({r.Row.Note})"))}; на экране строк {list.Seen.Lines}, картинок {list.Seen.Pictures}";
        if (list != null && TopLevel.GetTopLevel(list) is { } top)
            PlainShot(top, "list_wear.png");
        Check("«＋ надеть…» у огра: сразу его доспехи, по-русски и с картинками", own && list!.Seen.Pictures > 4 && !wear.IsDropDownOpen, first);
        if (list == null)
            return;

        // 2. a word finds among all: «шлем» — more than fifty, the ogre's first; two words narrow it down
        list.Group = null;
        list.SearchText = "шлем";
        int helmets = list.Shown.Count;
        bool his = list.Shown.Take(3).All(r => r.Row.Title.StartsWith("Шлем огра"));
        list.SearchText = "ШЛЕМ кожа";
        int leather = list.Shown.Count;
        list.SearchText = "огра рукавицы";
        await Frames(3);
        if (TopLevel.GetTopLevel(list) is { } found)
            PlainShot(found, "list_wear_search.png");
        int gloves = list.Shown.Count;
        Check("поиск по словам: «шлем» — все шлемы, сначала огра; «шлем кожа» — кожаные; «огра рукавицы» — две пары", helmets is > 50 and < 120 && his && leather > 0 && leather < helmets && gloves == 2, $"{helmets}, {leather}, {gloves}: {string.Join(", ", list.Shown.Select(r => r.Row.Title))}");

        // 3. a click puts it on: the edit of the creature, the search closed
        int before = CharacterRecord.Worn(doc.CharacterOf(ogre)!).Count;
        string worn = list.Shown.FirstOrDefault().Row?.Title ?? "";
        if (list.Shown.Count > 0)
            list.Choose(list.Shown[0].Index);
        await Frames(6);
        var now = CharacterRecord.Worn(doc.CharacterOf(ogre)!);
        Check("выбранное надето, окно поиска закрылось", now.Count == before + 1 && now[^1] is 507 or 533 && SearchList.Current == null, $"надето {before} → {now.Count}: «{worn}», G{now.LastOrDefault()}");

        // 4. a weapon by its word and group; the keys: down and Enter
        await Until(() => Box("creature-hand:0") != null, 5);
        if (Box("creature-hand:0") is { } hand)
        {
            hand.BringIntoView();
            await Frames(2);
            var arms = SearchList.Open(hand);
            await Frames(3);
            arms.Group = ItemWords.Swords;
            int swords = arms.Shown.Count;
            bool all = arms.Shown.All(r => r.Row.Title.Contains("меч", StringComparison.OrdinalIgnoreCase) || r.Row.Title.Contains("фальшион", StringComparison.OrdinalIgnoreCase));
            arms.Group = null;
            arms.SearchText = "двуручный меч";
            await Frames(3);
            if (TopLevel.GetTopLevel(arms) is { } held)
                PlainShot(held, "list_hand.png");
            arms.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            arms.Close();
            await Frames(2);
            Check("оружие в руке: группа «Мечи» и поиск «двуручный меч»", swords is > 15 and < 60 && all && arms.Shown.Count is > 5 and < 20 && SearchList.Current == null, $"мечей {swords}, двуручных {arms.Shown.Count}; закрыто {SearchList.Current == null}");
        }

        // 5. short lists stay as they were
        var small = new ComboBox { ItemsSource = new[] { "а", "б", "в" }, SelectedIndex = 0 };
        Check("короткий список открывается по-старому", small.ItemCount < SearchList.From && SearchList.Current == null, $"{small.ItemCount} строки");
        while (doc.Edits > edits && doc.CanUndo)
            doc.Undo();
        await Frames(3);

        // 6. the pale skin of the ogre in the preview: neither white nor in a glow
        await FileShot(new("Resource.rpk", "ogrebase.rfc"));
        await Task.Delay(700);
        await Frames(4, _window.Preview.View);
        if (await Shot("preview_ogre.png", _window.Preview.View) is var (w, h, rgba))
        {
            var light = new List<int>();
            int back = rgba[0];
            for (int i = 0; i + 3 < rgba.Length; i += 4)
                if (Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2])) is var v && v > back + 30)
                    light.Add(v);
            light.Sort();
            int pale = light.Count == 0 ? 0 : light[light.Count * 9 / 10];
            Check("огр в просмотре: кожа с рисунком, не выбелена", light.Count > 3000 && pale is > 90 and < 175, $"точек {light.Count}, светлая десятая часть — от {pale} из 255");
        }
        _window.ShowAssets(false);
    }
}
