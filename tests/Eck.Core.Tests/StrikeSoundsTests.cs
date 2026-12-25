using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Game;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>What a thing sounds like when it strikes against something: the game's own sets.</summary>
public class StrikeSoundsTests(ITestOutputHelper output)
{
    /// <summary>The game's formula of a blow: faster — louder and higher, heavier — lower; the fires by their size.</summary>
    [Fact]
    public void A_blow_is_louder_the_faster_and_lower_the_heavier()
    {
        var soft = GameSounds.Blow(60, 1.5f);
        var hard = GameSounds.Blow(420, 1.5f);
        var chest = GameSounds.Blow(420, 40);
        Assert.InRange(soft.Gain, 0.05f, 0.25f);
        Assert.InRange(hard.Gain, 1.2f, 1.5f);
        Assert.True(hard.Pitch > soft.Pitch && chest.Pitch < hard.Pitch * 0.6f && chest.Gain < hard.Gain, $"{soft} {hard} {chest}");
        Assert.Equal(GameSounds.Blow(450, 1).Gain, GameSounds.Blow(4000, 1).Gain);
        Assert.True(GameSounds.Rest(400) < GameSounds.Rest(50));
        Assert.Equal("firel01", GameSounds.Fire(1.5f)[0].Entry);
        Assert.All([0.05f, 0.2f, 0.4f, 0.8f, 2f], s => Assert.InRange(GameSounds.Fire(s).Sum(f => f.Gain), 0.3f, 2f));
    }

    [SkippableFact]
    public void Things_strike_with_the_sound_of_what_they_are_made_of()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        // what they are made of is heard when they strike against something: iron of a hammer, wood of a buckler, of a torch its cage, not its fire
        string Strikes(string model)
        {
            var id = LevelObjects.TemplatesWithModel(globals, model).First().Id;
            var i = doc.AddInstance(id, Matrix4x4.CreateTranslation(8100, 0, 3920), model);
            var o = LevelObjects.Describe(doc.File, i, globals);
            var sets = StrikeSounds.Strike(game, globals, doc.LevelTemplates, i, o.HasModel ? game.ReadModel(game.ItemModelPath(o.Model!)) : null);
            output.WriteLine($"{model}: {string.Join(", ", sets)}");
            Assert.NotNull(StrikeSounds.Pick(game, sets, 0));
            return sets[0];
        }
        Assert.Equal("mtlcol", Strikes("MasHam01"));
        Assert.StartsWith("w", Strikes("bucklerA"));
        Assert.EndsWith("col", Strikes("TorchA02"));

        foreach (var m in new[] { "Chest A04", "USwrALmpS2", "Door UW01A" })
            Assert.EndsWith("col", Strikes(m));

        // another sound each time, the same ones round and round
        var set = StrikeSounds.SetsOf(game)["wodcol"];
        Assert.Equal(set.Count, Enumerable.Range(0, set.Count * 3).Select(k => StrikeSounds.Pick(game, ["нет такого", "wodcol"], k)).Distinct().Count());
        Assert.Null(StrikeSounds.Pick(game, ["нет такого"], 0));
    }
}
