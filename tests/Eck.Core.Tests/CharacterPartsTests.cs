using Eck.Core.Assets;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The bag and the roles of character records (research r8): reading, writing, roles given as the game gives them.</summary>
public sealed class CharacterPartsTests(ITestOutputHelper output)
{
    private static IEnumerable<(string Level, uint Id, byte[] Record)> AllRecords(GameData game)
    {
        foreach (var path in LevelScene.FindLevels(game))
        {
            LevelDocument doc;
            try
            {
                doc = new LevelDocument(path, game.Read(path));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (doc.CreatureBase is not { } b)
                continue;
            foreach (var e in b.Entries.Where(e => e.Size > 0))
                yield return (path.Entry, e.Id, b.Record(e.Id)!);
        }
    }

    [SkippableFact]
    public void Every_record_reads_its_bag_and_roles_and_writes_them_back_byte_for_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = CharacterRoles.Load(game);
        int records = 0, v7 = 0, things = 0, inHand = 0, rebuilt = 0, removedAndGiven = 0;
        var differ = new List<string>();
        foreach (var (level, id, r) in AllRecords(game))
        {
            records++;
            Assert.True(CharacterRecord.Locate(r) != null, $"{level} {id}: запись не разбирается");
            var bag = CharacterRecord.Inventory(r);
            things += bag.Count;
            inHand += bag.Count(e => e.InHand);
            Assert.Equal(r, CharacterRecord.WithInventory(r, bag));
            if (CharacterRecord.Type(r) != CharacterRecord.Version7)
            {
                Assert.Null(CharacterRecord.Roles(r));
                continue;
            }
            v7++;
            var list = CharacterRecord.Roles(r);
            Assert.NotNull(list);
            Assert.Equal(r, CharacterRecord.WithRoles(r, list!));
            Assert.All(list!, e => Assert.True(roles.Has(e.Id), $"{level} {id}: роли {e.Id} нет в charroles.rdb"));

            // given again from nothing, in the order they were given (the list holds the newest first)
            var again = new List<RoleEntry>();
            foreach (var e in list!.Where(e => e.Direct).Reverse())
                again = roles.Add(again, e.Id);
            if (Same(list!, again))
            {
                rebuilt++;
                // the first role taken and given again: the same list
                uint first = list!.FirstOrDefault(e => e.Direct)?.Id ?? 0;
                if (first == 0 || Same(list!, roles.Add(roles.Remove(list!, first), first)))
                    removedAndGiven++;
            }
            else
                differ.Add(roles.Describe(list!));
        }
        output.WriteLine($"записей {records}, v7 {v7}; вещей в сумках {things}, из них в руке {inHand}");
        output.WriteLine($"роли, выданные заново, как в файле: {rebuilt} из {v7}; снять и выдать первую — то же: {removedAndGiven}");
        foreach (var g in differ.GroupBy(d => d).OrderByDescending(g => g.Count()))
            output.WriteLine($"  не так: {g.Count()} × {g.Key}");
        Assert.True(records > 400);
        Assert.True(rebuilt >= 400, $"как в файле {rebuilt}");
        Assert.Equal(rebuilt, removedAndGiven);
        // the lists that differ only lack parents the game would add (records made by another tool)
        Assert.All(differ, d => Assert.True(d.Contains("Demon") || d.Contains("XA Undead Bandit"), d));
    }

    [SkippableFact]
    public void The_offered_roles_are_the_game_roles_they_say()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = CharacterRoles.Load(game);
        string[] factions = ["Human", "Undead", "Corpse", "Skeleton", "Ancient", "Demon", "Animal", "Golem", "Unaligned", "Faction 1", "Faction 2"];
        Assert.Equal(factions, CharacterRoles.Factions.Select(f => roles.Name(f.Id)));
        Assert.Equal(["Activity Wait", "Activity Sleep", "Activity Patrol"], CharacterRoles.Activities.Skip(1).Select(a => roles.Name(a.Id)));
        Assert.Contains("Actor.Activity = 2", roles.Role(33)!.Script);
        Assert.Contains("Actor.Activity = 3", roles.Role(44)!.Script);
        Assert.Contains("Actor.Activity = 7", roles.Role(43)!.Script);
        Assert.Equal([8u, 2u], roles.Chain(8));
        Assert.Throws<ArgumentException>(() => roles.Add([], 999));
        output.WriteLine($"ролей в charroles.rdb: {roles.All.Count}");
    }

    [SkippableFact]
    public void Zombie01_becomes_a_standing_human_and_carries_a_key()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = CharacterRoles.Load(game);
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var zombie = doc.Creatures.First(c => c.Template == 1);
        var r = doc.CharacterOf(zombie)!;
        var list = CharacterRecord.Roles(r)!;
        output.WriteLine($"Zombie01: {roles.Describe(list)}; сумка: {string.Join(", ", CharacterRecord.Inventory(r).Select(e => $"{CharacterRecord.Code(e.Ref)} 0x{e.Flags:X} ({e.X}, {e.Y})"))}");
        Assert.Equal("Corpse* | Undead+1", roles.Describe(list));
        Assert.Equal(8u, CharacterRoles.FactionOf(list));

        var human = roles.WithFaction(list, 1);
        Assert.Equal("Human*", roles.Describe(human));
        var standing = roles.WithActivity(human, 33);
        Assert.Equal("Activity Wait* | Human*", roles.Describe(standing));
        Assert.Equal("Activity Wait* | Skeleton* | Undead+1", roles.Describe(roles.WithFaction(standing, 9)));
        Assert.Equal("Human*", roles.Describe(roles.WithActivity(standing, 0)));

        var edited = CharacterRecord.WithRoles(r, standing);
        Assert.Equal(r.Length, edited.Length); // two entries of 12 bytes instead of two
        Assert.Equal("Activity Wait* | Human*", roles.Describe(CharacterRecord.Roles(edited)!));
        Assert.Equal(CharacterRecord.Inventory(r), CharacterRecord.Inventory(edited));
        Assert.Equal(CharacterRecord.Worn(r), CharacterRecord.Worn(edited));
        Assert.True(CharacterRecord.IsValid(edited));

        // a key in the bag at the game's own place, then the next thing beside it
        var bag = CharacterRecord.Inventory(edited);
        var place = CharacterRecord.PlaceFor(bag);
        Assert.Equal((CharacterRecord.NewX, CharacterRecord.NewY), place);
        bag.Add(new InventoryEntry(120, 0, place.X, place.Y));
        var carrying = CharacterRecord.WithInventory(edited, bag);
        Assert.Equal(edited.Length + 12, carrying.Length);
        Assert.Equal(bag, CharacterRecord.Inventory(carrying));
        Assert.Equal(standing.Select(e => e.Id), CharacterRecord.Roles(carrying)!.Select(e => e.Id));
        Assert.Equal(((short)140, (short)4), CharacterRecord.PlaceFor(bag));
    }

    [SkippableFact]
    public void A_new_weapon_in_hand_takes_the_old_ones_place_in_the_bag()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var r = doc.CharacterOf(doc.Creatures.First(c => c.Template == 1))!;
        Assert.Equal(23u, CharacterRecord.Hand(r, 0)); // Hatchet
        var before = CharacterRecord.Inventory(r);
        var copy = before.FirstOrDefault(e => e.InHand && (e.Ref & 0x80000000) != 0);
        Assert.True(copy.Ref != 0, "у Zombie01 в сумке нет копии уровня в руке");
        uint SourceOf(uint reference) => reference == copy.Ref ? 23u : 0u;

        var sword = CharacterRecord.WithHeld(r, 0, 1085, SourceOf);
        var after = CharacterRecord.Inventory(sword);
        Assert.Equal(1085u, CharacterRecord.Hand(sword, 0));
        Assert.DoesNotContain(after, e => e.Ref == copy.Ref);
        Assert.Single(after, e => e.InHand && e.Ref == 1085);
        Assert.Equal(before.Count, after.Count);

        var empty = CharacterRecord.WithHeld(sword, 0, 0, SourceOf);
        Assert.DoesNotContain(CharacterRecord.Inventory(empty), e => e.Ref == 1085);
        Assert.Equal(before.Count - 1, CharacterRecord.Inventory(empty).Count);
    }

    private static bool Same(IReadOnlyList<RoleEntry> a, IReadOnlyList<RoleEntry> b) =>
        a.Select(e => (e.Id, e.Direct, e.Inherited)).SequenceEqual(b.Select(e => (e.Id, e.Direct, e.Inherited)));
}
