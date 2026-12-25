using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>Level object database 0xDBC0, objdb.rdb / objstrings.rdb readers and the display model (docs/RESEARCH.md §4.8).</summary>
public class ObjectDbTests
{
    internal static byte[] U32s(params uint[] v)
    {
        var b = new byte[v.Length * 4];
        for (int i = 0; i < v.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), v[i]);
        return b;
    }

    internal static byte[] Name(string s)
    {
        var b = new byte[16];
        Encoding.Latin1.GetBytes(s).CopyTo(b, 0);
        return b;
    }

    internal static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>objdb.rdb layout: magic, (n+1)·16, index {id, kind, offset, size}, 16-byte tail, records of parts.</summary>
    internal static byte[] Database(params (uint Id, uint Kind, (uint Kind, byte[] Data)[] Parts)[] records)
    {
        var data = new List<byte>();
        var index = new List<byte>();
        foreach (var (id, kind, parts) in records)
        {
            int off = data.Count;
            foreach (var (k, d) in parts)
                data.AddRange(Cat(U32s(k, (uint)(8 + d.Length)), d));
            index.AddRange(U32s(id, kind, (uint)off, (uint)(data.Count - off)));
        }
        return Cat(U32s(RdbDatabase.Magic, (uint)((records.Length + 1) * 16)), index.ToArray(), new byte[16], data.ToArray());
    }

    internal static byte[] Strings(params string[] texts)
    {
        var pool = new List<byte>();
        var index = new List<byte>();
        foreach (var t in texts)
        {
            index.AddRange(U32s(0, 1, (uint)pool.Count, (uint)t.Length));
            pool.AddRange(Encoding.Latin1.GetBytes(t));
        }
        return Cat(U32s(RdbStrings.Magic, (uint)((texts.Length + 1) * 16)), index.ToArray(), new byte[16], pool.ToArray());
    }

    private static readonly byte[] GlobalDb = Database(
        (42, RdbPart.Base | RdbPart.Item | RdbPart.Container,
        [
            (RdbPart.Base, Cat(Name("Chest A01"), U32s(0, 7))),
            (RdbPart.Item, Cat(Name("chest a01"), U32s(0, 2, 0))),
            (RdbPart.Container, Cat(U32s(0x0032_0041), new byte[20])),
        ]),
        (131, RdbPart.Base | RdbPart.Item, [(RdbPart.Base, Cat(Name("Table A"), U32s(0, 9))), (RdbPart.Item, Cat(Name("@table a"), U32s(0, 0)))]));

    private static readonly byte[] LevelDb = Database(
        (1, RdbPart.Base | RdbPart.Trigger,
        [
            (RdbPart.Base, Cat(Name(">exanima02"), U32s(0, 0))),
            (RdbPart.Trigger, Cat([225, 0, 150, 0, 225, 0, 0, 0], U32s(0x1120, 1, 3, 0))),
        ]),
        // a level copy of the chest (parent 42) whose own name string is "none": the name comes from the source
        (2, RdbPart.Base | RdbPart.Item | RdbPart.Container,
        [
            (RdbPart.Base, Cat(Name("Chest A01"), U32s(0, 42))),
            (RdbPart.Item, Cat(Name("chest a01"), U32s(0, 0x80000000, 0))),
        ]),
        (3, RdbPart.Base | RdbPart.Item, [(RdbPart.Base, Cat(Name("Note"), U32s(0, 0))), (RdbPart.Item, Cat(Name("letter a"), U32s(0, 0x80000001, 0)))]));

    private static RfcFile SyntheticLevel()
    {
        var odb = new RfcObjectDbChunk();
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectTemplates, LevelDb));
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectStrings, Strings("Teleport note")));
        odb.SubChunks.Add(new RfcRawChunk(RfcChunkTypes.ObjectInstances, []));
        var chest = new RfcObjectInstance { Ref = 42, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 10, 20, 30] };
        chest.SubChunks.Add(new RfcRawChunk(0x3DE0ECAC, [1, 2, 3]));
        odb.Instances.Add(chest);
        odb.Instances.Add(new RfcObjectInstance { Ref = 0x80000001, Variant = 1, Flags = 0x80000, Matrix = [0, 0, -1, 0, 1, 0, 1, 0, 0, 100, 0, -50] });
        odb.Instances.Add(new RfcObjectInstance { Ref = 0x80000002, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        odb.Instances.Add(new RfcObjectInstance { Ref = 0x80000003, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        odb.Instances.Add(new RfcObjectInstance { Ref = 131, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        odb.Instances.Add(new RfcObjectInstance { Ref = 999, Matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] });
        var file = new RfcFile();
        file.Chunks.Add(new RfcPlacementsChunk());
        file.Chunks.Add(odb);
        return file;
    }

    [Fact]
    public void Object_database_round_trips_typed()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        var back = RfcReader.Parse(bytes);
        var odb = Assert.IsType<RfcObjectDbChunk>(back.ObjectDb);
        Assert.Equal([RfcChunkTypes.ObjectTemplates, RfcChunkTypes.ObjectStrings, RfcChunkTypes.ObjectInstances], odb.SubChunks.Select(c => c.Type));
        Assert.Equal(6, odb.Instances.Count);
        Assert.Equal(new Vector3(10, 20, 30), odb.Instances[0].Position);
        Assert.Equal(0x3DE0ECACu, Assert.Single(odb.Instances[0].SubChunks).Type);
        Assert.True(odb.Instances[1].UsesLevelTemplate);
        Assert.Equal((1u, 1u, 0x80000u), (odb.Instances[1].TemplateId, odb.Instances[1].Variant, odb.Instances[1].Flags));
        Assert.Equal(LevelDb, odb.Templates);
        Assert.Equal(bytes, RfcWriter.Write(back));
    }

    [Fact]
    public void Odd_object_database_stays_raw_and_round_trips()
    {
        var bytes = RfcWriter.Write(SyntheticLevel());
        // instance count of 0xDBCE one too high: the whole 0xDBC0 stays raw, the file is written back as it was
        int at = FindU32(bytes, RfcChunkTypes.ObjectInstances) + 8;
        Assert.Equal(6u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)));
        bytes[at] = 7;
        var parsed = RfcReader.Parse(bytes);
        Assert.Null(parsed.ObjectDb);
        Assert.Contains(parsed.Chunks, c => c is RfcRawTopChunk { Type: RfcChunkTypes.ObjectDb });
        Assert.Equal(bytes, RfcWriter.Write(parsed));

        // an older RFC version has a different instance layout: kept raw
        var old = RfcWriter.Write(SyntheticLevel());
        BinaryPrimitives.WriteUInt16LittleEndian(old.AsSpan(2), RfcChunkTypes.VersionOld);
        var parsedOld = RfcReader.Parse(old);
        Assert.Null(parsedOld.ObjectDb);
        Assert.Equal(old, RfcWriter.Write(parsedOld));
    }

    private static int FindU32(byte[] b, uint v)
    {
        for (int i = 0; i + 4 <= b.Length; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i)) == v)
                return i;
        }
        throw new InvalidOperationException($"{v:X} not found");
    }

    [Fact]
    public void Level_objects_resolve_templates_names_and_triggers()
    {
        var globals = new LevelObjects.Globals(RdbDatabase.Parse(GlobalDb), RdbStrings.Parse(Strings("Letter", "Chest")));
        var list = LevelObjects.Read(RfcReader.Parse(RfcWriter.Write(SyntheticLevel())), globals);
        Assert.Equal(6, list.Count);

        var chest = list[0];
        Assert.Equal(("Chest A01", "chest a01", "Chest", LevelObjectKind.Container), (chest.Name, chest.Model, chest.Title, chest.Category));
        Assert.Equal(new AssetPath("Objects.rpk", "chest a01"), chest.ModelPath);

        var exit = list[1];
        Assert.Equal(LevelObjectKind.Trigger, exit.Category);
        Assert.NotNull(exit.Trigger);
        Assert.Equal((TriggerKind.Exit, 3u), (exit.Trigger.Kind, exit.Trigger.B));
        Assert.Equal(new Vector3(225, 150, 225), exit.Trigger.Size);
        Assert.Equal("Выход → exanima02", exit.Label);
        Assert.Null(exit.Model);

        Assert.Equal(("Chest", 42u), (list[2].Title, list[2].SourceTemplate)); // name of the copy's source
        Assert.Equal("Teleport note", list[3].Title);                          // the level's own string
        Assert.True(list[4].BuiltFromParts);
        Assert.Null(list[4].ModelPath);
        Assert.False(list[5].TemplateFound);
        Assert.Equal("?", list[5].Name);
    }

    [Fact]
    public void Empty_libraries_are_the_bare_header()
    {
        // 11 levels of the game (the menu, the arenas…) store an empty string library as 8 bytes: magic + 16
        Assert.Equal(0, RdbStrings.Parse(U32s(RdbStrings.Magic, 16)).Count);
        Assert.Null(RdbStrings.Parse(U32s(RdbStrings.Magic, 16)).Text(1));
        Assert.Empty(RdbDatabase.Parse(U32s(RdbDatabase.Magic, 16)).Entries);
        Assert.Throws<InvalidDataException>(() => RdbStrings.Parse(U32s(RdbDatabase.Magic, 16)));
    }

    [Fact]
    public void Cp1252_maps_the_high_range()
    {
        Assert.Equal("“a”—€", RdbStrings.Cp1252(new byte[] { 0x93, (byte)'a', 0x94, 0x97, 0x80 }));
    }

    [SkippableFact]
    public void Real_levels_object_database_is_typed_and_resolves()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var objects = game.Package(LevelObjects.Library);
        int levels = 0, instances = 0, triggers = 0, parts = 0, none = 0, missingModels = 0;
        LevelObject? torch = null;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var rfc = RfcReader.Parse(game.Read(path));
            Assert.DoesNotContain(rfc.Chunks, c => c is RfcRawTopChunk { Type: RfcChunkTypes.ObjectDb });
            if (rfc.ObjectDb == null)
                continue;
            levels++;
            // the level's own templates and strings read without a problem (empty ones are 8-byte headers)
            if (rfc.ObjectDb.Templates is { } templates)
                RdbDatabase.Parse(templates);
            if (rfc.ObjectDb.Strings is { } strings)
                RdbStrings.Parse(strings);
            var list = LevelObjects.Read(rfc, globals);
            Assert.All(list, o => Assert.True(o.TemplateFound, $"{path}: {o}"));
            instances += list.Count;
            triggers += list.Count(o => o.Category == LevelObjectKind.Trigger);
            parts += list.Count(o => o.BuiltFromParts);
            none += list.Count(o => o.Model == null);
            missingModels += list.Count(o => o.HasModel && objects.Find(o.Model!) == null);
            if (path.Entry.Equals("menuscene.rfc", StringComparison.OrdinalIgnoreCase))
                torch = list.FirstOrDefault(o => o.Name == "Torch A01");
        }
        // docs/RESEARCH.md §4.8: 28 levels, 14 598 instances, 141 triggers, 383 built from parts, 153 without a model
        Assert.Equal((28, 14598, 141, 383, 153, 0), (levels, instances, triggers, parts, none, missingModels));
        Assert.NotNull(torch);
        Assert.True(Vector3.Distance(torch.Position, new Vector3(511, 230, 42)) < 2, $"факел меню: {torch.Position}");
    }
}
