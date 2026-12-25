using Eck.Core.Assets;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Creatures of the game's levels (<see cref="LevelCreatures"/>), against the research dump of exanima01.</summary>
public class LevelCreaturesTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Exanima01_creatures_have_places_and_names()
    {
        using var game = GameData.Open(RealGame.Require());
        var level = game.ReadModel(new AssetPath("Resource.rpk", "exanima01.rfc"));
        var creatures = LevelCreatures.Read(level);
        foreach (var c in creatures.Take(12))
            output.WriteLine($"{c.Index} {c.Id:X8} {c.Name,-12} {c.Position} yaw {c.Yaw:F3} state {c.State:X}");
        // research dump (r3_creatures.py level exanima01.rfc): 39 creatures, the first two of them
        Assert.Equal(39, creatures.Count);
        Assert.Equal(0x80000018u, creatures[0].Id);
        Assert.Equal(2104.8f, creatures[0].Position.X, 0.1f);
        Assert.Equal(-1480.2f, creatures[0].Position.Z, 0.1f);
        Assert.Equal(2.034f, creatures[0].Yaw, 0.001f);
        Assert.Equal("zombie04", creatures[1].Name);
        Assert.Contains(creatures, c => c.Name.Equals("Zombie01", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public void Every_level_reads_without_leftovers()
    {
        using var game = GameData.Open(RealGame.Require());
        int levels = 0, total = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var creatures = LevelCreatures.Read(game.ReadModel(path));
            Assert.All(creatures, c => Assert.True(float.IsFinite(c.Position.X) && float.IsFinite(c.Yaw), $"{path}: {c}"));
            total += creatures.Count;
            levels++;
        }
        output.WriteLine($"levels {levels}, creatures {total}");
        Assert.True(total > 100, $"существ {total}");
    }
}
