using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Xunit;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The Russian words of the game's things (0.9.54): the lists are looked through by them.</summary>
public class ItemWordsTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Helmet", "Barbute A", "Barbute_A", "Шлем")]
    [InlineData("Leather Boots", null, null, "Кожаные сапоги")]
    [InlineData("Rusty Mallet", null, null, "Ржавая киянка")]
    [InlineData("Two-handed Sword", null, null, "Двуручный меч")]
    [InlineData("Short Spear", null, null, "Короткое копьё")]
    [InlineData("Plate Leggings", null, null, "Латы для ног")]
    [InlineData("Breastplate", "OgreArmr Ma", "OgArAArmour", "Нагрудник огра")]
    [InlineData("Ogre Hammer", null, null, "Молот огра")]
    [InlineData("Cartographer", null, null, null)]
    [InlineData(null, "", null, null)]
    public void A_thing_is_called_by_its_word(string? title, string? name, string? model, string? word) => Assert.Equal(word, ItemWords.Of(title, name, model));

    [SkippableFact]
    public void Nearly_all_that_is_worn_and_held_has_a_word_and_a_group()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var worn = LevelObjects.GlobalTemplates(globals, LevelObjectKind.Apparel);
        var held = LevelObjects.GlobalTemplates(globals, LevelObjectKind.Weapon, LevelObjectKind.Shield);
        string? Word(LevelObjects.ItemTemplate t) => ItemWords.Of(t.Title, t.Name, globals.Database.Model(t.Ref));
        var none = worn.Concat(held).Where(t => Word(t) == null).ToList();
        output.WriteLine($"{worn.Count} worn, {held.Count} held; without a word {none.Count}: {string.Join("; ", none.Select(t => $"{t.Title}/{t.Name}").Distinct())}");
        output.WriteLine(string.Join("; ", worn.Concat(held).Select(Word).Where(w => w != null).GroupBy(w => w).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}")));
        Assert.True(none.Count < 40, $"{none.Count}");

        // every garment is in a group; the eleven of the ogre are his, and nobody else's
        var cut = worn.Select(t => (Thing: t, Part: Apparel.Read(globals.Database.Part(t.Ref, RdbPart.Apparel))!)).Where(x => x.Part != null).ToList();
        Assert.All(cut, x => Assert.NotNull(ItemWords.WornGroup(x.Thing.Title, x.Thing.Name, x.Part)));
        output.WriteLine(string.Join(", ", cut.GroupBy(x => ItemWords.WornGroup(x.Thing.Title, x.Thing.Name, x.Part)).Select(g => $"{g.Key} {g.Count()}")));
        var ogre = cut.Where(x => ItemWords.Fits(ItemWords.OgreRace, x.Thing.Title, x.Thing.Name, x.Part.Model)).ToList();
        output.WriteLine(string.Join(", ", ogre.Select(x => $"{x.Thing.Title} {x.Part.Model}")));
        Assert.Contains(ogre, x => x.Part.Model == "OgArAGaunt");
        Assert.All(ogre, x => Assert.StartsWith("OgAr", x.Part.Model));
        Assert.All(ogre, x => Assert.False(ItemWords.Fits(1, x.Thing.Title, x.Thing.Name, x.Part.Model)));
    }
}
