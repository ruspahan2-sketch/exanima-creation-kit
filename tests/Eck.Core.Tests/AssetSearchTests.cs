using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The browser's search (<see cref="AssetCatalog.Matches"/>) and the stairs of the game (0.9.38).</summary>
public class AssetSearchTests(ITestOutputHelper output)
{
    private static AssetInfo A(string package, string entry) => new(new AssetPath(package, entry), AssetKind.Model, 1);

    [Fact]
    public void Words_must_all_be_there_and_bars_give_alternatives()
    {
        var stair = A("Objlib.rpk", "stair stna a300");
        Assert.True(AssetCatalog.Matches(stair, null));
        Assert.True(AssetCatalog.Matches(stair, "  "));
        Assert.True(AssetCatalog.Matches(stair, "STAIR objlib"));
        Assert.False(AssetCatalog.Matches(stair, "stair objects"));
        Assert.True(AssetCatalog.Matches(stair, "ramp|stair"));
        Assert.True(AssetCatalog.Matches(stair, "ramp|stair a300"));
        Assert.False(AssetCatalog.Matches(stair, "ramp|ladder"));
        Assert.True(AssetCatalog.Matches(stair, "|"));
        Assert.True(AssetCatalog.Matches(A("Objlib.rpk", "ramp01_a"), AssetCatalog.StairsSearch));
        Assert.False(AssetCatalog.Matches(A("Objlib.rpk", "chair a01"), AssetCatalog.StairsSearch));
    }

    [SkippableFact]
    public void The_stairs_of_the_game_are_objlib_models_its_levels_place()
    {
        using var game = GameData.Open(RealGame.Require());
        var catalog = AssetCatalog.Build(game);
        var stairs = catalog.Items.Where(a => a.Path.Package.Equals(LevelScene.Library, StringComparison.OrdinalIgnoreCase) &&
                                              a.Kind == AssetKind.Model && AssetCatalog.Matches(a, AssetCatalog.StairsSearch)).ToList();
        output.WriteLine($"{stairs.Count}: " + string.Join(", ", stairs.Select(s => s.Path.Entry)));
        foreach (var name in new[] { "stair stna a300", "ladder wdo1 a01", "ramp01_a" })
            Assert.Contains(stairs, s => s.Path.Entry.Equals(name, StringComparison.OrdinalIgnoreCase));
        Assert.True(stairs.Count >= 40, $"{stairs.Count}");
        // the game's levels place them as furniture: exanima07 has "stair stna a300" eleven times
        var level = LevelScene.FindLevels(game).First(p => p.Entry.Equals("exanima07.rfc", StringComparison.OrdinalIgnoreCase));
        var file = RfcReader.Parse(game.Read(level));
        int placed = file.Chunks.OfType<RfcPlacementsChunk>().SelectMany(c => c.Items)
                         .Count(p => p.Name.Text.Equals("stair stna a300", StringComparison.OrdinalIgnoreCase));
        output.WriteLine($"exanima07: «stair stna a300» ×{placed}");
        Assert.Equal(11, placed);
    }
}
