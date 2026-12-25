using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Guards asleep until an alarm (<see cref="AlarmGuards"/>, 0.9.39).</summary>
public class AlarmGuardsTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void The_game_s_sleepers_are_the_golems_of_exanima06_and_every_alarm_has_some()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        int sleepers = 0, records = 0;
        var names = new Dictionary<string, int>();
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            var creatures = LevelCreatures.Records(file);
            var cbase = creatures.Count > 0 && LevelCreatures.BaseChunk(file) is { } chunk ? CreatureBase.Parse(chunk) : null;
            foreach (var c in creatures.Where(c => c.FromLevelBase))
            {
                if (cbase?.Record(c.Template) is not { } r || !CharacterRecord.IsValid(r))
                    continue;
                records++;
                if (!AlarmGuards.IsDormant(r))
                    continue;
                sleepers++;
                Assert.Equal("exanima06.rfc", path.Entry);
                // the three things that make a guard: the bit, a golem, the role that stands (0.9.49)
                Assert.True(AlarmGuards.IsGolem(r) && AlarmGuards.Sleeps(r) && !GolemPower.Lacks(r));
                names[CharacterRecord.Name(r)] = names.GetValueOrDefault(CharacterRecord.Name(r)) + 1;
                // the bit off and on again: only it changes
                var off = AlarmGuards.WithDormant(r, false);
                Assert.False(AlarmGuards.IsDormant(off));
                Assert.Equal(1, r.Zip(off).Count(p => p.First != p.Second));
                Assert.Equal(r, AlarmGuards.WithDormant(off, true));
            }
            foreach (var o in LevelObjects.Read(file, globals).Where(o => o.Trigger?.Kind == TriggerKind.Alarm))
            {
                var near = AlarmGuards.Near(file, o.Position);
                output.WriteLine($"{path.Entry} «{o.Name}» b {o.Trigger!.B} в {o.Position}: спящих в 8 м {near.Count} " +
                                 $"({string.Join(", ", near.Select(n => $"{n.Name} {n.Distance:0}"))})");
                Assert.NotEmpty(near);
            }
        }
        output.WriteLine($"записей {records}, спящих {sleepers}: {string.Join(", ", names.Select(n => $"{n.Key} ×{n.Value}"))}");
        Assert.Equal(47, sleepers);
        Assert.Equal(46, names["Golem"]);
        Assert.Equal(1, names["GolemBoss"]);
    }

    [SkippableFact]
    public void An_ambush_puts_to_sleep_the_golems_near_an_alarm_that_are_awake()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        // exanima06: around every alarm the golems sleep already, so they are no candidates
        var six = RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "exanima06.rfc")));
        var sixCreatures = LevelCreatures.Records(six);
        var sixBase = CreatureBase.Parse(LevelCreatures.BaseChunk(six)!);
        foreach (var o in LevelObjects.Read(six, globals).Where(o => o.Trigger?.Kind == TriggerKind.Alarm))
        {
            var awake = AlarmGuards.Awake(sixCreatures, c => c.FromLevelBase ? sixBase.Record(c.Template) : null, o.Position);
            Assert.DoesNotContain(awake, a => AlarmGuards.IsDormant(sixBase.Record(a.Creature.Template)));
            Assert.All(awake, a => Assert.True(a.Distance < AlarmGuards.Radius));
        }

        // exanima01: an alarm on the creature nearest the story start. No alarm wakes a man, so there is no candidate until
        // one is a golem; made a guard, it is the alarm's sleeper and no longer a candidate
        var one = RfcReader.Parse(game.Read(StoryStart.Level));
        var creatures = LevelCreatures.Records(one);
        var cbase = CreatureBase.Parse(LevelCreatures.BaseChunk(one)!);
        var records = creatures.Where(c => c.FromLevelBase).ToDictionary(c => c, c => cbase.Record(c.Template));
        var first = records.Where(p => p.Value != null && CharacterRecord.IsValid(p.Value)).Select(p => p.Key)
                           .OrderBy(c => AlarmGuards.FloorDistance(c.Position, StoryStart.Player)).First();
        var centre = first.Position;
        var roles = CharacterRoles.Load(game);
        Assert.Empty(AlarmGuards.Awake(creatures, c => records.GetValueOrDefault(c), centre));
        var man = records[first]!;
        Assert.Throws<ArgumentException>(() => AlarmGuards.WithGuard(man, roles));
        records[first] = AlarmGuards.WithDormant(man, true);
        Assert.Empty(AlarmGuards.Near(creatures, c => records.GetValueOrDefault(c), centre));
        records[first] = Eck.Core.Characters.CharacterLook.WithRace(man, 17);
        var near = AlarmGuards.Awake(creatures, c => records.GetValueOrDefault(c), centre);
        Assert.Equal(first, Assert.Single(near).Creature);
        Assert.Equal(0, near[0].Distance);
        // the bit alone is not enough: the golem would walk about (seen in the game), the kit offers it again
        records[first] = AlarmGuards.WithDormant(records[first]!, true);
        Assert.False(AlarmGuards.Sleeps(records[first]));
        Assert.Single(AlarmGuards.Awake(creatures, c => records.GetValueOrDefault(c), centre));
        var guard = AlarmGuards.WithGuard(records[first]!, roles);
        records[first] = guard;
        output.WriteLine($"{CharacterRecord.Name(guard)}: {roles.Describe(CharacterRecord.Roles(man)!)} → {roles.Describe(CharacterRecord.Roles(guard)!)}");
        Assert.True(CharacterRecord.IsValid(guard) && AlarmGuards.Sleeps(guard));
        Assert.Contains(GolemPower.Crystal, CharacterRecord.Worn(guard));
        // a sleeping golem whose crystal is gone: no alarm wakes it (seen in the game), so it is no guard and is offered again
        records[first] = CharacterRecord.WithWorn(guard, CharacterRecord.Worn(guard).Where(w => w != GolemPower.Crystal).ToList());
        Assert.True(GolemPower.Lacks(records[first]));
        Assert.Empty(AlarmGuards.Near(creatures, c => records.GetValueOrDefault(c), centre));
        Assert.Single(AlarmGuards.Awake(creatures, c => records.GetValueOrDefault(c), centre));
        records[first] = guard;
        Assert.Equal(AlarmGuards.SentryRole, CharacterRecord.Roles(guard)![0].Id);
        Assert.Empty(AlarmGuards.Awake(creatures, c => records.GetValueOrDefault(c), centre));
        Assert.Equal(first, Assert.Single(AlarmGuards.Near(creatures, c => records.GetValueOrDefault(c), centre)).Creature);
        Assert.Equal(guard, AlarmGuards.WithGuard(guard, roles));
    }

    [SkippableFact]
    public void A_golem_wears_the_power_crystal_its_race_asks_for()
    {
        using var game = GameData.Open(RealGame.Require());
        // the race table says who needs which: bits 0x1000 and 0x2000 of the field at 0x18
        var table = game.Read(RaceTable.Path);
        int index = BitConverter.ToInt32(table, 4), data = 8 + index;
        for (int i = 0; i < index / 16 - 1; i++)
        {
            int id = BitConverter.ToInt32(table, 8 + 16 * i), at = data + BitConverter.ToInt32(table, 16 + 16 * i);
            uint bits = BitConverter.ToUInt32(table, at + 0x18);
            uint? need = (bits & GolemPower.NeedsLargeCrystal) != 0 ? GolemPower.LargeCrystal : (bits & GolemPower.NeedsCrystal) != 0 ? GolemPower.Crystal : null;
            Assert.Equal(need, GolemPower.CrystalOf(id));
        }
        int golems = 0, lifeless = 0;
        byte[]? man = null;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            if (LevelCreatures.BaseChunk(file) is not { } chunk)
                continue;
            var cbase = CreatureBase.Parse(chunk);
            foreach (var c in LevelCreatures.Records(file).Where(c => c.FromLevelBase))
            {
                if (cbase.Record(c.Template) is not { } r || CharacterLook.Read(r) is not { } look)
                    continue;
                if (GolemPower.CrystalOf(look.RaceId) != null)
                {
                    if (GolemPower.Lacks(r))
                    {
                        // the suit of exanima08 lies there until the player gives it one
                        lifeless++;
                        Assert.Equal((19, "GolemSC", 0xA00u), (look.RaceId, CharacterRecord.Name(r), c.State));
                        continue;
                    }
                    golems++;
                    Assert.Same(r, GolemPower.WithCrystal(r));
                }
                else if (look.RaceId == 1 && CharacterRecord.WornCount(r) > 1)
                    man ??= r;
            }
        }
        Assert.Equal((67, 1), (golems, lifeless));
        // a man made a golem, the boss, a man again: the crystal comes, changes and goes, his own things stay
        var worn = CharacterRecord.Worn(man!);
        var golem = GolemPower.WithRace(man!, 17);
        Assert.Equal([.. worn, GolemPower.Crystal], CharacterRecord.Worn(golem));
        var boss = GolemPower.WithRace(golem, 18);
        Assert.Equal([.. worn, GolemPower.LargeCrystal], CharacterRecord.Worn(boss));
        Assert.Equal(CharacterLook.WithRace(man!, 1), GolemPower.WithRace(boss, 1));
        Assert.True(GolemPower.Lacks(CharacterLook.WithRace(man!, 17)));
        Assert.False(GolemPower.Lacks(man));
    }
}
