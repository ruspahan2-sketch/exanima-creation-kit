using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>Every creature of a level has a record of its own (0.9.57): two bodies of one record stop the game for ever when one is wounded near the other.</summary>
public class CreatureRecordsTests
{
    /// <summary>The start room with one zombie.</summary>
    private static LevelDocument Room(GameData game, out RfcCreature first)
    {
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)));
        first = doc.AddCreature(StartRoomLevel.OpponentTemplate(doc.File)!.Value, StartRoomLevel.OpponentPosition, 0, "первый");
        return doc;
    }

    [SkippableFact]
    public void No_creatures_of_the_games_levels_share_a_record()
    {
        using var game = GameData.Open(RealGame.Require());
        int creatures = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var doc = new LevelDocument(path, game.Read(path));
            Assert.Equal(0, doc.Separated);
            Assert.False(doc.Dirty);
            creatures += doc.Creatures.Count;
        }
        Assert.True(creatures > 400, $"{creatures}");
    }

    [SkippableFact]
    public void A_copy_and_a_second_creature_of_a_template_get_records_of_their_own()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = Room(game, out var first);
        var before = doc.Write();
        var copy = (RfcCreature)doc.Duplicate(first, first.Matrix * Matrix4x4.CreateTranslation(200, 0, 0));
        var third = doc.AddCreature(first.Template, new Vector3(8000, 0, 3700), 0, "ещё один");
        Assert.Equal(3, new[] { first.Template, copy.Template, third.Template }.Distinct().Count());
        Assert.Equal(doc.CharacterOf(first), doc.CharacterOf(copy));
        Assert.Equal(doc.CharacterOf(first), doc.CharacterOf(third));
        // each is one step back
        Assert.Equal(3, doc.Edits);
        doc.Undo();
        doc.Undo();
        Assert.Equal(before, doc.Write());
        doc.Redo();
        Assert.Equal(2, doc.Creatures.Select(c => c.Template).Distinct().Count());
    }

    [SkippableFact]
    public void A_level_saved_with_one_record_for_all_is_mended_when_it_is_read()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = Room(game, out var first);
        for (int k = 1; k <= 3; k++)
            doc.SetTemplate((RfcCreature)doc.Duplicate(first, first.Matrix * Matrix4x4.CreateTranslation(200 * k, 0, 0)), first.Template);
        var old = doc.Write();
        var read = new LevelDocument(StartRoomLevel.ProjectSource, old);
        Assert.Equal(3, read.Separated);
        Assert.True(read.Dirty);
        Assert.Equal(4, read.Creatures.Select(c => c.Template).Distinct().Count());
        Assert.All(read.Creatures, c => Assert.Equal(doc.CharacterOf(first), read.CharacterOf(c)));
        // and once is enough
        var again = new LevelDocument(StartRoomLevel.ProjectSource, read.Write());
        Assert.Equal(0, again.Separated);
        Assert.Equal(read.Write(), CreatureRecords.Separate(StartRoomLevel.ProjectSource, old));
        Assert.Same(old = again.Write(), CreatureRecords.Separate(StartRoomLevel.ProjectSource, old));
    }
}
