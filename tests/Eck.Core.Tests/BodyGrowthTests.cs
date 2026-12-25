using System.Globalization;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The body of the player's character that grows (the user's points 37, 39, 40): the four bodies, food, what the module of the game and a player of the mod get.</summary>
public class BodyGrowthTests(ITestOutputHelper output)
{
    private static string[] Lines(byte[] file) => Encoding.GetEncoding(1251).GetString(file).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void The_games_own_new_man_can_what_he_can_in_the_game()
    {
        // he stands between the four, as the window where a character is made begins: half fat, half soft
        var can = BodyTypes.Can(BodyBuild.Read(Hero.Plain())!.Value);
        output.WriteLine(can.ToString());
        foreach (float v in new[] { can.Health, can.Speed, can.Tempo, can.Strength, can.Burden })
            Assert.InRange(v, 0.985f, 1.015f);
        Assert.InRange(can.Balance, -0.01f, 0.01f);
        Assert.InRange(can.Carries, 395, 405);
        // nothing that he could in the game becomes too heavy for him
        Assert.True(can.OneThing >= 50 && can.Lifts >= 13, $"{can.OneThing}, {can.Lifts}");
        // the frail one is the weakest in all but the armour and the pace of a fat one
        Assert.All(BodyTypes.All.Skip(1), t => Assert.True(t.Powers.Strength > BodyTypes.Of(BodyKind.Frail).Powers.Strength && t.Powers.Carries > 240 && t.Powers.Lifts > 10));
    }

    [Fact]
    public void Two_measures_and_the_numbers_of_the_record_are_the_same_thing()
    {
        for (int f = 0; f <= 10; f++)
        for (int m = 0; m <= 10; m++)
        {
            var b = BodyTypes.With(BodyBuild.Plain, f / 10f, m / 10f);
            Assert.InRange(b.Fat, 0, 1);
            var (fat, muscles) = BodyTypes.Measures(b);
            Assert.Equal(f / 10f, fat, 4);
            Assert.Equal(m / 10f, muscles, 4);
        }
        // the corners are the four, each what it can itself
        foreach (var t in BodyTypes.All)
        {
            var b = BodyBuild.Plain with { Fat = t.Fat, Soft = t.Soft };
            Assert.Same(t, BodyTypes.Exactly(b));
            Assert.Equal(t.Powers with { }, BodyTypes.Can(b) with { });
        }
        Assert.Null(BodyTypes.Exactly(BodyBuild.Read(Hero.Plain())!.Value));
        // «wiry» of the game — all muscles, no weight at all: leaner than a strong one, and can the same; what he is comes back
        var wiry = BodyBuild.Plain with { Fat = 0, Soft = 0 };
        Assert.Equal((-1f, 1f), BodyTypes.Measures(wiry));
        Assert.Equal(BodyTypes.Of(BodyKind.Strong).Powers with { }, BodyTypes.Can(wiry) with { });
        for (int m = 1; m <= 10; m++)
        for (int f = 0; f < 10; f++)
        {
            var lean = BodyBuild.Plain with { Fat = f / 10f * (m / 20f), Soft = 1 - m / 10f };
            var (a, b) = BodyTypes.Measures(lean);
            Assert.Equal(lean.Fat, BodyTypes.With(BodyBuild.Plain, a, b).Fat, 4);
        }
    }

    [Fact]
    public void The_file_of_the_module()
    {
        var lines = Lines(new BodyRules { Grows = true }.ForGame([new(0x238, 0.06f, true, "Кружка пива"), new(0xA1, 0.08f, false, "Миска", "Bowl")], trial: true)!);
        Assert.Equal("eck-body 1", lines[0]);
        Assert.Contains("trial 1", lines);
        Assert.Contains("grow 1 1 1", lines);
        Assert.Contains("start 0 1", lines);
        Assert.Contains("body 0 0.7 0.94 0.88 0.65 -0.3 1.3 240 40 10", lines);
        Assert.Equal(4, lines.Count(l => l.StartsWith("body ", StringComparison.Ordinal)));
        Assert.Contains("food 238 0.06 1 Кружка пива", lines);
        Assert.Contains("en food a1 Bowl", lines);
        // every word has its English, and as many places for numbers
        var words = lines.Where(l => l.StartsWith("say ", StringComparison.Ordinal)).Select(l => l[4..].Split(' ', 2)).ToDictionary(p => p[0], p => p[1]);
        var english = lines.Where(l => l.StartsWith("en say ", StringComparison.Ordinal)).Select(l => l[7..].Split(' ', 2)).ToDictionary(p => p[0], p => p[1]);
        Assert.Equal(words.Keys.Order(), english.Keys.Order());
        Assert.All(words, w => Assert.Equal(w.Value.Count(c => c == '%'), english[w.Key].Count(c => c == '%')));

        var quick = Lines(new BodyRules { Grows = true, Pace = BodyPace.Quick, Begins = BodyBeginning.AsMade }.ForGame()!);
        Assert.Contains("grow 1 4 2", quick);
        Assert.Contains("trial 0", quick);
        Assert.DoesNotContain(quick, l => l.StartsWith("start", StringComparison.Ordinal));
        // as in the game, which it is until somebody chooses — nothing at all
        Assert.Null(new BodyRules().ForGame());
        Assert.Null(BodyRules.With(null, new BodyRules()));
        Assert.Equal([BodyRules.ModuleFile], BodyRules.With(null, new BodyRules { Grows = true })!.Keys);
    }

    [Fact]
    public void The_module_of_the_kit_knows_every_line_of_the_file()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_body.c")))
            root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", "eck_body.c"));
        var names = source[source.IndexOf("SayNames[SAYS] = {", StringComparison.Ordinal)..];
        names = names[..names.IndexOf('}')];
        foreach (var word in Lines(new BodyRules { Grows = true }.ForGame()!).Where(l => l.StartsWith("say ", StringComparison.Ordinal)).Select(l => l.Split(' ')[1]))
            Assert.Contains($"\"{word}\"", names);
    }

    [Fact]
    public void Food_is_kept_with_the_changes_of_the_items()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Еда", null);
        var edits = ItemEdits.Load(project);
        Assert.True(edits.SetFood(568, "Tankard", new ItemFood { Fat = 6, Drink = true }));
        Assert.False(edits.SetFood(568, "Tankard", new ItemFood { Fat = 6, Drink = true }));
        Assert.Throws<ArgumentOutOfRangeException>(() => edits.SetFood(568, "Tankard", new ItemFood { Fat = 200 }));
        Assert.Equal((1, 1), (edits.Count, edits.FoodCount));
        edits.Save(project);
        var again = ItemEdits.Load(project);
        Assert.Equal(ItemEdits.CurrentFormat, again.Format);
        Assert.True(again.FoodOf(568) is { Fat: 6, Drink: true });
        Assert.Null(again.FoodOf(569));
        // no food any more — the file is one for older kits again, here none at all
        Assert.True(again.SetFood(568, "Tankard", null));
        Assert.Equal(0, again.Count);
        again.SetTitle(568, "Tankard", "Кружка");
        again.Save(project);
        Assert.Equal(1, ItemEdits.Load(project).Format);
        // the rules of the body
        Assert.True(BodyRules.Load(project) is { Grows: false, Begins: BodyBeginning.Frail, Pace: BodyPace.Usual });
        new BodyRules { Grows = true, Pace = BodyPace.Slow }.Save(project);
        Assert.True(BodyRules.Load(EckProject.Load(project.Directory)) is { Grows: true, Pace: BodyPace.Slow });
        // up to 0.9.67 nobody had chosen: it grew by itself (point 49 put that off); how it would is kept
        File.WriteAllText(project.ScenePath(BodyRules.RelativePath), "{ \"format\": 1, \"grows\": true, \"begins\": 1, \"pace\": 2 }");
        var old = BodyRules.Load(project);
        Assert.True(old is { Grows: false, Begins: BodyBeginning.AsMade, Pace: BodyPace.Quick });
        old.Grows = true;
        old.Save(project);
        Assert.True(BodyRules.Load(project).Grows);
    }

    [SkippableFact]
    public void A_mod_takes_the_body_and_the_food()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Еда", game.Install);
        var globals = LevelObjects.Globals.Load(game);
        var edits = ItemEdits.Load(project);
        var beer = FoodTemplate.All[0].Add(project, globals, edits);
        var second = FoodTemplate.All[0].Add(project, globals, edits);
        edits.SetFood(161, "Bowl", new ItemFood { Fat = 8 });
        edits.Save(project);
        Assert.Equal(("Кружка пива", "Кружка пива 2"), (edits.TitleOf(beer.Id), edits.TitleOf(second.Id)));
        Assert.All(FoodTemplate.All, f => Assert.NotNull(globals.Database.Record(f.From)));
        Assert.All(FoodTemplate.All, f => Assert.Null(GameTextProblem(f)));

        // nobody has asked: the mod has the things, and says that nobody can eat them
        var plain = ModBuilder.Collect(game, project);
        Assert.Null(plain.Body);
        Assert.Contains(plain.Notes, n => n.Contains("Еда и питьё"));

        project.ModBody = true;
        Assert.Null(ModBuilder.Collect(game, project).Body);
        new BodyRules { Grows = true }.Save(project);
        var content = ModBuilder.Collect(game, project);
        Assert.NotNull(content.Body);
        var built = ModBuilder.Build(game, project.Id, new ModInfo("Еда"), content, t.Sub("food.eckmod"));
        Assert.Equal(ModManifest.BodyFormat, built.Manifest.Format);
        Assert.Contains(built.Manifest.Lines, l => l.Contains("Развитие тела"));
        Assert.Contains(built.Manifest.Lines, l => l.Contains("еда и питьё — 3"));
        var plan = ModInstaller.Plan(game, [ModPackage.Open(built.File)]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        var lines = Lines(plan.Body!);
        output.WriteLine(string.Join("\n", lines.Where(l => l.Contains("food"))));
        Assert.Contains("trial 0", lines);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"food {beer.Id:x} 0.06 1 Кружка пива"), lines);
        // a thing of the game is called as the game calls it, in both its languages
        Assert.Contains("en food a1 Bowl", lines);
        Assert.Contains(lines, l => l.StartsWith("food a1 0.08 0 ", StringComparison.Ordinal) && l.Any(c => c >= 'А'));

        // the mod of the body alone is a mod too
        var other = EckProject.Create(t.Sub("q"), "Тело", game.Install);
        other.ModBody = true;
        Assert.True(ModBuilder.Collect(game, other).IsEmpty);
        new BodyRules { Grows = true }.Save(other);
        Assert.False(ModBuilder.Collect(game, other).IsEmpty);
    }

    private static string? GameTextProblem(FoodTemplate f) =>
        Eck.Core.Formats.Rdb.GameText.Problem(f.Title, ItemEdits.TitleMax, false) ?? Eck.Core.Formats.Rdb.GameText.Problem(Eck.Core.Formats.Rdb.GameText.Normalize(f.Description), ItemEdits.DescriptionMax, true);
}
