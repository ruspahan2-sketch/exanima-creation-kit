using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Eck.Core.Rules;

namespace Eck.Core.Tests;

/// <summary>«Адреналин» (0.9.65): a block that slows the time and an ability that begins when its owner is wounded (src/Eck.Runtime/eck_time.c, eck_abilities.c).</summary>
public sealed class AdrenalineTests
{
    private static OwnAbility Adrenaline(AbilityStart by = AbilityStart.Bar)
    {
        var a = AbilityTemplates.All.First(t => t.Key == "adrenaline").Make();
        a.By = by;
        return a;
    }

    private static string[] Lines(OwnAbility a, bool test = false) => Encoding.Latin1.GetString(AbilityEdits.Compile([a], test: test)).TrimEnd('\n').Split('\n');

    [Fact]
    public void The_time_goes_slower_and_he_is_quicker_than_the_others()
    {
        var a = Adrenaline();
        Assert.DoesNotContain(AbilityEdits.Problems(a), p => p.Fatal);
        var lines = Lines(a);
        // three times for six seconds of the player's own time, the heart beats
        Assert.Contains(lines, l => l.StartsWith("step 57 who 0 next 1 other -1 a 3 b 6 c 1 "));
        Assert.Equal(2, lines.Count(l => l.StartsWith("step 33 who 0 ", StringComparison.Ordinal)));
        Assert.DoesNotContain(" by ", lines[1]);
        Assert.Contains("медленнее 3×, на 6 с, стучит сердце", AbilityBlocks.Say(a.Nodes[0]));

        a.Nodes[0]["look"] = 1;
        a.Nodes[0]["times"] = 5;
        Assert.Contains(Lines(a), l => l.StartsWith("step 57 who 0 next 1 other -1 a 5 b 6 c 0 "));
        foreach (var (key, value) in new[] { ("times", 1f), ("times", 50f), ("seconds", 0f), ("seconds", 600f), ("look", 2f) })
        {
            var bad = Adrenaline();
            bad.Nodes[0][key] = value;
            Assert.Contains(AbilityEdits.Problems(bad), p => p.Fatal && p.Text.Contains("Замедлить время"));
        }
        // the block is of the events of levels too
        Assert.False(AbilityBlocks.Find(AbilityBlocks.Slow)!.OfLevel);
    }

    [Fact]
    public void One_that_begins_by_a_wound_needs_no_place_on_the_bar_and_works_once()
    {
        var a = Adrenaline(AbilityStart.Hurt);
        a.Windup = 1;
        a.Hands = 36;
        a.Slot = 0;
        Assert.False(a.OnBar);
        Assert.DoesNotContain(AbilityEdits.Problems(a), p => p.Fatal);
        // no hands are needed; in the author's own copy it is known at once, a player learns it
        Assert.Contains(" windup 0 motion 0 ", Lines(a)[1]);
        Assert.EndsWith(" grant 0 creatures 0 by 4 move 1", Lines(a)[1]);
        Assert.EndsWith(" grant 1 creatures 0 by 4 move 1", Lines(a, test: true)[1]);

        a.Kind = AbilityKind.Lasting;
        Assert.Contains(AbilityEdits.Problems(a), p => p.Fatal && p.Text.StartsWith("«сама, когда ранят»"));
        a.Kind = AbilityKind.Passive;
        Assert.False(AbilityEdits.Problems(a).Any(p => p.Fatal));
        Assert.DoesNotContain(" by ", Lines(a)[1]);
    }

    [SkippableFact]
    public void An_older_installer_refuses_a_mod_that_slows_the_time()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        int Format(Action<EckProject> fill)
        {
            var project = EckProject.Create(t.Sub(Guid.NewGuid().ToString("N")), "Время", game.Install);
            project.ModMoves = false;
            fill(project);
            var built = ModBuilder.Build(game, project.Id, new ModInfo("Время"), ModBuilder.Collect(game, project), t.Sub(project.Id + ".eckmod"));
            var plan = ModInstaller.Plan(game, [ModPackage.Open(built.File)]);
            Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
            return built.Manifest.Format;
        }
        void Rule(EckProject p, AbilityNode node) => RuleEdits.Save(p, new LevelRuleSet
        {
            Level = "Resource.rpk/exanima02.rfc", Rules = [new LevelRule { Id = LevelRule.NewId(), Name = "Вход", Event = "start", Start = 1, Nodes = [node] }],
        }, "проверка");

        Assert.Equal(ModManifest.TimeFormat, Format(p => AbilityEdits.Save(p, Adrenaline())));
        Assert.Equal(ModManifest.TimeFormat, Format(p =>
        {
            var breath = AbilityTemplates.All.First(x => x.Key == "breath").Make();
            breath.By = AbilityStart.Hurt;
            AbilityEdits.Save(p, breath);
        }));
        Assert.Equal(ModManifest.TimeFormat, Format(p => Rule(p, new AbilityNode { Id = 1, Kind = AbilityBlocks.Slow })));
        // what has nothing of it is read by the installers of before
        Assert.Equal(ModManifest.RulesFormat, Format(p => Rule(p, new AbilityNode { Id = 1, Kind = "text" })));
        Assert.Equal(ModManifest.AbilitiesFormat, Format(p => AbilityEdits.Save(p, AbilityTemplates.All.First(x => x.Key == "breath").Make())));
    }
}
