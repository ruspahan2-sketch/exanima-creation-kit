using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>What a chest holds and which key a door takes: parts of the level's templates edited through the document.</summary>
public sealed class ContainerDoorTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_container_part_reads_and_writes_back_and_every_level_template_table_replaces_a_record()
    {
        using var game = GameData.Open(RealGame.Require());
        int containers = 0, entries = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            RfcFile file;
            try
            {
                file = RfcReader.Parse(game.Read(path));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (file.ObjectDb?.Templates is not { } table)
                continue;
            var db = RdbDatabase.Parse(table);
            foreach (var e in db.Entries)
            {
                if (db.Part(e.Id, RdbPart.Container) is not { } part)
                    continue;
                Assert.True(ContainerPart.IsValid(part), $"{path}: хранилище {e.Id}");
                Assert.Equal(part, ContainerPart.WithEntries(part, ContainerPart.Entries(part)));
                var record = db.Record(e.Id)!;
                Assert.Equal(record, TemplateRecord.WithPart(record, RdbPart.Container, part));
                containers++;
                entries += ContainerPart.Count(part);
            }
            // a record replaced by itself: the same parts, the index kind as it was
            var first = db.Entries.First(e => e.Size > 0);
            var replaced = RdbDatabase.Parse(LevelTemplates.Replace(table, first.Id, db.Record(first.Id)!));
            Assert.Equal(db.Record(first.Id), replaced.Record(first.Id));
            Assert.Equal(db.KindOf(first.Id), replaced.KindOf(first.Id));
            Assert.Equal(db.Entries.Count, replaced.Entries.Count);
        }
        output.WriteLine($"хранилищ {containers}, записей содержимого {entries}");
        // 1282 of them are placed (one instance each), one more template sits in a table unused
        Assert.Equal(1283, containers);
    }

    [SkippableFact]
    public void A_chest_gets_a_sword_and_a_key_a_copy_gets_a_template_of_its_own_a_door_unlocks_and_undo_returns_the_level()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var db = doc.LevelTemplates!;
        var chests = doc.Instances.Where(i => i.UsesLevelTemplate && db.Part(i.TemplateId, RdbPart.Container) != null)
            .OrderBy(i => Vector3.Distance(i.LocalMatrix.Translation, StoryStart.Player)).ToList();
        var chest = chests[0];
        var part = db.Part(chest.TemplateId, RdbPart.Container)!;
        var before = ContainerPart.Entries(part);
        output.WriteLine($"ближний сундук: {db.Name(chest.TemplateId)} L{chest.TemplateId} в {chest.LocalMatrix.Translation} " +
                         $"({Vector3.Distance(chest.LocalMatrix.Translation, StoryStart.Player):0} см от начала), панель {ContainerPart.Width(part)}×{ContainerPart.Height(part)}, " +
                         $"ёмкость {ContainerPart.Capacity(part)}, наибольший размер {ContainerPart.LargestSize(part)}");
        foreach (var e in before)
            output.WriteLine($"  {(e.IsEmpty ? "пусто" : LevelObjects.DescribeRef(e.Ref, doc.File, globals).Label)} variant 0x{e.Variant:X} ({e.X}, {e.Y})");

        var items = LevelObjects.ContainerItems(globals, ContainerPart.LargestSize(part));
        var keys = LevelObjects.Keys(doc.File, globals);
        output.WriteLine($"влезает вещей {items.Count}; ключей {keys.Count}: {string.Join(", ", keys.Take(8).Select(k => k.Label))}");
        Assert.True(items.Count > 50 && keys.Count > 10);
        Assert.Contains(keys, k => (k.Ref & RfcObjectInstance.LevelTemplateBit) != 0);
        var sword = items.FirstOrDefault(i => (i.Title ?? i.Name).Contains("Sword")) ?? items.First(i => i.Category == LevelObjectKind.Weapon);
        var key = keys.First(k => (k.Ref & RfcObjectInstance.LevelTemplateBit) != 0);
        var tables = LevelObjects.LootTables(doc.File, globals);
        output.WriteLine($"в сундук: {sword.Label} размер {sword.Size}; таблиц уровня {tables.Count(t => (t.Ref & RfcObjectInstance.LevelTemplateBit) != 0)}, " +
                         $"игры {tables.Count(t => (t.Ref & RfcObjectInstance.LevelTemplateBit) == 0)}; оружие, что влезает: " +
                         string.Join(", ", items.Where(i => i.Category == LevelObjectKind.Weapon).Take(12).Select(i => $"{i.Label}/{i.Size}")));
        Assert.Contains(tables, t => t.IsTable && (t.Ref & RfcObjectInstance.LevelTemplateBit) != 0);

        // 1. a sword and a key in the chest, the first thing out: its own template, changed in place
        var list = before.Skip(1).ToList();
        list.Add(ContainerPart.NewEntry(part, sword.Ref, list.Count));
        list.Add(ContainerPart.NewEntry(part, key.Ref, list.Count));
        uint chestRef = chest.Ref, kind = db.KindOf(chest.TemplateId);
        doc.SetObjectTemplate(chest, TemplateRecord.WithPart(db.Record(chest.TemplateId)!, RdbPart.Container, ContainerPart.WithEntries(part, list)), kind, "сундук");
        Assert.Equal(chestRef, chest.Ref);
        var now = ContainerPart.Entries(doc.LevelTemplates!.Part(chest.TemplateId, RdbPart.Container)!);
        Assert.Equal(list, now);
        Assert.Equal(kind, doc.LevelTemplates!.KindOf(chest.TemplateId));
        Assert.Equal(db.Entries.Count, doc.LevelTemplates!.Entries.Count);

        // 2. a copy of the chest shares its template: its own change makes a template of its own
        var copy = (RfcObjectInstance)doc.Duplicate(chest, chest.LocalMatrix * Matrix4x4.CreateTranslation(0, 0, 150));
        var copyRecord = doc.LevelTemplates!.Record(copy.TemplateId)!;
        doc.SetObjectTemplate(copy, TemplateRecord.WithPart(copyRecord, RdbPart.Container,
            ContainerPart.WithEntries(TemplateRecord.Part(copyRecord, RdbPart.Container)!, [])), kind, "копия");
        Assert.NotEqual(chest.Ref, copy.Ref);
        Assert.Equal(db.Entries.Max(e => e.Id) + 1, copy.TemplateId);
        Assert.Empty(ContainerPart.Entries(doc.LevelTemplates!.Part(copy.TemplateId, RdbPart.Container)!));
        Assert.Equal(list, ContainerPart.Entries(doc.LevelTemplates!.Part(chest.TemplateId, RdbPart.Container)!));

        // 3. a locked door with a key: unlocked, and another key
        var door = doc.Instances.Where(i => i.UsesLevelTemplate && (i.Variant & 1) != 0 && db.Part(i.TemplateId, RdbPart.Door) is { } d &&
                                            keys.Any(k => k.Ref == DoorPart.Key(d)))
            .OrderBy(i => Vector3.Distance(i.LocalMatrix.Translation, StoryStart.Player)).First();
        var doorPart = db.Part(door.TemplateId, RdbPart.Door)!;
        output.WriteLine($"ближняя запертая дверь: {db.Name(door.TemplateId)} L{door.TemplateId} в {door.LocalMatrix.Translation} " +
                         $"({Vector3.Distance(door.LocalMatrix.Translation, StoryStart.Player):0} см), ключ {LevelObjects.DescribeRef(DoorPart.Key(doorPart), doc.File, globals).Label}");
        doc.SetVariant(door, door.Variant & ~1u, "отпереть");
        Assert.Equal(0u, door.Variant & 1);
        var otherKey = keys.First(k => k.Ref != DoorPart.Key(doorPart));
        doc.SetObjectTemplate(door, TemplateRecord.WithPart(db.Record(door.TemplateId)!, RdbPart.Door, DoorPart.WithKey(doorPart, otherKey.Ref)),
            db.KindOf(door.TemplateId), "ключ");
        Assert.Equal(otherKey.Ref, DoorPart.Key(doc.LevelTemplates!.Part(door.TemplateId, RdbPart.Door)!));

        // 4. the file reads again with what was put; undo everything — the level of the game
        var again = LevelObjects.Read(RfcReader.Parse(doc.Write()), globals);
        Assert.Equal(doc.Instances.Count, again.Count);
        while (doc.CanUndo)
            doc.Undo();
        Assert.Equal(original, doc.Write());
    }
}
