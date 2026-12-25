using System.Buffers.Binary;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The AI part of creature records (research ai): traits, the record's tail, the NPC power block, roles' attitudes, exe numbers.</summary>
public sealed class AiTests(ITestOutputHelper output)
{
    private static IEnumerable<(string Level, uint Id, byte[] Record)> AllRecords(GameData game)
    {
        foreach (var path in LevelScene.FindLevels(game))
        {
            LevelDocument doc;
            try
            {
                doc = new LevelDocument(path, game.Read(path));
            }
            catch (InvalidDataException)
            {
                continue;
            }
            if (doc.CreatureBase is not { } b)
                continue;
            foreach (var e in b.Entries.Where(e => e.Size > 0))
                yield return (path.Entry, e.Id, b.Record(e.Id)!);
        }
    }

    [SkippableFact]
    public void Every_record_walks_to_its_end_and_the_five_power_blocks_read_and_write_back()
    {
        using var game = GameData.Open(RealGame.Require());
        int records = 0, old = 0;
        var blocks = new List<string>();
        var skill = new Dictionary<float, int>();
        foreach (var (level, id, r) in AllRecords(game))
        {
            records++;
            var t = CreatureAi.Traits(r);
            Assert.True(t != null, $"{level} {id}: черты ИИ не читаются");
            skill[t!.Value.Skill] = skill.GetValueOrDefault(t.Value.Skill) + 1;
            Assert.Equal(r, CreatureAi.WithTraits(r, t.Value.Courage, t.Value.Aggression, t.Value.Skill));
            var subs = CreatureAi.SubChunks(r);
            Assert.True(subs != null, $"{level} {id}: хвост записи не доходит до конца");
            if (CharacterRecord.Type(r) != CharacterRecord.Version7)
            {
                old++;
                Assert.NotNull(CreatureAi.WhyNoPowers(r));
                continue;
            }
            Assert.Null(CreatureAi.WhyNoPowers(r));
            var p = CreatureAi.Powers(r);
            if (p == null)
            {
                Assert.DoesNotContain(subs!, s => s.Type is CreatureAi.PowersTag or CreatureAi.PowersTagOld);
                continue;
            }
            blocks.Add($"{level} #{id} {CharacterRecord.Name(r)}: {string.Join(", ", p.Keys.Select(k => $"{k:X}"))}");
            Assert.All(p.Keys, k => Assert.True(CreatureAi.IsCastable(k), $"{level} {id}: {k:X} не из таблиц ИИ"));
            Assert.Equal(r, CreatureAi.WithPowers(r, p));
            Assert.Equal(r, CreatureAi.WithBar(r, p.Keys.ToList()));
        }
        output.WriteLine($"записей {records} (старых {old}), блоков сил {blocks.Count}");
        foreach (var b in blocks)
            output.WriteLine("  " + b);
        output.WriteLine("умение: " + string.Join(", ", skill.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Key}×{x.Value}")));
        Assert.True(records >= 500, $"записей {records}");
        Assert.Equal(5, blocks.Count);
        Assert.Contains(blocks, b => b.Contains("GdnShaperD") && b.EndsWith("10601, 602, 20603, 604"));
        Assert.Contains(blocks, b => b.Contains("UBM Thaumer E1") && b.EndsWith(": 401"));
    }

    [SkippableFact]
    public void A_power_bar_is_given_taken_and_the_rest_of_the_record_stays()
    {
        using var game = GameData.Open(RealGame.Require());
        var (level, id, r) = AllRecords(game).First(x => CharacterRecord.Type(x.Record) == CharacterRecord.Version7 && CreatureAi.Powers(x.Record) == null
                                                         && CharacterRecord.Roles(x.Record) is { Count: > 0 });
        var given = CreatureAi.WithBar(r, [0x201, 0x401]);
        Assert.True(CharacterRecord.IsValid(given));
        Assert.Equal(r.Length + 8 + 48 + 16, given.Length);
        var p = CreatureAi.Powers(given)!;
        Assert.Equal(new uint[] { 0x201, 0x401 }, p.Keys.ToArray());
        Assert.Equal(new[] { (0x201u, NpcPowers.KnownState), (0x401u, NpcPowers.KnownState) }, p.Entries.Select(e => (e.Key, e.State)).ToArray());
        Assert.Equal(0f, p.Capacity);
        Assert.Equal(CharacterRecord.Inventory(r), CharacterRecord.Inventory(given));
        Assert.Equal(CharacterRecord.Roles(r)!.Select(e => e.Id), CharacterRecord.Roles(given)!.Select(e => e.Id));
        Assert.Equal(r.AsSpan(8, r.Length - 8).ToArray(), given.AsSpan(8, r.Length - 8).ToArray());

        // Blast off, Vanish on: Shock keeps its slot, Vanish takes the free one
        var swapped = CreatureAi.WithBar(given, [0x401, 0x10601]);
        var q = CreatureAi.Powers(swapped)!;
        Assert.Equal(0x10601u, q.Bar[0]);
        Assert.Equal(0x401u, q.Bar[1]);
        Assert.Equal(new uint[] { 0x401, 0x10601 }, q.Entries.Select(e => e.Key).ToArray());

        // all off — the record is the game's again, byte for byte
        Assert.Equal(r, CreatureAi.WithBar(swapped, []));
        Assert.Throws<ArgumentException>(() => CreatureAi.WithBar(r, [0x103]));      // Calm: mind powers are never cast
        Assert.Throws<ArgumentException>(() => CreatureAi.WithBar(r, CreatureAi.CastableKeys.Append(0x202u).ToList()));   // 11 > 10 slots
        output.WriteLine($"{level} #{id} {CharacterRecord.Name(r)}: {r.Length} → {given.Length} байт");

        // traits: clamped, written where the game reads them
        var t = CreatureAi.WithTraits(r, courage: -150, aggression: 40, skill: 250);
        var read = CreatureAi.Traits(t)!.Value;
        Assert.Equal((-100, 40, 100f), (read.Courage, read.Aggression, read.Skill));
        int w = CreatureAi.TraitsAt(r);
        Assert.Equal(0, t[w + 21]);
        Assert.Equal(140, t[w + 22]);
    }

    [SkippableFact]
    public void Roles_give_the_attitudes_the_game_data_hold()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = CharacterRoles.Load(game);
        var player = roles.PlayerRoles;
        Assert.Contains(1u, player);
        List<RoleEntry> Given(params uint[] ids)
        {
            var list = new List<RoleEntry>();
            foreach (uint id in ids)
                list = roles.Add(list, id);
            return list;
        }
        var zombie = roles.Attitude(Given(8), player);              // Corpse → via Undead: Human −40 · 0.5
        Assert.Equal((2u, 1u, -20f), (zombie.By, zombie.Toward, zombie.Disposition));
        var skeleton = roles.Attitude(Given(9), player);            // Skeleton: Human −100 · 0.5
        Assert.Equal(-50f, skeleton.Disposition);
        var demon = roles.Attitude(Given(11), player);              // Demon: Human −100 · 1
        Assert.Equal(-100f, demon.Disposition);
        Assert.Equal(0u, roles.Attitude(Given(1), player).By);      // Human → Human: no relation
        var unaligned = roles.Attitude(Given(16), roles.Chain(17));  // arena: Unaligned vs Faction 1
        Assert.True(unaligned.Disposition < 0);
        foreach (var r in roles.All.Where(r => r.Relations.Count > 0).Take(12))
            output.WriteLine($"{r.Id} {r.Name} w{r.Weight}: {string.Join(", ", r.Relations.Select(x => $"{roles.Name(x.Target)} {x.Value} c{x.Restraint}"))}");
        Assert.Contains(roles.All, r => r.Relations.Any(x => x.Restraint == 100));

        // the formulas of the report: d = −100, p1 = p2 = 100 → 0.01 per tick, settles at 10
        Assert.Equal(0.01, AiRules.HostilityPerTick(-100, 100, 100), 9);
        Assert.Equal(10, AiRules.HostilityLimit(-100, 100, 100), 6);
        Assert.Equal(0, AiRules.HostilityPerTick(-100, 0, -100));
        Assert.Equal(10f, AiRules.EngageThreshold(1));
        var text = AiRules.Outlook(roles, Given(9), new AiTraits(0, 30, 0, 58, 58, 0));
        output.WriteLine(text);
        Assert.Contains("враждебно", text);
    }

    [SkippableFact]
    public void Memory_and_the_distances_of_running_after_an_enemy_patch_the_ai_code_only()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(install.ExePath);
        var s = new AiEngineSettings { MemoryFactor = 4, ChaseStillMetres = 14, ChaseMovingMetres = 3.5f };
        var patches = s.Patches();
        Assert.Equal(4, patches.Count);
        Assert.Null(ExePatching.Check(exe, patches));
        Assert.Equal(AiRules.ConcernDecay, BinaryPrimitives.ReadDoubleLittleEndian(exe.AsSpan(0x307fc8)));
        var copy = (byte[])exe.Clone();
        foreach (var p in patches)
            p.Patched.CopyTo(copy, p.Offset);
        // concern lasts four times longer: the same fall in four times the steps
        double slow = BinaryPrimitives.ReadDoubleLittleEndian(copy.AsSpan(0x307fc8));
        Assert.Equal(AiRules.ConcernDecay, Math.Pow(slow, 4), 12);
        Assert.Equal(4 * GameTime.HalfLife(AiRules.ConcernDecay), GameTime.HalfLife(slow), 3);
        // ADD RAX, imm32 (48 05 imm32) of FUN_1000b8440: IMUL by the random part right before it stays
        foreach (var (at, game, now) in new[] { (0xb7e9d, 200, 350), (0xb7ed2, 600, 1400), (0xb7f07, 600, 1400) })
        {
            Assert.Equal(new byte[] { 0x48, 0x05 }, exe[at..(at + 2)]);
            Assert.Equal(game, BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(at + 2)));
            Assert.Equal(now, BinaryPrimitives.ReadInt32LittleEndian(copy.AsSpan(at + 2)));
        }
        Assert.Equal(exe.Length, copy.Length);
        Assert.True(exe.Zip(copy).Count(p => p.First != p.Second) <= 8 + 3 * 4);

        // the window's words follow the numbers; the file keeps them
        var words = AiRules.Rules(s).ToDictionary(r => r.Title, r => r.Text);
        foreach (var (title, text) in words)
            output.WriteLine($"{title}: {text}");
        Assert.Contains("14–16 м", words["Погоня"]);
        Assert.Contains($"{3.5:0.#}–{4.5:0.#} м", words["Погоня"]);
        Assert.Contains("6–8 м", AiRules.Rules().First(r => r.Title == "Погоня").Text);
        using var tmp = new TempDir();
        var project = EckProject.Create(tmp.Path, "ai", install);
        AiEngineSettings.Save(project, s);
        var read = AiEngineSettings.Load(project);
        Assert.Equal((4f, 14f, 3.5f), (read.MemoryFactor!.Value, read.ChaseStillMetres!.Value, read.ChaseMovingMetres!.Value));
        output.WriteLine(AiEngineSettings.Describe(read));
    }

    /// <summary>The world's clock: 83 steps a second, one step ROUND(1000 / 83) = 12 ms — the exe's own numbers.</summary>
    [SkippableFact]
    public void The_worlds_clock_is_83_steps_of_12_ms()
    {
        var exe = File.ReadAllBytes(RealGame.Require().ExePath);
        Assert.Equal(GameTime.StepsPerSecond, BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(0x2acd40)));         // DAT_1002ae740
        double second = BinaryPrimitives.ReadDoubleLittleEndian(exe.AsSpan(0x300108));                               // DAT_100302708
        Assert.Equal(1000.0, second);
        Assert.Equal(GameTime.StepMilliseconds, (int)Math.Round(second / GameTime.StepsPerSecond));

        Assert.Equal(8.3, GameTime.HalfLife(AiRules.HostilityDecay), 1);
        Assert.Equal(27.7, GameTime.HalfLife(AiRules.ConcernDecay), 1);
        Assert.Equal(12.7, AiRules.LookAroundSeconds, 1);
        Assert.Equal(1.44, GameTime.Seconds(0x78), 2);                      // a door's wait before it opens on a signal
        // d = −100, p1 = p2 = 100 settles at 10: over the threshold 2 in ln(1 − 0.2) / ln(0.999) = 223 steps
        Assert.Equal(2.7, AiRules.SecondsToAttack(10, 2)!.Value, 1);
        Assert.Null(AiRules.SecondsToAttack(2, 2));
        Assert.Equal(1.5, AiRules.RestCourage(100));
        Assert.Equal(0, AiRules.RestCourage(-100));
        Assert.Equal(GameTime.SecondsToFall(10, 0.5, 0.999), AiRules.SecondsKept(10, 100), 6);
        Assert.Equal(0, AiRules.SecondsKept(1, 0));                          // below 2 − 0.5: nothing to remember it by
    }

    /// <summary>A lever's timer is in tenths of a second; what it does by itself is said in seconds.</summary>
    [Fact]
    public void A_levers_timer_reads_in_seconds()
    {
        var op = new byte[60];
        op[0] = 3;
        Assert.Equal("", OperativeFields.Return(op));
        var timed = OperativeFields.WithTimer(op, 50);
        Assert.Equal("через 5 с ручка сама вернётся и пошлёт «выкл»", OperativeFields.Return(timed));
        Assert.Equal($"через {2.5:0.#} с ручка сама вернётся", OperativeFields.Return(OperativeFields.WithFlags(OperativeFields.WithTimer(op, 25), 8)));
        Assert.Equal("", OperativeFields.Return(OperativeFields.WithFlags(timed, 2)));   // a spring: back at once, whatever the timer
        timed[0] = 5;
        Assert.Equal("", OperativeFields.Return(timed));                      // a button has no timer
    }

    [SkippableFact]
    public void The_ai_numbers_patch_the_game_exe_bytes_they_expect()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(install.ExePath);
        var s = new AiEngineSettings { DetectionMetres = 20, KeepMetres = 3, HostilityFactor = 10, RestraintSquare = 0 };
        var patches = s.Patches();
        Assert.Equal(8, patches.Count);
        Assert.Null(ExePatching.Check(exe, patches));
        var copy = (byte[])exe.Clone();
        foreach (var p in patches)
            p.Patched.CopyTo(copy, p.Offset);
        Assert.Equal(2000f, BinaryPrimitives.ReadSingleLittleEndian(copy.AsSpan(0x2b2004)));
        Assert.Equal(1200f, BinaryPrimitives.ReadSingleLittleEndian(copy.AsSpan(0x2b2000)));    // powers keep theirs
        // each moved load now reads VA 0x1002b3a04: next instruction VA + disp
        foreach (var (offset, va, length) in new[] { (0xaa567L, 0x1000ab167L, 9), (0xaa70cL, 0x1000ab30cL, 8), (0xb1bcbL, 0x1000b27cbL, 9), (0xb1c6eL, 0x1000b286eL, 8) })
            Assert.Equal(0x1002b3a04L, va + length + BinaryPrimitives.ReadInt32LittleEndian(copy.AsSpan((int)offset + length - 4)));
        Assert.Equal(300f, BinaryPrimitives.ReadSingleLittleEndian(copy.AsSpan(0x307b80)));
        Assert.Equal(5e-4, BinaryPrimitives.ReadDoubleLittleEndian(copy.AsSpan(0x307fb8)), 12);
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(copy.AsSpan(0x308000)));
        Assert.Null(ExePatching.Check(copy, patches));     // a copy already patched is accepted again

        // the game's numbers — nothing to patch; out of range — refused
        Assert.Empty(new AiEngineSettings { DetectionMetres = 12, KeepMetres = 6, HostilityFactor = 1, RestraintSquare = 7, MemoryFactor = 1, ChaseStillMetres = 6, ChaseMovingMetres = 2 }.Patches());
        Assert.Throws<ArgumentOutOfRangeException>(() => new AiEngineSettings { MemoryFactor = 0 }.Patches());
        Assert.Throws<ArgumentOutOfRangeException>(() => new AiEngineSettings { DetectionMetres = 500 }.Patches());

        // stored in the project, the file goes away when everything is the game's again
        using var tmp = new TempDir();
        var project = EckProject.Create(tmp.Path, "ai", install);
        AiEngineSettings.Save(project, s);
        Assert.Equal(8, AiEngineSettings.Build(project).Count);
        AiEngineSettings.Save(project, new AiEngineSettings());
        Assert.False(File.Exists(project.ScenePath(AiEngineSettings.File)));
    }
}
