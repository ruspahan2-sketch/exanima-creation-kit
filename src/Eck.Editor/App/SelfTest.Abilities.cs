using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfi;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Powers;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Abilities of the project's own (0.9.52, §8): a ready one taken, blocks added, linked with the mouse and changed, a fault named, the icon chosen,
/// the ability given to a creature and followed into another tree, its node in the tree of powers, what F5 and the mod get, everything undone.
/// </summary>
public sealed partial class SelfTest
{
    private async Task AbilityChecks()
    {
        if (_window.Document is not { } doc || _window.Game is not { } game || _window.Project is not { } project)
        {
            Check("свои способности", false, "нет уровня или проекта");
            return;
        }
        var written = doc.Write();
        if (_window.ShowAbilities() is not { } w)
        {
            Check("свои способности", false, "окно не открылось");
            return;
        }
        await Frames(3);
        T? Field<T>(string tag) where T : Control => w.Panel.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        OwnAbility Saved(uint key) => AbilityEdits.Load(project).First(a => AbilityEdits.Same(a.Identity, key));

        // 1. a ready one: in the project, in the list, its blocks drawn
        int had = w.Abilities.Count;
        var a = w.New(AbilityTemplates.All.First(t => t.Key == "dash"));
        await Frames(4);
        uint key = a?.Identity ?? 0;
        Check("«＋ Новая способность → Рывок с ударом»: файл в проекте, пять блоков со стрелками, замечаний нет",
            a != null && w.Abilities.Count == had + 1 && File.Exists(AbilityEdits.PathOf(project, a)) && w.Canvas.DrawnBoxes == 5 && w.Canvas.DrawnArrows == 4 && w.ProblemsText == "Замечаний нет." &&
            AbilityEdits.IsOwn(key) && a.Slot >= 3,
            $"ключ {key:X}, ячейка {a?.Slot}, блоков {w.Canvas.DrawnBoxes}, стрелок {w.Canvas.DrawnArrows}; «{w.ProblemsText}»; {w.StateText}");
        if (a == null)
            return;
        PlainShot(w, "window_ability.png");

        // 2. a number changed, a block put after the chosen one, an arrow pulled with the mouse
        var hurt = a.Nodes.First(n => n.Kind == "hurt");
        w.ChooseNode(hurt.Id);
        await Frames(2);
        if (Field<NumericUpDown>("block-strength") is { } strength)
        {
            strength.Focus();
            strength.Value = 35;
            w.Canvas.Focus();
        }
        await Until(() => hurt["strength"] == 35, 5);
        var wait = w.AddAfter("wait");
        await Frames(3);
        PlainShot(w, "window_ability_block.png");
        bool between = wait != null && hurt.Next == wait.Id && a.Node(wait.Next)?.Kind == "push";
        var chance = w.AddAt("chance", new Point(330, 60));
        await Frames(2);
        if (chance != null)
            AbilityDrag(w, w.Canvas.ScreenOfWay(chance.Id, second: true), w.Canvas.ScreenOf(wait!.Id));
        await Frames(2);
        Check("число блока — из поля; новый блок встал между выбранным и следующим; красная стрелка протянута мышью от точки под блоком к другому",
            Saved(key).Node(hurt.Id)!["strength"] == 35 && between && chance != null && Saved(key).Node(chance.Id)?.Other == wait!.Id,
            $"урон {Saved(key).Node(hurt.Id)!["strength"]}, между {between}, «нет» ведёт к {chance?.Other} (ждали {wait?.Id}); {w.StateText}");

        // 3. a box dragged; a ring without a pause named and kept out of the game; undone
        var box = w.Canvas.ScreenOf(chance!.Id);
        float was = chance.X;
        AbilityDrag(w, box, box + new Vector(60, 0));
        await Frames(2);
        bool moved = Saved(key).Node(chance.Id)!.X > was + 20;
        w.Link(hurt.Id, false, a.Nodes.First(n => n.Kind == "target").Id);
        bool named = w.ProblemsText.StartsWith("Ошибка: Блоки ходят по кругу") && AbilityEdits.Ready([w.Ability!]).Count == 0;
        w.Undo();
        await Frames(2);
        Check("блок передвинут мышью; круг без паузы назван ошибкой и в игру не идёт; Ctrl+Z возвращает связь",
            moved && named && w.Ability!.Node(hurt.Id)!.Next == wait!.Id && AbilityEdits.Ready([w.Ability!]).Count == 1, $"передвинут {moved}, назван {named}, после отмены ведёт к {w.Ability!.Node(hurt.Id)!.Next}; «{w.ProblemsText}»");

        // 4. the icon: from the game's (28 of them), then a picture of one's own
        var icons = await w.Icons();
        w.ShowPage(false);
        await Frames(2);
        // what opens at the buttons, as it is seen
        if (Field<Button>("ability-icon")?.Flyout is Flyout { Content: Control tiles } picker)
        {
            picker.ShowAt(Field<Button>("ability-icon")!);
            await Until(() => tiles.GetLogicalDescendants().OfType<Image>().Count() == 28, 10);
            await Frames(2);
            if (TopLevel.GetTopLevel(tiles) is { } root && root != (TopLevel)w)
                PlainShot(root, "ability_icons.png");
            picker.Hide();
        }
        foreach (var (word, shot) in new[] { ("＋ Блок ▾", "ability_blocks.png"), ("＋ Новая способность ▾", "ability_new.png") })
            if (w.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content, word)) is { Flyout: MenuFlyout menu } opener)
            {
                menu.ShowAt(opener);
                await Frames(2);
                var first = menu.Items.OfType<MenuItem>().First();
                if (first.Items.Count > 0)
                    first.IsSubMenuOpen = true;
                await Frames(3);
                if (TopLevel.GetTopLevel(first) is { } root && root != (TopLevel)w)
                    PlainShot(root, shot);
                if (first.Items.OfType<MenuItem>().FirstOrDefault() is { } inner && TopLevel.GetTopLevel(inner) is { } sub && sub != (TopLevel)w)
                    PlainShot(sub, shot.Replace(".png", "_sub.png"));
                menu.Hide();
                await Frames(1);
            }
        w.Edit(x => x.Icon = "power:10E");
        var file = Path.Combine(_dir, "ability_icon.png");
        var paint = new byte[96 * 64 * 4];
        for (int i = 0; i < paint.Length; i += 4)
            (paint[i], paint[i + 1], paint[i + 2], paint[i + 3]) = (220, 40, 30, 255);
        File.WriteAllBytes(file, Eck.Core.Export.TextureExport.EncodePng(paint, 96, 64));
        w.UsePicture(file);
        await Frames(3);
        var made = AbilityEdits.Icon(game, project, w.Ability!);
        int middle = (256 * 512 + 256) * 4;
        Check("значок: 28 картинок игры на выбор; своя картинка скопирована в проект и стала круглой",
            icons.Count == 28 && w.IconCount == 28 && w.Ability!.Icon == "abilities/icons/ability_icon.png" && File.Exists(project.ScenePath(w.Ability.Icon)) && made[middle] == 220 && made[0] == 0,
            $"картинок {icons.Count}, значок «{w.Ability!.Icon}», середина {made[middle]}, угол {made[0]}; {w.StateText}");

        // 5. given to a creature; another kind keeps it, another tree takes it along
        var creature = doc.Creatures.First(c => doc.CharacterOf(c) is { } r && CreatureAi.WhyNoPowers(r) == null && CreatureAi.Traits(r) != null);
        List<uint> Bar() => CreatureAi.Powers(doc.CharacterOf(creature)!)?.Keys.ToList() ?? [];
        var bar = Bar();
        _window.SelectEntry(_window.OpenedLevel!.Markers.First(m => ReferenceEquals(m.Record, creature)));
        await Frames(3);
        w.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Дать выбранному существу")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(3);
        bool given = Bar().SequenceEqual(bar.Append(key));
        string shown = string.Join(" | ", _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<TextBlock>()).Select(t => t.Text?.Trim()).Where(t => t?.Contains("своя") == true));
        w.Edit(x => x.Kind = AbilityKind.Lasting);
        await Frames(3);
        bool lasting = Field<NumericUpDown>("ability-upkeep") != null && Field<NumericUpDown>("ability-period") != null && w.Ability!.Identity == (key | 0x20000) && doc.CharacterOf(creature) is { } still && CreatureAi.Powers(still)!.Keys.Any(k => AbilityEdits.Same(k, w.Ability.Identity));
        w.MoveTo(PowerDomain.Energy);
        await Frames(3);
        uint other = w.Ability!.Identity;
        bool followed = w.Ability is { Domain: PowerDomain.Energy, Number: 17 } && Bar().Contains(other) && !Bar().Any(k => AbilityEdits.Same(k, key)) && !File.Exists(Path.Combine(project.ScenePath(AbilityEdits.Folder), "force-17.json"));
        w.Undo();
        w.Undo();
        await Frames(3);
        Check("«Дать выбранному существу» — на его панели сил, под своим именем в свойствах; другой вид её не теряет, в другое дерево существо идёт за ней; отмена возвращает",
            given && shown.Contains("«Рывок» — своя") && lasting && followed && w.Ability!.Identity == key && Bar().Any(k => AbilityEdits.Same(k, key)) && File.Exists(AbilityEdits.PathOf(project, w.Ability)),
            $"дана {given}, в свойствах «{shown}», длительная {lasting}, в энергии {other:X} {followed}; после отмены {w.Ability!.Identity:X}, панель {string.Join(" ", Bar().Select(k => k.ToString("X")))}");

        // 6. its place in the tree of powers
        var tree = _window.ShowPowers();
        if (tree != null)
        {
            tree.ShowOwn(w.Ability!);
            await Frames(4);
            await Task.Delay(400);
            await Frames(2);
            var node = tree.Canvas.SelectedNode;
            bool stands = node != null && AbilityEdits.Same(node.Key.Value, key) && tree.Tree!.NameOf(node) == "Рывок" && tree.Properties.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("Своя способность проекта") == true) && !tree.FromProject;
            PlainShot(tree, "powers_own.png");
            tree.AddPrerequisite(tree.Tree!.Nodes[1]);
            await Frames(2);
            var kept = PowerEdits.ProjectTree(project, PowerDomain.Force);
            var there = kept?.Nodes.FirstOrDefault(n => AbilityEdits.Same(n.Key.Value, key));
            w.Edit(x => x.Name = "Прыжок");
            await Frames(3);
            bool renamed = tree.Tree!.NameOf(tree.Tree.Nodes.First(n => AbilityEdits.Same(n.Key.Value, key))) == "Прыжок";
            Check("в окне деревьев сил способность стоит со своим значком и названием; требование к ней записано в дерево проекта; новое название видно сразу",
                stands && there is { Links.Count: 2 } && renamed, $"стоит {stands}, требований {there?.Links.Count}, переименована {renamed}; {tree.StateText}");
            tree.Close();
        }
        else
            Check("окно деревьев сил", false, "не открылось");

        // 7. what the game gets: the module's file, the tree and the sheet of icons; the mod
        var levels = new List<BuiltLevel>();
        var problems = new List<string>();
        var ready = AbilityEdits.AddTo(game, project, levels, problems);
        var files = AbilityEdits.Files(ready);
        var text = files == null ? "" : System.Text.Encoding.Latin1.GetString(files[AbilityEdits.ModuleFile]);
        var sheet = levels.FirstOrDefault(l => l.Target.Equals(new AssetPath("Resource.rpk", PowerKey.IconAtlas(PowerDomain.Force))));
        var texture = sheet == null ? null : RfiTexture.Parse(sheet.Data);
        var built = levels.FirstOrDefault(l => l.Target.Equals(PowerEdits.Target(PowerDomain.Force)));
        var content = ModBuilder.Collect(game, project);
        // (after the project's own come the kit's moves of close combat; a mod only asks for those: the installer has them)
        int after = text.IndexOf("\nability ", Math.Min(text.Length, 30), StringComparison.Ordinal);
        string whole = after > 0 ? text[..after] : text;
        Check("F5: файл для модуля игры, дерево и лист значков со своими; мод несёт способности блоками и картинку автора, без листов игры; приёмы комплекта он просит у установщика",
            problems.Count == 0 && whole.StartsWith("eck-abilities 1\nability " + key.ToString("x")) && whole.Split('\n').Count(l => l.StartsWith("step ")) == w.Ability!.Nodes.Count(n => AbilityEdits.Numbers(w.Ability).ContainsKey(n.Id)) && texture is { Width: 2048, Height: 2560 } &&
            built != null && content.Abilities.Count == 1 && ready.Count == 1 + KitMoves.All.Count && content.Moves != null && !content.Levels.Any(l => l.Target.Equals(sheet!.Target)) && content.Icons.ContainsKey(w.Ability!.Icon),
            $"способностей {ready.Count}, замечаний {problems.Count} {problems.FirstOrDefault()}, лист {texture?.Width}×{texture?.Height}, в моде {content.Abilities.Count}; {text.Split('\n').ElementAtOrDefault(1)}");

        // 8. deleted: the file, the creature's power and the node of the tree go
        w.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Удалить")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(4);
        Check("«Удалить» убирает её из проекта, у существа и из дерева",
            w.Abilities.Count == had && !AbilityEdits.Load(project).Any(x => AbilityEdits.Same(x.Identity, key)) && Bar().SequenceEqual(bar) && PowerEdits.ProjectTree(project, PowerDomain.Force)?.Nodes.Any(n => AbilityEdits.Same(n.Key.Value, key)) != true,
            $"в проекте {AbilityEdits.Load(project).Count}, панель {string.Join(" ", Bar().Select(k => k.ToString("X")))}; {w.StateText}");

        // 9. «Адреналин» (0.9.65): the block that slows the time; from the bar to «сама, когда ранят» by the list
        var slow = w.New(AbilityTemplates.All.First(t => t.Key == "adrenaline"));
        await Frames(4);
        bool drawn = slow is { OnBar: true } && w.Canvas.DrawnBoxes == 3 && w.StateText.Contains("C — панель сил");
        await Until(() => w.Panel.GetLogicalDescendants().OfType<Image>().Any(i => i.Source != null), 5);
        await Frames(2);
        PlainShot(w, "window_adrenaline.png");
        // (0.9.74: how the creatures use it is one of four words; what begins by itself is not asked about)
        bool never = Field<ComboBox>("ability-creatures") is { SelectedIndex: 3 };
        if (Field<ComboBox>("ability-creatures") is { } use)
            use.SelectedIndex = 1;
        await Frames(3);
        bool sometimes = w.Ability is { } asked && Saved(asked.Identity).Creatures == AbilityUse.Sometimes && Field<ComboBox>("ability-creatures") is { SelectedIndex: 1 };
        PlainShot(w, "window_ability_use.png");
        if (Field<ComboBox>("ability-by") is { } begins)
            begins.SelectedIndex = (int)AbilityStart.Hurt;
        await Frames(4);
        Check("«Противники применяют»: при каждой возможности, иногда, редко, никогда; выбранное — в файле; у способности, что срабатывает сама, строки нет",
            never && sometimes && Field<ComboBox>("ability-creatures") == null, $"«никогда» {never}, «иногда» {sometimes}, строка у той, что сама: {Field<ComboBox>("ability-creatures") != null}");
        bool wounded = w.Ability is { By: AbilityStart.Hurt, OnBar: false } now && Saved(now.Identity).By == AbilityStart.Hurt && w.ProblemsText == "Замечаний нет." &&
            w.Panel.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("когда вашего персонажа ранят") == true);
        PlainShot(w, "window_adrenaline_hurt.png");
        if (Field<ComboBox>("ability-kind") is { } works)
            works.SelectedIndex = (int)AbilityKind.Lasting;
        await Frames(3);
        bool refused = w.ProblemsText.Contains("«сама, когда ранят» — для той, что срабатывает один раз");
        w.Undo();
        await Frames(2);
        Check("«Адреналин»: три блока, время медленнее; «Когда → сама, когда ранят» — без панели и подготовки, подсказка говорит, как увидеть в игре; длительной быть не может",
            drawn && wounded && refused, $"блоков {w.Canvas.DrawnBoxes}, на панели {drawn}, сама {wounded}, отказ {refused}; «{w.ProblemsText}»; {w.StateText}");
        w.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Удалить")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(3);
        w.Close();
        PowerEdits.RemoveTree(project, PowerDomain.Force);
        while (doc.CanUndo && !doc.Write().AsSpan().SequenceEqual(written))
            doc.Undo();
        await Frames(2);
        Check("после отмены — уровень как был (способности)", doc.Write().AsSpan().SequenceEqual(written), $"правок {doc.Edits}");
    }

    /// <summary>
    /// F5 for real, for the kit's developers (<c>ECK_SELFTEST_ONLY=play</c>, on the hidden desktop: the game starts): the start room with an ability of
    /// the project; the module of the game tells that the character has got it.
    /// </summary>
    private async Task PlayChecks()
    {
        _window.UseProject(Eck.Core.Projects.EckProject.Create(Path.Combine(_dir, "projects", "Игра"), "Игра", _window.Game!.Install));
        _window.NewStartRoom();
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        var w = _window.ShowAbilities()!;
        var a = w.New(AbilityTemplates.All.First(t => t.Key == "dash"))!;
        // and an event of the room: another opponent, like the one in it, a second after the start
        var events = _window.ShowRules()!;
        var rule = events.New(Eck.Core.Rules.RuleTemplates.All.First(t => t.Key == "words"))!;
        events.Edit(r => r["after"] = 1);
        var foe = _window.RuleThings(AbilityField.Creature).FirstOrDefault();
        if (foe != null && events.AddAfter("spawn") is { } comes)
            events.Edit(_ => comes.SetText("who", "@" + new LevelRef(foe.Id, foe.Title)));
        // the character of the project: a sword, a breastplate, one more power
        if (_window.Document is { Hero: { } me } doc)
        {
            var dressed = CharacterRecord.WithWorn(CharacterRecord.WithHeld(me.Record, 0, 12), [Eck.Core.Characters.Hero.Loincloth, 1]);
            doc.SetCharacter(me.Creature, Eck.Core.Characters.Hero.WithPowers(dressed, [new(0x101, 1), new(0x201, 2), new(0x401, 5)]));
        }
        // the kit's own body, which grows; and something to drink
        new Eck.Core.Characters.BodyRules { Grows = true }.Save(_window.Project!);
        _window.ShowItems();
        await Until(() => _window.ItemEntries != null, 60);
        _window.AddFood(Eck.Core.Items.FoodTemplate.All[0]);
        // rain at two in the afternoon over the room
        LevelSkies.Keep(_window.Project!, StartRoomLevel.ProjectSource, new LevelSky { Hour = 14, Rain = 0.6f, Clouds = 0.8f });
        // a pond in the room, painted and not saved (0.9.70)
        _window.SetGroundBrush(true);
        await Until(() => _window.GroundShown?.Set != null, 60);
        var pond = _window.Document!.Start!.Now.Feet + new System.Numerics.Vector3(-500, 0, -380);
        _window.SetGroundTool(GroundTool.Water);
        _window.SetGroundRadius(240);
        if (_window.GroundBrush is { } pour && pour.Begin(pond, false))
        {
            pour.Rub(pond, 0.1f);
            pour.End(true);
        }
        _window.SetGroundBrush(false);
        await Frames(4);
        var copy = Path.Combine(Path.GetPathRoot(_dir)!, "Exanima Mod", "work", "pt_play");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, Eck.Core.Playtest.PlaytestBuilder.MarkerFile), "self-test");
        _window.Settings.PlaytestFolder = copy;
        _window.Settings.PlaytestBars = true;
        var log = Path.Combine(copy, "Userdata", "eck_runtime.log");
        // what an earlier run of this check left there is not this game's
        File.Delete(log);
        _window.PlayNow();
        string Read()
        {
            try
            {
                using var s = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s);
                return r.ReadToEnd();
            }
            catch (IOException)
            {
                return "";
            }
        }
        await Until(() => Read() is var log1 && log1.Contains("given slot") && log1.Contains("ability actor"), 60);
        await Frames(2);
        var text = Read();
        Check("F5 в редакторе: игра идёт, у персонажа способность проекта в своей ячейке", text.Contains($"ability {a.Identity:X} given slot={a.Slot}"), $"{_window.StatusText}; {string.Join(" | ", text.Split('\n').Where(l => l.Contains("abilit")).Select(l => l.Trim()))}");
        Check("F5 в редакторе: событие комнаты случилось — слова и ещё один противник, такой же, как в ней",
            text.Contains("events count=1") && text.Contains("event 0 happens kind=1") && text.Contains("ability actor came") && _window.StatusText.Contains("Своих событий в уровне: 1"),
            $"«{foe?.Title}», {events.ProblemsText}; {string.Join(" | ", text.Split('\n').Where(l => l.Contains("event") || l.Contains("actor")).Select(l => l.Trim()))}; {_window.StatusText}");
        Check("F5 в редакторе: вселение и полоски здоровья — файл в копии, модуль их включил (вместе со способностями)",
            File.Exists(Path.Combine(copy, Eck.Core.Playtest.PlayFile.FileName)) && text.Contains("play on body=66 bars=1 hud=1 as=0") && !text.Contains("play off"),
            string.Join(" | ", text.Split('\n').Where(l => l.Contains(" play ")).Select(l => l.Trim())));
        Check("F5 в редакторе: игра в копии на русском — слова в копии, модуль их принял, «Manual» из меню убран",
            File.Exists(Path.Combine(copy, Eck.Core.Language.GameWords.FileName)) && text.Contains("words on constants=") && text.Contains("manual=0") &&
            (text.Contains("words ru ") || File.Exists(Path.Combine(copy, "Userdata", Eck.Core.Language.GameWords.ChoiceFile))) && !text.Contains("words off"),
            string.Join(" | ", text.Split('\n').Where(l => l.Contains(" words ")).Select(l => l.Trim())));
        Check("F5 в редакторе: персонаж из проекта — модуль одел его, дал меч и силы",
            File.Exists(Path.Combine(copy, Eck.Core.Characters.Hero.ModuleFile)) && text.Contains("hero wears=2 hands=C 0 carries=1 powers=3 race=1 look=1"),
            string.Join(" | ", text.Split('\n').Where(l => l.Contains(" hero ")).Select(l => l.Trim())));
        Check("F5 в редакторе: тело растёт — герой начал хилым, новая сумка, питьё проекта — питьё",
            File.Exists(Path.Combine(copy, Eck.Core.Characters.BodyRules.ModuleFile)) && text.Contains("body on bag=1 grow=1 numbers=1 food=1 start=1") && text.Contains("body begins fat 0.00 soft 1.00") &&
            text.Contains("body of the hero fat 0.000 muscles 0.000"),
            string.Join(" | ", text.Split('\n').Where(l => l.Contains(" body ")).Select(l => l.Trim())));
        Check("F5 в редакторе: небо стартовой комнаты — файл в копии, модуль его поставил", File.Exists(Path.Combine(copy, LevelSkies.ModuleFile)) && text.Contains("sky on levels=1") && text.Contains("sky time=0.583 ") && text.Contains(" rain=0.60 "),
            string.Join(" | ", text.Split('\n').Where(l => l.Contains(" sky ")).Select(l => l.Trim())));
        using (var packed = Eck.Core.Formats.Rpk.RpkArchive.Open(Path.Combine(copy, "Resource.rpk")))
        {
            var there = packed.Find(StoryStart.Terrain.Entry) is { } e ? Ground.Of(packed.Read(e)) : null;
            float deep = there?.HeightAt(pond.X, pond.Z) ?? 0, mine = _window.Document!.Ground!.HeightAt(pond.X, pond.Z);
            Check("F5 в редакторе: земля комнаты, нарисованная кистью и не сохранённая, — в копии, с водой", there != null && mine < -30 && deep == mine && File.Exists(Path.Combine(copy, GameData.OwnModels)) && text.Contains("sky on"),
                $"дно озерца {mine:0} см, в копии {deep:0}; {string.Join(" | ", text.Split('\n').Where(l => l.Contains(" ground ")).Select(l => l.Trim()))}");
        }
        events.Close();
        w.Close();

        // «Играть за него» (0.9.55): the opponent of the room, by a press in its properties; the game before it is closed by the editor itself
        if (_window.Document?.Creatures.FirstOrDefault(c => !c.HasPose) is { } body && _window.OpenedLevel?.Markers.FirstOrDefault(m => ReferenceEquals(m.Record, body)) is { } marker)
        {
            _window.Select(null);
            _window.SetSelection([marker]);
            await Frames(4);
            var play = _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().Prepend(l)).OfType<Button>().FirstOrDefault(b => Equals(b.Tag, "play-as"));
            play?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Read() is var log2 && log2.Contains("body entered"), 60);
            await Frames(2);
            text = Read();
            uint number = Eck.Core.Rules.RuleEdits.NumberOf(body);
            Check("«Играть за него»: игра началась в теле противника", play != null && text.Contains($" as={number:X}") && text.Contains($"body entered {number:X} "),
                $"«{marker.Title}», номер {number:X}; {string.Join(" | ", text.Split('\n').Where(l => l.Contains(" play ") || l.Contains(" body ")).Select(l => l.Trim()))}; {_window.StatusText}");
        }
        // the game saves itself when it is closed; «Продолжить с сохранения» opens that: the seconds it had been played go on (0.9.68)
        await Task.Delay(3000);
        await _window.CloseGame();
        await Until(() => Eck.Core.Playtest.CopySaves.List(copy, 1).Count == 1, 10);
        string Saves(string s) => string.Join(" | ", s.Split('\n').Where(l => l.Contains(" saves ")).Select(l => l.Trim()));
        var saved = Eck.Core.Playtest.CopySaves.List(copy, 1).FirstOrDefault();
        File.Delete(log);
        _window.PlaySaved();
        await Until(() => Read().Contains("saves level="), 60);
        await Frames(2);
        text = Read();
        Check("«Продолжить с сохранения»: игра открыла то, что записала при закрытии", saved is { Seconds: > 0, Of: { Whole: false, Place: "Room" } } && text.Contains($"saves level=2 number={saved.Number} played={saved.Seconds}") &&
                                                                                  _window.StatusText.Contains("с сохранения"),
            $"{saved?.File}, сыграно {saved?.Seconds}; {Saves(text)}; {_window.StatusText}");
        await _window.CloseGame();
        // the whole game: its own main menu, and nobody in a level; the saves of the room wait among the old ones
        File.Delete(log);
        _window.PlayWhole();
        await Until(() => Read().Contains("play on "), 60);
        await Task.Delay(6000);
        text = Read();
        var userdata = Path.Combine(copy, Eck.Core.Playtest.CopySaves.Userdata);
        Check("«Вся игра с главным меню»: меню игры, персонажа ещё нет; сохранения проб отложены отдельно", text.Contains("play on ") && !text.Contains("saves level=") && !text.Contains(" pos ") &&
                                                                                                       Eck.Core.Playtest.CopySaves.ReadOf(userdata) is { Whole: true } && !Directory.EnumerateFiles(userdata, "Exanima0*").Any(),
            $"{string.Join(" | ", text.Split('\n').Where(l => l.Contains(" play ") || l.Contains("player")).Select(l => l.Trim()))}; {_window.StatusText}");
        await _window.CloseGame();
    }

    /// <summary>A left-button drag over the sheet of blocks, as Avalonia's own events (its window is not the main one).</summary>
    private void AbilityDrag(AbilityWindow w, Point from, Point to)
    {
        var view = w.Canvas;
        void Send(RoutedEvent what, Point p, PointerUpdateKind kind, RawInputModifiers held)
        {
            var root = view.TranslatePoint(p, w) ?? default;
            var props = new PointerPointProperties(held, kind);
            view.RaiseEvent(what == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(view, _pointer, w, root, 0, props, KeyModifiers.None)
                : what == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(view, _pointer, w, root, 0, props, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(what, view, _pointer, w, root, 0, props, KeyModifiers.None));
        }
        Send(InputElement.PointerPressedEvent, from, PointerUpdateKind.LeftButtonPressed, RawInputModifiers.LeftMouseButton);
        for (int i = 1; i <= 6; i++)
            Send(InputElement.PointerMovedEvent, from + (to - from) * (i / 6.0), PointerUpdateKind.Other, RawInputModifiers.LeftMouseButton);
        Send(InputElement.PointerReleasedEvent, to, PointerUpdateKind.LeftButtonReleased, RawInputModifiers.None);
    }
}
