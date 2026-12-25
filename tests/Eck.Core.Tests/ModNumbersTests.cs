using System.IO.Compression;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Physics;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The numbers of the game's own code in a mod (<see cref="ModNumbers"/>, 0.9.51).</summary>
public sealed class ModNumbersTests(ITestOutputHelper output)
{
    private const uint Blast = 0x201, Shock = 0x401;
    private const int Ogre = 4;

    private static void SetCost(EckProject project, uint power, float cost)
    {
        var costs = PowerEdits.LoadCosts(project);
        costs.Set(power, cost);
        PowerEdits.SaveCosts(project, costs);
    }

    [SkippableFact]
    public void The_numbers_of_a_project_go_into_its_mod_and_change_the_copy_as_they_change_the_test_copy()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "Числа", install);
        SetCost(project, Blast, 0.5f);
        SetCost(project, Shock, 0.05f);
        AiEngineSettings.Save(project, new AiEngineSettings { DetectionMetres = 20, MemoryFactor = 3 });
        WorldPhysics.Save(project, new WorldPhysics { Gravity = 5 });
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        var set = new RaceEditSet();
        // the health of an Ogre is put over the record by the code; the running of people is in the record alone
        Assert.True(set.Set(races.Single(r => r.Id == Ogre), "health", 12) && set.Set(races.Single(r => r.Id == RaceStats.Human), "run", 6));
        RaceStats.Save(project, set);

        var content = ModBuilder.Collect(game, project);
        Assert.Empty(content.Notes);
        var mod = ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo("Числа"), content, t.Sub("numbers.eckmod")).File);
        output.WriteLine(string.Join("\n", mod.Lines));
        Assert.Equal(ModManifest.NumbersFormat, mod.Manifest.Format);
        Assert.Equal("races.rdb", Assert.Single(mod.Manifest.Changes).Entry);
        Assert.Contains(mod.Lines, l => l.StartsWith("Стоимость сил:") && l.Contains("50 %"));
        Assert.Contains(mod.Lines, l => l.StartsWith("Разум существ:") && l.Contains("обнаружение 20 м"));
        Assert.Contains(mod.Lines, l => l.StartsWith("Физика мира:") && l.Contains("тяжесть 5"));
        Assert.Equal((Ogre, "health"), Assert.Single(mod.Manifest.Numbers!.Races!.Races.Select(r => (r.Id, r.Values.Keys.Single()))));

        // byte for byte what F5 puts into the test copy
        List<ExePatch> test = [.. PowerEdits.BuildCosts(project, null), .. AiEngineSettings.Build(project), .. WorldPhysics.Build(project), .. RaceStats.BuildPatches(project)];
        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        var patches = plan.Numbers!.Patches();
        static List<string> Seen(IEnumerable<ExePatch> l) => l.Select(p => $"{p.Offset:X} {Convert.ToHexString(p.Original)} {Convert.ToHexString(p.Patched)}").Order().ToList();
        Assert.Equal(Seen(test), Seen(patches));
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        Assert.Null(ExePatching.Check(exe, [.. GameFixes.Patches(), .. StartPoint.AsIs(false, false), .. patches]));
        // and the base of races is the test copy's too
        var rdb = Assert.Single(RaceStats.Build(game, project, withExe: true)).Data;
        Assert.Equal(Hashes.Sha256(rdb), mod.Manifest.Changes[0].ResultSha256);
    }

    [SkippableFact]
    public void A_mod_of_numbers_alone_is_a_mod_and_the_later_of_two_wins()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        ModPackage Of(string name, float blast, float? gravity)
        {
            var project = EckProject.Create(t.Sub(name), name, install);
            SetCost(project, Blast, blast);
            if (gravity is { } g)
                WorldPhysics.Save(project, new WorldPhysics { Gravity = g });
            return ModPackage.Open(ModBuilder.Build(game, project.Id, new ModInfo(name), ModBuilder.Collect(game, project), t.Sub(name + ".eckmod")).File);
        }
        var first = Of("Первый", 0.3f, 4);
        var second = Of("Второй", 0.2f, null);
        Assert.Empty(first.Manifest.Changes);
        var plan = ModInstaller.Plan(game, [first, second]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        Assert.Empty(plan.Overrides);
        Assert.Equal((0.2f, 4f), (plan.Numbers!.Powers!.Get(Blast)!.Value, plan.Numbers.World!.Gravity!.Value));
        Assert.Contains(plan.Warnings, w => w.Contains("Стоимость силы") && w.Contains("взято из «Второй» 1.0"));
        // the packages stay as they were opened
        Assert.Equal(0.3f, first.Manifest.Numbers!.Powers!.Get(Blast));
    }

    [Theory]
    [InlineData("{\"powers\":{\"costs\":[{\"identity\":513,\"cost\":5}]}}")]
    [InlineData("{\"powers\":{\"costs\":[{\"identity\":123456,\"cost\":0.5}]}}")]
    [InlineData("{\"world\":{\"gravity\":1e9}}")]
    [InlineData("{\"ai\":{\"detectionMetres\":-3}}")]
    [InlineData("{\"races\":{\"races\":[{\"id\":4,\"values\":{\"wings\":2}}]}}")]
    [InlineData("{\"races\":{\"races\":[{\"id\":4,\"values\":{\"health\":1e20}}]}}")]
    public void Numbers_outside_the_limits_do_not_open(string numbers)
    {
        using var t = new TempDir();
        var file = t.Sub("bad.eckmod");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open()))
            w.Write($"{{\"format\":6,\"id\":\"x\",\"name\":\"x\",\"changes\":[],\"numbers\":{numbers}}}");
        Assert.Contains("числа мода не подходят", Assert.Throws<InvalidDataException>(() => ModPackage.Open(file)).Message);
    }
}
