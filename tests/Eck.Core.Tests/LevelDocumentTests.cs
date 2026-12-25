using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Editing a game level: <see cref="LevelDocument"/> and the project's edited levels.</summary>
public sealed class LevelDocumentTests(ITestOutputHelper output)
{
    private const uint Bottle = 109; // objdb.rdb "Bottle 03" (the test level puts it in zone D)

    [SkippableFact]
    public void Untouched_level_writes_back_byte_for_byte_and_undo_returns_to_it()
    {
        using var game = GameData.Open(RealGame.Require());
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        Assert.Equal(original, doc.Write());
        Assert.False(doc.Dirty);

        var moved = doc.Placements.First(p => p.SubChunks.Count == 0);
        var removed = doc.Placements.Skip(10).First();
        var item = doc.Instances.First(i => !i.UsesLevelTemplate && !i.UsesOtherBase);
        int placements = doc.Placements.Count(), instances = doc.Instances.Count;

        doc.Move(moved, moved.LocalMatrix * Matrix4x4.CreateTranslation(120, 0, -80));
        doc.Remove(removed);
        var added = doc.AddPlacement(moved.Name.Text, Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(150, 0, 0)));
        var bottle = doc.AddInstance(Bottle, Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(-120, 10, 0)), "Bottle 03");
        doc.Move(item, item.LocalMatrix * Matrix4x4.CreateTranslation(0, 0, 50));
        Assert.True(doc.Dirty);
        Assert.Equal(5, doc.Edits);
        Assert.Equal(placements, doc.Placements.Count()); // one removed, one added
        Assert.Equal(instances + 1, doc.Instances.Count);
        Assert.Equal(added.Flags, moved.Flags); // a new record of a name the level has takes that record's fields

        // the written file reads back with the changes
        var again = new LevelDocument(StoryStart.Level, doc.Write());
        Assert.Contains(again.Placements, p => p.Name.Text == added.Name.Text && Vector3.Distance(p.Position, added.Position) < 0.01f);
        Assert.Contains(again.Instances, i => i.Ref == Bottle && Vector3.Distance(i.Position, bottle.Position) < 0.01f);
        Assert.Equal(original.Length - RfcPlacement.Size + RfcPlacement.Size + RfcObjectInstance.Size + 8, doc.Write().Length);

        for (int i = 0; i < 5; i++)
            doc.Undo();
        Assert.False(doc.CanUndo);
        Assert.False(doc.Dirty);
        Assert.Equal(original, doc.Write());

        for (int i = 0; i < 5; i++)
            doc.Redo();
        Assert.True(doc.Dirty);
        Assert.Equal(again.Write(), doc.Write());
        output.WriteLine($"exanima01: {placements} placements, {instances} instances; edited file {doc.Write().Length:N0} bytes");
    }

    [SkippableFact]
    public void Creatures_of_every_level_split_and_write_back_and_edits_undo_to_the_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        int levels = 0, creatures = 0;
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
            var read = LevelCreatures.Read(doc.File);
            if (read.Count == 0)
                continue;
            levels++;
            creatures += read.Count;
            Assert.True(doc.CreaturesEditable, $"{path}: блок существ не разобран");
            Assert.Equal(read.Count, doc.Creatures.Count);
            for (int k = 0; k < read.Count; k++)
            {
                Assert.Equal(read[k].Position, doc.Creatures[k].Position);
                Assert.Equal(read[k].Yaw, doc.Creatures[k].Yaw);
                Assert.Equal(read[k].Id, doc.Creatures[k].Id);
            }
        }
        output.WriteLine($"уровней с существами {levels}, существ {creatures}");
        Assert.Equal(477, creatures);

        // exanima01: move and turn one, copy it, remove another, add one of the base; undo all — the file as it was
        var original = game.Read(StoryStart.Level);
        var level = new LevelDocument(StoryStart.Level, original);
        var first = level.Creatures[0];
        var second = level.Creatures[1];
        int count = level.Creatures.Count;
        float yaw0 = first.Yaw;
        var turned = Matrix4x4.CreateRotationY(first.Yaw + 0.5f) * Matrix4x4.CreateTranslation(first.Position + new Vector3(100, 0, -50));
        level.Move(first, turned);
        Assert.Equal(yaw0 + 0.5f, first.Yaw, 4);
        var copy = (RfcCreature)level.Duplicate(first, turned * Matrix4x4.CreateTranslation(80, 0, 0));
        level.Remove(second);
        var added = level.AddCreature(first.Template, StoryStart.Player + new Vector3(200, 0, 0), 1f, "zombie");
        Assert.Equal(count + 1, level.Creatures.Count);
        var reread = LevelCreatures.Read(RfcReader.Parse(level.Write()));
        Assert.Equal(count + 1, reread.Count);
        // (a creature that comes in has a record of its own: CreatureRecordsTests)
        Assert.Contains(reread, c => Vector3.Distance(c.Position, copy.Position) < 0.01f && c.Id == copy.Id && c.Id != first.Id);
        Assert.Contains(reread, c => Vector3.Distance(c.Position, added.Position) < 0.01f && c.State == 0 && c.Extra == 0 && c.Id != first.Id);
        Assert.DoesNotContain(reread, c => Vector3.Distance(c.Position, second.Position) < 0.01f && c.Id == second.Id);
        while (level.CanUndo)
            level.Undo();
        Assert.Equal(original, level.Write());
    }

    [SkippableFact]
    public void A_lying_body_moves_and_turns_with_its_bones_and_undoes_to_the_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var lying = doc.Creatures.Where(c => c.HasPose).ToList();
        Assert.Equal(7, lying.Count);
        Assert.All(doc.Creatures, c => Assert.False(c.HasUnknownParts));
        var body = lying[0];
        var bones = body.BonePositions().ToList();
        Assert.Equal(18, bones.Count);
        // every bone within 2 m of the record: the pose is in world space
        Assert.All(bones, b => Assert.True(Vector3.Distance(b with { Y = 0 }, body.Position with { Y = 0 }) < 200, $"кость {b}, запись {body.Position}"));

        var from = body.Matrix;
        var to = Matrix4x4.CreateRotationY(body.Yaw + MathF.PI / 2) * Matrix4x4.CreateTranslation(body.Position + new Vector3(250, 0, -120));
        doc.Move(body, to);
        Matrix4x4.Invert(from, out var inverse);
        var delta = inverse * to;
        var moved = body.BonePositions().ToList();
        for (int k = 0; k < bones.Count; k++)
            Assert.True(Vector3.Distance(moved[k], Vector3.Transform(bones[k], delta)) < 0.05f, $"кость {k}: {moved[k]}");
        // the bones keep their shape: distances between them are the same
        Assert.Equal(Vector3.Distance(bones[0], bones[5]), Vector3.Distance(moved[0], moved[5]), 2);

        var copy = (RfcCreature)doc.Duplicate(body, body.Matrix * Matrix4x4.CreateTranslation(0, 0, 300));
        Assert.True(Vector3.Distance(copy.BonePositions().First(), moved[0] + new Vector3(0, 0, 300)) < 0.05f);
        while (doc.CanUndo)
            doc.Undo();
        Assert.Equal(original, doc.Write());
    }

    [SkippableFact]
    public void Moving_an_object_moves_its_part_poses_and_a_copy_keeps_them()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        // a door: its leaf pose (sub-chunk 0x3DE0ECAC) is in level space
        var door = doc.Instances.First(i => i.SubChunks.Any(c => c.Type == TestFacilityLevel.PoseChunk));
        var poseBefore = PoseTranslation(door);
        var shift = new Vector3(300, 0, -200);
        doc.Move(door, door.LocalMatrix * Matrix4x4.CreateTranslation(shift));
        Assert.True(Vector3.Distance(PoseTranslation(door), poseBefore + shift) < 0.05f,
            $"поза {PoseTranslation(door)}, ждали {poseBefore + shift}");

        var copy = (RfcObjectInstance)doc.Duplicate(door, door.LocalMatrix * Matrix4x4.CreateTranslation(0, 0, 600));
        Assert.Equal(door.Ref, copy.Ref);
        Assert.Equal(door.Variant, copy.Variant);
        Assert.True(Vector3.Distance(PoseTranslation(copy), PoseTranslation(door) + new Vector3(0, 0, 600)) < 0.05f);

        doc.Undo();
        doc.Undo();
        Assert.True(Vector3.Distance(PoseTranslation(door), poseBefore) < 1e-4f);
        Assert.Equal(game.Read(StoryStart.Level), doc.Write());
    }

    [Fact]
    public void A_new_edit_after_undo_past_the_save_keeps_the_level_unsaved()
    {
        var doc = new LevelDocument(StoryStart.Level, SmallLevel());
        var p = doc.AddPlacement("barrel wdo1 a02", Matrix4x4.CreateTranslation(100, 0, 100));
        doc.MarkSaved();
        doc.Undo();
        Assert.True(doc.Dirty);
        doc.AddPlacement("stool a", Matrix4x4.Identity);
        Assert.True(doc.Dirty);
        Assert.False(doc.Contains(p));
        Assert.Throws<ArgumentException>(() => doc.Move(p, Matrix4x4.Identity));
    }

    [Fact]
    public void Project_keeps_the_edited_level_with_a_backup_and_gives_it_to_the_test_copy()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Правки", null);
        var doc = new LevelDocument(StoryStart.Level, SmallLevel());
        doc.AddPlacement("stool a", Matrix4x4.CreateTranslation(10, 0, 10));
        var entry = project.SaveLevel(doc.Source, doc.Write(), doc.Edits);
        Assert.Equal("levels/exanima01.rfc", entry.File);
        doc.AddPlacement("stool a", Matrix4x4.CreateTranslation(20, 0, 20));
        project.SaveLevel(doc.Source, doc.Write(), 1);
        Assert.Single(Directory.GetFiles(project.BackupDirectory, "exanima01.rfc.*.bak"));

        var reopened = EckProject.Load(project.Directory);
        var found = reopened.FindLevel(StoryStart.Level);
        Assert.NotNull(found);
        Assert.Equal(2, found!.Edits);
        Assert.Equal(doc.Write(), File.ReadAllBytes(reopened.LevelPath(found)));

        var built = LevelPlaytest.AddProjectLevels(reopened, []);
        var level = Assert.Single(built);
        Assert.Equal(StoryStart.Level, level.Target);
        Assert.Equal(2, level.Objects);

        Assert.True(reopened.RemoveLevel(StoryStart.Level));
        Assert.Null(EckProject.Load(project.Directory).FindLevel(StoryStart.Level));
    }

    /// <summary>A minimal level: a grid, an empty placements chunk and an empty object base.</summary>
    private static byte[] SmallLevel()
    {
        var level = new RfcFile();
        level.Chunks.Add(new RfcGridChunk { Width = 2, Height = 2, Walls = new uint[4], Variants = new uint[4], Sets = new uint[4] });
        level.Chunks.Add(new RfcPlacementsChunk());
        var db = new RfcObjectDbChunk();
        db.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));
        level.Chunks.Add(db);
        return RfcWriter.Write(level);
    }

    private static Vector3 PoseTranslation(RfcObjectInstance i)
    {
        var data = i.SubChunks.First(c => c.Type == TestFacilityLevel.PoseChunk).Data;
        const int at = 16 + 4 + 9 * 4;
        return new Vector3(BitConverter.ToSingle(data, at), BitConverter.ToSingle(data, at + 4), BitConverter.ToSingle(data, at + 8));
    }
}
