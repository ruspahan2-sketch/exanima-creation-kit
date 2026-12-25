using System.Numerics;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;
using Xunit;

namespace Eck.Core.Tests;

/// <summary>Traders (0.9.72): what they have on sale, how the project keeps them, what the game and a mod get.</summary>
public class TradeTests
{
    private static readonly AssetPath Room = StartRoomLevel.ProjectSource;

    [Fact]
    public void Money_is_counted_as_the_game_counts_it()
    {
        Assert.Equal("4 зол. 2 сер. 5 мед.", TradeEdits.Money(4 * 144 + 2 * 12 + 5));
        Assert.Equal("5 зол.", TradeEdits.Money(720));
        Assert.Equal("ничего", TradeEdits.Money(0));
    }

    [Fact]
    public void The_project_keeps_a_trader_and_gives_him_back_as_he_was()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "p", null);
        var smith = new Trader
        {
            Name = " Гас ", Goods = Goods.OneHanded | Goods.Armour, Rank = GoodsRank.Good, Amount = GoodsAmount.Few, Asks = 1.5f, Gives = 0.5f, Purse = 300, Minutes = 5,
            Always = [new TraderThing { Item = 18, Count = 3 }],
        };
        TradeEdits.Keep(project, Room, 0x8000002D, smith);
        TradeEdits.KeepStart(project, 600);
        var kept = TradeEdits.Find(project, Room, 0x8000002D)!;
        Assert.Equal(("8000002D", "Гас", Goods.OneHanded | Goods.Armour, GoodsRank.Good, GoodsAmount.Few, 1.5f, 0.5f, 300, 5),
            (kept.Creature, kept.Name, kept.Goods, kept.Rank, kept.Amount, kept.Asks, kept.Gives, kept.Purse, kept.Minutes));
        Assert.Equal((18u, 3), (kept.Always!.Single().Item, kept.Always!.Single().Count));
        Assert.Equal(600, TradeEdits.Load(project).Start);
        Assert.Null(TradeEdits.Find(project, StoryStart.Level, 0x8000002D));
        Assert.Contains("\"goods\": \"OneHanded, Armour\"", File.ReadAllText(project.ScenePath(TradeEdits.RelativePath)));

        // a file written by hand may hold anything
        var wild = new Trader { Creature = "8000002E", Asks = float.NaN, Gives = 99, Purse = -5, Minutes = 99_999, Name = new string('я', 80), Always = [new TraderThing { Item = 31, Count = 900 }, new TraderThing()] }.Bounded();
        Assert.Equal((1f, Trader.MostPart, 0, Trader.MostMinutes, Trader.NameMax, Trader.MostOfOne), (wild.Asks, wild.Gives, wild.Purse, wild.Minutes, wild.Name.Length, wild.Always!.Single().Count));

        // another number after an edit: the one he had is remembered, for the saves made with it
        TradeEdits.KeepLevel(project, Room, new Dictionary<uint, Trader> { [0x80000030] = kept });
        var moved = TradeEdits.Of(project, Room).Single();
        Assert.Equal((0x80000030u, 0x8000002Du), (moved.Number, moved.Before.Single()));
        Assert.Equal([0x80000030u], moved.Under(0x8000002D).Before);
        TradeEdits.Keep(project, Room, 0x80000030, null);
        Assert.Empty(TradeEdits.Load(project).Levels);

        File.WriteAllText(project.ScenePath(TradeEdits.RelativePath), "{\"format\": 99, \"levels\": [{\"level\": \"x\", \"traders\": []}]}");
        Assert.Empty(TradeEdits.Load(project).Levels);
    }

    [SkippableFact]
    public void The_goods_are_those_of_the_game_s_own_shop_and_as_common()
    {
        using var game = GameData.Open(RealGame.Require());
        var things = LevelObjects.Globals.Load(game).Database;
        var all = TradeEdits.Common(things, new Trader { Goods = Goods.All & ~Goods.Supplies });
        Assert.Equal(257, all.Count);                       // counted in the running game: what FUN_10019ae50 chooses from
        // p = 1 − rarity / 100, (10p)^(1+p) · 10: a breastplate (40) 6^1.6, a mail coif (30) 7^1.7
        Assert.Contains((1u, 176), all);
        Assert.Contains((279u, 273), all);
        Assert.DoesNotContain(all, c => c.Id == 14);        // its model is not in the game: «Unable to resolve item»
        Goods[] each = [Goods.OneHanded, Goods.TwoHanded, Goods.Armour, Goods.Clothes, Goods.Shields];
        Assert.Equal(257, each.Sum(g => TradeEdits.Common(things, new Trader { Goods = g }).Count));
        Assert.All(each, g => Assert.NotEmpty(TradeEdits.Common(things, new Trader { Goods = g })));
        Assert.All(TradeEdits.Common(things, new Trader { Rank = GoodsRank.Best }).Where(c => c.Id != 115), c => Assert.InRange(TradeEdits.KindOf(things, c.Id)!.Value.Rank, 4, 5));
        // supplies: what he always has; the salve has no price in the game and gets one
        var always = TradeEdits.Always(things, new Trader { Always = [new TraderThing { Item = 31, Count = 7 }] }, []);
        Assert.Equal([(18u, 2), (31u, 7)], always.OrderBy(a => a.Id));
        Assert.Equal((96, 12), (TradeEdits.PriceOf(things, 18), TradeEdits.PriceOf(things, TradeEdits.Coin)));
        var sample = TradeEdits.Sample(things, new Trader { Amount = GoodsAmount.Few }, [], 7);
        Assert.InRange(sample.Count, 8, 11);
        Assert.Equal(sample, TradeEdits.Sample(things, new Trader { Amount = GoodsAmount.Few }, [], 7));
    }

    [SkippableFact]
    public void Whoever_is_to_trade_keeps_the_peace_and_a_friend_stays_one()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = TalkEdits.Roles(game, null);
        var fighter = Fighter(Doc(game), out _);
        Assert.NotNull(TradeEdits.WhyNot(roles, fighter));
        var calm = TradeEdits.Calm(roles, fighter);
        Assert.Null(TradeEdits.WhyNot(roles, calm));
        Assert.Same(calm, TradeEdits.Calm(roles, calm));
        Assert.Equal(CharacterRecord.Worn(fighter), CharacterRecord.Worn(calm));
        var friend = TradeEdits.Calm(roles, PlayerTies.Give(roles, fighter, PlayerTie.Companion));
        Assert.Equal(PlayerTie.Companion, PlayerTies.Of(CharacterRecord.Roles(friend)!));
        var ready = TradeEdits.Ready(roles, fighter);
        Assert.Null(TradeEdits.WhyNot(roles, ready));
        Assert.Equal(TradeEdits.Wears, CharacterRecord.Worn(ready));
        Assert.Equal((0u, 0u, 0f), (CharacterRecord.Hand(ready, 0), CharacterRecord.Hand(ready, 1), BodyBuild.Read(ready)!.Value.Decay));
    }

    [Fact]
    public void A_phrase_or_a_block_opens_the_trade()
    {
        var talk = TalkTemplates.All.First(x => x.Key == "trader").Make();
        Assert.True(TradeEdits.Opens(talk));
        Assert.False(TradeEdits.Opens(TalkTemplates.All[0].Make()));
        Assert.Equal("trade", TalkScripts.Find(TalkScripts.Actions, TradeEdits.Script)!.Value.Kind.Key);
        // had once, it lets the player buy once: that is said
        talk.Id = TalkEdits.FirstId;
        Assert.DoesNotContain(TalkEdits.Problems(talk, null), p => p.Text.Contains("торговля"));
        talk.Topics.First(x => x.AllLines().Any(TradeEdits.Opens)).Again = 0;
        Assert.Contains(TalkEdits.Problems(talk, null), p => !p.Fatal && p.Text.Contains("только один раз"));

        var a = new OwnAbility { Name = "Лавка", Start = 1, Nodes = [new AbilityNode { Id = 1, Kind = "trade" }] };
        Assert.StartsWith("step 60 who 1 next -1", AbilityEdits.Steps(a));
    }

    [SkippableFact]
    public void The_game_and_a_mod_get_the_traders_by_the_numbers_of_their_creatures()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Лавка"), "Лавка", game.Install);
        var roles = CharacterRoles.Load(game);
        var talk = TalkTemplates.All.First(x => x.Key == "trader").Make();
        (talk.Id, talk.Name) = (TalkEdits.NextId(project), "Торговец");
        TalkEdits.Save(project, talk);
        roles = TalkEdits.Roles(game, project);
        var doc = Doc(game);
        var record = TradeEdits.Ready(roles, Fighter(doc, out uint fighter));
        RfcCreature Put(byte[] r, float x)
        {
            var c = doc.AddCreature(fighter, StoryStart.Player with { X = StoryStart.Player.X + x, Y = 0 }, 0, "Торговец");
            doc.SetCharacter(c, r);
            return c;
        }
        var (silent, speaks) = (Put(record, -190), Put(CharacterRecord.WithRoles(record, TalkEdits.With(roles, CharacterRecord.Roles(record)!, talk.Id)), 190));
        project.SaveLevel(Room, doc.Write(), 1);
        uint first = RuleEdits.NumberOf(silent), second = RuleEdits.NumberOf(speaks);
        TradeEdits.Keep(project, Room, first, new Trader { Name = "Марта", Was = ["80000004", second.ToString("X8")] });
        TradeEdits.Keep(project, Room, second, new Trader { Name = "Гас", Goods = Goods.None, Always = [new TraderThing { Item = 12, Count = 2 }], Purse = 0, Minutes = 0 });
        TradeEdits.Keep(project, Room, 0x80000FFF, new Trader { Name = "Никто" });

        var problems = new List<string>();
        var built = new List<BuiltLevel> { new("Стартовая комната", StoryStart.Level, doc.Write(), 1) { From = Room } };
        var lines = Encoding.GetEncoding(1251).GetString(TradeEdits.ForCopy(game, project, built, problems)!).Split('\n');
        Assert.Equal("eck-trade 1", lines[0]);
        Assert.Contains($"start {TradeFile.UsualStart}", lines);
        Assert.Contains($"trader 2 id {first:x8} talks 0 things 18 20 asks 1 gives 0.25 purse 720 every 900 name Марта", lines);
        Assert.Contains($"trader 2 id {second:x8} talks 1 things 2 2 asks 1 gives 0.25 purse 0 every 0 name Гас", lines);
        // the number of somebody who is there now does not mean him
        Assert.Equal(["was 80000004"], lines.Where(l => l.StartsWith("was ")));
        Assert.Contains("always 12 2", lines);
        Assert.Contains(problems, p => p.Contains("«Никто»"));
        Assert.All(["trade", "far", "busy", "body", "less", "broke", "gold", "silver", "copper"], w => Assert.Equal((1, 1), (lines.Count(l => l.StartsWith($"say {w} ")), lines.Count(l => l.StartsWith($"en say {w} ")))));

        var check = ProjectCheck.Run(game, project);
        Assert.Contains(check.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("«Никто»"));
        TradeEdits.Keep(project, Room, 0x80000FFF, null);

        project.ModMoves = false;
        var mod = ModBuilder.Build(game, project.Id, new ModInfo("Лавка"), ModBuilder.Collect(game, project, startRoom: true), t.Sub("Лавка.eckmod"));
        Assert.Equal(ModManifest.TradeFormat, mod.Manifest.Format);
        Assert.Contains("Торговцы: exanima01 — 2", mod.Manifest.Lines);
        var copy = ModInstaller.Install(game, [ModPackage.Open(mod.File)], t.Sub("Copy")).Directory;
        var file = Encoding.GetEncoding(1251).GetString(File.ReadAllBytes(Path.Combine(copy, TradeEdits.ModuleFile)));
        Assert.Contains($"trader 2 id {first:x8} talks 0 ", file);
        Assert.Contains($"trader 2 id {second:x8} talks 1 ", file);
        Assert.Contains("\ntalk 1\n", Encoding.GetEncoding(1251).GetString(File.ReadAllBytes(Path.Combine(copy, PlayFile.FileName))));
        Assert.True(File.Exists(Path.Combine(copy, RuntimeModule.FileName)));
    }

    private static LevelDocument Doc(GameData game) => new(Room, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)));

    /// <summary>The fighter of the arenas in the base of the start room: he goes for whoever comes near.</summary>
    private static byte[] Fighter(LevelDocument doc, out uint template)
    {
        var people = doc.CreatureBase!;
        template = people.Entries.First(e => people.Record(e.Id) is { } r && CharacterRecord.IsValid(r) && CharacterRecord.Name(r).StartsWith("opponent", StringComparison.OrdinalIgnoreCase)).Id;
        return people.Record(template)!;
    }
}
