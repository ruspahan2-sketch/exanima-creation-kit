using Eck.Core.Playtest;

namespace Eck.Core.Tests;

public sealed class QuickStartTests
{
    [Fact]
    public void Patches_do_not_overlap_and_keep_their_sizes()
    {
        var spans = QuickStart.Patches.Select(p => (p.Offset, End: p.Offset + p.Original.Length)).OrderBy(s => s.Offset).ToList();
        for (int i = 1; i < spans.Count; i++)
            Assert.True(spans[i].Offset >= spans[i - 1].End);
        Assert.All(QuickStart.Patches, p => Assert.Equal(p.Original.Length, p.Patched.Length));
        // the cave that starts the new game itself, in the room of a function nothing calls any more
        Assert.Equal(274, QuickStart.Patches.Single(p => p.Id == "H2").Patched.Length);
    }

    [Fact]
    public void Going_on_from_a_save_is_the_same_start_with_the_number_of_the_save()
    {
        var seven = QuickStart.GoOn(7);
        Assert.Equal(QuickStart.Patches.Select(p => p.Id).Order(), seven.Select(p => p.Id).Order());
        Assert.All(seven, p => Assert.Equal(p.Original.Length, p.Patched.Length));
        var differ = seven.Where(p => !QuickStart.Patches.Single(q => q.Id == p.Id).Patched.AsSpan().SequenceEqual(p.Patched)).Select(p => p.Id).Order();
        Assert.Equal(["E1", "H2"], differ);
        // the room after the code is 288 bytes
        Assert.InRange(seven.Single(p => p.Id == "H2").Patched.Length, 275, 288);
        // «mov dword [rax+34h], 7», and the numbers of the other saves differ from it nowhere else
        var (a, b) = (seven.Single(p => p.Id == "E1").Patched, QuickStart.GoOn(999).Single(p => p.Id == "E1").Patched);
        int at = Enumerable.Range(0, a.Length).First(i => a[i] != b[i]);
        Assert.Equal([0xc7, 0x40, 0x34, 7, 0, 0, 0], a[(at - 3)..(at + 4)]);
        Assert.Equal(2, a.Zip(b).Count(p => p.First != p.Second));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuickStart.GoOn(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuickStart.GoOn(1000));
    }

    [SkippableFact]
    public void A_copy_that_goes_on_is_still_known_for_the_game_it_is_made_of()
    {
        var exe = File.ReadAllBytes(Path.Combine(RealGame.Require().Directory, "Exanima.exe"));
        foreach (var p in QuickStart.GoOn(12))
        {
            Assert.Equal(p.Original, exe.AsSpan((int)p.Offset, p.Original.Length).ToArray());
            p.Patched.CopyTo(exe, p.Offset);
        }
        Assert.True(Eck.Core.Powers.PowerCatalog.IsKnownBuild(exe));
        Assert.Null(ExePatching.Check(exe, GameFixes.Patches()));
        // another change is another build
        exe[0x1237c0 + 60] ^= 1;
        Assert.False(Eck.Core.Powers.PowerCatalog.IsKnownBuild(exe));
    }

    [SkippableFact]
    public void The_game_exe_matches_and_a_copy_changes_only_at_the_patches()
    {
        var game = RealGame.Require();
        var original = File.ReadAllBytes(Path.Combine(game.Directory, "Exanima.exe"));
        Assert.Null(QuickStart.Check(original));
        var dir = Directory.CreateTempSubdirectory("eck-quick-");
        try
        {
            var copy = Path.Combine(dir.FullName, "Exanima.exe");
            File.WriteAllBytes(copy, original);
            Assert.Null(QuickStart.Apply(copy));
            var patched = File.ReadAllBytes(copy);
            Assert.Equal(original.Length, patched.Length);
            int changed = Enumerable.Range(0, original.Length).Count(i => original[i] != patched[i]);
            int expected = QuickStart.Patches.Sum(p => p.Original.Zip(p.Patched).Count(b => b.First != b.Second));
            Assert.Equal(expected, changed);
            // a second time it refuses: the exe is not the original build any more
            Assert.NotNull(QuickStart.Apply(copy));
            // the game's own file is as it was
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(game.Directory, "Exanima.exe")));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
