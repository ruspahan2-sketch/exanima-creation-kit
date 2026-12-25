using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using static Eck.Core.Tests.ObjectDbTests;

namespace Eck.Core.Tests;

/// <summary>
/// The kit's start room for a new game (<see cref="StartRoomLevel"/>) and the level templates it adds
/// (<see cref="LevelTemplates"/>). Why the wall torches need a template of their own: docs/RESEARCH.md §4.11.
/// </summary>
public class StartRoomTests
{
    private const uint TorchKind = RdbPart.Base | RdbPart.Item | 0x100;

    /// <summary>objdb.rdb with one torch template 31: base, item (model TorchA02, texts 1 and 2), light.</summary>
    private static readonly byte[] TorchDb = Database(
        (31, TorchKind,
        [
            (RdbPart.Base, Cat(Name("Torch A01"), U32s(0, 0))),
            (RdbPart.Item, Cat(Name("TorchA02"), U32s(0, 1, 2))),
            (0x100u, U32s(7, 7, 7)),
        ]));

    private static (uint Flags, uint Source) BaseOf(RdbDatabase db, uint id)
    {
        var b = db.Part(id, RdbPart.Base)!;
        return (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)));
    }

    private static (uint Name, uint Description) TextsOf(RdbDatabase db, uint id)
    {
        var i = db.Part(id, RdbPart.Item)!;
        return (BinaryPrimitives.ReadUInt32LittleEndian(i.AsSpan(20)), BinaryPrimitives.ReadUInt32LittleEndian(i.AsSpan(24)));
    }

    [Fact]
    public void Linked_template_takes_the_source_model_and_a_standalone_one_keeps_its_own()
    {
        var global = RdbDatabase.Parse(TorchDb);
        uint linkedId = LevelTemplates.NextId(null);
        var table = LevelTemplates.Add(null, linkedId, TorchKind, LevelTemplates.Derive(global, 31));
        uint ownId = LevelTemplates.NextId(table);
        table = LevelTemplates.Add(table, ownId, TorchKind, LevelTemplates.Standalone(global, 31, "TorchA01"));
        Assert.Equal((1u, 2u), (linkedId, ownId));
        // the game finds templates by binary search: a new id must come after the largest
        Assert.Throws<ArgumentException>(() => LevelTemplates.Add(table, ownId, TorchKind, LevelTemplates.Derive(global, 31)));
        Assert.Throws<ArgumentException>(() => LevelTemplates.Standalone(global, 31, "SixteenCharsLong"));
        Assert.Throws<ArgumentException>(() => LevelTemplates.Derive(global, 999));

        var db = RdbDatabase.Parse(table);
        Assert.Equal([linkedId, ownId], db.Entries.Select(e => e.Id));
        Assert.All(db.Entries, e => Assert.Equal(TorchKind, e.Kind));
        // linked: {1, source}, texts "none" (the source's show); every part copied
        Assert.Equal((1u, 31u), BaseOf(db, linkedId));
        Assert.Equal((LevelTemplates.NoText, LevelTemplates.NoText), TextsOf(db, linkedId));
        Assert.Equal(U32s(7, 7, 7), db.Part(linkedId, 0x100));
        // standalone: {1, 0}, its own model, the source's (global) texts
        Assert.Equal((1u, 0u), BaseOf(db, ownId));
        Assert.Equal("TorchA01", db.Model(ownId));
        Assert.Equal((1u, 2u), TextsOf(db, ownId));
        Assert.Equal(U32s(7, 7, 7), db.Part(ownId, 0x100));

        // the kit reads them the way the game loads them: a linked template shows its source's model
        var odb = new RfcObjectDbChunk();
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectTemplates, table));
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectStrings, LevelTemplates.EmptyStrings()));
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));
        foreach (var id in new[] { linkedId, ownId })
            odb.Instances.Add(new RfcObjectInstance { Ref = id | RfcObjectInstance.LevelTemplateBit, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        var level = new RfcFile();
        level.Chunks.Add(odb);
        var globals = new LevelObjects.Globals(global, RdbStrings.Parse(Strings("Torch", "A torch")));
        var list = LevelObjects.Read(RfcReader.Parse(RfcWriter.Write(level)), globals);
        Assert.Equal(("TorchA02", 31u, "Torch"), (list[0].Model, list[0].SourceTemplate, list[0].Title));
        Assert.Equal(("TorchA01", 0u, "Torch"), (list[1].Model, list[1].SourceTemplate, list[1].Title));
        Assert.Equal(new AssetPath(LevelObjects.Library, "TorchA01"), list[1].ModelPath);
    }

    [Fact]
    public void Empty_strings_are_the_menu_levels_eight_bytes()
    {
        Assert.Equal(U32s(LevelTemplates.StringsMagic, 0), LevelTemplates.EmptyStrings());
    }

    [Fact]
    public void Game_euler_is_the_decompiled_matrix_and_the_start_torch_lies_flat()
    {
        // FUN_10001dab0's nine products, as decompiled
        static float[] Game(float x, float y, float z)
        {
            float sx = MathF.Sin(x), cx = MathF.Cos(x), sy = MathF.Sin(y), cy = MathF.Cos(y), sz = MathF.Sin(z), cz = MathF.Cos(z);
            return [cz * cy, sz, -cz * sy, sx * sy - cx * sz * cy, cx * cz, sx * cy + cx * sz * sy,
                cx * sy + sx * sz * cy, -sx * cz, cx * cy - sx * sz * sy];
        }
        foreach (var d in new System.Numerics.Vector3[] { new(-48, 110, 88), new(30, -70, 15), new(100, 5, -140) })
        {
            var m = StoryStart.GameEuler(d, System.Numerics.Vector3.Zero);
            var r = d * (MathF.PI / 180f);
            float[] ours = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33];
            var game = Game(r.X, r.Y, r.Z);
            for (int i = 0; i < 9; i++)
                Assert.True(MathF.Abs(ours[i] - game[i]) < 1e-5f, $"{d}: [{i}] {ours[i]} != {game[i]}");
        }
        // the torch model's long axis (local Y, the fire at +48) ends up along the floor, as the game shows it
        var along = System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, StoryStart.TorchMatrix);
        Assert.True(MathF.Abs(along.Y) < 0.05f, $"{along}");
        Assert.Equal(StoryStart.Torch, StoryStart.TorchMatrix.Translation);
    }

    [SkippableFact]
    public void Start_room_is_a_closed_room_round_the_story_start_with_torches_the_game_has_pictures_for()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var room = StartRoomLevel.Build(game, globals);
        Assert.Empty(room.Notes);
        var level = RfcReader.Parse(room.Write());

        // the grid keeps exanima01's size (cell centres depend on it); the player and the start torch stand inside
        Assert.Equal((StoryStart.GridWidth, StoryStart.GridHeight), (level.Grid!.Width, level.Grid.Height));
        var (min, max) = StartRoomLevel.Bounds;
        foreach (var p in new[] { StoryStart.Player, StoryStart.Torch, StoryStart.Player + StartRoomLevel.OpponentOffset })
        {
            Assert.InRange(p.X, min.X + 50, max.X - 50);
            Assert.InRange(p.Z, min.Y + 50, max.Y - 50);
        }

        // four holders on the walls with the game's own torch (0.9.50: TorchA02, the one with pictures) in each, a fifth on the
        // floor by the player where the story has it; no template of the kit's own
        var holders = level.Chunks.OfType<RfcPlacementsChunk>().Single().Items;
        Assert.Equal(4, holders.Count);
        Assert.All(holders, h => Assert.Equal(StartRoomLevel.HolderName, h.Name.Text));
        var odb = level.ObjectDb!;
        Assert.Equal(10, odb.Instances.Count);
        Assert.DoesNotContain(odb.Instances, i => i.UsesLevelTemplate);
        var objects = LevelObjects.Read(level, globals);
        Assert.All(objects, o => Assert.True(o.TemplateFound && o.HasModel, o.ToString()));
        var torches = objects.Where(o => string.Equals(o.Model, StartRoomLevel.WallTorchModel, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(5, torches.Count);
        Assert.All(torches, t => Assert.Equal(StoryStart.TorchTemplate, t.Instance.Ref));
        Assert.Single(torches, t => System.Numerics.Vector3.Distance(t.Position, StoryStart.Torch) < 0.01f);
        Assert.DoesNotContain(objects, o => string.Equals(o.Model, StartRoomLevel.TorchWithoutTextures, StringComparison.OrdinalIgnoreCase));

        // the opponent, and the level as a change of the test copy
        Assert.Equal(StartRoomLevel.OpponentName, room.Opponent?.Name);
        Assert.Contains(level.Chunks, c => c.Type == 0xCAC00001);
        var built = room.ToBuiltLevel();
        Assert.Equal(StoryStart.Level, built.Target);
        Assert.Equal([StoryStart.Terrain.Entry], built.RemoveEntries);

        // without the opponent: no creatures chunk, the same objects
        var plain = StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: false));
        Assert.Null(plain.Opponent);
        var plainLevel = RfcReader.Parse(plain.Write());
        Assert.DoesNotContain(plainLevel.Chunks, c => c.Type == 0xCAC00001);
        Assert.Equal(10, plainLevel.ObjectDb!.Instances.Count);
    }

    [SkippableFact]
    public void The_opponent_is_a_creature_of_the_room_and_an_edited_room_keeps_the_creatures_it_has()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);

        // the editor's file of the room without the opponent: exanima01's creature base, nobody in it
        var file = StartRoomLevel.EditableFile(game, globals);
        var editable = RfcReader.Parse(file);
        Assert.Contains(editable.Chunks, c => c.Type == 0xCAC00001);
        Assert.Empty(LevelCreatures.Read(editable));
        Assert.Equal(10, editable.ObjectDb!.Instances.Count);
        // and with it: byte for byte the room the game gets
        var built = StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: true)).Write();
        var peopled = StartRoomLevel.EditableFile(game, globals, opponent: true);
        Assert.Equal(built, StartRoomLevel.FromFile(game, globals, peopled, opponent: true).Write());
        var enemy = Assert.Single(LevelCreatures.Read(RfcReader.Parse(peopled)));
        Assert.Equal((StartRoomLevel.OpponentName, StartRoomLevel.OpponentPosition), (enemy.Name, enemy.Position));

        // what the launch is asked about does not touch a room of this kit: nobody is put in, nobody taken away
        var without = StartRoomLevel.FromFile(game, globals, file, opponent: true);
        Assert.Null(without.Opponent);
        var level = RfcReader.Parse(without.Write());
        Assert.DoesNotContain(level.Chunks, c => c.Type == 0xCAC00001);
        Assert.Equal(10, level.ObjectDb!.Instances.Count);
        Assert.Equal(StoryStart.Level, without.ToBuiltLevel().Target);
        Assert.NotNull(StartRoomLevel.FromFile(game, globals, peopled, opponent: false).Opponent);

        // the opponent moved like any creature: the game gets it there
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, peopled);
        Assert.True(doc.CreaturesEditable);
        var aside = StartRoomLevel.OpponentPosition + new System.Numerics.Vector3(150, 0, 80);
        doc.Move(doc.Creatures[0], System.Numerics.Matrix4x4.CreateRotationY(1f) * System.Numerics.Matrix4x4.CreateTranslation(aside));
        doc.AddCreature(7, StoryStart.Player + new System.Numerics.Vector3(200, 0, 0), 1f, "человек");
        var edited = doc.Write();
        var both = StartRoomLevel.FromFile(game, globals, edited, opponent: false);
        Assert.Equal(["Zombie01", "opponent01"], LevelCreatures.Read(RfcReader.Parse(both.Write())).Select(c => c.Name));
        Assert.Equal(aside, both.Opponent!.Position);
        Assert.Same(edited, StartRoomLevel.Upgrade(game, globals, edited, opponent: true));
    }

    [SkippableFact]
    public void A_room_of_an_earlier_kit_gets_the_creature_base_torches_with_pictures_and_the_opponent()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var file = StartRoomLevel.EditableFile(game, globals);
        // as the kit saved it up to 0.9.49: the wall torches through a template of their own with TorchA01, none on the floor
        var old = RfcReader.Parse(file);
        var db = old.ObjectDb!;
        db.Instances.RemoveAll(i => System.Numerics.Vector3.Distance(i.LocalMatrix.Translation, StoryStart.Torch) < 0.01f);
        var table = db.SubChunks.First(c => c.Type == RfcChunkTypes.ObjectTemplates);
        uint own = LevelTemplates.NextId(table.Data);
        table.Data = LevelTemplates.Add(table.Data, own, globals.Database.KindOf(StoryStart.TorchTemplate),
            LevelTemplates.Standalone(globals.Database, StoryStart.TorchTemplate, StartRoomLevel.TorchWithoutTextures));
        foreach (var t in db.Instances.Where(i => i.Ref == StoryStart.TorchTemplate))
            t.Ref = RfcObjectInstance.LevelTemplateBit | own;
        var bytes = RfcWriter.Write(old);
        Assert.Equal(4, LevelObjects.Read(RfcReader.Parse(bytes), globals).Count(o => o.Model == StartRoomLevel.TorchWithoutTextures));

        var now = RfcReader.Parse(StartRoomLevel.Upgrade(game, globals, bytes, opponent: true));
        var objects = LevelObjects.Read(now, globals);
        Assert.Equal(5, objects.Count(o => o.Model == StartRoomLevel.WallTorchModel));
        Assert.DoesNotContain(objects, o => o.Model == StartRoomLevel.TorchWithoutTextures);
        Assert.Equal(StartRoomLevel.OpponentName, Assert.Single(LevelCreatures.Read(now)).Name);
        Assert.Empty(LevelCreatures.Read(RfcReader.Parse(StartRoomLevel.Upgrade(game, globals, bytes, opponent: false))));

        // saved before creatures could be put in at all: it gets the base
        var bare = RfcReader.Parse(file);
        bare.Chunks.RemoveAll(c => c.Type == 0xCAC00001);
        Assert.Equal(file, StartRoomLevel.WithCreatureBase(game, RfcWriter.Write(bare)));
        Assert.Same(file, StartRoomLevel.WithCreatureBase(game, file));
    }

    [SkippableFact]
    public void The_character_is_moved_like_a_record_and_the_project_keeps_its_place()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var dir = Directory.CreateTempSubdirectory("eck-start-");
        try
        {
            var project = Projects.EckProject.Create(Path.Combine(dir.FullName, "p"), "p", game.Install);
            var doc = new LevelDocument(StartRoomLevel.ProjectSource, StartRoomLevel.EditableFile(game, globals)) { Start = new LevelStart(StoryStart.Player, -MathF.PI / 2) };
            var start = doc.Start!;
            var before = doc.Write();
            Assert.False(start.Moved);
            doc.Move(start, System.Numerics.Matrix4x4.CreateRotationY(0.5f) * System.Numerics.Matrix4x4.CreateTranslation(8000, 30, 4000));
            Assert.True(start.Moved && doc.CanUndo && !doc.Dirty);
            Assert.Equal(new System.Numerics.Vector3(8000, 30, 4000), start.Feet);
            Assert.Equal(0.5f, start.Yaw, 4);
            // the level's file has nothing of it
            Assert.Equal(before, doc.Write());
            Assert.Throws<InvalidOperationException>(() => doc.Remove(start));
            Assert.Throws<InvalidOperationException>(() => doc.Duplicate(start, start.Matrix));

            LevelStarts.Keep(project, doc.Source, start.Now);
            var kept = LevelStarts.Find(project, StartRoomLevel.ProjectSource)!;
            Assert.Equal(start.Feet, kept.Feet);
            Assert.Equal(0.5f, kept.Yaw, 4);
            Assert.Null(LevelStarts.Find(project, StoryStart.Level));
            doc.Undo();
            Assert.False(start.Moved);
            LevelStarts.Keep(project, doc.Source, null);
            Assert.Null(LevelStarts.Find(project, StartRoomLevel.ProjectSource));

            // a real edit counts, undone or not
            doc.AddLight(StoryStart.Player);
            Assert.True(doc.Dirty);
            doc.MarkSaved();
            doc.PlaceStart(new StandPlace(new(1, 2, 3), 0));
            Assert.False(doc.Dirty);
            doc.Undo();
            doc.Undo();
            Assert.True(doc.Dirty);
            doc.PlaceStart(new StandPlace(new(4, 5, 6), 0));
            Assert.True(doc.Dirty);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [SkippableFact]
    public void The_room_has_a_key_of_its_own_in_a_project()
    {
        // the room's key in a project is not a game file and never goes into a copy by itself
        Assert.True(StartRoomLevel.IsProjectSource(AssetPath.Parse(StartRoomLevel.ProjectSource.ToString())));
        Assert.False(StartRoomLevel.IsProjectSource(StoryStart.Level));
    }
}
