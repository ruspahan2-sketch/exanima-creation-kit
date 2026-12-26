using System.Text.RegularExpressions;
using Eck.Core.Abilities;
using Eck.Core.Language;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The language is one for the whole program: while a test turns it nobody else may be asking.</summary>
[CollectionDefinition("language", DisableParallelization = true)]
public class LanguageCollection;

/// <summary>The interface in English (0.9.60): the table, how a text made of pieces is met in it.</summary>
[Collection("language")]
public class TongueTests(ITestOutputHelper output)
{
    private static List<string> Holes(string s) => Regex.Matches(s.Replace("{{", "").Replace("}}", ""), @"\{\d+\}").Select(m => m.Value).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Every_row_of_the_table_is_whole()
    {
        var rows = Tongue.Kit.Rows;
        Assert.InRange(rows.Count, 6000, 20000);
        Assert.All(rows, r => Assert.Equal(Holes(r.Russian), Holes(r.English)));
        // Russian letters stay only where the text is about them
        var russian = rows.Where(r => Tongue.HasRussian(r.English)).ToList();
        Assert.True(russian.Count <= 4, string.Join("\n", russian.Select(r => r.English)));
        Assert.Equal(rows.Count, rows.Select(r => r.Russian).Distinct().Count());
    }

    [Fact]
    public void Every_text_is_found_and_every_template_with_its_values()
    {
        var book = Tongue.Kit;
        static string Plain(string s) => s.Replace("{{", "{").Replace("}}", "}");
        static string Fill(string s) => Regex.Replace(Plain(s), @"\{(\d+)\}", m => (7 + int.Parse(m.Groups[1].Value)).ToString());
        static string Same(string s) => Regex.Replace(s.Replace('«', '“').Replace('»', '”'), @"(?<![\p{L}\d])([\p{L}][\p{L} '’-]*) \(\1\)", "$1", RegexOptions.IgnoreCase);
        int whole = 0, other = 0;
        var wrong = new List<string>();
        foreach (var (ru, en) in book.Rows)
        {
            var shown = book.Translate(Fill(ru));
            if (shown == Same(Fill(en)))
                whole++;
            else if (Tongue.HasRussian(shown) && !Tongue.HasRussian(en))
                wrong.Add($"{ru} → {shown}");
            else
                other++; // two templates can make one text: one of them is taken
        }
        output.WriteLine($"слово в слово {whole}, другим шаблоном {other}, не переведено {wrong.Count}\n{string.Join("\n", wrong.Take(40))}");
        Assert.Empty(wrong);
        Assert.InRange(other, 0, book.Rows.Count / 50);
    }

    [Fact]
    public void Lines_put_together_of_pieces_are_met_piece_by_piece()
    {
        var book = new TongueBook("Меч\tSword\nщит\tshield\nВыбрано {0} из {1}\t{0} of {1} chosen\n{0} из {1}\t{0} of {1}\nиз базы уровня\tfrom the level's base\nправка\tedit\nправок\tedits\n" +
                                  "Стоит на месте.\tIt stands still.\n: этого мало\t: that is not enough\nУровень {0}: {1}\tLevel {0}: {1}\nсилы нет\t-\n({0} км/ч)\t({0} km/h)\nСкорость {0}\tSpeed {0}\n");
        Assert.Equal("Sword", book.Translate("Меч"));
        Assert.Equal("sword", book.Translate("меч"));
        Assert.Equal("Shield", book.Translate("Щит"));
        Assert.Equal("5 edits", book.Translate("5 правок"));
        Assert.Equal("3 of 8 chosen", book.Translate("Выбрано 3 из 8"));
        Assert.Equal("7 from the level's base", book.Translate("7 из базы уровня"));
        Assert.Equal("Sword, shield · 5 edits", book.Translate("Меч, щит · 5 правок"));
        Assert.Equal("Level exanima01: that is not enough", book.Translate("Уровень exanima01: этого мало").Replace(": that", ": that"));
        Assert.Equal("Speed 3 (12,6 km/h)", book.Translate("Скорость 3 (12,6 км/ч)"));
        Assert.Equal("Level 2: “Sword”\n  It stands still.", book.Translate("Уровень 2: «Меч»\n  Стоит на месте."));
        Assert.Equal("aim, “Blow”, health (red) 8 %, sword", new TongueBook("цель\taim\nУдар\tBlow\nЗдоровье (красная)\tHealth (red)\nздоровье\tlife\nмеч\tsword\n").Translate("цель, «Удар», здоровье (красная) 8 %, меч"));
        // a weak template does not run over two texts put together
        Assert.Equal("Speed 3, sword", book.Translate("Скорость 3, меч"));
        Assert.Equal("Look: game font from “D:/a”, frames too",
            new TongueBook("Вид: \tLook: \nшрифт игры из «{0}»\tgame font from “{0}”\n{0} из «{1}»\t{0} of “{1}”\n, рамки тоже\t, frames too\n").Translate("Вид: шрифт игры из «D:/a», рамки тоже"));
        Assert.Equal("17:32:09.640 [INF] look: Speed 3, sword", book.Translate("17:32:09.640 [INF] look: Скорость 3, меч"));
        // names nobody but the user knows are theirs; «-» in the table: never shown, never turned
        Assert.Equal("Мой мод", book.Translate("Мой мод"));
        Assert.Equal("Level 1: Дом у реки", book.Translate("Уровень 1: Дом у реки"));
        Assert.Equal("силы нет", book.Translate("силы нет"));
        // long lines of many pieces do not take long
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var line = string.Join(", ", Enumerable.Range(0, 400).Select(i => $"меч {i}, неизвестно что {i}"));
        Assert.Contains("неизвестно", book.Translate(line));
        Assert.True(watch.ElapsedMilliseconds < 4000, $"{watch.ElapsedMilliseconds} мс");
    }

    [Fact]
    public void What_a_mod_is_called_by_its_author_stays_whole()
    {
        var book = new TongueBook("Сохранение\tSave\n{0} и {1}\t{0} and {1}\n{0} из {1}\t{0} of {1}\nавтор {0}\tauthor {0}\n{0} требует мод {1} — добавьте его в список.\t{0} requires the mod {1}: add it to the list.\nМеч\tSword\n");
        Assert.Equal("“Сохранение и загрузка” 1.0 — author Гас", book.Translate("«Сохранение и загрузка» 1.0 — автор Гас"));
        Assert.Equal("“Виды из глаз” 1.0 requires the mod “Sword”: add it to the list.", book.Translate("«Виды из глаз» 1.0 требует мод «Меч» — добавьте его в список."));
        // (what is not in quotes is met piece by piece, as before)
        Assert.Equal("Save and загрузка", book.Translate("Сохранение и загрузка"));

        var m = new Mods.ModManifest { Name = "Остров", NameEn = "The island", Version = "1.0" };
        var shelf = new Mods.ShelfMod { Title = "Остров", TitleEn = "The island", Version = "1.0" };
        Assert.Equal(("«Остров» 1.0", "«Остров» 1.0"), (m.Title, shelf.Shown));
        try
        {
            Tongue.Speak(true);
            Assert.Equal(("«The island» 1.0", "«The island» 1.0"), (m.Title, shelf.Shown));
            Assert.Equal("«Остров» 1.0", new Mods.ModManifest { Name = "Остров", Version = "1.0" }.Title);
            Assert.Equal("Сохранение и загрузка — разное", Tongue.Whole("Сохранение и загрузка — разное"));
            Assert.Equal("Multiplayer", Tongue.Whole("Сетевая игра"));
            Assert.Equal(("Сохранение и загрузка — разное", "Multiplayer"), (Tongue.T(Tongue.Own("Сохранение и загрузка — разное")), Tongue.T(Tongue.Own("Сетевая игра"))));
            // written in both languages it is read in one
            const string both = "Остров у моря.\r\nAn island by the sea, with a town.\nhttps://example.com/a/b/c/d/e/f";
            Assert.Equal("An island by the sea, with a town.\nhttps://example.com/a/b/c/d/e/f", Tongue.Whole(both));
            // the note in a mod is of two halves, whoever builds it
            var note = Mods.ModBuilder.Readme(m);
            Assert.Contains("«Остров» 1.0", note);
            Assert.Contains("“The island” 1.0", note);
        }
        finally
        {
            Tongue.Speak(false);
        }
        Assert.Equal(("Остров", "Island"), (Tongue.T(Tongue.Own("Остров")), Tongue.Own("Island")));
        Assert.Equal("Остров у моря.\r\nhttps://example.com/a/b/c/d/e/f", Tongue.T(Tongue.Own("Остров у моря.\r\nAn island by the sea, with a town.\nhttps://example.com/a/b/c/d/e/f")));
    }

    [Fact]
    public void Russian_is_the_language_until_another_is_chosen_and_what_is_written_into_a_project_is_in_it()
    {
        Assert.False(Tongue.English);
        Assert.Equal("Меч", Tongue.T("Меч"));
        Assert.Null(Tongue.T(null));
        try
        {
            Tongue.Speak(true);
            foreach (var t in AbilityTemplates.All)
            {
                var a = Spoken.In(t.Make());
                Assert.False(Tongue.HasRussian(a.Name + a.Description), $"{a.Name}: {a.Description}");
            }
            foreach (var t in RuleTemplates.All)
            {
                var r = Spoken.In(t.Make());
                Assert.False(Tongue.HasRussian(r.Name), r.Name);
                Assert.All(r.Nodes.SelectMany(n => n.Texts?.Values.ToList() ?? []), x => Assert.False(Tongue.HasRussian(x), x));
            }
            foreach (var t in TalkTemplates.All)
            {
                var talk = Spoken.In(t.Make());
                talk.Name = "x";
                var lines = talk.Topics.SelectMany(x => x.AllLines()).ToList();
                Assert.All(lines.SelectMany(l => l.Texts), x => Assert.False(Tongue.HasRussian(x.Text), x.Text));
                // what a script calls by name is there under that name
                foreach (Match m in lines.SelectMany(l => Regex.Matches(l.Do + " " + l.If, @"(?:TopicUsed|ActivateTopic|StartDialogue)\(([^)]*)\)")))
                    Assert.Contains(talk.Topics, x => x.Name == m.Groups[1].Value.Trim());
                Assert.True(string.IsNullOrEmpty(talk.Greeting) || talk.Topics.Any(x => x.Name == talk.Greeting), talk.Greeting);
            }
        }
        finally
        {
            Tongue.Speak(false);
        }
    }
}
