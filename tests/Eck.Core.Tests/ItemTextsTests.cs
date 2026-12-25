using System.Buffers.Binary;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rpk;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Own item names and descriptions (0.9.23): new objstrings.rdb rows after the game's, the item part pointing at them.</summary>
public sealed class ItemTextsTests(ITestOutputHelper output)
{
    /// <summary>A library as the game writes it: rows {0, uses, offset, length}, a tail row of leftover bytes, cp1252 text.</summary>
    private static byte[] Library(params string[] texts)
    {
        var pool = texts.Select(Encoding.Latin1.GetBytes).ToList();
        int table = (texts.Length + 1) * 16;
        var o = new byte[8 + table + pool.Sum(p => p.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(o, RdbStrings.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(4), (uint)table);
        int offset = 0;
        for (int i = 0; i < pool.Count; i++)
        {
            var row = o.AsSpan(8 + i * 16);
            BinaryPrimitives.WriteUInt32LittleEndian(row[4..], (uint)(i + 2));
            BinaryPrimitives.WriteUInt32LittleEndian(row[8..], (uint)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)pool[i].Length);
            pool[i].CopyTo(o.AsSpan(8 + table + offset));
            offset += pool[i].Length;
        }
        for (int i = 0; i < 16; i++)
            o[8 + texts.Length * 16 + i] = (byte)(0xA0 + i); // the tail: not a string
        return o;
    }

    [Fact]
    public void New_strings_go_after_the_old_ones_which_keep_their_numbers_rows_and_bytes()
    {
        var old = Library("Falchion", "A sword.\r\nCurved.", "Stage Sword");
        var made = RdbStrings.Append(old, [Encoding.Latin1.GetBytes("My Sword"), GameText.Encode("Мой меч")!]);
        var lib = RdbStrings.Parse(made);
        Assert.Equal(5, lib.Count);
        Assert.Equal("Falchion", lib.Text(1));
        Assert.Equal("A sword.\r\nCurved.", lib.Text(2));
        Assert.Equal("Stage Sword", lib.Text(3));
        Assert.Equal("My Sword", lib.Text(4));
        Assert.Equal(new byte[] { 0xCC, 0xEE, 0xE9, 0x20, 0xEC, 0xE5, 0xF7 }, lib.Bytes(5)); // cp1251
        Assert.Null(lib.Text(6));
        // the old rows byte for byte, the tail row last, the old text at the start of the pool
        Assert.True(made.AsSpan(8, 3 * 16).SequenceEqual(old.AsSpan(8, 3 * 16)));
        int table = (int)BinaryPrimitives.ReadUInt32LittleEndian(made.AsSpan(4));
        Assert.Equal(6 * 16, table);
        Assert.True(made.AsSpan(8 + table - 16, 16).SequenceEqual(old.AsSpan(8 + 3 * 16, 16)));
        Assert.True(made.AsSpan(8 + table, old.Length - 8 - 4 * 16).SequenceEqual(old.AsSpan(8 + 4 * 16)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(made.AsSpan(8 + 3 * 16 + 4))); // uses
        // nothing to add — the same bytes; an empty library (8 bytes) takes strings from number 1
        Assert.Equal(old, RdbStrings.Append(old, []));
        var empty = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(empty, RdbStrings.Magic);
        var fromEmpty = RdbStrings.Parse(RdbStrings.Append(empty, [Encoding.Latin1.GetBytes("One")]));
        Assert.Equal(1, fromEmpty.Count);
        Assert.Equal("One", fromEmpty.Text(1));
    }

    [Fact]
    public void Text_the_game_cannot_show_is_refused_with_the_reason()
    {
        Assert.Equal("a\r\nb\r\nc", GameText.Normalize("  a\nb\r\nc \n"));
        Assert.Null(GameText.Problem("Falchion", 60, false));
        Assert.Null(GameText.Problem("Café — «sword»", 60, false));
        Assert.Null(GameText.Problem("Тесак мясника", 60, false));
        Assert.Null(GameText.Problem("Line one\nline two", 2000, true));
        Assert.Equal("пустой текст", GameText.Problem("   ", 60, false));
        Assert.StartsWith("длиннее 60 знаков", GameText.Problem(new string('x', 61), 60, false));
        Assert.Equal("перенос строки в названии", GameText.Problem("a\nb", 60, false));
        Assert.Equal("служебные знаки в тексте", GameText.Problem("a\tb", 60, false));
        Assert.StartsWith("в тексте есть знаки", GameText.Problem("剣", 60, false));
        Assert.StartsWith("в тексте есть знаки", GameText.Problem("Café меч", 60, false)); // no code page has both
        Assert.Equal(new byte[] { 0x43, 0x61, 0x66, 0xE9 }, GameText.Encode("Café"));
        Assert.Equal(new byte[] { 0xC0, 0xE1, 0xE2 }, GameText.Encode("Абв"));
        Assert.True(GameText.HasRussian("Мой sword"));
        Assert.False(GameText.HasRussian("Café"));
        // the game's quality mark (0x10) is written {качество}: in a description only, once
        Assert.Null(GameText.Problem("A pair of {качество} rusty greaves.", 2000, true));
        Assert.False(GameText.HasRussian("A pair of {качество} rusty greaves."));
        Assert.Equal("[sq]", GameText.RatingMark("A strange mask. [sq]"));
        Assert.Equal("[sc]", GameText.RatingMark("A strange mask. [sc]. "));
        Assert.Null(GameText.RatingMark("A mask [sq] of brass."));
        Assert.Null(GameText.RatingMark("A mask [42]"));
        Assert.Null(GameText.RatingMark(null));
        Assert.Equal("A pair of \x10 boots.", GameText.ToGame("A pair of {качество} boots."));
        Assert.Equal("A pair of {качество} boots.", GameText.Shown("A pair of \x10 boots."));
        Assert.StartsWith("метка {качество} бывает только в описании", GameText.Problem("Boots {качество}", 60, false));
        Assert.StartsWith("метка {качество} — не больше одной", GameText.Problem("{качество} {качество}", 2000, true));
    }

    [Fact]
    public void Own_texts_are_kept_in_the_project_and_go_back_to_the_game()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Тексты", null);
        var edits = new ItemEdits();
        Assert.True(edits.SetTitle(12, "Falchion", "  Old Falchion "));
        Assert.Equal("Old Falchion", edits.TitleOf(12));
        Assert.False(edits.SetTitle(12, "Falchion", "Old Falchion"));
        Assert.True(edits.SetDescription(12, "Falchion", "First line\nsecond line"));
        Assert.Equal("First line\r\nsecond line", edits.DescriptionOf(12));
        edits.Set(12, "Falchion", "value", 500);
        Assert.Equal(3, edits.Count);
        Assert.Equal(2, edits.TextCount);
        Assert.Throws<ArgumentException>(() => edits.SetTitle(12, "Falchion", "two\nlines"));
        Assert.Throws<ArgumentException>(() => edits.SetTitle(1085, "Stage Sword", new string('x', ItemEdits.TitleMax + 1)));
        Assert.False(edits.Has(1085)); // a refused text adds no item
        edits.Save(project);
        Assert.Contains("\"title\"", File.ReadAllText(ItemEdits.PathIn(project)), StringComparison.OrdinalIgnoreCase);

        var back = ItemEdits.Load(project);
        Assert.Equal("Old Falchion", back.TitleOf(12));
        Assert.Equal("First line\r\nsecond line", back.DescriptionOf(12));
        Assert.Equal(500, back.Get(12, "value"));
        Assert.True(back.SetTitle(12, null, "  "));       // blank — the game's
        Assert.True(back.SetDescription(12, null, null));
        Assert.True(back.Has(12));                        // the number stays
        Assert.True(back.Set(12, null, "value", null));
        Assert.False(back.Has(12));
        Assert.Empty(back.Items);
    }

    [SkippableFact]
    public void Own_texts_become_new_strings_the_item_points_at_and_reach_the_playtest_and_a_mod()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var globals = LevelObjects.Globals.Load(game);
        var objdb = game.Read(ItemEdits.Target);
        var strings = game.Read(ItemEdits.StringsTarget);
        var library = RdbStrings.Parse(strings);
        output.WriteLine($"objstrings: {library.Count} строк, {strings.Length:N0} байт; Falchion: «{ItemCatalog.Description(globals, 12)}»");
        Assert.Equal("Falchion", ItemCatalog.Title(globals, 12));
        Assert.Equal("falchion", ItemCatalog.Description(globals, 12)); // a noun phrase: the game adds the article, quality, condition
        // a description with the game's quality mark is shown with {качество} and goes back as the same byte
        var marked = ItemCatalog.List(globals).Select(e => (e.Id, Text: ItemCatalog.Description(globals, e.Id)))
            .First(e => e.Text?.Contains(GameText.QualityToken) == true);
        output.WriteLine($"с меткой: {marked.Id} «{marked.Text}»");
        Assert.Null(GameText.Problem(marked.Text!, ItemEdits.DescriptionMax, true));

        var edits = new ItemEdits();
        edits.SetTitle(12, "Falchion", "Butcher's Falchion");
        edits.SetDescription(12, "Falchion", "A heavy blade.\nKept sharp.");
        edits.SetTitle(1085, "Stage Sword", "Butcher's Falchion"); // the same text — one string
        edits.SetTitle(109, "Bottle 03", "Бутылка");
        edits.SetDescription(marked.Id, "с меткой", marked.Text!.Replace("A pair of", "Two"));
        var skipped = new List<string>();
        var (db, texts) = edits.ApplyAll(objdb, strings, skipped);
        Assert.Empty(skipped);
        Assert.NotNull(texts);
        Assert.Equal(objdb.Length, db.Length);

        var lib = RdbStrings.Parse(texts!);
        Assert.Equal(library.Count + 4, lib.Count);
        for (uint n = 1; n <= library.Count; n++)
            Assert.True(library.Bytes(n).AsSpan().SequenceEqual(lib.Bytes(n)), $"строка {n} изменилась");
        var after = RdbDatabase.Parse(db);
        uint TextOf(uint id, int at) => BinaryPrimitives.ReadUInt32LittleEndian(after.Part(id, RdbPart.Item).AsSpan(at));
        // new numbers right after the game's, one string for the shared name
        var numbers = new[] { TextOf(12, ItemEdits.TitleAt), TextOf(12, ItemEdits.DescriptionAt), TextOf(109, ItemEdits.TitleAt), TextOf(marked.Id, ItemEdits.DescriptionAt) };
        Assert.Equal(Enumerable.Range(library.Count + 1, 4).Select(n => (uint)n), numbers.Order());
        Assert.Equal(TextOf(12, ItemEdits.TitleAt), TextOf(1085, ItemEdits.TitleAt));
        Assert.Equal("Butcher's Falchion", lib.Text(TextOf(12, ItemEdits.TitleAt)));
        Assert.Equal("A heavy blade.\r\nKept sharp.", lib.Text(TextOf(12, ItemEdits.DescriptionAt)));
        Assert.Equal(GameText.Encode("Бутылка"), lib.Bytes(TextOf(109, ItemEdits.TitleAt)));
        Assert.Equal(GameText.ToGame(marked.Text!.Replace("A pair of", "Two")), lib.Text(TextOf(marked.Id, ItemEdits.DescriptionAt)));
        Assert.Contains((byte)0x10, lib.Bytes(TextOf(marked.Id, ItemEdits.DescriptionAt))!);
        // only the pointers changed: 3 items, at most 4 bytes of each of 4 numbers
        var before = RdbDatabase.Parse(objdb);
        Assert.True(before.Entries.SequenceEqual(after.Entries));
        Assert.InRange(objdb.Zip(db).Count(p => p.First != p.Second), 5, 20);
        // the description of 1085 stays the game's
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(before.Part(1085, RdbPart.Item).AsSpan(ItemEdits.DescriptionAt)),
            TextOf(1085, ItemEdits.DescriptionAt));
        // no texts — no new library
        var numbersOnly = new ItemEdits();
        numbersOnly.Set(12, "Falchion", "value", 700);
        Assert.Null(numbersOnly.ApplyAll(objdb, strings).Strings);

        // F5: both files go into the test copy
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Названия", install);
        edits.Save(project);
        var built = ItemEdits.Build(game, project);
        Assert.Equal([ItemEdits.Target, ItemEdits.StringsTarget], built.Select(b => b.Target));
        Assert.Equal(db, built[0].Data);
        Assert.Equal(texts, built[1].Data);
        Assert.StartsWith("Названия и описания предметов (5)", built[1].Title);
        Assert.Contains("Предметы:", ModBuilder.ItemsTitle(edits));
        Assert.Contains("5 названий или описаний", ModBuilder.ItemsTitle(edits));
        // the project check says that there are letters for Russian texts: the kit draws them (0.9.52)
        var check = ProjectCheck.Run(game, project);
        Assert.Equal(0, check.Errors);
        Assert.Single(check.Issues, i => i.Severity == CheckSeverity.Info && i.Where == "Русские тексты" && i.Text.Contains("рисует комплект"));

        // a mark of quality after the words about a thing that has none leaves a scrap in the game (0.9.49): the check says so
        var scrapped = EckProject.Create(t.Sub("Marks"), "Метки", install);
        var scraps = new ItemEdits();
        scraps.SetDescription(59, "Heater Shield", "A shield of the first light. [sc]");
        scraps.SetDescription(12, "Falchion", "A blade that remembers the moon. [sq]");
        scraps.Save(scrapped);
        Assert.StartsWith("59 ", Assert.Single(ProjectCheck.Run(game, scrapped).Issues, i => i.Where == "Предметы" && i.Text.Contains("обрывок")).Text);

        // a mod: the texts travel in the item changes; the installer adds them to the player's own objstrings.rdb
        var mod = ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo("Названия"), ModBuilder.Collect(game, project), t.Sub("names.eckmod")).File);
        Assert.Equal([ModChangeKind.Items], mod.Manifest.Changes.Select(c => c.Kind));
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Resource.rpk"));
        var made = Assert.Single(plan.Overrides).BuildItems(archive).ToDictionary(i => i.Name, i =>
        {
            using var ms = new MemoryStream();
            i.Data.CopyTo(ms);
            return ms.ToArray();
        });
        Assert.Equal(db, made["objdb.rdb"]);
        Assert.Equal(texts, made["objstrings.rdb"]);

        // two mods naming the same item: the last one wins, with a warning
        var other = new ItemEdits();
        other.SetTitle(12, "Falchion", "Rusty Falchion");
        var project2 = EckProject.Create(t.Sub("Project2"), "Другие названия", install);
        other.Save(project2);
        var mod2 = ModPackage.Open(ModBuilder.Build(game, project2.Id, new ModInfo("Другие"), ModBuilder.Collect(game, project2), t.Sub("other.eckmod")).File);
        var plan2 = ModInstaller.Plan(game, [mod, mod2]);
        Assert.True(plan2.CanInstall, string.Join("; ", plan2.Problems));
        Assert.Contains(plan2.Warnings, w => w.Contains("название") && w.Contains("последний в списке"));
        var made2 = Assert.Single(plan2.Overrides).BuildItems(archive).ToDictionary(i => i.Name, i =>
        {
            using var ms = new MemoryStream();
            i.Data.CopyTo(ms);
            return ms.ToArray();
        });
        var lib2 = RdbStrings.Parse(made2["objstrings.rdb"]);
        var db2 = RdbDatabase.Parse(made2["objdb.rdb"]);
        Assert.Equal("Rusty Falchion", lib2.Text(BinaryPrimitives.ReadUInt32LittleEndian(db2.Part(12, RdbPart.Item).AsSpan(ItemEdits.TitleAt))));
        Assert.Equal("Butcher's Falchion", lib2.Text(BinaryPrimitives.ReadUInt32LittleEndian(db2.Part(1085, RdbPart.Item).AsSpan(ItemEdits.TitleAt))));
        output.WriteLine(string.Join(" | ", plan2.Warnings));
    }
}
