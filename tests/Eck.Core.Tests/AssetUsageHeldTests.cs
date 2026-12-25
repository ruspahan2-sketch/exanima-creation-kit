using Eck.Core.Assets;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Dependency search (0.9.30, ТЗ §12.1): things in storages and with creatures, who uses a sound.</summary>
public sealed class AssetUsageHeldTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Things_in_storages_and_with_creatures_and_the_users_of_sounds_are_found()
    {
        using var game = GameData.Open(RealGame.Require());
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var usage = AssetUsage.Build(game);
        output.WriteLine($"{sw.ElapsedMilliseconds} мс; уровней {usage.Levels}, хранилищ {usage.Storages}, существ {usage.Creatures}, вещей {usage.HeldModels.Count}");
        // every placed storage (as ContainerDoorTests counts them) and every creature of the levels' own bases
        Assert.Equal(1282, usage.Storages);
        Assert.Equal(477, usage.Creatures);

        // most storages hold loot tables: the game rolls a random thing in their place
        var loot = usage.Held(new AssetPath("Objects.rpk", "droptable"));
        Assert.Contains(loot, u => u is { Level: "exanima07", How: AssetUsage.InStorage, Count: 973 });
        var lootText = usage.ModelText(new AssetPath("Objects.rpk", "droptable"));
        output.WriteLine(lootText);
        Assert.Contains("лежит в хранилищах", lootText);
        Assert.Contains("таблиц добычи", lootText);

        // clothes the creatures wear; a crystal both in storages and with creatures
        Assert.Contains(usage.Held(new AssetPath("Objects.rpk", "Trouser_A.rfc")), u => u is { Level: "exanima01", How: AssetUsage.OnCreature, Count: 30 });
        var crystal = usage.Held(new AssetPath("Objects.rpk", "PowerCrystalA"));
        Assert.Contains(crystal, u => u is { Level: "exanima06", How: AssetUsage.OnCreature, Count: 46 });
        Assert.Contains(crystal, u => u is { Level: "exanima05", How: AssetUsage.InStorage, Count: 5 });
        Assert.Equal(AssetUsage.InStorage, crystal[0].How);
        var crystalText = usage.ModelText(new AssetPath("Objects.rpk", "PowerCrystalA"));
        output.WriteLine(crystalText);
        Assert.Contains("у существ (в руках, надето, в сумке)", crystalText);

        // the torch: placed only, the old text kept
        var torch = usage.ModelText(new AssetPath("Objects.rpk", "TorchA02.rfc"));
        Assert.StartsWith("объект: 7 из 29 уровней, всего 10 раз — arena3 ×2", torch);
        Assert.StartsWith("Ни в одном из 29 уровней", usage.ModelText(new AssetPath("Objects.rpk", "no_such_model_here")));

        // sounds
        string Sound(string name)
        {
            var text = usage.SoundText(new AssetPath("Sound.rpk", name));
            output.WriteLine($"{name}: {text}");
            return text;
        }
        var sword = Sound("wh_sworda01.wav");
        Assert.StartsWith("Набор звуков удара WH_SwordA (значение поля «Звук удара» 0): у 74 шаблонов", sword);
        Assert.Contains("Falchion A", sword);
        Assert.Contains("1 или 4", Sound("wh_macema02.wav"));
        Assert.Contains("не стоит ни у одного шаблона", Sound("wh_clawsl01.wav"));
        Assert.Contains("в таблице наборов звуков удара оружия его нет", Sound("wh_haftwooda01.wav"));
        Assert.Contains("«камень (stn)»", Sound("stncol01.wav"));
        Assert.Contains("PARTIALLY VERIFIED", Sound("glsscol02.wav"));
        var voice = Sound("vhm01_grunts01.wav");
        Assert.Contains("vi01 ×440", voice);
        Assert.Contains("UNKNOWN", voice);
        Assert.Contains("код игры", Sound("stpwet2.wav"));
    }
}
