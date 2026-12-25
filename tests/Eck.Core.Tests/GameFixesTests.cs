using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Playtest;

namespace Eck.Core.Tests;

/// <summary>The errors of the game's own code mended in a test copy (<see cref="GameFixes"/>).</summary>
public class GameFixesTests
{
    [SkippableFact]
    public void The_fixes_fit_the_game_and_everything_else_a_copy_gets()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        var fixes = GameFixes.Patches();
        Assert.NotEmpty(fixes);
        Assert.All(fixes, p => Assert.Equal(p.Original.Length, p.Patched.Length));
        Assert.All(fixes, p => Assert.False(p.Original.AsSpan().SequenceEqual(p.Patched)));
        Assert.Equal(fixes.Count, fixes.Select(p => p.Id).Distinct().Count());
        Assert.Null(ExePatching.Check(exe, fixes));
        // nothing else the kit writes into a copy touches the same bytes
        var others = QuickStart.Patches.Concat(StartPoint.Patches(StoryStart.Player, true)).Concat(StartPoint.TestLevel(StoryStart.Player)).Concat(StartPoint.Facing(System.Numerics.Vector3.UnitZ)).ToList();
        Assert.All(fixes, p => Assert.DoesNotContain(others, q => q.Offset < p.Offset + p.Original.Length && p.Offset < q.Offset + q.Original.Length));
        // after the quick start, and together with a start point, the copy is still known
        var quick = (byte[])exe.Clone();
        foreach (var q in QuickStart.Patches)
            q.Patched.CopyTo(quick, q.Offset);
        Assert.Null(ExePatching.Check(quick, [.. fixes, .. StartPoint.TestLevel(StoryStart.Player)]));
    }

    /// <summary>
    /// The game catches its errors by addresses: a table for every function says from where to where its «try» goes and where its
    /// «except» begins. None of these may stand in the middle of a changed place, or a piece of it is guarded by the wrong handler.
    /// </summary>
    [SkippableFact]
    public void No_try_of_the_game_begins_or_ends_inside_the_changed_code()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        int I(int at) => BitConverter.ToInt32(exe, at);
        int pe = I(0x3C), optional = pe + 24, sections = BitConverter.ToUInt16(exe, pe + 6), first = optional + BitConverter.ToUInt16(exe, pe + 20);
        int Offset(int rva) => Enumerable.Range(0, sections).Select(k => first + 40 * k).Where(s => rva >= I(s + 12) && rva < I(s + 12) + I(s + 16)).Select(s => rva - I(s + 12) + I(s + 20)).First();
        int table = Offset(I(optional + 112 + 8 * 3)), count = I(optional + 112 + 8 * 3 + 4) / 12, looked = 0;
        foreach (var p in GameFixes.Patches())
        {
            int from = (int)p.Offset + 0xC00, to = from + p.Patched.Length;        // .text: the address is 0xC00 further than the place in the file
            for (int i = 0; i < count; i++)
            {
                int o = table + 12 * i;
                if (I(o) >= to || I(o + 4) <= from)
                    continue;
                looked++;
                int unwind = Offset(I(o + 8)), codes = exe[unwind + 2];
                if ((exe[unwind] >> 3 & 3) == 0)
                    continue;
                int scopes = unwind + 4 + 2 * ((codes + 1) & ~1) + 4;
                for (int k = 0; k < I(scopes); k++)
                    foreach (int edge in new[] { I(scopes + 4 + 16 * k + 4), I(scopes + 4 + 16 * k + 8) })
                        Assert.False(edge > from && edge < to, $"{p.Id}: {edge:X} is inside {from:X}…{to:X}");
            }
        }
        Assert.Equal(GameFixes.Patches().Count, looked);
    }

    /// <summary>«78 09» inside mov [rsi+978],rax at 100157E65.</summary>
    private static readonly int[] NoInstruction = [0x157E68];

    /// <summary>
    /// A changed place of the code may only be entered at its beginning: a jump of the game that lands inside the new bytes runs
    /// half an instruction. (It was so: the way past the empty loop of FUN_100080cd0 came into the middle of the jump put there,
    /// and the main menu failed at every step.)
    /// </summary>
    [SkippableFact]
    public void No_jump_of_the_game_lands_inside_the_changed_code()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        foreach (var id in GameFixes.All.Select(f => (string?)f.Id).Append(null))
        {
            var patches = GameFixes.Patches(id);
            var made = (byte[])exe.Clone();
            foreach (var p in patches)
                p.Patched.CopyTo(made, p.Offset);
            foreach (var p in patches)
            {
                // a displacement of one byte is not entered at all
                int first = (int)p.Offset, last = first + p.Patched.Length - 1;
                var into = Jumps(made, Math.Max(0, first - 0x3000), Math.Min(made.Length - 8, last + 0x3000))
                    .Where(j => j.To > first && j.To <= last && (j.At < first || j.At > last) && !NoInstruction.Contains(j.At + 0xC00)).Select(j => $"{j.At + 0xC00:X} -> {j.To + 0xC00:X}").ToList();
                Assert.True(into.Count == 0, $"{p.Id} ({p.What}): {string.Join(", ", into)}");
            }
        }

        // every place that reads as a near or a short jump, whether an instruction begins there or not: the ones looked up in the
        // disassembly that are the middle of another instruction are in NoInstruction
        static IEnumerable<(int At, int To)> Jumps(byte[] code, int from, int to)
        {
            for (int o = from; o < to; o++)
            {
                byte c = code[o];
                if (c is 0xEB or 0xE3 or (>= 0x70 and <= 0x7F))
                    yield return (o, o + 2 + (sbyte)code[o + 1]);
                if (c is 0xE9 or 0xE8)
                    yield return (o, o + 5 + BitConverter.ToInt32(code, o + 1));
                if (c == 0x0F && code[o + 1] is >= 0x80 and <= 0x8F)
                    yield return (o, o + 6 + BitConverter.ToInt32(code, o + 2));
            }
        }
    }
}
