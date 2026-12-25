using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The «Предметы» tab (0.9.0): the game's items read; a search finds the Stage Sword (G1085); its value and slash typed
/// in go into the project's items/items.json at once, ↺ takes one back; a level object of exanima01 leads to its item
/// («Свойства предмета…»); the test copy's objdb.rdb gets the change (the project is checked in the game). «＋ Положить в
/// уровень» puts the Falchion (assembled from parts) into the open level, Ctrl+Z takes it away (0.9.11).
/// </summary>
public sealed partial class SelfTest
{
    private async Task ItemChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game)
        {
            Check("вкладка «Предметы»", false, "нет проекта или игры");
            return;
        }
        _window.ShowItems();
        bool read = await Until(() => _window.ItemEntries != null, 30);
        var entries = _window.ItemEntries;
        Check("вкладка «Предметы»: предметы игры прочитаны", read && entries is { Count: > 1000 },
            $"{entries?.Count} предметов: оружие {entries?.Count(e => e.Kind == "оружие")}, одежда {entries?.Count(e => e.Kind == "одежда")}, " +
            $"щиты {entries?.Count(e => e.Kind == "щит")}");
        if (entries == null)
            return;

        // 1. the search finds the Stage Sword; choosing it shows its numbers
        _window.Palette.SearchText = "stage";
        await Frames(1);
        var rows = _window.ItemRows;
        var row = rows.FirstOrDefault(r => r.Entry.Id == 1085);
        if (row != null)
            _window.ShowItems(row.Entry.Id);
        await Frames(1);
        TextBox? Field(string key) => _window.ItemPanel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).FirstOrDefault(t => Equals(t.Tag, key));
        Check("поиск «stage» → Stage Sword (G1085), его числа справа", row != null && _window.ShownItem == 1085 && Field("value")?.Text == "0" && Field("weight")?.Text == "25",
            $"строк {rows.Count}: {string.Join("; ", rows.Take(3))}; цена {Field("value")?.Text}, вес {Field("weight")?.Text}, рубящий {Field("slash")?.Text}");

        // 2. typed numbers go into the project at once
        void Type(string key, string text)
        {
            if (Field(key) is not { } box)
                return;
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = box });
        }
        Type("value", "777");
        await Frames(2);
        Type("slash", "60");
        await Frames(2);
        var saved = ItemEdits.Load(project);
        bool marked = _window.Palette.Tiles.Any(t => t.Tag is MainWindow.ItemRow { Entry.Id: 1085, Changed: true } && t.Badge == "● ");
        Check("цена 777 и рубящий 60 — сразу в проекте (items/items.json), строка отмечена ●",
            saved.Get(1085, "value") == 777 && saved.Get(1085, "slash") == 60 && marked && Field("value")?.Text == "777",
            $"в файле: цена {saved.Get(1085, "value")}, рубящий {saved.Get(1085, "slash")}; отмечена {marked}");

        // 3. ↺ takes the slash back to the game's number
        var reset = _window.ItemPanel.Children.OfType<Grid>()
            .FirstOrDefault(g => g.Children.OfType<TextBox>().Any(t => Equals(t.Tag, "slash")))?.Children.OfType<Button>().FirstOrDefault();
        reset?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(3);
        saved = ItemEdits.Load(project);
        Check("↺ у «Рубящий» — снова как в игре (0), цена осталась", reset is { IsVisible: true } && saved.Get(1085, "slash") == null && saved.Get(1085, "value") == 777 &&
                                                                    Field("slash")?.Text == "0",
            $"в файле правок {saved.Count}; поле «Рубящий» {Field("slash")?.Text}");

        // 3a. own name and description (0.9.23): typed — at once in the project, the list shows the name, the search finds it
        TextBox? TextField(string key) => _window.ItemPanel.Children.OfType<StackPanel>().SelectMany(c => c.Children.OfType<TextBox>()).FirstOrDefault(t => Equals(t.Tag, key));
        string gameTitle = TextField("title")?.Text ?? "";
        if (TextField("title") is { } titleBox)
        {
            titleBox.Text = "Тренировочный меч";
            titleBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = titleBox });
        }
        await Frames(2);
        if (TextField("description") is { } descBox)
        {
            descBox.Text = "Тупой меч для сцены.\nНе режет.";
            descBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.Control, Source = descBox });
        }
        await Frames(2);
        saved = ItemEdits.Load(project);
        _window.Palette.SearchText = "тренировочный";
        await Frames(1);
        var named = _window.ItemRows;
        // the game has no Russian letters: the kit draws them in its copies, there is nothing to warn of (0.9.52)
        bool note = Eck.Core.Fonts.RussianLetters.Wanted(project) && Eck.Core.Fonts.RussianLetters.Problem(_window.Game!) == null &&
                    !_window.ItemPanel.Children.OfType<TextBlock>().Any(t => t.Text?.Contains("Русские буквы") == true);
        Check("своё название и описание — сразу в проекте, в списке и в поиске; русские буквы для них есть",
            gameTitle == "Stage Sword" && saved.TitleOf(1085) == "Тренировочный меч" && saved.DescriptionOf(1085) == "Тупой меч для сцены.\r\nНе режет." &&
            named.Count == 1 && named[0].ToString().StartsWith("● Тренировочный меч") && note && TextField("title")?.Text == "Тренировочный меч",
            $"в игре «{gameTitle}»; в файле «{saved.TitleOf(1085)}» / «{saved.DescriptionOf(1085)?.Replace("\r\n", " ⏎ ")}»; поиск: {string.Join("; ", named.Take(2))}; буквы {note}");
        _window.Palette.SearchText = "";
        await Frames(1);
        await WindowShot("window_items.png");

        // 3b. what a garment covers (0.9.49): the parts of the body of the Plate Helm; the chest typed in, ↺ gives it back; its physics
        _window.ShowItems(3);
        await Frames(2);
        TextBox? Cover(int part) => _window.ItemPanel.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault(t => Equals(t.Tag, $"part_{part}"));
        int boxes = Enumerable.Range(1, 18).Count(p => Cover(p) != null);
        string head = Cover(10)?.Text ?? "", chest = Cover(9)?.Text ?? "";
        if (Cover(9) is { } chestBox)
        {
            chestBox.Text = "25";
            chestBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = chestBox });
        }
        await Frames(3);
        int? covered = ItemEdits.Load(project).Get(3, "part_9");
        bool physics = _window.ItemPanel.GetLogicalDescendants().OfType<Button>().Any(b => Equals(b.Tag, "item-physics"));
        await WindowShot("window_item_body.png");
        (Cover(9)?.Parent as Grid)?.Children.OfType<Button>().FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(3);
        Check("«Что закрывает на теле»: у шлема 18 частей тела, голова 80 %; грудь 25 % — сразу в проекте, ↺ — как в игре; кнопка «Физика…»",
            boxes == 18 && head == "80" && chest == "0" && covered == 25 && ItemEdits.Load(project).Get(3, "part_9") == null && Cover(9)?.Text == "0" && physics,
            $"полей {boxes}, голова {head}, грудь {chest} → {covered} → {Cover(9)?.Text}; «Физика…» {physics}");

        // 4. a weapon of the open level leads to its game item
        _window.ShowAssets(false);
        await Frames(1);
        LevelObject? weapon = null;
        uint expected = 0;
        if (_window.OpenedLevel is { } level && _window.Document is { } doc)
        {
            var db = LevelObjects.Globals.Load(game).Database;
            foreach (var o in level.Objects)
            {
                uint id = o.Instance.UsesLevelTemplate
                    ? doc.LevelTemplates?.Part(o.Instance.TemplateId, RdbPart.Base) is { Length: >= 24 } b ? BitConverter.ToUInt32(b, 20) : 0
                    : o.Instance.UsesOtherBase ? 0 : o.Instance.TemplateId;
                if (id != 0 && db?.Part(id, RdbPart.Weapon) is { Length: ItemStats.WeaponPartSize })
                {
                    weapon = o;
                    expected = id;
                    break;
                }
            }
        }
        if (weapon != null)
        {
            _window.SelectEntry(weapon);
            await Frames(1);
            var go = _window.PropertyLines.OfType<Button>().FirstOrDefault(b => b.Content as string == "Свойства предмета…");
            go?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Frames(2);
            Check("оружие уровня → «Свойства предмета…» → его предмет игры", go != null && _window.ShownItem == expected,
                $"«{weapon.Label}» ({CharacterRecord.Code(weapon.Instance.Ref)}) → G{expected}; показан G{_window.ShownItem}");
        }
        else
            Check("оружие уровня → «Свойства предмета…» → его предмет игры", false, "в уровне нет оружия");

        // 5. the test copy gets objdb.rdb with the change
        var built = ItemEdits.Build(game, project).FirstOrDefault(b => b.Target.Equals(ItemEdits.Target));
        var after = built != null ? RdbDatabase.Parse(built.Data) : null;
        int? value = after?.Record(1085) is { } rec ? ItemStats.Read(rec, ItemStats.Find("value")!) : null;
        Check("F5: в тестовую копию идёт objdb.rdb с ценой 777 у Stage Sword", built?.Target.Equals(ItemEdits.Target) == true && value == 777,
            $"{built?.Target} ← {built?.SceneFile}, {built?.Data.Length:N0} байт; цена {value}");
        var texts = ItemEdits.Build(game, project).FirstOrDefault(b => b.Target.Equals(ItemEdits.StringsTarget));
        uint number = after?.Part(1085, RdbPart.Item) is { Length: >= 28 } part ? BitConverter.ToUInt32(part, ItemEdits.TitleAt) : 0;
        var library = texts != null ? RdbStrings.Parse(texts.Data) : null;
        int gameStrings = RdbStrings.Parse(game.Read(ItemEdits.StringsTarget)).Count;
        Check("F5: и objstrings.rdb — строки игры на месте, своё название новой строкой, предмет указывает на неё",
            library != null && number > gameStrings && library.Bytes(number) is { } bytes && GameText.Encode("Тренировочный меч")!.AsSpan().SequenceEqual(bytes) &&
            library.Count == gameStrings + 2,
            $"{texts?.Title}: строк {library?.Count} (в игре {gameStrings}), название — строка {number}");

        // 6. «＋ Положить в уровень» (0.9.11): the Falchion, a weapon the game assembles, into the open level — put
        //    together and painted as the game does it (0.9.46), lying on the floor, chosen; Ctrl+Z takes it away
        if (_window.Document is { } open)
        {
            _window.ShowItems(12);
            await Frames(2);
            int before = open.Instances.Count(i => i.Ref == 12), edits = open.Edits;
            var put = _window.ItemPanel.GetLogicalDescendants().OfType<Button>().FirstOrDefault(x => x.Content as string == "＋ Положить в уровень");
            put?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => open.Instances.Count(i => i.Ref == 12) > before, 20);
            await Until(() => _window.SelectedEntry is LevelObject, 10);
            var added = _window.SelectedEntry as LevelObject;
            var parts = _window.World.Items.Where(i => added != null && ReferenceEquals(i.Tag, added)).ToList();
            var (min, max) = parts.Count > 0
                ? (parts.Select(i => i.WorldBounds.Min).Aggregate(System.Numerics.Vector3.Min), parts.Select(i => i.WorldBounds.Max).Aggregate(System.Numerics.Vector3.Max))
                : (default, default);
            var size = max - min;
            int pieces = parts.Count == 1 ? parts[0].Model.Data?.NodeCount ?? 0 : 0;
            Check("«＋ Положить в уровень»: фальшион (собирается из деталей) — в уровне, собран и раскрашен, лежит, выбран",
                put is { IsEnabled: true } && added is { BuiltFromParts: true } && added.Instance.Ref == 12 && pieces >= 3 && open.Edits == edits + 1 &&
                parts[0].Model.Materials[0].Albedo?.Paint != null && size.Y < 20 && MathF.Max(size.X, size.Z) > 60,
                $"кнопка {(put == null ? "нет" : put.IsEnabled ? "есть" : "выключена")}; объект {added?.Label} ({added?.Model}); деталей {pieces}: " +
                $"{parts.FirstOrDefault()?.Model.Materials[0].Source}; размер {size.X:F0} × {size.Y:F0} × {size.Z:F0} см; правок {open.Edits - edits}; {_window.StatusText}");
            bool seen = false;
            if (added != null)
            {
                // the character camera: the new thing lies in front of the character, not under its feet
                var view = _window.View;
                seen = parts.Any(i => view.ToScreen((i.WorldBounds.Min + i.WorldBounds.Max) / 2) is { } on &&
                                      on.X > 0 && on.Y > 0 && on.X < view.Bounds.Width && on.Y < view.Bounds.Height &&
                                      ReferenceEquals(view.PickAt(on)?.Item.Tag, added));
                await Shot("item_put.png");
                // close up: the free camera at the chosen thing (numpad "."), then back to the character (Num 1)
                _window.FreeCameraHere();
                view.Frame(min, max, keepAngle: true, animate: false);
                await Frames(4);
                await Shot("item_put_close.png");
                view.ToCharacterCamera(animate: false);
                await Frames(2);
                _window.ShowAssets(false);
                await Frames(2);
                await WindowShot("window_item_put.png");
            }
            Check("положенный предмет виден: в виде от персонажа — на полу перед ним", seen,
                $"камера {(_window.View.FreeCamera ? "свободная" : "персонажа")}; центр предмета {(min + max) / 2}");
            _window.UndoEdit();
            await Frames(2);
            Check("Ctrl+Z убирает положенный предмет вместе с деталями",
                open.Instances.Count(i => i.Ref == 12) == before && !_window.World.Items.Any(i => added != null && ReferenceEquals(i.Tag, added)),
                $"фальшионов в уровне {open.Instances.Count(i => i.Ref == 12)} (было {before})");
        }
        else
            Check("«＋ Положить в уровень»", false, "уровень не открыт для правки");
        _window.ShowAssets(false);
        _window.Select(null);
    }
}
