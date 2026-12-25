using Eck.Core.Assets;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The resource browser's list of everything the game ships (<see cref="AssetCatalog"/>).</summary>
public class AssetCatalogTests(ITestOutputHelper output)
{
    [Fact]
    public void Kind_groups_cover_every_kind_and_levels_go_apart()
    {
        foreach (var kind in Enum.GetValues<AssetKind>())
        {
            var group = AssetCatalog.KindGroup(new AssetInfo(new AssetPath("Resource.rpk", "x"), kind, 1));
            Assert.Contains(group, AssetCatalog.KindGroups);
        }
        var level = new AssetInfo(new AssetPath("Resource.rpk", "menuscene.rfc"), AssetKind.Model, 1) { IsLevel = true };
        Assert.Equal("Уровни", AssetCatalog.KindGroup(level));
        Assert.Equal("Модели", AssetCatalog.KindGroup(level with { IsLevel = false }));
        Assert.NotEqual("objects.rpk", AssetCatalog.PackageTitle("Objects.rpk"));
    }

    [SkippableFact]
    public void Real_game_catalog_has_every_entry_with_its_kind()
    {
        using var game = GameData.Open(RealGame.Require());
        var catalog = AssetCatalog.Build(game);
        int entries = game.PackageNames.Sum(p => game.Package(p).Entries.Count);
        int materials = catalog.Items.Count(a => a.Path.Inner != null);
        output.WriteLine($"entries {entries}, library materials {materials}, total {catalog.Items.Count}");
        foreach (var g in catalog.Items.GroupBy(a => a.Kind).OrderBy(g => g.Key))
            output.WriteLine($"{g.Key}: {g.Count()}");

        Assert.Equal(entries + materials, catalog.Items.Count);
        Assert.True(materials > 0, "materials of the .rml libraries are listed");
        Assert.All(catalog.Items.Where(a => a.Path.Inner != null), a => Assert.Equal(AssetKind.Material, a.Kind));
        var unknown = catalog.Items.Where(a => a.Kind == AssetKind.Unknown).ToList();
        foreach (var a in unknown)
            output.WriteLine($"unknown: {a.Path} ({a.Size} bytes)");
        Assert.True(unknown.Count == 0, "unknown kinds: " + string.Join(", ", unknown.Select(a => a.Path)));
        Assert.Equal(LevelScene.FindLevels(game).Count(), catalog.Items.Count(a => a.IsLevel));
        Assert.Contains(catalog.Items, a => a.Path.ToString().Equals("Objects.rpk/torcha02", StringComparison.OrdinalIgnoreCase) && a.Kind == AssetKind.Model);
        Assert.Contains(catalog.Items, a => a.Path.ToString().Equals("Resource.rpk/menuscene.rfc", StringComparison.OrdinalIgnoreCase) && a.IsLevel);
        Assert.All(catalog.Items.Where(a => a.Path.PackageStem.Equals("Sound", StringComparison.OrdinalIgnoreCase)), a => Assert.Equal(AssetKind.Sound, a.Kind));
        Assert.Contains(catalog.Items, a => a.Path.ToString().Equals("Resource.rpk/narrator.rcd", StringComparison.OrdinalIgnoreCase) && a.Kind == AssetKind.Dialogue);
    }

    [SkippableFact]
    public void Model_usage_counts_match_the_level_objects()
    {
        using var game = GameData.Open(RealGame.Require());
        var usage = AssetUsage.Build(game);
        var torch = usage.Of(new AssetPath("Objects.rpk", "TorchA02.rfc"));
        output.WriteLine($"levels {usage.Levels}; TorchA02: " + string.Join(", ", torch.Select(u => $"{u.Level} x{u.Count} ({u.How})")));
        Assert.Equal(LevelScene.FindLevels(game).Count(), usage.Levels);

        // the same count the level's object list gives (linked level templates take the source's model)
        var globals = LevelObjects.Globals.Load(game);
        foreach (var name in new[] { "arena3", "menuscene" })
        {
            var level = Eck.Core.Formats.Rfc.RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", name + ".rfc")));
            int listed = LevelObjects.Read(level, globals).Count(o => string.Equals(Path.GetFileNameWithoutExtension(o.Model ?? ""), "TorchA02", StringComparison.OrdinalIgnoreCase));
            var here = Assert.Single(torch, u => u.Level == name);
            Assert.Equal(listed, here.Count);
            Assert.Equal("объект", here.How);
        }
        // exanima01 keeps no TorchA02 of its own: the start torch comes from the game's code (RESEARCH.md §4.11)
        Assert.DoesNotContain(torch, u => u.Level == "exanima01");
        Assert.Empty(usage.Of(new AssetPath("Objects.rpk", "no_such_model_here")));
    }
}
