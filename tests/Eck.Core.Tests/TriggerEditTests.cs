using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

public sealed class TriggerEditTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_trigger_of_the_game_is_written_back_byte_for_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        int triggers = 0, levels = 0, passages = 0, plain = 0;
        var exits = new List<(uint From, uint To, uint Gate, string Name)>();
        var arrivals = new HashSet<(uint In, uint From, uint Gate)>();
        var otherShape = new List<string>();
        var otherNames = new List<string>();
        foreach (var locale in TriggerTemplates.LevelLocales)
        {
            var path = new AssetPath("Resource.rpk", locale.Level + ".rfc");
            if (game.FindEntry(path) == null)
                continue;
            levels++;
            var doc = new LevelDocument(path, game.Read(path));
            var db = doc.LevelTemplates!;
            foreach (var e in db.Entries)
            {
                if (db.Record(e.Id) is not { } record || TemplateRecord.Part(record, RdbPart.Trigger) is not { } part)
                    continue;
                triggers++;
                var t = LevelTrigger.Parse(part)!;
                Assert.Equal(part, TriggerTemplates.Part(t));
                Assert.Equal(record, TriggerTemplates.WithTrigger(record, t));
                Assert.Equal(record, TriggerTemplates.WithName(record, TriggerTemplates.Name(record)));
                Assert.True(TriggerTemplates.IsValidScript(t.Script), t.Script);
                // a new record of the same name and part is the game's own when that has two parts and a clean base
                var parts = TemplateRecord.Parts(record);
                if (parts.Count == 2 && TriggerTemplates.Record(TriggerTemplates.Name(record), t).AsSpan().SequenceEqual(record))
                    plain++;
                else
                    otherShape.Add($"{locale.Level} L{e.Id} «{TriggerTemplates.Name(record)}» {t.Kind}: части " +
                                   string.Join(",", parts.Select(x => $"0x{x.Kind:X}:{x.Data.Length}")));
                if (t.Kind == TriggerKind.Exit)
                    exits.Add((locale.Id, t.B, t.A, $"{locale.Level} «{TriggerTemplates.Name(record)}»"));
                if (t.Kind == TriggerKind.Arrival)
                    arrivals.Add((locale.Id, t.B, t.A));
                // the names of exits and arrivals are labels: most are the level's ("Sewers_1" is not)
                if (t.Kind is TriggerKind.Exit or TriggerKind.Arrival)
                {
                    passages++;
                    if (!string.Equals(TriggerTemplates.NameFor(t.Kind, t.B), TriggerTemplates.Name(record), StringComparison.OrdinalIgnoreCase))
                        otherNames.Add($"{locale.Level} L{e.Id} «{TriggerTemplates.Name(record)}» b {t.B} a {t.A} flags 0x{t.Flags:X} size {t.Size} at {string.Join(";", doc.Instances.Where(i => i.UsesLevelTemplate && i.TemplateId == e.Id).Select(i => i.LocalMatrix.Translation))}");
                }
                if (t.Kind == TriggerKind.Memory && TriggerTemplates.MemoryScript(t.B) != t.Script)
                    otherNames.Add($"{locale.Level} L{e.Id} память b {t.B}: {t.Script}");
            }
        }
        output.WriteLine($"уровней {levels}, триггеров {triggers}, переходов {passages}, с другим именем или скриптом {otherNames.Count}:");
        foreach (var n in otherNames)
            output.WriteLine("  " + n);
        output.WriteLine($"как новая запись набора (две части, чистая основа) {plain}, другие {otherShape.Count}:");
        foreach (var n in otherShape)
            output.WriteLine("  " + n);
        Assert.True(triggers >= 100, $"{triggers}");
        // an exit (b = where, a = the passage) meets in that level the arrival from here of the same passage
        var unmatched = exits.Where(x => !arrivals.Contains((x.To, x.From, x.Gate))).ToList();
        output.WriteLine($"выходов {exits.Count}, с прибытием того же прохода в том уровне {exits.Count - unmatched.Count}:");
        foreach (var x in unmatched)
            output.WriteLine($"  без пары: {x.Name} → {TriggerTemplates.Locale(x.To)?.Name ?? x.To.ToString()}, проход {x.Gate}");
        Assert.All(unmatched, x => Assert.Null(TriggerTemplates.Locale(x.To)?.Level));
    }

    [SkippableFact]
    public void A_checkpoint_is_added_turned_into_an_exit_and_undone()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var tableBefore = doc.LevelTemplates!.Entries.Count;
        int count = doc.Instances.Count;

        var (name, checkpoint) = TriggerTemplates.Checkpoint();
        var at = Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(0, checkpoint.Size.Y, 0));
        var inst = doc.AddTemplateInstance(TriggerTemplates.Record(name, checkpoint), TriggerTemplates.IndexKind, at, "Контрольная точка");
        Assert.Equal(count + 1, doc.Instances.Count);
        Assert.Equal(tableBefore + 1, doc.LevelTemplates!.Entries.Count);
        Assert.Equal(TriggerTemplates.IndexKind, doc.LevelTemplates!.KindOf(inst.TemplateId));

        var read = LevelObjects.Read(RfcReader.Parse(doc.Write()), globals);
        var made = read.Single(o => o.Name == "Checkpoint" && Vector3.Distance(o.Position, at.Translation) < 1);
        Assert.Equal(LevelObjectKind.Trigger, made.Category);
        Assert.Equal(TriggerKind.Script, made.Trigger!.Kind);
        Assert.Equal("CheckpointSave(1);", made.Trigger.Script);
        Assert.Equal("Контрольная точка", made.Label);
        output.WriteLine($"добавлен {made.Label} L{inst.TemplateId} в {made.Position}, размер {made.Trigger.Size * 2}");

        // the same object becomes an exit to exanima02: its own template is replaced in place
        var record = doc.LevelTemplates!.Record(inst.TemplateId)!;
        var exit = TriggerTemplates.AsKind(checkpoint, TriggerKind.Exit) with { B = 3, Script = "", Size = new Vector3(100, 150, 120) };
        doc.SetObjectTemplate(inst, TriggerTemplates.WithName(TriggerTemplates.WithTrigger(record, exit), TriggerTemplates.NameFor(TriggerKind.Exit, 3)!),
                              TriggerTemplates.IndexKind, "Выход");
        Assert.Equal(tableBefore + 1, doc.LevelTemplates!.Entries.Count);
        read = LevelObjects.Read(RfcReader.Parse(doc.Write()), globals);
        made = read.Single(o => Vector3.Distance(o.Position, at.Translation) < 1 && o.Trigger != null && o.Name == ">exanima02");
        Assert.Equal(TriggerKind.Exit, made.Trigger!.Kind);
        Assert.Equal(3u, made.Trigger.B);
        Assert.Equal(new Vector3(100, 150, 120), made.Trigger.Size);
        Assert.Equal("Выход → exanima02", made.Label);

        // two undos: the level is the game's again, byte for byte
        doc.Undo();
        doc.Undo();
        Assert.Equal(count, doc.Instances.Count);
        Assert.Equal(original, doc.Write());
        doc.Redo();
        Assert.Equal(count + 1, doc.Instances.Count);
        Assert.Equal(tableBefore + 1, doc.LevelTemplates!.Entries.Count);
    }

    [SkippableFact]
    public void The_events_of_exanima01_are_its_triggers_signals_and_keys()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var file = RfcReader.Parse(game.Read(StoryStart.Level));
        var objects = LevelObjects.Read(file, globals);
        var events = LevelEvents.Of(file, objects, globals);
        foreach (var g in events.GroupBy(e => e.Kind))
        {
            output.WriteLine($"{LevelEvents.KindText(g.Key)}: {g.Count()}");
            foreach (var e in g.Take(4))
                output.WriteLine($"  когда {e.When} → {e.Then}");
        }
        Assert.Equal(objects.Count(o => o.Trigger != null), events.Count(e => e.Subject.Trigger != null));
        Assert.Single(events, e => e.When.StartsWith("ссылка на L132"));
        Assert.Contains(events, e => e.Kind == LevelEventKind.Checkpoint && e.Then.Contains("CheckpointSave"));
        Assert.Contains(events, e => e.Kind == LevelEventKind.Exit && e.Then == "переход в exanima02");
        Assert.Contains(events, e => e.Kind == LevelEventKind.Arrival && e.When == "персонаж приходит из exanima02");
        Assert.Contains(events, e => e.Kind == LevelEventKind.Signal);
        Assert.Contains(events, e => e.Kind == LevelEventKind.Key);
    }

    [SkippableFact]
    public void Alarms_take_a_thing_of_the_game_as_their_pass()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var passes = LevelObjects.AlarmPasses(globals);
        output.WriteLine($"пропусков в списке {passes.Count}: " + string.Join("; ", passes.Select(LevelObjects.PassLabel)));
        // exanima06's alarms take the tokens G474–479; every alarm of the game names one of the list
        foreach (uint token in new uint[] { 474, 475, 476, 477, 478, 479 })
            Assert.Contains(passes, x => x.Ref == token && x.Name.StartsWith("Key Tkn UB5", StringComparison.Ordinal));
        int alarms = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            foreach (var o in LevelObjects.Read(file, globals).Where(o => o.Trigger?.Kind == TriggerKind.Alarm))
            {
                alarms++;
                Assert.True(LevelObjects.IsAlarmPass(o.Trigger!.B, globals));
                Assert.Contains(passes, x => x.Ref == o.Trigger.B);
                Assert.Equal("", o.Trigger.Script);
                Assert.StartsWith("пропуск «Key Tkn UB5", LevelObjects.AlarmPassText(o.Trigger.B, file, globals));
            }
        }
        Assert.Equal(14, alarms);
        Assert.True(LevelObjects.IsAlarmPass(0, globals));
        Assert.False(LevelObjects.IsAlarmPass(0x80000000 | 474, globals));
        Assert.False(LevelObjects.IsAlarmPass(999999, globals));

        // a new alarm with the pass G476 in exanima01: written, read back as an alarm, its event names the pass
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var (name, alarm) = TriggerTemplates.Preset(TriggerKind.Alarm);
        Assert.Equal((0u, 0x1102u, ""), (alarm.B, alarm.Flags, alarm.Script));
        var at = Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(300, alarm.Size.Y, 0));
        doc.AddTemplateInstance(TriggerTemplates.Record(name, alarm with { B = 476 }), TriggerTemplates.IndexKind, at, "Тревога");
        var written = RfcReader.Parse(doc.Write());
        var objects = LevelObjects.Read(written, globals);
        var made = objects.Single(o => o.Name == "Alarm" && Vector3.Distance(o.Position, at.Translation) < 1);
        Assert.Equal(TriggerKind.Alarm, made.Trigger!.Kind);
        Assert.Equal(476u, made.Trigger.B);
        var e = LevelEvents.Of(written, objects, globals).Single(x => ReferenceEquals(x.Subject, made));
        output.WriteLine($"когда {e.When} → {e.Then}");
        Assert.Equal(LevelEventKind.Alarm, e.Kind);
        Assert.Contains("Key Tkn UB5 C", e.When);
        Assert.Equal("без пропуска", LevelObjects.AlarmPassText(0, written, globals));
    }

    [Fact]
    public void Presets_are_the_game_s_kinds_and_parts_read_back()
    {
        foreach (var kind in TriggerTemplates.Makeable)
        {
            var (name, t) = TriggerTemplates.Preset(kind, 3, 4);
            Assert.Equal(kind, t.Kind);
            Assert.True(TriggerTemplates.IsValidName(name), name);
            var record = TriggerTemplates.Record(name, t);
            Assert.Equal(name, TriggerTemplates.Name(record));
            Assert.Equal(t, LevelTrigger.Parse(TemplateRecord.Part(record, RdbPart.Trigger)));
        }
        Assert.Equal(">exanima02", TriggerTemplates.Preset(TriggerKind.Exit, 3).Name);
        Assert.Equal("Exanima02", TriggerTemplates.Preset(TriggerKind.Arrival, 3).Name);
        Assert.Equal("GameEvent(C00010);", TriggerTemplates.MemoryScript(0x10));
        Assert.Equal("GameEvent(C00040);", TriggerTemplates.MemoryScript(64));
        Assert.Equal("GameEvent(C00080);", TriggerTemplates.Preset(TriggerKind.Memory).Trigger.Script);
        Assert.Equal(0x100u, TriggerTemplates.FreeMemoryBit([0x80u, 0x1u]));
        Assert.True(TriggerTemplates.IsMemoryBit(0x8000) && !TriggerTemplates.IsMemoryBit(0x18) && !TriggerTemplates.IsMemoryBit(0x10000));
        Assert.Equal(3u, TriggerTemplates.LocaleOfLevel("Resource.rpk/exanima02.rfc")!.Id);
        Assert.Null(TriggerTemplates.LocaleOfLevel("mylevel"));
        Assert.Equal(TriggerKind.Exit, TriggerTemplates.AsKind(TriggerTemplates.Checkpoint().Trigger, TriggerKind.Exit).Kind);
        // sizes are clamped to the u16 of the part
        var big = TriggerTemplates.Checkpoint().Trigger with { Size = new Vector3(0, 70000, 5) };
        Assert.Equal(new Vector3(1, 65535, 5), LevelTrigger.Parse(TriggerTemplates.Part(big))!.Size);
        Assert.False(TriggerTemplates.IsValidName("ОченьДлинноеИмяШаблона"));
        Assert.False(TriggerTemplates.IsValidScript("Скрипт"));
    }
}
