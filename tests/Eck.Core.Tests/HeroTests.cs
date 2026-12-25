using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The player's character of a project (the user's point 24): his record, what is put into it, what the game and a player of the mod get of it.</summary>
public class HeroTests(ITestOutputHelper output)
{
    /// <summary>
    /// The record of a quick start's character, as the game's own writer (FUN_1001140a0) wrote it in the running game (2026-12-23) before the story gave him roles, the letter
    /// and a seed: what those are is left out here.
    /// </summary>
    private const string AsTheGameHasIt =
        "07accd0010010000" + "54657374657200000000000000000000" + "00000000000000000000000000000000" + "0000003f0000003f0000000000000000" + "00800080" + "00000000" + "40804000" + "00000000" +
        "76693031000000000000000000000000" + "0000803f" + "00000000" + "00000000" + "00000000000000000000000000000000" + "00000000000000000000000000000000" + "01000000" + "0800000000000000" +
        "00000000" + "ffffffffffffffff" + "0000000000000000" + "64646464" + "00000000" + "00000000" + "00005100" + "00000000" + "00000000" + "0000000000000000" + "00000000" + "00000000" + "00000000" +
        "01eccd00" + "40000000" + "00008040" + "01011000" + "01020000" + "0000000000000000000000000000000000000000000000000000000000000000" + "02000000" + "01010000ff5f0000" + "01020000ff5f0000";

    [Fact]
    public void A_new_character_is_the_one_the_game_makes()
    {
        var plain = Hero.Plain();
        Assert.Equal(AsTheGameHasIt, Convert.ToHexString(plain).ToLowerInvariant());
        Assert.Null(Hero.Problem(plain));
        Assert.True(Hero.IsPlain(plain) && Hero.IsPlain(null));
        Assert.Equal(("Tester", 1), (Hero.Name(plain), CharacterLook.Read(plain)!.RaceId));
        Assert.Equal([new HeroPower(0x101, 1), new HeroPower(0x201, 2)], Hero.Powers(plain));
        Assert.Equal([Hero.Loincloth], Hero.Things(plain));
    }

    [Fact]
    public void Powers_keep_their_places_and_what_they_take()
    {
        var r = Hero.WithPowers(Hero.Plain(), [new(0x20208, 5), new(0x401, 1), new(0x201, 1), new(0x10601, 0), new(0x401, 7)]);
        // a place holds one, a power is there once
        Assert.Equal([new HeroPower(0x401, 1), new HeroPower(0x20208, 5), new HeroPower(0x201, 0), new HeroPower(0x10601, 0)], Hero.Powers(r));
        Assert.Equal(2 + 4 + 2 + 4, Hero.Capacity(Hero.Powers(r).Select(p => p.Key)));
        Assert.Equal(4, Hero.Capacity([0x201]));
        // the first of the bar is the chosen one, as the game has it
        var bar = Ai.CreatureAi.Powers(r)!.Bar;
        Assert.Equal((0x100401u, 0x20208u), (bar[0], bar[4]));
        Assert.True(Hero.NeedsContinuity(r));
        Assert.False(Hero.NeedsContinuity(CharacterSkills.With(r, CharacterSkills.Concentration, CharacterSkills.Continuity)));
        Assert.Empty(Hero.Powers(Hero.WithPowers(r, [])));
        Assert.Null(Hero.Problem(Hero.WithPowers(r, [])));
    }

    [Fact]
    public void A_technique_brings_what_it_takes_and_takes_away_what_takes_it()
    {
        var r = CharacterSkills.With(Hero.Plain(), CharacterSkills.CloseCombat, 8);
        Assert.Equal([1, 4, 8], CharacterSkills.Of(r, CharacterSkills.CloseCombat));
        Assert.Equal(new SkillRow(0, 15000, [1, 4, 8]).Points, CharacterRecord.Skills(r)!.Single().Points);
        r = CharacterSkills.With(r, CharacterSkills.Concentration, 4);
        Assert.Equal([2, 3, 4], CharacterSkills.Of(r, CharacterSkills.Concentration));
        // five of a skill at most
        r = CharacterSkills.With(CharacterSkills.With(r, 0, 2), 0, 3);
        Assert.Equal(5, CharacterSkills.Of(r, 0).Count);
        var insight = CharacterSkills.Put(r, CharacterSkills.Insight, [1, 2, 3, 4, 5]);
        Assert.Contains("не больше 5", CharacterSkills.WhyNot(insight, CharacterSkills.Insight, 6));
        Assert.Throws<InvalidOperationException>(() => CharacterSkills.With(insight, CharacterSkills.Insight, 6));
        // without the first none of those that take it
        Assert.Equal([4, 2, 3], CharacterSkills.Of(CharacterSkills.Without(r, 0, 1), 0));
        Assert.Empty(CharacterSkills.Of(CharacterSkills.Without(r, CharacterSkills.Concentration, 2), CharacterSkills.Concentration));
        Assert.Null(Hero.Problem(r));
        // the rest of the record is as it was
        Assert.Equal(Hero.Plain(), CharacterSkills.Put(CharacterSkills.Put(r, 0, []), CharacterSkills.Concentration, []));
        // every number is within the record's room, what is needed is of the same skill and there
        Assert.All(CharacterSkills.All, s => Assert.All(s.Techniques, t => Assert.True(t.Number is >= 1 and <= 8 && (t.Needs == 0 || s.Find(t.Needs) != null) && (t.AlsoNeeds == 0 || s.Find(t.AlsoNeeds) != null))));
    }

    [Fact]
    public void A_name_is_what_the_font_of_the_game_can_write()
    {
        Assert.Equal("Гримвальд", Hero.Name(Hero.WithName(Hero.Plain(), " Гримвальд ")));
        Assert.Equal("Bear", Hero.Name(Hero.WithName(Hero.WithName(Hero.Plain(), "Гримвальд"), "Bear")));
        Assert.NotNull(Hero.NameProblem("  "));
        Assert.NotNull(Hero.NameProblem("Шестнадцать букв"));
        Assert.NotNull(Hero.NameProblem("名"));
        Assert.Throws<ArgumentException>(() => Hero.WithName(Hero.Plain(), ""));
    }

    [Fact]
    public void Things_in_the_bag_do_not_lie_on_one_another()
    {
        var items = new List<InventoryEntry>();
        for (uint k = 1; k <= 20; k++)
        {
            var (x, y) = Hero.PlaceFor(items);
            items.Add(new InventoryEntry(k, 0, x, y));
        }
        Assert.Equal(20, items.Select(i => (i.X, i.Y)).Distinct().Count());
        Assert.All(items, i => Assert.True(i.X is >= -300 and <= 460 && i.Y is >= -150 and <= 260));
    }

    [SkippableFact]
    public void The_project_keeps_him_the_game_and_the_mod_get_him()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("project"), "Hero", game.Install);
        Assert.Null(Hero.Load(project));
        var db = Hero.ThingsOf(game, []);
        uint Thing(string name) => db.Entries.First(e => db.Name(e.Id) == name).Id;
        var r = Hero.Plain();
        r = CharacterRecord.WithHeld(r, 0, Thing("Falchion A"));
        r = CharacterRecord.WithHeld(r, 1, Thing("HeatShield A"));
        r = CharacterRecord.WithWorn(r, [Hero.Loincloth, Thing("Breastplate A"), 1_000_000]);
        r = GolemPower.WithRace(CharacterSkills.With(r, 0, 8), 2);
        Hero.Keep(project, r, db);
        Assert.Equal(r, Hero.Load(project));
        var text = File.ReadAllText(project.ScenePath(Hero.RelativePath));
        output.WriteLine(text);
        Assert.Contains("Falchion A", text);

        // for the module: with the head of the file, without what the base does not have and without roles
        var missing = new List<uint>();
        var file = Hero.ForGame(r, look: true, db, missing);
        Assert.Equal([1_000_000u], missing);
        Assert.Equal("EHR1", System.Text.Encoding.ASCII.GetString(file, 0, 4));
        var inside = file.AsSpan(16).ToArray();
        Assert.Equal(inside.Length, BitConverter.ToInt32(file, 12));
        Assert.Equal([Hero.Loincloth, Thing("Breastplate A")], CharacterRecord.Worn(inside));
        Assert.Equal(2, CharacterLook.Read(inside)!.RaceId);
        Assert.Empty(CharacterRecord.Roles(inside)!);
        Assert.Same(Hero.With(null, Hero.Plain(), look: true), null);
        Assert.Contains(Hero.ModuleFile, Hero.With(null, r, look: true, db)!.Keys);

        // a mod: the record goes along, the installer makes the file of the module without the body and the name
        var content = ModBuilder.Collect(game, project);
        Assert.Equal(r, content.Hero);
        var built = ModBuilder.Build(game, project.Id, new ModInfo("Hero", "t", "1.0"), content, Path.Combine(t.Path, "hero.eckmod"));
        Assert.Equal(ModManifest.HeroFormat, built.Manifest.Format);
        Assert.Contains(built.Manifest.Lines, l => l.Contains("Falchion A"));
        var plan = ModInstaller.Plan(game, [ModPackage.Open(built.File)]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Equal(0u, BitConverter.ToUInt32(plan.Hero!, 4));
        Assert.Contains(plan.Warnings, w => w.Contains("не будет"));
        // «no»: the author does not want it
        project.ModHero = false;
        Assert.Null(ModBuilder.Collect(game, project).Hero);

        // the game's own new one again: no file
        Hero.Keep(project, Hero.Plain());
        Assert.False(File.Exists(project.ScenePath(Hero.RelativePath)));
        // things of a level are nobody's in another
        Assert.NotNull(Hero.Problem(CharacterRecord.WithHand(Hero.Plain(), 0, 0x80000007)));
        Assert.NotNull(Hero.Problem([1, 2, 3]));
    }

    [SkippableFact]
    public void In_a_level_he_is_changed_as_a_creature_is_and_taken_back()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        doc.TakeHero(Hero.Plain());
        var hero = doc.Hero!;
        var changes = new List<LevelChange>();
        doc.Changed += c => changes.AddRange(c);
        Assert.Equal(Hero.Plain(), doc.CharacterOf(hero.Creature));
        doc.SetCharacter(hero.Creature, CharacterRecord.WithHeld(hero.Record, 0, 12), "Меч");
        Assert.Equal(12u, CharacterRecord.Hand(hero.Record, 0));
        Assert.Same(hero, Assert.Single(changes).Record);
        // he is no part of the level's file
        Assert.False(doc.Dirty);
        Assert.False(doc.Contains(hero.Creature));
        Assert.Throws<ArgumentException>(() => doc.SetCharacter(hero.Creature, CharacterRecord.WithHand(hero.Record, 0, 0x80000001)));
        doc.Undo();
        Assert.True(Hero.IsPlain(hero.Record));
        doc.Redo();
        Assert.Equal(12u, CharacterRecord.Hand(hero.Record, 0));
        // another project: no edit
        int edits = doc.Edits;
        doc.TakeHero(Hero.Plain());
        Assert.True(Hero.IsPlain(hero.Record) && doc.Edits == edits);
    }
}
