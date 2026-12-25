using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The level's creature base and the character records of its templates: what creatures hold and wear.</summary>
public sealed class CreatureBaseTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_creature_base_writes_back_byte_for_byte_and_its_records_hold_together()
    {
        using var game = GameData.Open(RealGame.Require());
        int bases = 0, records = 0, v7 = 0;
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
            if (!doc.CreaturesEditable || LevelCreatures.BaseChunk(doc.File) is not { } chunk)
                continue;
            var b = CreatureBase.Parse(chunk);
            Assert.NotNull(b);
            Assert.Equal(chunk, b!.Write());
            Assert.NotNull(doc.CreatureBase);
            bases++;
            foreach (var e in b.Entries.Where(e => e.Size > 0))
            {
                var r = b.Record(e.Id)!;
                Assert.True(CharacterRecord.IsValid(r), $"{path}: запись {e.Id}");
                records++;
                if (CharacterRecord.Type(r) == CharacterRecord.Version7)
                    v7++;
            }
            // the ids grow along the index: the game finds them by halves
            Assert.True(b.Entries.Select(e => e.Id).SequenceEqual(b.Entries.Select(e => e.Id).Order()), $"{path}: номера не по порядку");
        }
        output.WriteLine($"баз существ {bases}, записей {records}, из них v7 {v7}");
        Assert.Equal(13, bases);
        Assert.True(records > 400);
    }

    [SkippableFact]
    public void A_zombie_gets_a_sword_a_shield_and_a_helmet_of_its_own_and_undo_returns_the_level()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var zombie = doc.Creatures.First(c => c.Template == 1);
        var other = doc.Creatures.First(c => c.Template != 1 && !c.HasPose);
        uint otherTemplate = other.Template;
        var record = doc.CharacterOf(zombie)!;
        Assert.Equal("Zombie01", CharacterRecord.Name(record));
        Assert.Equal("G23", CharacterRecord.Code(CharacterRecord.Hand(record, 0)));
        Assert.Equal(["L71"], CharacterRecord.Worn(record).Select(CharacterRecord.Code));
        var club = LevelObjects.DescribeRef(CharacterRecord.Hand(record, 0), doc.File, globals);
        var rags = LevelObjects.DescribeRef(CharacterRecord.Worn(record)[0], doc.File, globals);
        output.WriteLine($"в руке {club.Label} — {club.Category}; надето {rags.Label} — {rags.Category}");
        Assert.Equal(LevelObjectKind.Weapon, club.Category);
        Assert.Equal(LevelObjectKind.Apparel, rags.Category);

        var weapons = LevelObjects.GlobalTemplates(globals, LevelObjectKind.Weapon);
        var shields = LevelObjects.GlobalTemplates(globals, LevelObjectKind.Shield);
        var apparel = LevelObjects.GlobalTemplates(globals, LevelObjectKind.Apparel);
        output.WriteLine($"оружия {weapons.Count}, щитов {shields.Count}, одежды {apparel.Count}");
        output.WriteLine("оружие: " + string.Join(", ", weapons.Take(12).Select(w => w.Label)));
        output.WriteLine("щиты: " + string.Join(", ", shields.Take(8).Select(w => w.Label)));
        Assert.True(weapons.Count > 20 && shields.Count > 3 && apparel.Count > 20);
        var sword = weapons.First(w => (w.Title ?? w.Name).Contains("Sword", StringComparison.OrdinalIgnoreCase));
        var shield = shields.First();
        var helmet = apparel.FirstOrDefault(a => (a.Title ?? a.Name).Contains("Helm", StringComparison.OrdinalIgnoreCase)) ?? apparel.First();
        uint maxId = doc.CreatureBase!.MaxId;

        // 1. a sword: the zombie gets a template of its own after the last; template 1 stays as it was (for others)
        doc.SetCharacter(zombie, CharacterRecord.WithHand(record, 0, sword.Ref));
        Assert.Equal(maxId + 1, zombie.Template);
        Assert.Equal(sword.Ref, CharacterRecord.Hand(doc.CharacterOf(zombie)!, 0));
        Assert.Equal(record, doc.CreatureBase!.Record(1));
        Assert.Equal("Zombie01", CharacterRecord.Name(doc.CharacterOf(zombie)!));

        // 2. a shield and a helmet: the same template of its own, new bytes (no new template)
        var armed = CharacterRecord.WithHand(doc.CharacterOf(zombie)!, 1, shield.Ref);
        armed = CharacterRecord.WithWorn(armed, [.. CharacterRecord.Worn(armed), helmet.Ref]);
        doc.SetCharacter(zombie, armed);
        Assert.Equal(maxId + 1, zombie.Template);
        Assert.Equal(maxId + 1, doc.CreatureBase!.MaxId);
        var now = doc.CharacterOf(zombie)!;
        Assert.True(CharacterRecord.IsValid(now));
        Assert.Equal(shield.Ref, CharacterRecord.Hand(now, 1));
        Assert.Equal([CharacterRecord.Worn(record)[0], helmet.Ref], CharacterRecord.Worn(now));

        // 3. the file reads again: the base, the names, the template of the zombie
        var again = new LevelDocument(StoryStart.Level, doc.Write());
        var z2 = again.Creatures[doc.Creatures.ToList().IndexOf(zombie)];
        Assert.Equal(now, again.CharacterOf(z2));
        Assert.Contains(LevelCreatures.Read(again.File), c => c.Id == (0x80000000 | (maxId + 1)) && c.Name == "Zombie01");

        // 4. another template of the base for a creature (Brennis), then undo everything: the level as it was
        var brennis = doc.CreatureBase!.Entries.First(e => e.Size > 0 && CharacterRecord.Name(doc.CreatureBase!.Record(e.Id)!) == "Brennis").Id;
        doc.SetTemplate(other, brennis);
        Assert.Equal(brennis, other.Template);
        while (doc.CanUndo)
            doc.Undo();
        Assert.Equal(original, doc.Write());
        Assert.Equal(1u, zombie.Template);
        Assert.Equal(otherTemplate, other.Template);
    }
}
