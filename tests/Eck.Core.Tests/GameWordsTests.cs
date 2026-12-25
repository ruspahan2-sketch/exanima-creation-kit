using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Assets;
using Eck.Core.Fonts;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Game;
using Eck.Core.Language;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The game in Russian (0.9.59): the kit's own words against the player's own game — the kit has no English text of it.</summary>
public class GameWordsTests(ITestOutputHelper output)
{
    private static readonly Encoding Western = Encoding.GetEncoding(1252), Cyrillic = Encoding.GetEncoding(1251);

    private static List<string> Marks(string s) => Regex.Matches(s, @"\{[^}]*\}|\[/?(tcol|algn|scrp|sq|pq|sc)[^\]]*\]|@WEAR\d\d:").Select(m => m.Value).Order(StringComparer.Ordinal).ToList();

    [SkippableFact]
    public void The_words_stand_where_the_game_has_them()
    {
        var exe = File.ReadAllBytes(RealGame.Require().ExePath);
        var words = GameWords.Kit;
        Assert.Null(words.Problem(exe));
        Assert.InRange(words.Constants.Count, 900, 1100);
        var image = new ExeImage(exe);
        foreach (var c in words.Constants)
        {
            var english = Western.GetString(exe, image.Offset(c.Rva), c.Length);
            // what is put together of pieces keeps its spaces, what has marks keeps them
            if (c.Russian.Length > 0 && c.Russian != ".")
                Assert.True(english.StartsWith(' ') == c.Russian.StartsWith(' ') || c.Russian[0] is ':' or '.' or ',', $"«{english}» — «{c.Russian}»");
            Assert.Equal(Marks(english).Distinct(), Marks(c.Russian).Distinct());
            Assert.Equal(Regex.Count(c.Russian, @"\[tcol="), Regex.Count(c.Russian, @"\[/tcol\]"));
        }
        Assert.All(words.Names, n => Assert.InRange(Cyrillic.GetByteCount(n.Russian), 1, 15));

        // another word in one place — another build or a translation of its own: hands off
        var other = (byte[])exe.Clone();
        other[image.Offset(words.Constants[5].Rva)]++;
        Assert.NotNull(words.Problem(other));
        other = (byte[])exe.Clone();
        other[image.Offset(words.Constants[7].Places[0].Rva)] ^= 0x40;
        Assert.NotNull(words.Problem(other));
        Assert.NotNull(words.Problem(new byte[100]));
        if (Environment.GetEnvironmentVariable("ECK_GAME_FONT_DIR") is { } translated && File.Exists(Path.Combine(translated, GameInstall.ExeName)))
            Assert.NotNull(words.Problem(File.ReadAllBytes(Path.Combine(translated, GameInstall.ExeName))));
    }

    [SkippableFact]
    public void Every_text_of_the_games_data_has_its_translation()
    {
        using var game = GameData.Open(RealGame.Require());
        int seen = 0;
        void Check(string where, string? english)
        {
            if (string.IsNullOrWhiteSpace(english) || !english.Any(char.IsAsciiLetter))
                return;
            seen++;
            var russian = GameWords.Kit.Russian(english);
            Assert.True(russian != null, $"{where}: «{english}»");
            Assert.True(GameText.HasRussian(russian!) || russian!.Length < 8, $"{where}: «{russian}»");
            var gone = Marks(english).Except(Marks(russian!)).ToList();
            Assert.True(gone.All(m => m == "{®Exanima.Unknown.HeShe}"), $"{where}: нет {string.Join(", ", gone)}");
            Assert.Empty(Marks(russian!).Except(Marks(english)));
            Assert.Equal(english.Contains(GameText.QualityMark), russian!.Contains(GameText.QualityMark));
        }
        var things = RdbStrings.Parse(game.Read(new AssetPath("Resource.rpk", "objstrings.rdb")));
        for (uint i = 0; i <= things.Count + 5; i++)
            Check($"вещь {i}", things.Text(i));
        foreach (var p in new[] { "pwr_displace", "pwr_energy", "pwr_force", "pwr_mind" })
        {
            var tree = PowerTree.Parse(game.Read(new AssetPath("Resource.rpk", p + ".pwr")));
            for (int i = 0; i < 200; i++)
                if (tree.HasText(i))
                    Check($"{p} {i}", tree.Text(i));
        }
        foreach (var path in LevelScene.FindLevels(game))
            if (RfcReader.Parse(game.Read(path)).ObjectDb?.Strings is { } s)
            {
                var own = RdbStrings.Parse(s);
                for (uint i = 0; i <= own.Count + 5; i++)
                    Check($"{path.Entry} {i}", own.Text(i));
            }
        output.WriteLine($"текстов {seen}, в переводе {GameWords.Kit.Texts.Count}");
        Assert.InRange(seen, 850, 5000);
        // a text of the author's own is nobody's
        Assert.Null(GameWords.Kit.Russian("My very own sword"));
        // what may be asked for its gender has it
        Assert.InRange(GameWords.Kit.Texts.Count(t => t.Gender != null), 400, 700);
    }

    [Fact]
    public void The_file_of_the_module_holds_all_of_it()
    {
        var words = GameWords.Kit;
        var file = words.Write(GameLanguage.English, titles: true);
        int at = 0;
        int Int() => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan((at += 4) - 4));
        uint Word() => (uint)Int();
        Assert.Equal("ECKWORD1", Encoding.ASCII.GetString(file, 0, 8));
        at = 8;
        Assert.Equal((2, 1), (Int(), Int()));
        int constants = Int(), places = Int(), names = Int(), texts = Int(), phrases = Int(), letters = Int();
        Assert.Equal((words.Constants.Count, words.Constants.Sum(c => c.Places.Count), words.Names.Count, words.Texts.Count, GameWords.PhraseOrder.Count, TitleLetters.Letters.Letters.Count),
            (constants, places, names, texts, phrases, letters));
        int first = at + 24 * constants + 8 * places + 28 * names;
        at = first;
        (uint, int) before = default;
        for (int i = 0; i < texts; i++, at += 8)
        {
            var now = (Word(), Int());
            Assert.True(i == 0 || before.CompareTo(now) < 0, "тексты не по порядку");
            before = now;
        }
        at += 4 * phrases + 28 + 16 + 8 * letters;
        int strings = Int();
        Assert.Equal(file.Length, at + strings);
        // the letters of the first constant, where its record says
        int text = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8 + 32 + 20));
        int n = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + text));
        Assert.Equal(words.Constants[0].Russian, Cyrillic.GetString(file, at + text + 4, n));
        // every phrase the module asks for is there, those with forms have four
        Assert.All(GameWords.PhraseOrder, p => Assert.True(words.Phrases.ContainsKey(p), p));
        Assert.All(new[] { "w1", "w8", "made", "it" }, p => Assert.Equal(4, words.Phrases[p].Split('|').Length));
        Assert.All(Enumerable.Range(0, 15), i => Assert.Equal(2, words.Phrases["q" + i].Split('|').Length));
    }

    [SkippableFact]
    public void The_menu_has_all_the_russian_capitals()
    {
        using var game = GameData.Open(RealGame.Require());
        var sheet = TitleLetters.Letters;
        Assert.All("АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ", c => Assert.Contains(sheet.Letters, l => l.Code == Cyrillic.GetBytes([c])[0]));
        Assert.All(sheet.Letters, l => Assert.InRange(l.Advance, 15, sheet.CellWidth));
        var picture = TitleLetters.Picture(game)!;
        Assert.True(picture.Adds);
        var t = RfiTexture.Parse(picture.Data);
        Assert.Equal((RfiPixelFormat.La8, TitleLetters.Sheet.Side, TitleLetters.Sheet.Side), (t.Format, t.Width, t.Height));
        var rgba = RfiTexture.FlipRows(t.DecodeRgba(), t.Width, t.Height);
        foreach (var l in sheet.Letters)
        {
            int x0 = l.Cell % sheet.Columns * sheet.CellWidth, y0 = l.Cell / sheet.Columns * sheet.CellHeight, dark = 0;
            for (int y = 0; y < sheet.CellHeight; y++)
                for (int x = 0; x < sheet.CellWidth; x++)
                    dark += rgba[((y0 + y) * t.Width + x0 + x) * 4 + 3] > 200 ? 1 : 0;
            Assert.True(dark > 60, $"буква {l.Code:X}: {dark}");
        }
        // every word of the menus can be written with them
        var known = sheet.Letters.Select(l => l.Code).ToHashSet();
        var menus = GameWords.Kit.Constants.Where(c => c.Places.Any(p => p.Rva is >= 0x122C40 and < 0x125000)).Select(c => c.Russian).ToList();
        output.WriteLine(string.Join(", ", menus));
        Assert.InRange(menus.Count, 15, 60);
        Assert.All(menus.Where(m => m == m.ToUpperInvariant()), m => Assert.All(Cyrillic.GetBytes(m).Where(b => b != ' '), b => Assert.Contains(b, known)));
    }

    [SkippableFact]
    public void A_mod_with_the_words_brings_them_the_letters_and_the_module()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Слова", install);
        // nobody has asked: no words; the author's wish is kept with the project
        Assert.False(ModBuilder.Collect(game, project).Words);
        project.ModWords = true;
        var file = ModBuilder.Build(game, project.Id, new ModInfo("Слова"), ModBuilder.Collect(game, project), t.Sub("words.eckmod")).File;
        Assert.InRange(new FileInfo(file).Length, 100, 20_000); // only the wish, not the words
        var mod = ModPackage.Open(file);
        Assert.True(mod.Manifest.Words);
        Assert.Contains(mod.Manifest.Lines, l => l.Contains("Игра на русском"));
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Empty(plan.Warnings);
        Assert.NotNull(plan.Words);
        Assert.Equal(11, plan.Letters.Count);
        var result = ModInstaller.Install(game, [mod], t.Sub("copy"));
        Assert.Empty(result.Warnings);
        Assert.Equal(plan.Words, File.ReadAllBytes(Path.Combine(result.Directory, GameWords.FileName)));
        Assert.True(File.Exists(Path.Combine(result.Directory, RuntimeModule.FileName)));
        Assert.True(File.Exists(Path.Combine(result.Directory, RussianLetters.LicenceFile)));
        using var copy = GameData.Open(GameInstall.TryOpen(result.Directory, out _)!);
        Assert.NotNull(copy.FindEntry(TitleLetters.Target));
        // the exe of the copy has the words untouched: they are turned in its memory
        var exe = File.ReadAllBytes(Path.Combine(result.Directory, GameInstall.ExeName));
        Assert.Null(GameWords.Kit.Problem(exe));
    }
}
