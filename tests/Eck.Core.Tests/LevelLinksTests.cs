using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Links of mechanisms (refA, refB → a template) read on all levels and edited through the document.</summary>
public sealed class LevelLinksTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Links_of_all_levels_read_and_a_retarget_moves_only_those_links()
    {
        using var game = GameData.Open(RealGame.Require());
        int links = 0, dangling = 0, levels = 0;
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
            levels++;
            var db = RdbDatabase.Parse(table);
            var all = LevelLinks.All(db);
            links += all.Count;
            dangling += all.Count(l => (l.To & RfcObjectInstance.LevelTemplateBit) != 0 && !db.Contains(l.To & 0x3FFFFFFF));
            if (all.FirstOrDefault() is { From: not 0 } first)
            {
                uint free = RfcObjectInstance.LevelTemplateBit | LevelTemplates.NextId(table);
                var moved = RdbDatabase.Parse(LevelLinks.Retarget(table, first.To, free));
                var after = LevelLinks.All(moved);
                Assert.Equal(all.Count, after.Count);
                Assert.Equal(all.Count(l => l.To == first.To), after.Count(l => l.To == free));
                Assert.DoesNotContain(after, l => l.To == first.To);
                Assert.Equal(all.Where(l => l.To != first.To), after.Where(l => l.To != free));
            }
        }
        output.WriteLine($"уровней {levels}, связей механизмов {links}, висячих {dangling}");
        Assert.True(links >= 100, "связей механизмов меньше, чем в игре 0.9.5.2g (102)");
    }

    [SkippableFact]
    public void A_copied_gate_gets_its_own_lever_the_first_keeps_its_links_and_undo_returns_the_level()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var db = doc.LevelTemplates!;
        var links = LevelLinks.All(db);

        // the levers of the level and what they reach, nearest to the start first
        var levers = doc.Instances.Where(i => i.UsesLevelTemplate && OperativeFields.SendsSignal(db.Part(i.TemplateId, RdbPart.Operative)))
            .OrderBy(i => Vector3.Distance(i.Position, StoryStart.Player)).ToList();
        foreach (var l in levers.Take(8))
        {
            var op = db.Part(l.TemplateId, RdbPart.Operative)!;
            uint a = OperativeFields.Target(op, LinkField.A);
            var target = doc.Instances.FirstOrDefault(i => i.Ref == a);
            output.WriteLine($"{db.Name(l.TemplateId)} L{l.TemplateId} {OperativeFields.Class(op)}/{OperativeFields.Subclass(op)} флаги 0x{OperativeFields.Flags(op):X} " +
                             $"таймер {OperativeFields.Timer(op)} в {Vector3.Distance(l.Position, StoryStart.Player):0} см → " +
                             $"{(a == 0 ? "ничего" : $"{(db.Name(a & 0x3FFFFFFF) ?? "?")} L{a & 0x3FFFFFFF}")}" +
                             (target != null ? $" (объект в {Vector3.Distance(target.Position, l.Position):0} см от рычага, вариант {target.Variant})" : " (без объекта)"));
        }

        // a lever whose target is a door with an object of its own
        var lever = levers.First(l => db.Part(l.TemplateId, RdbPart.Operative) is { } op && OperativeFields.Class(op) == 3 &&
                                      doc.Instances.Count(i => i.Ref == OperativeFields.Target(op, LinkField.A)) == 1 &&
                                      db.Part(OperativeFields.Target(op, LinkField.A) & 0x3FFFFFFF, RdbPart.Door) != null);
        uint gateRef = OperativeFields.Target(db.Part(lever.TemplateId, RdbPart.Operative)!, LinkField.A);
        var gate = doc.Instances.Single(i => i.Ref == gateRef);
        output.WriteLine($"рычаг L{lever.TemplateId} → решётка «{db.Name(gate.TemplateId)}» L{gate.TemplateId}");

        // 1. copies of the gate and of the lever: they share templates with the originals
        var gateCopy = (RfcObjectInstance)doc.Duplicate(gate, gate.LocalMatrix * Matrix4x4.CreateTranslation(300, 0, 0));
        var leverCopy = (RfcObjectInstance)doc.Duplicate(lever, lever.LocalMatrix * Matrix4x4.CreateTranslation(300, 0, 0));
        Assert.Equal(gate.Ref, gateCopy.Ref);
        Assert.Equal(lever.Ref, leverCopy.Ref);

        // 2. the lever copy is linked to the gate copy: both get templates of their own; the originals stay as they were
        doc.ChangeTemplates(leverCopy, "связь", c =>
        {
            uint mine = c.Own(leverCopy, globals.Database);
            uint target = c.Own(gateCopy, globals.Database);
            var record = c.Record(mine);
            c.Put(mine, TemplateRecord.WithPart(record, RdbPart.Operative,
                OperativeFields.WithTarget(TemplateRecord.Part(record, RdbPart.Operative)!, LinkField.A, target)));
        });
        var now = doc.LevelTemplates!;
        Assert.NotEqual(lever.Ref, leverCopy.Ref);
        Assert.NotEqual(gate.Ref, gateCopy.Ref);
        Assert.Equal(gateCopy.Ref, OperativeFields.Target(now.Part(leverCopy.TemplateId, RdbPart.Operative)!, LinkField.A));
        Assert.Equal(gateRef, OperativeFields.Target(now.Part(lever.TemplateId, RdbPart.Operative)!, LinkField.A));
        Assert.Equal(gateRef, gate.Ref);
        Assert.Single(doc.Instances, i => i.Ref == gateCopy.Ref);
        Assert.Equal(links.Count + 1, LevelLinks.All(now).Count);
        Assert.Equal(1, doc.Edits - 2);

        // 3. the original gate (the first of a shared template) taking a template of its own carries its links along
        var second = (RfcObjectInstance)doc.Duplicate(gate, gate.LocalMatrix * Matrix4x4.CreateTranslation(-300, 0, 0));
        Assert.Equal(gate.Ref, second.Ref);
        doc.ChangeTemplates(gate, "своя", c => c.Own(gate, globals.Database));
        now = doc.LevelTemplates!;
        Assert.NotEqual(gateRef, gate.Ref);
        Assert.Equal(gateRef, second.Ref);
        Assert.Equal(gate.Ref, OperativeFields.Target(now.Part(lever.TemplateId, RdbPart.Operative)!, LinkField.A));
        Assert.Empty(LevelLinks.To(now, gateRef));

        // 4. an object of objdb.rdb (no level template) gets a copy linked to its source
        var plain = doc.Instances.First(i => !i.UsesLevelTemplate && !i.UsesOtherBase && globals.Database.Contains(i.TemplateId));
        uint plainRef = plain.Ref;
        doc.ChangeTemplates(plain, "копия", c => c.Own(plain, globals.Database));
        Assert.True(plain.UsesLevelTemplate);
        Assert.True(doc.LevelTemplates!.Part(plain.TemplateId, RdbPart.Base) is { Length: >= 24 } b && BitConverter.ToUInt32(b, 20) == plainRef);

        // 5. the file reads again; undo everything — the level of the game to the byte
        var again = RfcReader.Parse(doc.Write());
        Assert.Equal(doc.Instances.Count, again.ObjectDb!.Instances.Count);
        while (doc.CanUndo)
            doc.Undo();
        Assert.Equal(original, doc.Write());
    }
}
