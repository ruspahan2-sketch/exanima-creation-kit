using System.Text;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Talk;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Talks and reactions of creatures: roles of charroles.rdb, whole (0.9.50).</summary>
public class TalkTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_role_of_the_game_is_read_and_written_back_byte_for_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var raw = game.Read(CharacterRoles.File);
        var file = RoleFile.Parse(raw);
        Assert.Equal(raw, file.Write());
        int talks = 0, topics = 0, lines = 0, meets = 0;
        foreach (uint id in file.Ids)
        {
            var record = file.Record(id)!;
            var role = RoleRecord.Read(record, Encoding.Latin1);
            Assert.Equal(record, role.Write(Encoding.Latin1.GetBytes));
            foreach (var e in role.Entries)
            {
                meets += e.Meet != null ? 1 : 0;
                if (e.Talk is not { } talk)
                    continue;
                talks++;
                topics += talk.Topics.Count;
                lines += talk.Topics.Sum(t => t.AllLines().Count());
                Assert.Equal(e.Target, talk.Target);
                // what links and lines point at is there
                foreach (var t in talk.Topics)
                {
                    Assert.All(t.LinkedTopics, k => Assert.InRange(k, -1, talk.Topics.Count - 1));
                    Assert.All(t.AllLines(), l => Assert.All(l.Texts, x => Assert.InRange(x.Who, 1, 2)));
                }
            }
        }
        output.WriteLine($"ролей {file.Ids.Count()}, разговоров {talks}, тем {topics}, реплик {lines}, встреч {meets}");
        Assert.Equal((49, 11, 7), (file.Ids.Count(), talks, meets));
    }

    [SkippableFact]
    public void The_narrator_s_file_is_a_talk_too()
    {
        using var game = GameData.Open(RealGame.Require());
        var raw = game.Read(new AssetPath("Resource.rpk", "narrator.rcd"));
        var talk = TalkGraph.Read(raw, Encoding.Latin1, out int length);
        Assert.Equal(raw.Length, length);
        Assert.Equal(raw, talk.Write(Encoding.Latin1.GetBytes));
        output.WriteLine(string.Join("; ", talk.Topics.Select(t => $"{t.Name} {t.Flags:X8}: {t.Lines.FirstOrDefault()?.Texts.FirstOrDefault()?.Text}")));
    }

    /// <summary>A guard who greets once, takes one along and remembers a refusal.</summary>
    internal static OwnTalk Guard(uint id = 40_100)
    {
        TalkLine Line(int who, string text, string act = "", string cond = "", params TalkLine[] then) =>
            new() { Texts = [new TalkText(who, text)], Do = act, If = cond, Then = [.. then] };
        var join = TalkScripts.Actions.First(a => a.Key == "join").Script;
        return new OwnTalk
        {
            Id = id, Name = "Стражник", Feeling = 60, Greeting = "Привет", Variables = ["Refused"],
            Topics =
            [
                new TalkTopic
                {
                    Name = "Привет", Kind = TalkTopicKind.CreatureStarts, Again = 0, Lines =
                    [
                        Line(1, "Стой. Кто ты?", "", "",
                            Line(2, "Путник. Пойдём вместе?", "", "", Line(1, "Пойдём.", join)),
                            Line(2, "Не твоё дело.", "Role.Refused = 1;")),
                    ],
                },
                new TalkTopic
                {
                    Name = "Дорога", Again = 14, Lines =
                    [
                        Line(2, "Как отсюда выйти?", "", "", Line(1, "Никак.", "", "result = (Role.Refused = 1);"), Line(1, "По лестнице наверх.")),
                    ],
                },
            ],
        };
    }

    [SkippableFact]
    public void A_talk_of_one_s_own_stands_among_the_game_s_roles()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("project"), "Talks", game.Install);
        uint id = TalkEdits.NextId(project);
        Assert.InRange(id, TalkEdits.FirstId, TalkEdits.LastId);
        var talk = Guard(id);
        Assert.Empty(TalkEdits.Problems(talk, CharacterRoles.Load(game)));
        TalkEdits.Save(project, talk);
        var read = Assert.Single(TalkEdits.Load(project));
        Assert.Equal(JsonSerializer.Serialize(talk, TalkEdits.Json), JsonSerializer.Serialize(read, TalkEdits.Json));
        Assert.Contains("\"0x", File.ReadAllText(TalkEdits.PathOf(project, id)));
        Assert.NotEqual(id, TalkEdits.NextId(project));

        var built = Assert.Single(TalkEdits.Build(game, project));
        Assert.Equal(TalkEdits.Target, built.Target);
        var before = RoleFile.Parse(game.Read(TalkEdits.Target));
        var after = RoleFile.Parse(built.Data);
        Assert.Equal(before.Ids.Append(id).Order(), after.Ids);
        foreach (uint old in before.Ids)
            Assert.Equal(before.Record(old), after.Record(old));
        // the index is sorted: the game halves it
        var ids = Enumerable.Range(0, after.Ids.Count()).Select(i => BitConverter.ToUInt32(built.Data, 8 + 16 * i)).ToList();
        Assert.Equal(ids.Order(), ids);

        // the role as the kit's own reader of roles sees it: with the player, friendly, no parents
        var roles = TalkEdits.Roles(game, project);
        var role = roles.Role(id)!;
        Assert.Equal(($"ECK {id}", false), (role.Name, role.HasParent));
        var relation = Assert.Single(role.Relations);
        Assert.Equal((CharacterRoles.PlayerRole, (sbyte)60, (byte)50), (relation.Target, relation.Value, relation.Restraint));
        var attitude = roles.Attitude([new RoleEntry(id, 0, 1, 0, 0, [])], roles.PlayerRoles);
        Assert.Equal((id, 60f), (attitude.By, attitude.Disposition));

        // the bytes: what the game's code walks through
        var record = RoleRecord.Read(after.Record(id)!, Encoding.GetEncoding(1251));
        var entry = Assert.Single(record.Entries);
        Assert.Equal((0x1006u, 7u, "StartDialogue(Привет);"), (entry.Flags, entry.Target, entry.Meet));
        Assert.Equal(["Привет", "Дорога"], entry.Talk!.Topics.Select(x => x.Name));
        // said once: the game's StartDialogue does not look at it itself
        Assert.Equal("result = (TopicUsed(Привет) = 0);", entry.Talk.Topics[0].Lines[0].If);
        Assert.Equal("", entry.Talk.Topics[1].Lines[0].If);
        // what begins with the player's words has the mark of a beginning, as the game's own
        Assert.Equal(0x0100000Eu, entry.Talk.Topics[1].Flags);
        Assert.Equal("Refused", Assert.Single(record.Variables).Name);

        Assert.True(TalkEdits.Remove(project, id));
        Assert.Empty(TalkEdits.Build(game, project));
    }

    private static TalkLine Said(int who, string text, params TalkLine[] then) => new() { Texts = [new TalkText(who, text)], Then = [.. then] };

    /// <summary>«he — I — he», said by indents: what follows a line stands under it.</summary>
    private static string Print(IEnumerable<TalkLine> lines) => string.Join(" ", lines.Select(l => $"{(TalkOrder.Speaker(l) == 1 ? "он" : "я")}:{l.Texts[0].Text}" + (l.Then.Count > 0 ? $"({Print(l.Then)})" : "")));

    private static string Print(IEnumerable<TalkLine> lines, int depth) => string.Concat(lines.Select(l =>
        $"{new string(' ', depth * 2)}{(TalkOrder.Speaker(l) == 1 ? "он" : "я")} {l.Flags:X} {l.Texts[0].Text.Replace("\r\n", " / ")} [{l.If.Trim()}] n{l.Next}\n{Print(l.Then, depth + 1)}"));

    /// <summary>The user's point 42: three lines of a topic written one after another were heard up to the first (seen in the game).</summary>
    [Fact]
    public void Lines_written_one_after_another_are_said_one_after_another()
    {
        var topic = new List<TalkLine> { Said(1, "ты мясо?"), Said(2, "я друг"), Said(1, "бить мясо") };
        topic[2].Do = "Actor[0].AddRole($1F);";
        Assert.Equal(1, TalkOrder.LostFrom(topic));
        Assert.Equal(3, TalkOrder.Straighten(topic));
        Assert.Equal("он:ты мясо?(я:я друг(он:бить мясо))", Print(topic));
        Assert.Equal("Actor[0].AddRole($1F);", topic[0].Then[0].Then[0].Do);
        Assert.Equal(-1, TalkOrder.LostFrom(topic));
        Assert.Equal(0, TalkOrder.Straighten(topic));

        // what he says after the player's choices follows each of them that leads nowhere
        topic = [Said(1, "кто ты?"), Said(2, "друг"), Said(2, "враг", Said(1, "бить")), Said(2, "никто"), Said(1, "иди")];
        TalkOrder.Straighten(topic);
        Assert.Equal("он:кто ты?(я:друг(он:иди) я:враг(он:бить) я:никто(он:иди))", Print(topic));

        // one more choice beside those there are; his words go to the end of the branch
        topic = [Said(1, "а?", Said(2, "да"), Said(2, "нет")), Said(2, "что?")];
        TalkOrder.Straighten(topic);
        Assert.Equal("он:а?(я:да я:нет я:что?)", Print(topic));

        // the first of several that suits stays a choice of the game's: they have conditions
        topic = [Said(1, "мой друг"), Said(1, "кто ты?")];
        topic[0].If = "result = Actor[0].HasRole($1F);";
        Assert.Equal(-1, TalkOrder.LostFrom(topic));
        Assert.Equal(0, TalkOrder.Straighten(topic));
        // …and come before what he says anyway
        topic = [Said(1, "отстань"), Said(1, "мой друг"), Said(2, "пойдём")];
        topic[1].If = "result = Actor[0].HasRole($1F);";
        Assert.Equal(2, TalkOrder.Straighten(topic));
        Assert.Equal("он:мой друг он:отстань(я:пойдём)", Print(topic));
        // the player's words to choose from are no fault
        topic = [Said(2, "да"), Said(2, "нет")];
        Assert.Equal(0, TalkOrder.Straighten(topic));
        Assert.Equal("нет", topic[^1].Texts[0].Text);
    }

    [SkippableFact]
    public void The_game_s_own_talks_are_in_order_but_for_two_places_of_Derrin_s()
    {
        using var game = GameData.Open(RealGame.Require());
        var moved = new List<string>();
        foreach (var (id, role, entry) in TalkEdits.GameTalks(game))
        {
            var talk = OwnTalk.From(id, role.Name, role, entry);
            foreach (var t in talk.Topics.Where(t => t.Kind != TalkTopicKind.Event))
            {
                string before = Print(t.Lines, 0);
                if (TalkOrder.Straighten(t.Lines) is > 0 and var n)
                    moved.Add($"{role.Name} / {t.Name}: {n}\n{before}");
            }
        }
        output.WriteLine(string.Join("\n", moved));
        // of 79 topics two have lines that the game never says: its authors stumbled over the same
        Assert.Equal(["XA_Derrin / Find bandits: 1", "XA_Derrin_Meet / Reconsider: 2"], moved.Select(m => m.Split('\n')[0]));
    }

    [Fact]
    public void What_the_game_would_choke_on_is_named()
    {
        List<TalkProblem> Of(Action<OwnTalk> change)
        {
            var talk = Guard();
            change(talk);
            return TalkEdits.Problems(talk, null);
        }
        Assert.Contains(Of(t => t.Topics[1].Name = "Привет"), p => p.Fatal && p.Text.Contains("«Привет» — 2"));
        Assert.Contains(Of(t => t.Topics[1].Name = "Дорога, вторая"), p => p.Fatal && p.Text.Contains("запятая"));
        Assert.Contains(Of(t => t.Topics[1].Name = "Слишком длинное название"), p => p.Fatal);
        Assert.Contains(Of(t => t.Topics[0].Lines[0].Next = 2), p => p.Fatal && p.Text.Contains("продолжается"));
        Assert.Contains(Of(t => t.Greeting = "Нет такой"), p => p.Fatal);
        Assert.Contains(Of(t => t.Topics[0].Lines[0].Texts[0].Text = "日本"), p => p.Fatal && p.Text.Contains("шрифт"));
        Assert.Contains(Of(t => t.Topics[1].Lines[0].Do = "Actor[0].Explode(1);"), p => !p.Fatal && p.Text.Contains("Explode"));
        Assert.Contains(Of(t => t.Topics[1].Lines[0].Texts[0].Who = 1), p => !p.Fatal && p.Text.Contains("ничего не ведёт"));
    }

    [Fact]
    public void Ready_actions_and_conditions_are_known_again_by_their_scripts()
    {
        foreach (var list in new[] { TalkScripts.Actions, TalkScripts.Conditions })
        {
            foreach (var s in list)
            {
                var (value, second) = s.Param switch
                {
                    TalkParam.Number => ("37", ""), TalkParam.Thing => ("1DE", ""), TalkParam.Topic => ("Дорога", ""), TalkParam.Memory => ("Refused", "3"), _ => ("", ""),
                };
                var script = s.Make(value, second);
                var found = TalkScripts.Find(list, script);
                Assert.NotNull(found);
                Assert.Equal((s.Key, value, second), (found.Value.Kind.Key, found.Value.Value, found.Value.Second));
                Assert.DoesNotContain(ScriptCheck.Check(script.Replace("Дорога", "Road")), p => true);
                output.WriteLine($"{TalkScripts.Say(list, script)}  ←  {script.Replace("\r\n", " ")}");
            }
        }
        Assert.Null(TalkScripts.Find(TalkScripts.Actions, "GameEvent(4);"));
        Assert.Equal("GameEvent(4);", TalkScripts.Say(TalkScripts.Actions, "GameEvent(4);"));
    }

    [SkippableFact]
    public void Ready_talks_have_no_faults_and_go_into_the_game_s_file()
    {
        using var game = GameData.Open(RealGame.Require());
        var roles = CharacterRoles.Load(game);
        uint id = TalkEdits.FirstId;
        var talks = TalkTemplates.All.Select(t => { var talk = t.Make(); talk.Id = id++; talk.Name = t.Title; return talk; }).ToList();
        foreach (var talk in talks)
        {
            Assert.Empty(TalkEdits.Problems(talk, roles));
            output.WriteLine($"{talk.Name}: {TalkEdits.Describe(talk)}");
        }
        var file = RoleFile.Parse(TalkEdits.Apply(game.Read(TalkEdits.Target), talks));
        Assert.All(talks, t => Assert.True(file.Has(t.Id)));
        // the game's own talks as a beginning: taken over whole
        foreach (uint own in RoleFile.Parse(game.Read(TalkEdits.Target)).Ids)
        {
            var role = RoleRecord.Read(file.Record(own)!, Encoding.GetEncoding(1252));
            foreach (var e in role.Entries.Where(e => e.Talk != null))
            {
                var talk = OwnTalk.From(41_000, role.Name, role, e);
                Assert.Equal(e.Talk!.Topics.Count, talk.Topics.Count);
                Assert.DoesNotContain(TalkEdits.Problems(talk, roles), p => p.Fatal);
            }
        }
    }
}
