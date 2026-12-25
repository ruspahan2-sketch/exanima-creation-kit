using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Playtest;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Events of levels of a project's own (<see cref="RuleEdits"/>, 0.9.53): files, faults, what the module of the game reads, the level, mods.</summary>
public sealed class LevelRuleTests(ITestOutputHelper output)
{
    private static readonly AssetPath Second = new("Resource.rpk", "exanima02.rfc");

    /// <summary>(Till 0.9.78 the balance of a frail one was an error in the check of the project, and no mod could be built of it: the kit's own «Телосложение → Хилый» had made it.)</summary>
    [Fact]
    public void Every_build_the_kit_gives_a_creature_is_within_the_limits_of_a_creature_of_its_own()
    {
        var limits = RuleEvents.Find(RuleEvents.Being)!.Params.ToDictionary(p => p.Key);
        foreach (var body in Core.Characters.BodyTypes.All)
            foreach (var (key, value) in new[] { ("health", body.Powers.Health), ("speed", body.Powers.Speed), ("tempo", body.Powers.Tempo), ("strength", body.Powers.Strength), ("balance", body.Powers.Balance) })
                Assert.InRange(value, limits[key].Min, limits[key].Max);
    }

    private static LevelRule Ready(string key) => RuleTemplates.All.First(t => t.Key == key).Make();

    /// <summary>What a template leaves to the author is chosen: somebody, a door, a place, a thing.</summary>
    private static LevelRule Filled(LevelRule r)
    {
        void Fill(IEnumerable<AbilityParam> all, Func<string, string> get, Action<string, string> set)
        {
            foreach (var p in all.Where(p => get(p.Key).Length == 0))
                switch (p.Field)
                {
                    case AbilityField.Creature: set(p.Key, "80000011 Zombie01"); break;
                    case AbilityField.Thing or AbilityField.Driven or AbilityField.Lever or AbilityField.Object: set(p.Key, "80000064 Gate"); break;
                    case AbilityField.Item: set(p.Key, "1DA Key"); break;
                    case AbilityField.Place: set(p.Key, "1200;0;-350.5 Дверь"); break;
                }
        }
        Fill(r.Kind.Params, r.Text, r.SetText);
        foreach (var n in r.Nodes)
            Fill(AbilityBlocks.Find(n.Kind)!.Params.Where(p => AbilityBlocks.Asked(n, p)), n.Text, n.SetText);
        return r;
    }

    private static string Json(LevelRuleSet s) => JsonSerializer.Serialize(s, EckJson.Options);

    private static string? Fatal(LevelRule r, LevelRuleSet? set = null) => RuleEdits.Problems(r, set).FirstOrDefault(p => p.Fatal)?.Text;

    [Fact]
    public void Every_ready_event_needs_only_the_choices_it_names_and_reads_back_as_written()
    {
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "События", null);
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = RuleTemplates.All.Where(x => x.Key != "empty").Select(x => Filled(x.Make())).ToList() };
        Assert.All(set.Rules, r => Assert.True(Fatal(r, set) == null, $"{r.Name}: {Fatal(r, set)}"));
        Assert.Contains("добавьте первый блок", Fatal(Ready("empty")));
        Assert.Equal(set.Rules.Count, set.Rules.Select(r => r.Id).Distinct().Count());
        RuleEdits.Save(project, set, "проверка");
        var problems = new List<string>();
        Assert.Equal(Json(set), Json(Assert.Single(RuleEdits.LoadAll(project, problems))));
        Assert.Equal(Json(set), Json(RuleEdits.Load(project, Second.ToString(), problems)));
        Assert.Empty(problems);
        // each says what it waits for and what it does
        Assert.All(set.Rules, r => Assert.DoesNotContain("…", r.Beginning));
        output.WriteLine(string.Join("\n", set.Rules.Select(r => $"{r.Name}: {r.Beginning}, {RuleEvents.Say(r.Once, r.Rest)}")));

        // a file that does not read is named, one a newer kit has written too; a level without events has no file, the old one is kept aside
        var path = RuleEdits.PathOf(project, Second.ToString());
        File.WriteAllText(path, "{");
        Assert.Empty(RuleEdits.LoadAll(project, problems));
        File.WriteAllText(path, "{\"format\": 99, \"level\": \"x\", \"rules\": []}");
        Assert.Empty(RuleEdits.LoadAll(project, problems));
        Assert.Contains("новее", problems[1]);
        set.Rules.Clear();
        RuleEdits.Save(project, set);
        Assert.False(File.Exists(path));
        Assert.Equal(1, Directory.GetFiles(project.BackupDirectory, "rules-*").Select(Path.GetFileName).Count(n => n!.StartsWith("rules-Resource.rpk-exanima02.rfc")));
    }

    [Fact]
    public void The_module_reads_what_the_kit_writes()
    {
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = RuleTemplates.All.Where(x => x.Key != "empty").Select(x => Filled(x.Make())).ToList() };
        foreach (var e in RuleEvents.All)
        {
            var r = Filled(new LevelRule { Id = LevelRule.NewId(), Name = e.Title, Event = e.Key });
            if (!r.IsBeing)
                r.Add("text", 0, 0);
            Assert.Null(Fatal(r));
            set.Rules.Add(r);
        }
        var lines = RuleEdits.Lines(set.Rules, 3).TrimEnd('\n').Split('\n');
        output.WriteLine(string.Join("\n", lines));
        var being = new Regex(@"^being locale 3 id [0-9a-f]+ health [\d.]+ speed [\d.]+ tempo [\d.]+ strength [\d.]+ balance [\d.]+ reach [\d.]+$");
        var form = new Regex(@"^event (\d+) locale 3 once [012] key ([0-9a-f]+) rest \d+ id [0-9a-f]+ a -?[\d.]+ at -?[\d.]+ -?[\d.]+ -?[\d.]+$");
        int at = 0;
        foreach (var r in set.Rules)
        {
            if (r.IsBeing)
            {
                Assert.Matches(being, lines[at++]);
                continue;
            }
            var m = form.Match(lines[at++]);
            Assert.True(m.Success, lines[at - 1]);
            Assert.Equal((r.Kind.Code.ToString(), r.Id.ToString("x")), (m.Groups[1].Value, m.Groups[2].Value));
            Assert.All(Enumerable.Range(at, r.Nodes.Count), i => Assert.StartsWith("step ", lines[i]));
            at += r.Nodes.Count;
        }
        Assert.Equal(lines.Length, at);

        // the source of the module has the same numbers for the events, and reads as many fields of the line
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_abilities.c")))
            root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", "eck_abilities.c")) + File.ReadAllText(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_ability.h"));
        var codes = Regex.Match(source, @"enum \{ EV_START = 1, ([^}]*)\}").Groups[1].Value.Split(',').Select(s => s.Trim()).Prepend("EV_START").ToList();
        Assert.Equal(["START", "DIED", "ALL_DEAD", "HURT", "TOOK", "NEAR", "SWITCHED", "USED", "CALLED", "MOVED", "FIGHT", "CAME", "STRUCK", "REACHED"], codes.Select(c => c["EV_".Length..]));
        Assert.Equal(["start", "died", "alldead", "hurt", "took", "near", "switched", "used", "called", "moved", "fight", "came", "struck", "reached"], RuleEvents.All.Where(e => e.Code > 0).OrderBy(e => e.Code).Select(e => e.Key));
        Assert.Equal(Enumerable.Range(0, codes.Count + 1), RuleEvents.All.Select(e => e.Code).Order());
        Assert.Contains("\"locale %d id %x health %f speed %f tempo %f strength %f balance %f reach %f\"", source);
        Assert.Contains("\"%d locale %d once %d key %x rest %d id %x a %f at %f %f %f\"", source);
        Assert.Contains($"#define MAX_RULES {RuleEdits.MaxRules}", source);
        // every block becomes a step the module knows, each its own; questions are below 20, as the module takes them
        var ops = new Dictionary<int, string>();
        int code = -1;
        foreach (Match m in Regex.Matches(Regex.Match(source, @"enum\r?\n\{\r?\n\s*OP_END,.*?\};", RegexOptions.Singleline).Value, @"\b(OP_[A-Z]+)(?:\s*=\s*(\d+))?\s*[,}\r\n]"))
            ops[code = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : code + 1] = m.Groups[1].Value;
        var steps = AbilityBlocks.All.ToDictionary(b => b.Key, b => b.Make(new AbilityNode { Kind = b.Key }).Op);
        Assert.Equal(steps.Count, steps.Values.Distinct().Count());
        Assert.All(steps, s => Assert.True(ops.ContainsKey(s.Value), $"{s.Key}: шага {s.Value} модуль не знает"));
        Assert.Equal(ops.Count - 1, steps.Count);
        Assert.All(AbilityBlocks.All, b => Assert.Equal(b.Group == AbilityGroup.Ask, steps[b.Key] < 20));

        // a number of 32 bits goes as two halves: a fraction does not hold all of it
        var gate = Filled(Ready("gate"));
        Assert.Contains("step 34 who 0 next 1 other -1 a 100 b 32768 c 1 ", RuleEdits.Lines([gate], 2));
        Assert.Contains("once 2 key", RuleEdits.Lines([gate], 2));
        gate.Once = RuleOnce.Never;
        gate.Rest = 1.5f;
        Assert.Contains("once 0 key", RuleEdits.Lines([gate], 2));
        Assert.Contains("rest 1500 id 80000011", RuleEdits.Lines([gate], 2));
    }

    /// <summary>The block that sends a creature somewhere (0.9.54): what the module gets of its four «куда», and what a round of it may be.</summary>
    [Fact]
    public void A_creature_goes_where_an_event_sends_it()
    {
        var node = new AbilityNode { Kind = "go" };
        string Step() => RuleEdits.Lines([new LevelRule { Id = 5, Name = "x", Start = 1, Nodes = [node] }], 2).Split('\n')[1];
        node.Id = 1;
        node.SetText("where", "1200;-20;-350.5 Дверь");
        node.SetText("what", "80000064 Gate");
        (node["gait"], node["after"]) = (2, 1);
        Assert.Equal("step 54 who 1 next -1 other -1 a 2 b 1 c 1200 d -20 e -350.5 f 0", Step());
        Assert.Equal("у «Дверь», бегом, остаётся там", AbilityBlocks.Say(node));
        node["way"] = 1;
        Assert.Contains(" a 2 b 5 ", Step());
        Assert.Equal("у «Дверь», бегом, никого не замечает, остаётся там", AbilityBlocks.Say(node));
        node["way"] = 0;
        node["to"] = 2;
        (node["then"], node["gait"]) = (1, 0);
        Assert.Equal("step 54 who 1 next -1 other -1 a 0 b 3 c 100 d 32768 e 0 f 2", Step());
        Assert.Equal("«Gate», шагом, дальше — сразу, остаётся там", AbilityBlocks.Say(node));
        (node["to"], node["then"], node["after"]) = (1, 0, 0);
        Assert.Equal("step 54 who 1 next -1 other -1 a 0 b 0 c 0 d 0 e 0 f 1", Step());
        node["to"] = 3;
        Assert.EndsWith(" f 3", Step());
        Assert.Equal("на своё место, шагом", AbilityBlocks.Say(node));

        // a round of two walks takes time by itself; «не дошла» leads back at once: a pause is asked for
        var round = Filled(Ready("patrol"));
        Assert.Null(Fatal(round));
        round.Nodes.RemoveAll(n => n.Kind == "wait");
        var (pick, there, back) = (round.Nodes[0], round.Nodes[1], round.Nodes[2]);
        (there.Next, there.Other, back.Next, back.Other) = (back.Id, 0, there.Id, 0);
        Assert.Null(Fatal(round));
        there.Other = pick.Id;
        Assert.Contains("по кругу", Fatal(round));
        there.Other = 0;
        there["then"] = back["then"] = 1;
        Assert.Contains("по кругу", Fatal(round));

        // the wounded: the player, one creature, any — the target of the blocks is he, when it is a creature
        var hurt = Filled(Ready("flee"));
        Assert.Contains("event 4 locale 2 once 2 key", RuleEdits.Lines([hurt], 2));
        Assert.Contains(" id 80000011 a 40 ", RuleEdits.Lines([hurt], 2));
        Assert.Equal((true, "У «Zombie01» меньше 40 % здоровья"), (RuleEvents.HasTarget(hurt), hurt.Beginning));
        hurt["whom"] = 2;
        Assert.Contains(" id ffffffff a 40 ", RuleEdits.Lines([hurt], 2));
        hurt["whom"] = 0;
        Assert.Contains(" id 0 a 40 ", RuleEdits.Lines([hurt], 2));
        Assert.Equal((false, "У игрока меньше 40 % здоровья"), (RuleEvents.HasTarget(hurt), hurt.Beginning));

        // without somebody to send it is said
        var alone = new LevelRule { Id = 6, Name = "Никто", Event = "start" };
        alone.Add("go", 0, 0).SetText("where", "0;0;0 точка");
        Assert.Contains(RuleEdits.Problems(alone), p => !p.Fatal && p.Text.Contains("нужна цель"));
    }

    /// <summary>A creature with numbers of its own (0.9.54): one record a creature, no blocks, its words.</summary>
    [Fact]
    public void A_creature_may_be_stronger_than_its_race()
    {
        var boss = Filled(Ready("boss"));
        Assert.Null(Fatal(boss));
        Assert.Equal("«Zombie01»: здоровье ×3, быстрота ударов ×1,1, сила ×1,3, равновесие +1", boss.Beginning);
        Assert.Equal("being locale 2 id 80000011 health 3 speed 1 tempo 1.1 strength 1.3 balance 1 reach 1", RuleEdits.Lines([boss], 2).TrimEnd('\n'));
        Assert.Contains(0x80000011, RuleEdits.Refs([boss]).Creatures);
        // an older installer would leave it out: the mod says it needs a newer one
        Assert.Equal((true, true, false), (RuleEdits.IsNewer(boss), RuleEdits.IsNewer(Ready("patrol")), RuleEdits.IsNewer(Ready("gate"))));
        Assert.Equal("Свои события уровней: exanima02 — 1, особых существ 1", RuleEdits.Title([new LevelRuleSet { Level = Second.ToString(), Rules = [boss, Ready("gate")] }]));
        boss["health"] = 50;
        Assert.Contains("здоровье", Fatal(boss));
        boss["health"] = 2;
        var twin = boss.Clone();
        twin.Id = LevelRule.NewId();
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = [boss, twin] };
        Assert.Contains("уже особое", Fatal(twin, set));
        twin.Off = true;
        Assert.Null(Fatal(boss, set));
        boss.Add("text", 0, 0);
        Assert.Contains(RuleEdits.Problems(boss, set), p => !p.Fatal && p.Text.Contains("не выполняются"));
    }

    [SkippableFact]
    public void What_a_choice_has_left_behind_is_not_looked_for_in_the_level()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = RfcReader.Parse(game.Read(Second));
        var r = new LevelRule { Id = 6, Name = "Никто", Event = "start" };
        var go = r.Add("go", 0, 0);
        go.SetText("where", "0;0;0 точка");
        go.SetText("what", "800000FF Давно убранное");
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = [r] };
        Assert.Empty(RuleEdits.Missing(set, level));
        go["to"] = 2;
        Assert.Contains("Давно убранное", Assert.Single(RuleEdits.Missing(set, level)));
    }

    [SkippableFact]
    public void The_numbers_of_a_creature_nobody_has_saved_are_no_mistake_and_belong_to_nobody()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = RfcReader.Parse(game.Read(Second));
        var creatures = LevelCreatures.Records(level).Select(RuleEdits.NumberOf).ToHashSet();
        LevelRule Of(uint number, string name)
        {
            var r = new LevelRule { Id = LevelRule.NewId(), Name = "Особое: " + name, Event = RuleEvents.Being };
            r["balance"] = -0.3f;
            r["health"] = 0.7f;
            r.SetText("who", new LevelRef(number, name).ToString());
            return r;
        }
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = [Of(creatures.First(n => n != 0), "Стоит здесь"), Of(0x800000FF, "Не сохранён")] };
        Assert.Empty(RuleEdits.Missing(set, level));
        Assert.Contains("Не сохранён", Assert.Single(RuleEdits.Idle(set, creatures)).Name);
        // (and what is less than usual is said so)
        Assert.Contains("равновесие −0,3", RuleEvents.Different(set.Rules[0]));
        Assert.Contains("здоровье ×0,7", RuleEvents.Different(set.Rules[0]));
    }

    [Fact]
    public void What_is_wrong_is_said_in_words()
    {
        var set = new LevelRuleSet { Level = "Resource.rpk/exanima02.rfc" };
        var gate = Ready("gate");
        Assert.Equal("Событие: не выбрано, какое существо.", Fatal(gate));
        gate.SetText("who", "80000011 Zombie01");
        Assert.Equal("«Открыть, зажечь»: не выбрано, что.", Fatal(gate));
        gate["whose"] = 1;
        gate.Nodes[0].SetText("what", "80000064 Gate");
        Assert.Null(Fatal(gate));
        var ambush = Ready("ambush");
        Assert.Equal("Событие: не выбрано место.", Fatal(ambush));
        Assert.Contains("не известно", Fatal(new LevelRule { Id = 1, Name = "x", Event = "rain" }));

        // one event calls another: not itself, not one that is gone; its new name goes with it
        var shared = new LevelRule { Id = 7, Name = "Общее", Event = "called" };
        shared.Add("text", 0, 0);
        var call = new LevelRule { Id = 8, Name = "Зовёт" };
        call.Add("call", 0, 0).SetText("which", "8 Зовёт");
        set.Rules.AddRange([shared, call]);
        Assert.Contains("само это событие", Fatal(call, set));
        call.Nodes[0].SetText("which", "7 Общее");
        Assert.Null(Fatal(call, set));
        Assert.DoesNotContain(RuleEdits.Problems(shared, set), p => p.Text.Contains("не вызывает"));
        RuleEdits.Renamed(set.Rules, 7, "Иное");
        Assert.Equal(("7 Иное", "«Иное»"), (call.Nodes[0].Text("which"), AbilityBlocks.Say(call.Nodes[0])));
        set.Rules.Remove(shared);
        Assert.Contains("больше нет", Fatal(call, set));
        set.Rules.Insert(0, shared);
        call.Nodes[0].SetText("which", "");
        Assert.Contains(RuleEdits.Problems(shared, set), p => !p.Fatal && p.Text.Contains("не вызывает"));

        // blocks of a level are not for abilities: an ability does not know the level it is used in
        var a = AbilityTemplates.All[0].Make();
        a.Add("move", 0, 0);
        Assert.Contains(AbilityEdits.Problems(a), p => p.Fatal && p.Text.Contains("блок событий уровня"));
        // a thing on the floor is for both: it needs its number, not a place
        a = AbilityTemplates.All[0].Make();
        var thing = a.Add("item", 0, 0);
        Assert.Contains(AbilityEdits.Problems(a), p => p.Fatal && p.Text == "«Появляется вещь»: не выбрано, что.");
        thing.SetText("what", "3B Heater Shield");
        Assert.DoesNotContain(AbilityEdits.Problems(a), p => p.Fatal);
        Assert.Equal("«Heater Shield», впереди, в 1,5 м", AbilityBlocks.Say(thing));
        Assert.Equal(new AbilityStep(52, 0, 0x3B, 0, F: 150), AbilityBlocks.Find("item")!.Make(thing));
        thing["at"] = 1;
        Assert.Equal((new AbilityStep(52, 0, 0x3B, 0, F: -1), "«Heater Shield», у цели"), (AbilityBlocks.Find("item")!.Make(thing), AbilityBlocks.Say(thing)));
        thing["at"] = 2;
        thing.SetText("where", "1200;0;-350 Дверь");
        Assert.Equal(new AbilityStep(52, 0, 0x3B, 0, 1200, 0, -350), AbilityBlocks.Find("item")!.Make(thing));
        Assert.Contains(AbilityEdits.Problems(a), p => p.Fatal && p.Text.Contains("«в месте уровня» — для событий уровня"));
        // a target nobody has chosen is only a remark, the event of a death has one
        var words = Ready("words");
        words.Add("hurt", 0, 0).OnTarget = true;
        Assert.Contains(RuleEdits.Problems(words), p => !p.Fatal && p.Text.Contains("«Существо уровня»"));
        Assert.DoesNotContain(RuleEdits.Problems(Filled(Ready("gate"))), p => p.Text.Contains("цели нет"));

        // those switched off and those with faults stay in the project
        var problems = new List<string>();
        shared.Off = true;
        Assert.Empty(RuleEdits.Ready(set, problems));
        Assert.StartsWith("«Зовёт» (exanima02) в игру не идёт. «Другое событие»: не выбрано, какое событие.", Assert.Single(problems));
    }

    [SkippableFact]
    public void The_copy_of_the_game_gets_the_events_where_their_levels_stand()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "События", install);
        var doc = new LevelDocument(Second, game.Read(Second));
        // somebody, and two copies of him the author has made since: they share his number until the level goes into the game
        var who = doc.Creatures.First(c => doc.CharacterOf(c) is { } r && doc.Creatures.Count(x => x.FromLevelBase && x.Template == c.Template) == 1);
        uint number = RuleEdits.NumberOf(who);
        var copies = new[] { 100f, 200f }.Select(x => (RfcCreature)doc.Duplicate(who, who.Matrix * System.Numerics.Matrix4x4.CreateTranslation(x, 0, 0))).ToList();
        var ambush = Filled(Ready("ambush"));
        ambush.Nodes[1].SetText("who", $"@{number:X} Такой же");
        var gate = Ready("gate");
        gate.SetText("who", new LevelRef(number, "Он").ToString());
        gate.Nodes[0].SetText("what", new LevelRef(doc.Instances[0].Ref, "Вещь").ToString());
        var set = new LevelRuleSet { Level = Second.ToString(), Rules = [ambush, gate] };
        RuleEdits.Save(project, set);
        Assert.Empty(RuleEdits.Missing(set, doc.File));

        // the level as the game has it: its own number, no copies, the list of actors with one more
        var levels = new List<BuiltLevel>();
        var problems = new List<string>();
        var lines = RuleEdits.AddTo(game, project, levels, problems);
        Assert.Empty(problems);
        Assert.Contains($"event 6 locale 3 once 2 key {ambush.Id:x} ", lines);
        Assert.Contains($"text ek03{number:x8}\n", lines);
        var actors = Assert.Single(levels);
        Assert.Equal(RuleEdits.Actors, actors.Target);
        using (var list = RpkArchive.FromMemory(actors.Data, "actors.rpk"))
        using (var was = RpkArchive.FromMemory(game.Read(RuleEdits.Actors), "actors.rpk"))
        {
            Assert.Equal(was.Entries.Count + 1, list.Entries.Count);
            Assert.True(list.Read(list.Entries.Single(e => e.Name == $"ek03{number:x8}")).AsSpan().SequenceEqual(doc.CharacterOf(who)));
            Assert.All(was.Entries, e => Assert.True(was.Read(e).AsSpan().SequenceEqual(list.Read(list.Entries.Single(x => x.Name == e.Name))), e.Name));
        }

        // F5 puts the open level in place of the first one: the game knows it by the number of that; the copies get numbers of their own
        levels.Clear();
        levels.AddRange(StartPoint.InPlaceOfFirst(game, Second, doc.Write(), "открытый уровень"));
        lines = RuleEdits.AddTo(game, project, levels, problems);
        Assert.Empty(problems);
        Assert.Equal(2, Regex.Matches(lines, "^event \\d+ locale 2 ", RegexOptions.Multiline).Count);
        var put = new LevelDocument(StoryStart.Level, levels.Single(l => l.IsLevel).Data);
        var mine = put.Creatures[doc.Creatures.ToList().IndexOf(who)];
        Assert.Equal(number, RuleEdits.NumberOf(mine));
        Assert.Equal(1, put.Creatures.Count(c => RuleEdits.NumberOf(c) == number));
        Assert.All(copies, c => Assert.True(put.CharacterOf(put.Creatures[doc.Creatures.ToList().IndexOf(c)])!.AsSpan().SequenceEqual(doc.CharacterOf(who))));
        // another level there, or the start room: the events of the first level are not for it
        RuleEdits.Save(project, new LevelRuleSet { Level = StoryStart.Level.ToString(), Rules = [Ready("words")] });
        Assert.DoesNotContain("event 1 ", RuleEdits.AddTo(game, project, levels, problems));
        Assert.Empty(problems);

        // somebody taken out of the level: the check says who is missing
        doc.Remove(who);
        foreach (var c in copies)
            doc.Remove(c);
        project.SaveLevel(Second, doc.Write(), 1);
        Assert.Equal(["«Засада»: в уровне нет «Такой же» — выберите заново", "«Путь открыт»: в уровне нет «Он» — выберите заново"], RuleEdits.Missing(set, doc.File));
        var issues = ProjectCheck.Run(game, project).Issues;
        Assert.Contains(issues, i => i.Severity == CheckSeverity.Error && i.Where == "События: exanima02" && i.Text.Contains("нет «Он»"));
        Assert.Contains(issues, i => i.Severity == CheckSeverity.Info && i.Where == "События: exanima01" && i.Text.StartsWith("1: «Начало» — Игрок в уровне 2 с, один раз за игру"));
    }

    [SkippableFact]
    public void The_events_follow_a_creature_that_gets_another_number()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = new LevelDocument(Second, game.Read(Second));
        // every creature of the game's levels has a record of its own, and so has a copy the kit makes (0.9.57)
        Assert.Equal(doc.Creatures.Count(c => c.FromLevelBase), doc.Creatures.Where(c => c.FromLevelBase).Select(c => c.Template).Distinct().Count());
        var first = doc.Creatures.First(c => doc.CharacterOf(c) != null);
        var many = new[] { first, (RfcCreature)doc.Duplicate(first, first.Matrix) };
        uint shared = many[0].Template, own = many[1].Template;
        Assert.NotEqual(shared, own);
        Assert.True(doc.CharacterOf(many[1])!.AsSpan().SequenceEqual(doc.CharacterOf(many[0])));
        Assert.Equal(own, doc.OwnTemplate(many[1]));
        Assert.Equal(1, doc.Edits);
        doc.Undo();
        Assert.Equal((shared, false), (many[0].Template, doc.Creatures.Contains(many[1])));

        var gate = Ready("gate");
        gate.SetText("who", $"{0x80000000 | shared:X} Он");
        gate.Nodes[0].SetText("what", $"{0x80000000 | shared:X} Дверь с тем же номером");
        gate.Add("spawn", 0, 0).SetText("who", $"@{0x80000000 | shared:X} Он");
        gate.Add("has", 0, 0).SetText("what", "1DA Ключ");
        Assert.False(RuleEdits.Follow([gate], new Dictionary<uint, uint>(), new Dictionary<uint, uint> { [0x1DA] = 5 }));
        Assert.True(RuleEdits.Follow([gate], new Dictionary<uint, uint> { [0x80000000 | shared] = 0x80000000 | own }, new Dictionary<uint, uint>()));
        Assert.Equal(($"{0x80000000 | own:X} Он", $"@{0x80000000 | own:X} Он", $"{0x80000000 | shared:X} Дверь с тем же номером"),
            (gate.Text("who"), gate.Nodes[2].Text("who"), gate.Nodes[0].Text("what")));
        Assert.Equal([0x80000000 | own], RuleEdits.Refs([gate]).Creatures);
        Assert.Equal([0x80000000 | shared], RuleEdits.Refs([gate]).Objects);
    }

    [SkippableFact]
    public void A_mod_carries_events_by_blocks_and_the_player_gets_them_of_his_own_files()
    {
        var install = RealGame.Require();
        using var game = GameData.Open(install);
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("Project"), "События", install);
        var doc = new LevelDocument(Second, game.Read(Second));
        var who = doc.Creatures.First(c => doc.CharacterOf(c) != null);
        doc.OwnTemplate(who);
        doc.Duplicate(who, who.Matrix);
        project.SaveLevel(Second, doc.Write(), 1);
        var ambush = Filled(Ready("ambush"));
        ambush.Nodes[1].SetText("who", $"@{RuleEdits.NumberOf(who):X} Такой же");
        var broken = Ready("lever");
        RuleEdits.Save(project, new LevelRuleSet { Level = Second.ToString(), Rules = [ambush, broken] });
        var dash = AbilityTemplates.All.First(x => x.Key == "dash").Make();
        AbilityEdits.Save(project, dash);
        var used = new LevelRule { Id = LevelRule.NewId(), Name = "Рывок сделан", Event = "used", Values = { ["power"] = dash.Identity } };
        used.Add("text", 0, 0).SetText("text", "Ух!");
        RuleEdits.Save(project, new LevelRuleSet { Level = StartRoomLevel.ProjectSource.ToString(), Rules = [used] });

        StartLevels.Choose(project, StartLevels.Room);
        project.ModMoves = false;
        var content = ModBuilder.Collect(game, project, startRoom: true);
        Assert.Contains("Рычаг", Assert.Single(content.Notes));
        Assert.True(content.Russian);
        var file = ModBuilder.Build(game, project.Id, new ModInfo("События"), content, t.Sub("events.eckmod")).File;
        var mod = ModPackage.Open(file);
        Assert.Equal(ModManifest.RulesFormat, mod.Manifest.Format);
        // the start room stands in place of the first level: that is where its events are
        Assert.Equal(["Resource.rpk/exanima01.rfc", "Resource.rpk/exanima02.rfc"], mod.Manifest.Rules!.Select(s => s.Level).Order());
        Assert.Contains("Свои события уровней: ", Assert.Single(mod.Lines, l => l.Contains("события")));
        Assert.DoesNotContain(mod.Manifest.Changes, c => c.Entry == "actors.rpk");

        var plan = ModInstaller.Plan(game, [mod]);
        Assert.True(plan.CanInstall, string.Join("; ", plan.Problems));
        // the author's F5 of these levels and the player's copy get the same
        var test = LevelPlaytest.AddProjectLevels(project, []);
        test.Add(LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent: false).ToBuiltLevel());
        var lines = RuleEdits.AddTo(game, project, test, []);
        Assert.Equal(lines.Split('\n').Order(), plan.Events.Split('\n').Order());
        Assert.Contains("eck-abilities 1\nability ", Encoding.Latin1.GetString(AbilityEdits.Files(plan.Abilities, plan.Events)![AbilityEdits.ModuleFile]));
        var made = plan.Overrides.Single(o => o.PackageFileName == "Resource.rpk").BuildItems(game.Package("Resource.rpk")).ToDictionary(i => i.Name);
        byte[] Bytes(string name)
        {
            using var ms = new MemoryStream();
            made[name].Data.CopyTo(ms);
            return ms.ToArray();
        }
        Assert.All(test.Where(l => l.Target.Entry is "actors.rpk" or "exanima02.rfc"), l => Assert.True(Bytes(l.Target.Entry).AsSpan().SequenceEqual(l.Data), l.Target.Entry));

        // the ability gets another number beside a mod that has taken it: the event waits for that one — and for its own again without the other
        var second = EckProject.Create(t.Sub("Second"), "Другой", install);
        var heavy = AbilityTemplates.All.First(x => x.Key == "bolt").Make();
        AbilityEdits.Save(second, heavy);
        second.ModMoves = false;
        Assert.Equal(dash.Identity, heavy.Identity);
        var other = ModPackage.Open(ModBuilder.Build(game, second.Id, new ModInfo("Другой"), ModBuilder.Collect(game, second), t.Sub("other.eckmod")).File);
        Assert.Contains($"id {dash.Identity + 1:x} ", ModInstaller.Plan(game, [other, mod]).Events);
        Assert.Contains($"id {dash.Identity:x} ", ModInstaller.Plan(game, [mod]).Events);

        // a manifest somebody has changed by hand: an event of an unknown kind is not taken
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(ModManifest.FileName)!;
            string text;
            using (var r = new StreamReader(entry.Open()))
                text = r.ReadToEnd();
            entry.Delete();
            using var w = new StreamWriter(zip.CreateEntry(ModManifest.FileName).Open());
            w.Write(text.Replace("\"used\"", "\"rain\""));
        }
        Assert.Contains("события мода", Assert.Throws<InvalidDataException>(() => ModPackage.Open(file)).Message);
    }
}
