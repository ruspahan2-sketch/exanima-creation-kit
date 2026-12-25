using System.Numerics;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Mods;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Xunit;

namespace Eck.Core.Tests;

public class LevelSkyTests
{
    /// <summary>Hours of the day with what the running game had for them (its own functions called with clouds 1.0 and 2.0 of 0.2…2.6): the light's colour linear × 4.5, its direction, the light everywhere.</summary>
    [SkippableTheory]
    [InlineData(12f, 0.7501f, 3.2207f, 2.9313f, 2.1831f, 0.5277f, 0.7701f, 0.3586f, 0.1559f, 0.1878f, 0.2232f)]
    [InlineData(7.2f, 0.57f, 2.7851f, 1.6347f, 0.8064f, 0.6053f, 0.5640f, -0.5617f, 0.1610f, 0.1822f, 0.2106f)]
    [InlineData(6f, 0.5f, 0.4637f, 0.2213f, 0.0927f, 0.4799f, 0.5207f, -0.7062f, 0.0639f, 0.0791f, 0.1126f)]
    [InlineData(4.8f, 0.43f, 0.0059f, 0.0059f, 0.0059f, -0.4314f, 0.3560f, 0.8290f, 0.0378f, 0.0520f, 0.0865f)]
    [InlineData(0f, 0.2499f, 0.0462f, 0.0462f, 0.0462f, 0.4911f, 0.8046f, 0.3338f, 0.0370f, 0.0569f, 0.0862f)]
    [InlineData(21.6f, 0.3060f, 0.0462f, 0.0462f, 0.0462f, 0.7074f, 0.6711f, -0.2220f, 0.0370f, 0.0569f, 0.0862f)]
    public void Light_of_an_hour_is_what_the_game_makes_of_it(float hour, float day, float r, float g, float b, float x, float y, float z, float br, float bg, float bb)
    {
        var light = Table().At(new LevelSky { Hour = hour, Turn = 0.31f * 180, Clouds = 0.8f / 2.4f });
        Assert.Equal(day, LevelSkyLight.DayOf(hour), 3);
        Near(new Vector3(r, g, b), light.Sun, 0.004f);
        Near(new Vector3(x, y, z), light.Direction, 0.002f);
        Near(new Vector3(br, bg, bb), light.Base, 0.0004f);
    }

    [SkippableFact]
    public void Clouds_take_the_colour_and_the_strength_of_the_sun_as_in_the_game()
    {
        var light = Table().At(new LevelSky { Hour = 12, Clouds = 1.8f / 2.4f });       // 2.0 of the game's 0.2…2.6
        Near(new Vector3(1.7703f, 1.6437f, 1.3080f), light.Sun, 0.004f);
        Near(new Vector3(0.1511f, 0.1750f, 0.2016f), light.Base, 0.0004f);
        Assert.Equal(0.4f, light.Soft, 3);
        var thick = Table().At(new LevelSky { Hour = 12, Clouds = 2.3f / 2.4f });       // 2.5
        Near(new Vector3(0.3071f, 0.2919f, 0.2504f), thick.Sun, 0.003f);
    }

    [Fact]
    public void Blocks_of_weather_and_of_the_hour_are_steps_of_the_module()
    {
        var a = new OwnAbility { Name = "Гроза", Start = 1, Nodes = [new AbilityNode { Id = 1, Kind = AbilityBlocks.Weather, Next = 2 }, new AbilityNode { Id = 2, Kind = AbilityBlocks.Hour }] };
        a.Nodes[0]["what"] = 4;
        a.Nodes[0]["seconds"] = 20;
        a.Nodes[1]["hour"] = 18;
        a.Nodes[1]["seconds"] = 0;
        var steps = AbilityEdits.Steps(a).Split('\n');
        Assert.StartsWith("step 58 who 0 next 1 other -1 a 1 b 1 c 110 d 0.9 e 20", steps[0]);
        Assert.StartsWith("step 59 who 0 next -1 other -1 a 0.75 b 0 ", steps[1]);
        Assert.True(AbilityEdits.ChangesSky(a));
        Assert.False(AbilityEdits.IsNewer(a));
        Assert.Contains("гроза", AbilityBlocks.Say(a.Nodes[0]));
    }

    [SkippableFact]
    public void A_mod_carries_the_skies_and_an_older_installer_refuses_it()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        ModBuildResult Make(string name, bool room, Action<EckProject> fill)
        {
            var project = EckProject.Create(t.Sub(name), name, game.Install);
            fill(project);
            StartLevels.Choose(project, StartLevels.Room);
            return ModBuilder.Build(game, project.Id, new ModInfo(name), ModBuilder.Collect(game, project, startRoom: room), t.Sub(name + ".eckmod"));
        }
        // a sky alone is a mod too; the one of the start room goes with the room only
        var storm = Make("Гроза", false, p => LevelSkies.Keep(p, new AssetPath("Resource.rpk", "exanima02.rfc"), new LevelSky { Rain = 1, Clouds = 1 }));
        Assert.Equal(ModManifest.SkyFormat, storm.Manifest.Format);
        Assert.Contains(storm.Manifest.Lines, l => l.StartsWith("Небо и погода: exanima02 — 12:00, пасмурно, гроза"));
        var evening = Make("Вечер", true, p =>
        {
            LevelSkies.Keep(p, StartRoomLevel.ProjectSource, new LevelSky { Hour = 18 });
            LevelSkies.Keep(p, StoryStart.Level, new LevelSky { Hour = 3 });
            LevelSkies.Keep(p, new AssetPath("Resource.rpk", "exanima02.rfc"), new LevelSky { Hour = 21 });
        });
        var plan = ModInstaller.Plan(game, [ModPackage.Open(storm.File), ModPackage.Open(evening.File)]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Contains(plan.Warnings, w => w.StartsWith("Небо над exanima02 есть в"));
        var lines = Encoding.ASCII.GetString(plan.Skies!).Split('\n');
        Assert.Equal(["eck-sky 1", "sky 2 0.75 -0.31111 0.3 400 0 0.4 0 1", "sky 3 0.875 -0.31111 0.3 400 0 0.4 0 1", ""], lines);
        // an event that brings the rain needs the same installer
        var rain = Make("Дождь", false, p => RuleEdits.Save(p, new LevelRuleSet
        {
            Level = "Resource.rpk/exanima02.rfc", Rules = [new LevelRule { Id = LevelRule.NewId(), Name = "Вход", Event = "start", Start = 1, Nodes = [new AbilityNode { Id = 1, Kind = AbilityBlocks.Weather }] }],
        }, "проверка"));
        Assert.Equal(ModManifest.SkyFormat, rain.Manifest.Format);
    }

    private static LevelSkyLight Table()
    {
        var install = RealGame.Require();
        Skip.IfNot(install.Version.IsKnown, "другая сборка игры");
        var table = LevelSkyLight.Read(File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName)));
        Assert.NotNull(table);
        return table;
    }

    private static void Near(Vector3 want, Vector3 got, float by) => Assert.True(Vector3.Distance(want, got) < by * 2, $"ждали {want}, вышло {got}");

    [Fact]
    public void Another_exe_has_no_table_and_that_is_said()
    {
        Assert.Null(LevelSkyLight.Read(new byte[100]));
        Assert.Null(LevelSkyLight.Read(new byte[LevelSkyLight.TableOffset + 6 * 55 * 4]));
    }

    [Fact]
    public void Numbers_of_a_file_written_by_hand_are_brought_to_what_they_mean()
    {
        var s = new LevelSky { Hour = 25.5f, Turn = -90, Clouds = 7, Fog = float.NaN, Rain = 0.05f, Wind = -1, DayMinutes = 0.01f }.Bounded();
        Assert.Equal(1.5f, s.Hour, 3);
        Assert.Equal(270, s.Turn, 2);
        Assert.Equal((1f, LevelSky.NearFog, LevelSky.LeastRain, 0f, 0.5f), (s.Clouds, s.Fog, s.Rain, s.Wind, s.DayMinutes));
        Assert.Equal(0, new LevelSky { Hour = 24 }.Bounded().Hour);
        // the direction of the noon sun is the game's half turns, −1 … 1
        Assert.Equal(-0.31f, LevelSkyLight.SideOf(0.31f * 180), 4);
        Assert.Equal(0.5f, LevelSkyLight.SideOf(270), 4);
        Assert.InRange(LevelSkyLight.SideOf(180), -1f, 1f);
        // every ready one says in words what it is
        Assert.All(LevelSky.Presets, p => Assert.Equal(p.Sky, p.Sky.Bounded()));
        Assert.Equal("16:00, пасмурно, гроза", LevelSky.Presets.Single(p => p.Name == "Гроза").Sky.Describe());
        Assert.True(LevelSky.Presets.Single(p => p.Name == "Ночь").Sky.IsNight);
    }

    [Fact]
    public void Where_there_is_no_sky_blocks_about_it_say_so()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Небо", null);
        const string level = "Resource.rpk/exanima02.rfc";
        var storm = RuleTemplates.All.Single(r => r.Key == "storm").Make();
        var quiet = RuleTemplates.All.Single(r => r.Key == "words").Make();
        Assert.Null(LevelSkies.Missing(project, level, quiet));
        Assert.Contains("у этого уровня нет неба", LevelSkies.Missing(project, level, storm)!.Text);
        Assert.False(LevelSkies.Missing(project, level, storm)!.Fatal);
        Assert.Contains("ни у одного уровня", LevelSkies.Missing(project, null, storm)!.Text);
        LevelSkies.Keep(project, StoryStart.Level, new LevelSky());
        // an ability works in any level: one with a sky is enough; an event only in its own
        Assert.Null(LevelSkies.Missing(project, null, storm));
        Assert.NotNull(LevelSkies.Missing(project, level, storm));
        LevelSkies.Keep(project, AssetPath.Parse(level), new LevelSky());
        Assert.Null(LevelSkies.Missing(project, level, storm));
    }

    [Theory]
    [InlineData("Resource.rpk/arenao3.rfc", true, false)]
    [InlineData("Resource.rpk/arena3.rfc", false, false)]
    [InlineData("Resource.rpk/exanima03.rfc", false, true)]
    [InlineData("ECK.rpk/startroom.rfc", false, true)]
    public void The_open_arenas_have_a_sky_of_their_own_and_the_story_goes_through_the_others(string level, bool own, bool story)
    {
        Assert.Equal(own, LevelSkies.HasItsOwn(AssetPath.Parse(level)));
        Assert.Equal(story, LevelSkies.IsOfTheStory(AssetPath.Parse(level)));
    }

    [SkippableFact]
    public void The_black_tops_of_walls_are_not_lit()
    {
        using var game = GameData.Open(RealGame.Require());
        Eck.Core.Formats.Rfc.RfcMaterial Of(string name) => new(Eck.Core.IO.Name16.From(name), game.Read(AssetPath.Parse("Resource.rpk/common.rml/" + name)));
        // its specular colour is 0.9: under the sun it would blaze
        Assert.False(Of("_black").Lit);
        Assert.True(Of("_black").SpecularColor.X > 0.8f);
        Assert.True(Of("_component").Lit);
    }

    [Fact]
    public void A_project_keeps_the_skies_of_its_levels_and_the_module_gets_them_by_the_numbers_of_the_levels()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("p"), "Небо", null);
        var room = StartRoomLevel.ProjectSource;
        var second = new AssetPath("Resource.rpk", "exanima02.rfc");
        Assert.Null(LevelSkies.Find(project, room));
        Assert.Null(LevelSkies.Text(LevelSkies.ForGame(project, true, null)));
        LevelSkies.Keep(project, room, new LevelSky { Hour = 18, Rain = 0.5f });
        LevelSkies.Keep(project, second, new LevelSky { Hour = 6, Turn = 180, DayMinutes = 10, OpenAir = false });
        LevelSkies.Keep(project, StoryStart.Level, new LevelSky { Hour = 3 });
        Assert.Equal(18, LevelSkies.Find(project, room)!.Hour);
        // the start room stands in the place of the first level: its sky is there, not that of exanima01
        var lines = Encoding.ASCII.GetString(LevelSkies.Text(LevelSkies.ForGame(project, true, LevelSkies.Find(project, room)))!).Split('\n');
        Assert.Equal("eck-sky 1", lines[0]);
        Assert.Equal("sky 2 0.75 -0.31111 0.3 400 0.5 0.4 0 1", lines[1]);
        Assert.Equal("sky 3 0.25 -1 0.3 400 0 0.4 600 0", lines[2]);
        // the game itself: every level with its own
        lines = Encoding.ASCII.GetString(LevelSkies.Text(LevelSkies.ForGame(project, false, null))!).Split('\n');
        Assert.StartsWith("sky 2 0.125 ", lines[1]);
        LevelSkies.Keep(project, room, null);
        LevelSkies.Keep(project, second, null);
        LevelSkies.Keep(project, StoryStart.Level, null);
        Assert.Null(LevelSkies.Text(LevelSkies.ForGame(project, false, null)));
        Assert.Empty(LevelSkies.All(project));
    }
}
