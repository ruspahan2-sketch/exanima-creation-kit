using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Characteristics of races (<see cref="RaceStats"/>, races.rdb, 0.9.44).</summary>
public class RaceStatsTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void The_games_races_read_with_what_the_code_puts_over_them()
    {
        using var game = GameData.Open(RealGame.Require());
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        Assert.Equal(18, races.Count);
        foreach (var r in races)
            output.WriteLine($"{r.Id,2} {r.Title,-28} " + string.Join(" ", RaceStats.Fields.Select(f => $"{f.Key} {r[f.Key]:0.###}")));
        var human = races.First(r => r.Id == RaceStats.Human);
        // 3.2, 12.6, 17 and 2.8 km/h
        Assert.Equal((0.89f, 3.5f, 4.72f, 0.78f), (MathF.Round(human["walk"], 2), human["run"], MathF.Round(human["sprint"], 2), MathF.Round(human["back"], 2)));
        Assert.Equal((1f, 1f, 1f, 0.5f, 1.25f, 0.5f), (human["health"], human["strength"], human["mass"], human["stiffness"], human["grip"], human["reach"]));
        float Of(string name, string key) => races.First(r => r.Name == name)[key];
        Assert.Equal(6f, Of("Ogre", "health"));
        Assert.Equal(1.5f, Of("Manipulator", "health"));        // the record says 1, the code 1.5
        Assert.Equal(2f, Of("Ghoul", "balance"));               // the record says 1.5, the code 2
        Assert.Equal(1.5f, Of("DemonA01", "strength"));         // the record says 1.8, the code takes 1.5 at most
        Assert.Equal(1.5f, Of("Ghoul", "tempo"));
        Assert.All(races, r => Assert.All(RaceStats.Fields, f => Assert.InRange(r[f.Key], f.Min, f.Max)));
        Assert.All(races, r => Assert.NotEqual(r.Name, r.Title));
    }

    [SkippableFact]
    public void Changed_numbers_go_into_the_record_and_the_step_keeps_pace()
    {
        using var game = GameData.Open(RealGame.Require());
        var rdb = game.Read(RaceStats.Target);
        var races = RaceStats.Read(rdb);
        var skeleton = races.First(r => r.Name == "Skeleton");
        var set = new RaceEditSet();
        Assert.True(set.Set(skeleton, "run", 7));                // twice 3.5
        Assert.True(set.Set(skeleton, "health", 3));
        Assert.False(set.Set(skeleton, "health", 3));
        Assert.False(set.Set(skeleton, "mass", skeleton["mass"]));   // the game's own value is no change
        Assert.Throws<ArgumentOutOfRangeException>(() => set.Set(skeleton, "run", 0));
        Assert.Throws<ArgumentException>(() => set.Set(skeleton, "luck", 1));
        Assert.Empty(RaceStats.Patches(set));                    // a skeleton's health is the record's: no exe change

        var changed = RaceStats.Apply(rdb, set, withExe: false);
        Assert.Equal(rdb.Length, changed.Length);
        var differs = Enumerable.Range(0, rdb.Length / 4).Where(k => BitConverter.ToUInt32(rdb, 4 * k) != BitConverter.ToUInt32(changed, 4 * k)).ToList();
        Assert.Equal(3, differs.Count);                          // run, its pace, health
        var after = RaceStats.Read(changed).First(r => r.Id == skeleton.Id);
        Assert.Equal((7f, 3f), (after["run"], after["health"]));
        int at = At(rdb, skeleton.Id);
        Assert.Equal(2 * BitConverter.ToSingle(rdb, at + 0xb4), BitConverter.ToSingle(changed, at + 0xb4), 3);
        Assert.Equal(700f, BitConverter.ToSingle(changed, at + 0xa8), 2);
        foreach (var other in races.Where(r => r.Id != skeleton.Id))
            Assert.Equal(other.Values, RaceStats.Read(changed).First(r => r.Id == other.Id).Values);

        Assert.True(set.Set(skeleton, "health", null));
        Assert.True(set.Reset(skeleton.Id));
        Assert.True(set.IsEmpty);
        Assert.Equal(rdb, RaceStats.Apply(rdb, set, withExe: true));
    }

    [SkippableFact]
    public void Where_the_code_sets_the_number_its_store_is_switched_off_in_the_copy()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        var exe = File.ReadAllBytes(install.ExePath);
        var rdb = game.Read(RaceStats.Target);
        var races = RaceStats.Read(rdb);

        // every place is what the kit expects, all at once
        var all = new RaceEditSet();
        foreach (var o in RaceStats.Overrides)
            all.Set(races.First(r => r.Id == o.Races[0]), o.Key, 0.75f);
        var patches = RaceStats.Patches(all);
        Assert.Equal(RaceStats.Overrides.Count, patches.Count);
        Assert.Null(ExePatching.Check(exe, patches));

        // a ghoul's balance: the store is shared with «Ghoul H», which must keep the code's 2 (its record says 1.5)
        var ghoul = races.First(r => r.Name == "Ghoul");
        var other = races.First(r => r.Name == "Ghoul H");
        var set = new RaceEditSet();
        set.Set(ghoul, "balance", 4);
        set.Set(ghoul, "run", 5);
        Assert.Single(RaceStats.Patches(set));
        var copy = RaceStats.Apply(rdb, set, withExe: true);
        Assert.Equal(4f, BitConverter.ToSingle(copy, At(rdb, ghoul.Id) + 0x74));
        Assert.Equal(1.5f, BitConverter.ToSingle(rdb, At(rdb, other.Id) + 0x74));
        Assert.Equal(2f, BitConverter.ToSingle(copy, At(rdb, other.Id) + 0x74));

        // a mod has no exe: the speed goes, the balance is left out and said
        var left = new List<string>();
        var mod = RaceStats.Apply(rdb, set, withExe: false, left);
        Assert.Equal(1.5f, BitConverter.ToSingle(mod, At(rdb, ghoul.Id) + 0x74));
        Assert.Equal(500f, BitConverter.ToSingle(mod, At(rdb, ghoul.Id) + 0xa8), 2);
        Assert.Contains("Равновесие", Assert.Single(left));
        output.WriteLine(left[0]);
    }

    [SkippableFact]
    public void The_projects_races_go_to_the_copy_the_mod_and_the_check()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var tmp = new TempDir();
        var project = EckProject.Create(tmp.Path, "races", install);
        Assert.Empty(RaceStats.Build(game, project, withExe: true));
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        var set = new RaceEditSet();
        set.Set(races.First(r => r.Name == "Skeleton"), "run", 5);
        set.Set(races.First(r => r.Name == "Ogre"), "health", 1);
        RaceStats.Save(project, set);
        output.WriteLine(File.ReadAllText(project.ScenePath(RaceStats.File)));
        var built = Assert.Single(RaceStats.Build(game, project, withExe: true));
        Assert.Equal(RaceStats.Target, built.Target);
        output.WriteLine(built.Title);
        Assert.Single(RaceStats.BuildPatches(project));

        var content = ModBuilder.Collect(game, project);
        var inMod = Assert.Single(content.Levels, l => l.Target.Equals(RaceStats.Target));
        // the Ogre's health is put there by the code: since 0.9.51 the mod carries the number and its installer takes that away
        Assert.Equal(built.Data, inMod.Data);
        Assert.Equal(1f, content.Numbers!.Races!.Get(races.First(r => r.Name == "Ogre").Id, "health"));
        Assert.Empty(content.Notes);

        var check = ProjectCheck.Run(game, project);
        foreach (var i in check.Issues.Where(i => i.Where == "Расы"))
            output.WriteLine($"{i.Severity}: {i.Text}");
        Assert.Contains(check.Issues, i => i.Where == "Расы" && i.Severity == CheckSeverity.Info && i.Text.Contains("бег 5 м/с"));
        Assert.DoesNotContain(check.Issues, i => i.Where == "Расы" && i.Severity == CheckSeverity.Warning);

        RaceStats.Save(project, new RaceEditSet());
        Assert.False(File.Exists(project.ScenePath(RaceStats.File)));
        File.WriteAllText(project.ScenePath(RaceStats.File), "{\"format\":1,\"races\":[{\"id\":2,\"values\":{\"run\":900}}]}");
        var problems = new List<string>();
        Assert.Empty(RaceStats.Build(game, project, withExe: true, problems));
        Assert.Contains("Бег", Assert.Single(problems));
    }

    private static int At(byte[] rdb, int race)
    {
        int index = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(4));
        for (int e = 8; e < 8 + index; e += 16)
            if (BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(e)) == race)
                return 8 + index + BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(e + 8));
        throw new InvalidOperationException($"нет расы {race}");
    }
}
