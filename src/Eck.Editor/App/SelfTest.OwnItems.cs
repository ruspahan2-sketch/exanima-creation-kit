using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Items of the project's own (spec §7.1, 0.9.49): a falchion copied by the button and named, held in both hands, with
/// another blade and a dye, put into the level and into a creature's hand; a goblet with an own model; neither goes out of
/// the project while a level has it; Ctrl+Z and the removal leave everything as it was.
/// </summary>
public sealed partial class SelfTest
{
    private async Task OwnItemChecks()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder || _window.Game is not { } game)
        {
            Check("свои предметы", false, "нет уровня");
            return;
        }
        var before = _window.Project;
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Свои предметы"), "Свои предметы", game.Install);
        _window.UseProject(project);
        var written = doc.Write();
        int start = doc.Edits;
        T? Field<T>(string tag) where T : Control => _window.ItemPanel.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        IReadOnlyList<MainWindow.ItemRow> Rows() => _window.ItemRows;
        void Press(string tag) => Field<Button>(tag)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Type(TextBox? box, string text, KeyModifiers with = KeyModifiers.None)
        {
            if (box == null)
                return;
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = with, Source = box });
        }
        async Task Settled()
        {
            await Frames(2);
            await Until(() => !_window.OwnModelsBusy && builder.Pending == 0, 30);
            await Frames(2);
        }
        ItemEdits Saved() => ItemEdits.Load(project);
        byte[]? Part(uint id, uint part) => _window.Globals?.Database.Part(id, part);
        RenderItem? Shown(object tag) => _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, tag));

        // 1. the button makes a copy with the project's own number, first in the list, its name ready to be typed over
        const uint falchion = 12;
        _window.ShowItems(falchion);
        await Until(() => _window.ItemEntries != null && _window.ShownItem == falchion, 30);
        Press("own-item-new");
        await Until(() => _window.ShownItem >= ItemEdits.FirstOwn, 10);
        await Settled();
        uint sword = _window.ShownItem;
        var title = Field<TextBox>("title");
        var first = Rows().FirstOrDefault();
        Check("«＋ Свой предмет из этого»: копия фальшиона под номером проекта — первая в списке, название выделено",
            Saved().OwnOf(sword) is { From: falchion } && sword == ItemEdits.FirstId(project) && first?.Entry.Id == sword && first.ToString().StartsWith("★ Falchion 2") &&
            title is { Text: "Falchion 2", SelectedText: "Falchion 2" } && Part(sword, RdbPart.Weapon)?.AsSpan().SequenceEqual(Part(falchion, RdbPart.Weapon)) == true,
            $"G{sword}; строка «{first}»; поле «{title?.Text}», выделено «{title?.SelectedText}»; {_window.StatusText}");
        if (Saved().OwnOf(sword) == null)
        {
            _window.UseProject(before);
            return;
        }

        // 2. its name and description
        Type(title, "Moon Blade");
        await Settled();
        Type(Field<TextBox>("description"), "A blade that remembers the moon. [sq]", KeyModifiers.Control);
        await Settled();
        Type(Field<TextBox>("slash"), "120");
        await Settled();
        var saved = Saved();
        Check("название, описание и рубящий 120 — только у своего предмета, фальшион игры прежний",
            saved.TitleOf(sword) == "Moon Blade" && saved.DescriptionOf(sword)?.StartsWith("A blade that") == true && saved.Get(sword, "slash") == 120 && saved.Get(falchion, "slash") == null &&
            _window.ItemEntries!.First(e => e.Id == sword).Title == "Moon Blade" && _window.ItemEntries!.First(e => e.Id == falchion).Title == "Falchion" && Rows().Any(r => r.ToString().StartsWith("★ Moon Blade")),
            $"«{saved.TitleOf(sword)}», рубящий {saved.Get(sword, "slash")}; в списке «{Rows().FirstOrDefault()}»");

        // 3. the kind: held in both hands; the source's one is no change
        uint KindNow() => WeaponKinds.Of(Part(sword, RdbPart.Weapon));
        uint was = KindNow();
        void Kind(uint code)
        {
            if (Field<ComboBox>("own-item-kind") is { } box)
                box.SelectedIndex = WeaponKinds.All.ToList().FindIndex(k => k.Code == code);
        }
        Kind(0x421);
        await Until(() => KindNow() == 0x421, 10);
        await Settled();
        uint two = KindNow();
        var kept = Saved().OwnOf(sword)?.Kind;
        Kind(was);
        await Until(() => KindNow() == was, 10);
        await Settled();
        Check("«Тип и хват»: длинный меч двумя руками — и обратно; исходный тип правкой не считается", was == 0x011 && two == 0x421 && kept == 0x421 && Saved().OwnOf(sword)?.Kind == null,
            $"0x{was:X3} → 0x{two:X3} (в файле 0x{kept:X3}) → 0x{KindNow():X3}");

        // 4. in the level: put by the button, put together of its pieces, named by its own name
        _window.ItemPanel.Children.OfType<WrapPanel>().SelectMany(p => p.Children).OfType<Button>().FirstOrDefault(b => b.Content as string == "＋ Положить в уровень")?
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => _window.SelectedEntry is LevelObject o && o.Instance.Ref == sword && Shown(o) != null, 20);
        await Settled();
        var lies = _window.SelectedEntry as LevelObject;
        var model0 = lies == null ? null : Shown(lies)?.Model;
        Check("«＋ Положить в уровень»: свой меч лежит в уровне под своим именем, собран из деталей",
            lies is { BuiltFromParts: true, Label: "Moon Blade" } && lies.Instance.Ref == sword && doc.Edits == start + 1 && model0?.Data?.NodeCount >= 3,
            $"«{lies?.Label}» ({lies?.Model}), деталей {model0?.Data?.NodeCount}; {_window.StatusText}");

        // 5. the look: another blade and a dye — in the picture of the tab and in the level at once
        _window.ShowItems(sword);
        await Until(() => _window.Stage?.Scene != null, 20);
        var picture0 = _window.Stage?.Scene;
        var recipe = FactoryRecipe.Load(game, _window.Globals!.Database.Model(sword)!)!;
        int blade = recipe.Parts.ToList().FindIndex(p => p.Name == "Blade");
        ForgedWeapon Look() => Forge.Look(recipe, Part(sword, RdbPart.Weapon)!, Scene.WorldBuilder.ExampleSeed(sword));
        var look0 = Look();
        int other = look0.Choices[blade] == 1 ? 2 : 1;
        if (Field<ComboBox>($"look-piece:{blade}") is { } blades)
            blades.SelectedIndex = other;
        await Until(() => Look().Choices[blade] == other, 10);
        await Settled();
        if ((Field<Button>("look-dye:1")?.Flyout as Flyout)?.Content is DyePalette palette)
            palette.Pick(0xE4);
        await Until(() => Look().Materials[1].Colour == 0xE4, 10);
        await Settled();
        await Until(() => _window.Stage?.Scene is { } s && !ReferenceEquals(s, picture0), 20);
        var model1 = lies == null ? null : Shown(lies)?.Model;
        var look1 = Look();
        Check("«Вид» своего предмета: другой клинок и краска рукояти — на картинке и на мече в уровне сразу; рубящий 120 остался",
            look1.Choices[blade] == other && look1.Materials[1].Colour == 0xE4 && !look1.Example && Saved() is { } s2 && s2.OwnOf(sword)?.Look != null && s2.Get(sword, "slash") == 120 &&
            model1 != null && !ReferenceEquals(model1, model0) && _window.Stage?.Scene is { } picture1 && !ReferenceEquals(picture1, picture0) &&
            Part(falchion, RdbPart.Weapon)!.AsSpan().IndexOf(Part(sword, RdbPart.Weapon)!.AsSpan(0x50, 16)) < 0,
            $"клинок {look0.Choices[blade]} → {look1.Choices[blade]}, краска {look0.Materials[1].Colour} → {look1.Materials[1].Colour}; модель в уровне {(ReferenceEquals(model1, model0) ? "прежняя" : "новая")}; в окошке справа {(_window.Stage?.Scene == null ? "ничего" : ReferenceEquals(_window.Stage.Scene, picture0) ? "прежний" : "новый")}");

        // 6. in a creature's hand
        var marker = _window.OpenedLevel!.Markers.FirstOrDefault(m => m.Record is { HasPose: false } r && doc.CharacterOf(r) is { } c && CharacterRecord.IsValid(c) && m.Hands.Any(h => h != 0));
        if (marker?.Record is { } person)
        {
            _window.ShowAssets(false);
            _window.Select(_window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, marker)));
            await Frames(2);
            var hand = _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<ComboBox>()).FirstOrDefault(c => Equals(c.Tag, "creature-hand:0"));
            var offers = (hand?.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
            int mine = offers.FindIndex(o => o.Contains("Moon Blade"));
            if (hand != null && mine > 0)
                hand.SelectedIndex = mine;
            await Until(() => marker.Hands.Contains(sword), 10);
            await Settled();
            bool inHand = _window.World.Items.Any(i => ReferenceEquals(i.Tag, marker) && i.Model.Path.Entry.Contains("Falchion", StringComparison.OrdinalIgnoreCase));
            // a shield beside a weapon for both hands: said that they do not go together
            TextBlock? Hands() => _window.PropertyLines.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, "creature-hands"));
            bool quiet = Hands() == null;
            int edits6 = doc.Edits;
            doc.SetCharacter(person, CharacterRecord.WithHand(CharacterRecord.WithHand(doc.CharacterOf(person)!, 0, 47), 1, 80), "двуручный меч и щит");
            await Until(() => Hands() != null, 5);
            string clash = Hands()?.Text ?? "";
            while (doc.Edits > edits6)
                _window.UndoEdit();
            await Settled();
            Check("двуручное оружие и щит у одного существа — предупреждение; с одноручным его нет", quiet && clash.Contains("двумя руками") && Hands() == null, $"«{clash}»");
            Check("«В руке» у существа: в списке всё оружие игры, собираемое из деталей тоже, и свой меч; выбран — уровень хранит его по номеру",
                offers.Count > 200 && offers.Any(o => o.StartsWith("Falchion")) && marker.Hands.Contains(sword) && ItemEdits.CountIn(doc.File, sword) == 2 && inHand,
                $"в списке {offers.Count}, свой — {mine}-й; «{marker.Title}»: в руках {string.Join(", ", marker.Hands.Select(CharacterRecord.Code))}; в уровне {ItemEdits.CountIn(doc.File, sword)}; видно {inHand}: " +
                string.Join(", ", _window.World.Items.Where(i => ReferenceEquals(i.Tag, marker)).Select(i => i.Model.Path.Entry).Distinct()));
        }
        else
            Check("«В руке» у существа: свой меч", false, "подходящего существа нет");

        // 7. a goblet with a model of one's own
        var shape = OwnModels.AddShape(game, project, ShapeSizes.Default(ShapeKind.Column) with { Width = 14, Height = 22, Depth = 14 }, null, null, "Кубок");
        _window.UseProject(null);
        _window.UseProject(project);
        await Settled();
        uint goblet = _window.ItemEntries!.First(e => e.Title == "Goblet" && e.Model?.StartsWith('@') == false).Id;
        _window.ShowItems(goblet);
        await Until(() => _window.ShownItem == goblet, 10);
        Press("own-item-new");
        await Until(() => _window.ShownItem != goblet, 10);
        await Settled();
        uint cup = _window.ShownItem;
        int offered = Field<ComboBox>("own-item-model")?.ItemCount ?? 0;
        if (Field<ComboBox>("own-item-model") is { } models)
            models.SelectedIndex = 1;
        await Until(() => Saved().OwnOf(cup)?.Model == shape.Name, 10);
        await Until(() => _window.Stage?.Scene != null, 20);
        _window.AddItemToLevel(cup);
        await Until(() => _window.SelectedEntry is LevelObject o && o.Instance.Ref == cup && Shown(o) != null, 20);
        await Settled();
        var stands = _window.SelectedEntry as LevelObject;
        var size = stands != null && Shown(stands) is { } seen ? seen.Model.BoundsMax - seen.Model.BoundsMin : default;
        var content = ItemEdits.Build(game, project);
        Check("кубок со своей моделью: выбрана из списка, видна в уровне; в копию игры — запись предмета и модель в Objects.rpk",
            offered == 2 && cup == sword + 1 && Vector3.Distance(size, new Vector3(14, 22, 14)) < 0.2f && content.Count == 3 &&
            content.Any(b => b is { Adds: true } && b.Target.Package == LevelObjects.Library && b.Target.Entry == shape.Name),
            $"в списке моделей {offered}; G{cup} «{stands?.Label}», размер {size}; в игру: {string.Join(", ", content.Select(b => b.Target))}");
        _window.ShowItems(sword);
        await Until(() => _window.Stage?.Scene != null, 20);
        await Frames(3);
        await WindowShot("window_own_item.png");
        _window.ShowItems(cup);
        await Until(() => _window.Stage?.Scene != null, 20);
        await Frames(3);
        await WindowShot("window_own_item_model.png");

        // 8. while a level has it, it stays; then it goes, and nothing is left of it
        Press("own-item-remove");
        await Settled();
        bool refused = Saved().OwnOf(cup) != null && _window.StatusText.Contains("Сначала уберите");
        string why = _window.StatusText;
        while (doc.Edits > start && doc.CanUndo)
            _window.UndoEdit();
        await Settled();
        _window.ShowItems(cup);
        await Settled();
        Press("own-item-remove");
        await Until(() => Saved().OwnOf(cup) == null, 10);
        _window.ShowItems(sword);
        await Settled();
        Press("own-item-remove");
        await Until(() => Saved().OwnCount == 0, 10);
        await Settled();
        Check("свой предмет из проекта не убрать, пока он в уровне; потом — вместе с правками, уровень байт в байт прежний",
            refused && Saved() is { OwnCount: 0, Count: 0 } && _window.ItemEntries!.All(e => e.Id < ItemEdits.FirstOwn) && game.OwnItems == null && _window.ShownItem == falchion &&
            doc.Write().AsSpan().SequenceEqual(written) && !File.Exists(ItemEdits.PathIn(project)),
            $"{why}; своих осталось {Saved().OwnCount}, правок {Saved().Count}; показан G{_window.ShownItem}; уровень {(doc.Write().AsSpan().SequenceEqual(written) ? "прежний" : "другой")}");
        _window.UseProject(before);
        await Settled();
        _window.ShowAssets(false);
        _window.Select(null);
    }
}
