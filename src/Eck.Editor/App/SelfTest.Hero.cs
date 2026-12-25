using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Editor.App;

/// <summary>
/// The player's character dressed and taught in his properties (the user's point 24): hands, clothes, the bag, a power with what it takes, a technique with what it takes, the
/// place on the bar, race and name; the project keeps him, Ctrl+Z takes back, the mod carries his things.
/// </summary>
public sealed partial class SelfTest
{
    private async Task HeroChecks()
    {
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Персонаж"), "Персонаж", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(90);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 60);
        _window.SelectCharacter();
        await Frames(4);
        if (_window.Document is not { } doc || _window.PlayerHero is not { } hero || _window.Project is not { } project || _window.Game is not { } game)
        {
            Check("персонаж игрока: блок «Персонаж» в свойствах", false, "нет уровня или персонажа");
            return;
        }
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<T>().Concat(l is T t ? [t] : [])).FirstOrDefault(c => Equals(c.Tag, tag));
        List<string> Labels(string tag) => (Field<ComboBox>(tag)?.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
        async Task<bool> Pick(string tag, Func<string, bool> which)
        {
            var box = Field<ComboBox>(tag);
            int k = Labels(tag).FindIndex(s => which(s));
            if (box == null || k < 0)
                return false;
            box.SelectedIndex = k;
            await Frames(4);
            return true;
        }
        var file = project.ScenePath(Hero.RelativePath);
        var texts = _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<TextBlock>()).Select(t => t.Text ?? "").ToList();
        Check("у «Персонаж (вы)» те же настройки, что у существа, и свои: имя, способности, навыки; без сторон, разговора и ИИ",
            Field<TextBox>("hero-name") is { Text: Hero.PlainName } && Field<ComboBox>("creature-hand:0") != null && Field<ComboBox>("body-race") != null && Field<ComboBox>("creature-wear") != null &&
            Field<ComboBox>("hero-power-add") != null && Field<ComboBox>("hero-skill-add") != null && Field<ComboBox>("creature-talk") == null && Field<ComboBox>("ai-power-add") == null && !File.Exists(file),
            $"имя «{Field<TextBox>("hero-name")?.Text}», сил {Labels("hero-power-add").Count}, приёмов {Labels("hero-skill-add").Count}");
        await WindowShot("hero_plain.png");

        // a sword, a breastplate, bread in the bag
        int parts = _window.World.Items.Count(i => i.Layer == "character");
        int undo = doc.Edits;
        bool sword = await Pick("creature-hand:0", s => s.Contains("Falchion"));
        bool plate = await Pick("creature-wear", s => s.Contains("Breastplate"));
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(6);
        var r = hero.Record;
        uint held = CharacterRecord.Hand(r, 0);
        Check("меч в руку и нагрудник на тело: видно в сцене сразу, в проекте — characters/hero.json",
            sword && plate && held != 0 && CharacterRecord.Worn(r).Count == 2 && CharacterRecord.Inventory(r).Any(i => i.InHand && i.Ref == held) && _window.World.Items.Count(i => i.Layer == "character") > parts &&
            Hero.Load(project) is { } kept && kept.AsSpan().SequenceEqual(r) && doc.Edits == undo + 2 && !doc.Dirty,
            $"в руке G{held}, надето {CharacterRecord.Worn(r).Count}, частей тела в сцене {parts} → {_window.World.Items.Count(i => i.Layer == "character")}; {Hero.Describe(r)}");

        // a lasting power brings the technique without which it cannot be held; it goes to the first free place and to another by the list
        bool shell = await Pick("hero-power-add", s => s.Contains("(Shell)"));
        r = hero.Record;
        var power = Hero.Powers(r).FirstOrDefault(p => new PowerKey(p.Key).Number == 8 && new PowerKey(p.Key).Domain == PowerDomain.Force);
        bool first = power.Slot == 3 && CharacterSkills.Knows(r, CharacterSkills.Concentration, CharacterSkills.Continuity) && !Hero.NeedsContinuity(r);
        bool moved = await Pick($"hero-place:{power.Key:X}", s => s == "1");
        var places = Hero.Powers(hero.Record);
        Check("«Оболочка» дана: место 3, с ней приём «Непрерывность»; переставлена на 1 — та, что была там, заняла её место",
            shell && first && moved && places.Single(p => p.Key == power.Key).Slot == 1 && places.Single(p => p.Key == 0x101).Slot == 3, string.Join(", ", places.Select(p => $"{p.Key:X} на {p.Slot}")));

        // a technique with those it takes first
        bool dual = await Pick("hero-skill-add", s => s.Contains("Dual Wield"));
        var close = CharacterSkills.Of(hero.Record, CharacterSkills.CloseCombat);
        Check("«Два клинка» — с приёмами, без которых их не выучить", dual && close.SequenceEqual([1, 4, 8]), string.Join(", ", close));

        // race and name
        bool ogre = await Pick("body-race", s => s.Contains("Ogre"));
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(4);
        bool big = CharacterLook.Read(hero.Record)?.RaceId is > 1;
        await WindowShot("hero_ogre.png");
        doc.Undo();
        await Frames(3);
        if (Field<TextBox>("hero-name") is { } name)
        {
            name.Focus();
            name.Text = "Гримвальд";
            _window.View.Focus();
        }
        await Until(() => Hero.Name(hero.Record) == "Гримвальд", 5);
        await Until(() => (_window.Builder?.Pending ?? 1) == 0, 30);
        await Frames(4);
        await WindowShot("hero_dressed.png");
        _window.ScrollPropertiesToEnd();
        await Frames(3);
        await WindowShot("hero_powers.png");
        Check("раса меняется и возвращается, имя — русскими буквами", ogre && big && CharacterLook.Read(hero.Record)?.RaceId == 1 && Hero.Name(hero.Record) == "Гримвальд", $"имя «{Hero.Name(hero.Record)}»");

        // an ability of the project's own: a new one stands on its place of the bar at once; taken away — it has to be learned; Ctrl+Z gives it back
        var own = _window.ShowAbilities()!.New(Eck.Core.Abilities.AbilityTemplates.All.First(t => t.Key == "dash"))!;
        _window.ShowAbilities()!.Close();
        _window.SelectCharacter();
        await Frames(4);
        bool Listed() => _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<TextBlock>()).Any(t => t.Text?.Contains($"«{own.Name}»") == true);
        int Slot() => Eck.Core.Abilities.AbilityEdits.Load(project).Single().Slot;
        bool listed = Listed() && Slot() > 0;
        int was = Slot(), edits = doc.Edits;
        var line = _window.PropertyLines.SelectMany(l => l.GetLogicalDescendants().OfType<StackPanel>().Concat(l is StackPanel p ? [p] : [])).LastOrDefault(p => p.Children.OfType<TextBlock>().Any(t => t.Text?.Contains($"«{own.Name}»") == true));
        line?.Children.OfType<Button>().First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => Slot() == 0, 5);
        await Frames(4);
        bool taken = Slot() == 0 && doc.Edits == edits + 1 && Labels("hero-power-add").FirstOrDefault()?.Contains(own.Name) == true;
        doc.Undo();
        await Frames(4);
        Check("своя способность проекта — в том же списке: убрать, вернуть (Ctrl+Z)", listed && taken && Slot() == was, $"место {was}, видна {listed}, убрана {taken}, после Ctrl+Z {Slot()}");

        // what the game and a player of the mod get
        var content = ModBuilder.Collect(game, project);
        var module = Hero.ForGame(hero.Record, look: true, Hero.ThingsOf(game, []));
        Check("в мод идут вещи, силы и приёмы; в файле для модуля — вся запись", content.Hero != null && !content.IsEmpty && module.Length == hero.Record.Length + 16 && module[4] == 1, $"файл модуля {module.Length} байт");

        // all of it back
        while (doc.CanUndo)
            doc.Undo();
        await Frames(4);
        Check("Ctrl+Z до конца — снова новый персонаж игры, файла в проекте нет", Hero.IsPlain(hero.Record) && !File.Exists(file), Hero.Describe(hero.Record));
    }
}
