using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Item stats of objdb.rdb: the fields every weapon and apparel record has, changes kept in a project, a changed copy.</summary>
public sealed class ItemEditsTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_weapon_and_apparel_has_its_fields_and_a_change_touches_only_its_bytes()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var raw = game.Read(ItemEdits.Target);
        var db = RdbDatabase.Parse(raw);
        int weapons = 0, apparel = 0;
        foreach (var e in db.Entries)
        {
            var record = db.Record(e.Id)!;
            if (db.Part(e.Id, RdbPart.Weapon) != null)
            {
                weapons++;
                bool flips = db.Part(e.Id, RdbPart.Weapon)![ItemStats.FlipZoneAt] != 0;
                Assert.All(ItemStats.All.Where(s => s.Part == RdbPart.Weapon),
                    s => Assert.Equal(!s.NeedsFlip || flips, ItemStats.Read(record, s) != null));
            }
            if (db.Part(e.Id, RdbPart.Apparel) != null)
            {
                apparel++;
                Assert.All(ItemStats.All.Where(s => s.Part == RdbPart.Apparel), s => Assert.NotNull(ItemStats.Read(record, s)));
            }
        }
        // every number of the game fits its field's range (as shown), so the editor never shows what it would refuse
        var outside = new List<string>();
        foreach (var e in db.Entries)
        {
            var record = db.Record(e.Id)!;
            foreach (var st in ItemStats.Of(record))
            {
                int v = ItemStats.ReadShown(record, st)!.Value;
                if (v < st.Min || v > st.Max)
                    outside.Add($"{e.Id} {st.Key}={v}");
            }
        }
        output.WriteLine($"вне диапазона: {outside.Count} — {string.Join(", ", outside.Take(20))}");
        Assert.Empty(outside);
        Assert.Equal(600, ItemStats.ReadShown(db.Record(12)!, ItemStats.Find("value")!));
        output.WriteLine($"оружие {weapons}, одежда {apparel}, предметов в списке {ItemCatalog.List(globals).Count}");
        Assert.Equal(208, weapons);
        Assert.Equal(388, apparel);
        Assert.Equal("Stage Sword", ItemCatalog.Title(globals, 1085));
        Assert.Equal("Falchion", ItemCatalog.Title(globals, 12));

        var slash = ItemStats.Find("slash")!;
        var value = ItemStats.Find("value")!;
        Assert.Equal(80, ItemStats.Read(db.Record(12)!, slash));
        var edits = new ItemEdits();
        Assert.True(edits.Set(12, "Falchion", "slash", 99));
        Assert.True(edits.Set(1085, "Stage Sword", "value", 1234));
        Assert.True(edits.Set(1085, "Stage Sword", "a_slash", null) == false);
        var skipped = new List<string>();
        edits.Items.Add(new ItemEdit { Id = 999999, Name = "нет такого", Stats = { ["value"] = 1 } });
        edits.Items.Add(new ItemEdit { Id = 1085, Name = "Stage Sword", Stats = { ["a_slash"] = 5 } });
        var changed = edits.Apply(raw, skipped);
        Assert.Equal(2, skipped.Count); // no item 999999; a sword has no apparel part
        Assert.Equal(raw.Length, changed.Length);
        var after = RdbDatabase.Parse(changed);
        Assert.Equal(99, ItemStats.Read(after.Record(12)!, slash));
        Assert.Equal(1234, ItemStats.Read(after.Record(1085)!, value));
        int diff = raw.Zip(changed).Count(p => p.First != p.Second);
        Assert.InRange(diff, 1, 3); // one byte of slash, at most two of the value
        Assert.True(db.Entries.SequenceEqual(after.Entries));
    }

    /// <summary>What a garment covers (0.9.49): the parts of the body as the game's own things have them, a change of one is four bytes of it.</summary>
    [SkippableFact]
    public void A_garment_covers_the_parts_of_the_body_its_numbers_say()
    {
        using var game = GameData.Open(RealGame.Require());
        var raw = game.Read(ItemEdits.Target);
        var db = RdbDatabase.Parse(raw);
        int Cover(byte[] record, int part) => ItemStats.ReadShown(record, ItemStats.Find($"part_{part}")!)!.Value;
        Assert.Equal(18, ItemStats.All.Count(s => s.IsBodyPart));
        Assert.Equal(Enumerable.Range(1, 18), ItemStats.BodyParts.SelectMany(p => p.Left == 0 ? new[] { p.Right } : [p.Right, p.Left]).Order());
        // a helmet covers the head alone, boots — shins and feet, a mail shirt with short sleeves — the body, shoulders and a half of the arms
        var helmet = db.Record(3)!;
        Assert.Equal([10], Enumerable.Range(1, 18).Where(p => Cover(helmet, p) != 0));
        Assert.Equal([3, 4, 6, 7], Enumerable.Range(1, 18).Where(p => Cover(db.Record(4)!, p) != 0));
        Assert.Equal([1, 8, 9, 11, 12, 14, 15], Enumerable.Range(1, 18).Where(p => Cover(db.Record(10)!, p) != 0));

        var edits = new ItemEdits();
        edits.Set(3, "Plate Helm", "part_9", 25);
        edits.Set(3, "Plate Helm", "part_10", 100);
        var after = RdbDatabase.Parse(edits.Apply(raw));
        Assert.Equal((25, 100), (Cover(after.Record(3)!, 9), Cover(after.Record(3)!, 10)));
        Assert.Equal(2, helmet.Zip(after.Record(3)!).Count(p => p.First != p.Second));
        Assert.Throws<ArgumentOutOfRangeException>(() => edits.Set(3, null, "part_9", 101));

        // an installer that does not know these numbers must not take the mod: it would leave them out
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Шлем", game.Install);
        edits.Save(project);
        var mod = Eck.Core.Mods.ModPackage.Open(Eck.Core.Mods.ModBuilder.Build(game, project.Id, new Eck.Core.Mods.ModInfo("Шлем"),
            Eck.Core.Mods.ModBuilder.Collect(game, project), t.Sub("helm.eckmod")).File);
        Assert.Equal(Eck.Core.Mods.ModManifest.ItemsFormat, mod.Manifest.Format);
    }

    [Fact]
    public void Value_is_stored_as_the_game_encodes_it()
    {
        Assert.Equal(600, ItemStats.DecodeMoney(600));
        Assert.Equal(12 * 100, ItemStats.DecodeMoney((1 << 14) | 100));
        Assert.Equal(1440 * 0x3FFF, ItemStats.DecodeMoney(0xFFFF));
        Assert.Equal(16383, ItemStats.EncodeMoney(16383));
        Assert.Equal((1 << 14) | 1365, ItemStats.EncodeMoney(16384)); // 16 380: the nearest multiple of 12
        Assert.Equal((1 << 14) | 2000, ItemStats.EncodeMoney(24000));
        Assert.Equal((1 << 14) | 12000, ItemStats.EncodeMoney(144000)); // the smallest multiplier that fits
        Assert.Equal((2 << 14) | 10000, ItemStats.EncodeMoney(1440000));
        Assert.Equal((3 << 14) | 10000, ItemStats.EncodeMoney(14400000));
        Assert.Equal(ItemStats.MoneyMax, ItemStats.DecodeMoney(ItemStats.EncodeMoney(int.MaxValue)));
        var value = ItemStats.Find("value")!;
        Assert.Equal(16380, value.Normalize(16384));
        var edits = new ItemEdits();
        edits.Set(12, "Falchion", "value", 20000);
        Assert.Equal(20004, edits.Get(12, "value")); // kept as the game will hold it
        var impact = ItemStats.Find("impact")!;
        Assert.Equal(0, impact.Shown(127));
        Assert.Equal(177, impact.Raw(50));
    }

    [Fact]
    public void Changes_are_kept_in_the_project_and_reset_to_the_game()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Предметы", null);
        Assert.Equal(0, ItemEdits.Load(project).Count);
        var edits = new ItemEdits();
        edits.Set(1085, "Stage Sword", "value", 500);
        edits.Set(1085, "Stage Sword", "slash", 40);
        edits.Set(12, "Falchion", "weight", 10);
        edits.Save(project);
        Assert.True(File.Exists(ItemEdits.PathIn(project)));

        var back = ItemEdits.Load(project);
        Assert.Equal(3, back.Count);
        Assert.Equal(500, back.Get(1085, "value"));
        Assert.Equal(new uint[] { 12, 1085 }, back.Items.Select(i => i.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => back.Set(12, null, "weight", 256));
        Assert.Throws<ArgumentException>(() => back.Set(12, null, "nonsense", 1));
        Assert.False(back.Set(12, null, "weight", 10));
        Assert.True(back.Set(12, null, "weight", null));
        Assert.True(back.Reset(1085));
        Assert.Equal(0, back.Count);
        back.Save(project);
        Assert.False(File.Exists(ItemEdits.PathIn(project)));
        Assert.NotEmpty(Directory.GetFiles(project.BackupDirectory, "items.json.*.bak"));
    }
}
