using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Scripts of the game: the check (characters, brackets, names) and «Собрать скрипт из блоков».</summary>
public sealed class GameScriptsTests(ITestOutputHelper output)
{
    private static ScriptBlockType Type(string id) => ScriptBlocks.BuiltIn.Single(t => t.Id == id);

    [Fact]
    public void Check_finds_strange_characters_open_brackets_the_missing_end_and_names_the_game_lacks()
    {
        Assert.Empty(ScriptCheck.Check(""));
        Assert.Empty(ScriptCheck.Check("CheckpointSave(1);"));
        Assert.Empty(ScriptCheck.Check("?Actor.HasItem(Key01) { GameEvent(C00080); } / { Actor[1].AddRole(Operative); }"));
        Assert.Empty(ScriptCheck.Check("Actor.Activity = Role.Activity;"));
        Assert.Contains(ScriptCheck.Check("Привет(1);"), p => p.Level == ScriptProblemLevel.Error && p.Text.Contains("не читает"));
        Assert.Contains(ScriptCheck.Check("GameEvent(C00080;"), p => p.Level == ScriptProblemLevel.Error && p.Text.Contains("не закрыта"));
        Assert.Contains(ScriptCheck.Check("GameEvent(C00080));"), p => p.Level == ScriptProblemLevel.Error && p.Text.Contains("лишняя"));
        Assert.Contains(ScriptCheck.Check("GameEvent(C00080)"), p => p.Level == ScriptProblemLevel.Warning && p.Text.Contains("«;»"));
        var unknown = ScriptCheck.Check("PlaySound(Bell); Actor.Fly(3); World.Rain = 1;");
        Assert.Contains(unknown, p => p.Text.Contains("«PlaySound»"));
        Assert.Contains(unknown, p => p.Text.Contains("«Fly»"));
        Assert.Contains(unknown, p => p.Text.Contains("«World»"));
        Assert.All(unknown, p => Assert.Equal(ScriptProblemLevel.Warning, p.Level));
        Assert.Contains("ошибка: ", ScriptCheck.Describe(ScriptCheck.Check("x(")));
    }

    [Fact]
    public void Blocks_build_statements_and_conditions_guard_the_next_action()
    {
        var memory = new ScriptBlock(Type("memory"));
        Assert.Equal("GameEvent(C00080);", ScriptBlocks.Build([memory]).Script);
        memory.Values["bit"] = "100";
        var hasItem = new ScriptBlock(Type("hasItem"));
        var hasRole = new ScriptBlock(Type("hasRole"));
        hasRole.Values["when"] = Type("hasRole").Params[1].Choices![1];
        var save = new ScriptBlock(Type("checkpoint"));
        var built = ScriptBlocks.Build([memory, hasItem, hasRole, save]);
        Assert.Equal("GameEvent(C00100); ?Actor.HasItem(Key01) & !Actor.HasRole(Operative): CheckpointSave(1);", built.Script);
        Assert.Empty(built.Problems);

        var topic = new ScriptBlock(Type("topic"));
        topic.Values["name"] = "Magic Lamps";
        topic.Values["zone"] = Type("topic").Params[3].Choices![1];
        Assert.Equal("Actor.ActivateTopicN(19, 7, Magic Lamps, ZoneID);", ScriptBlocks.Build([topic]).Script);
        var activity = new ScriptBlock(Type("activity"));
        activity.Values["value"] = ScriptBlocks.Activities[2];
        Assert.Equal("Actor.Activity = 7;", ScriptBlocks.Build([activity]).Script);
        Assert.Equal("WitnessRole(Operative, $E1D1);", ScriptBlocks.Build([new ScriptBlock(Type("witness"))]).Script);

        // a condition at the end guards nothing; bad values and a wrong memory bit are errors, the rest still builds
        var tail = ScriptBlocks.Build([save, new ScriptBlock(Type("hasItem"))]);
        Assert.Equal("CheckpointSave(1);", tail.Script);
        Assert.Contains(tail.Problems, p => p.Text.Contains("ничего не охраняет"));
        var wrong = new ScriptBlock(Type("memory"));
        wrong.Values["bit"] = "3";
        var badName = new ScriptBlock(Type("addRole"));
        badName.Values["role"] = "Роль";
        var errors = ScriptBlocks.Build([wrong, badName, save]);
        Assert.True(errors.HasErrors);
        Assert.Equal("CheckpointSave(1);", errors.Script);
        Assert.Contains(errors.Problems, p => p.Text.StartsWith("блок 1") && p.Text.Contains("бит"));
        Assert.Contains(errors.Problems, p => p.Text.StartsWith("блок 2") && p.Text.Contains("латинские"));
        // «own text» goes as it is and is checked like any script
        var raw = new ScriptBlock(ScriptBlocks.Raw);
        raw.Values["text"] = "Summon(Golem)";
        var own = ScriptBlocks.Build([raw]);
        Assert.Equal("Summon(Golem);", own.Script);
        Assert.Contains(own.Problems, p => p.Text.Contains("«Summon»"));
    }

    [Fact]
    public void Scripts_open_as_blocks_and_another_type_takes_what_it_knows()
    {
        var blocks = ScriptBlocks.Split("GameEvent(C00080); Actor.ActivateTopicN(19, 7, Deeper); Summon(Golem); CheckpointSave(1);");
        Assert.Equal(["memory", "topic", "raw", "checkpoint"], blocks.Select(b => b.Type.Id));
        Assert.Equal("80", blocks[0].Values["bit"]);
        Assert.Equal("нет — без ZoneID", blocks[1].Values["zone"]);
        Assert.Equal("GameEvent(C00080); Actor.ActivateTopicN(19, 7, Deeper); Summon(Golem); CheckpointSave(1);", ScriptBlocks.Build(blocks).Script);
        // a guarded statement opens as its conditions and its action; what is built from blocks opens as the same blocks
        var guarded = ScriptBlocks.Split("GameEvent(C00100); ?Actor.HasItem(Key01) & !Actor.HasRole(Operative): CheckpointSave(1);");
        Assert.Equal(["memory", "hasItem", "hasRole", "checkpoint"], guarded.Select(b => b.Type.Id));
        Assert.Equal("нет — когда неверно", guarded[2].Values["when"]);
        Assert.Equal("GameEvent(C00100); ?Actor.HasItem(Key01) & !Actor.HasRole(Operative): CheckpointSave(1);", ScriptBlocks.Build(guarded).Script);
        Assert.Equal(["topicUsed", "raw"], ScriptBlocks.Split("?TopicUsed(Deeper): Summon(Golem);").Select(b => b.Type.Id));
        // an unknown condition, braces, line breaks: one «own text» block, as it was
        Assert.Equal("raw", Assert.Single(ScriptBlocks.Split("?Actor.Health < 50: CheckpointSave(1);")).Type.Id);
        Assert.Equal("raw", Assert.Single(ScriptBlocks.Split("?Actor.Awake { CheckpointSave(1); }")).Type.Id);
        Assert.Equal("raw", Assert.Single(ScriptBlocks.Split("Actor.Activity = 2;\r\nActor.IdleActivity = 6;")).Type.Id);
        Assert.Empty(ScriptBlocks.Split("  "));

        // a type from outside (as a plugin adds) with its own parser goes before «own text»
        var bell = new ScriptBlockType("bell", "Колокол", [new ScriptParam("n", "Раз", ScriptParamKind.Number, "3")],
            v => $"GameEvent(DA{int.Parse(v["n"]):X4});", "пример",
            Parse: s => s.StartsWith("GameEvent(DA") && s.EndsWith(");") ? new Dictionary<string, string> { ["n"] = Convert.ToInt32(s[12..^2], 16).ToString() } : null)
        { Source = "тест" };
        var withBell = ScriptBlocks.Split("GameEvent(DA0005);", [bell]);
        Assert.Equal("bell", Assert.Single(withBell).Type.Id);
        Assert.Equal("5", withBell[0].Values["n"]);
        // a type whose parser throws or gives the statement back changed is skipped
        var broken = bell with { Id = "broken", Parse = _ => throw new FormatException("плохо") };
        Assert.Equal("raw", Assert.Single(ScriptBlocks.Split("GameEvent(DA0005);", [broken])).Type.Id);
        var liar = bell with { Id = "liar", Parse = _ => new Dictionary<string, string> { ["n"] = "6" } };
        Assert.Equal("raw", Assert.Single(ScriptBlocks.Split("GameEvent(DA0005);", [liar])).Type.Id);
    }

    [SkippableFact]
    public void Every_script_of_the_game_passes_the_check_and_comes_back_from_blocks_byte_for_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var scripts = new List<string>();
        foreach (var path in LevelScene.FindLevels(game))
        {
            var file = RfcReader.Parse(game.Read(path));
            foreach (var o in LevelObjects.Read(file, globals))
                if (o.Trigger is { Script.Length: > 0 } t)
                    scripts.Add(t.Script);
        }
        var roles = CharacterRoles.Load(game).All.Where(r => r.Script.Length > 0).Select(r => r.Script).ToList();
        Assert.True(scripts.Count >= 18, $"скриптов в триггерах {scripts.Count}");
        Assert.True(roles.Count >= 5);
        foreach (var s in scripts.Concat(roles).Append("WitnessRole(Operative, $E1D1);"))
        {
            var problems = ScriptCheck.Check(s);
            Assert.True(problems.Count == 0, $"{s}: {ScriptCheck.Describe(problems)}");
            var blocks = ScriptBlocks.Split(s);
            Assert.Equal(s, ScriptBlocks.Build(blocks).Script);
        }
        // every trigger script of the game is a known block, none needs «own text»
        var kinds = scripts.Select(s => Assert.Single(ScriptBlocks.Split(s)).Type.Id).ToList();
        Assert.DoesNotContain("raw", kinds);
        output.WriteLine($"скриптов триггеров {scripts.Count}: " + string.Join(", ", kinds.GroupBy(k => k).Select(g => $"{g.Key} {g.Count()}")) +
                         $"; скриптов ролей {roles.Count}: " + string.Join(", ", roles.Select(r => ScriptBlocks.Split(r)[0].Type.Id).GroupBy(k => k).Select(g => $"{g.Key} {g.Count()}")));
    }
}
