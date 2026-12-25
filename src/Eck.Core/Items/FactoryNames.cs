using Eck.Core.Characters;

namespace Eck.Core.Items;

/// <summary>What the slots, the groups and the materials of the game's assembled weapons are called in the editor (0.9.47).</summary>
public static class FactoryNames
{
    private static readonly Dictionary<string, string> Slots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bar"] = "Брус", ["BHook"] = "Крюк сзади", ["Blade"] = "Клинок", ["Body"] = "Основа", ["Bolt"] = "Болт", ["Boss"] = "Умбон",
        ["Bossrim"] = "Кромка умбона", ["Cap"] = "Наконечник", ["Club"] = "Дубина", ["Core"] = "Сердечник", ["Face"] = "Лицевая сторона",
        ["Ferrel"] = "Обойма", ["Front"] = "Передняя часть", ["Fuller"] = "Дол", ["Grip"] = "Рукоять", ["Guard"] = "Гарда",
        ["Guard F"] = "Кольцо гарды", ["Haft"] = "Древко", ["Haft L"] = "Древко, низ", ["Haft T"] = "Древко, верх", ["Haft Mtl"] = "Древко (металл)",
        ["Handle"] = "Ручка", ["Head"] = "Боевая часть", ["Head / Cap"] = "Конец", ["Holes"] = "Отверстия", ["Langets"] = "Боковые накладки",
        ["Mid"] = "Середина", ["Nagel"] = "Нагель", ["Neck"] = "Шейка", ["Pommel"] = "Навершие", ["Queue"] = "Подток", ["Rear"] = "Обратная сторона",
        ["Ricasso"] = "Рикассо", ["Rim"] = "Кромка", ["Rings"] = "Кольца", ["Spike"] = "Шип", ["Spike B"] = "Шип сзади", ["SpikeB"] = "Шип сзади",
        ["Spike T"] = "Шип сверху", ["Spikes"] = "Шипы", ["Sword"] = "Меч", ["Top"] = "Верх", ["Wing"] = "Крылья",
    };

    private static readonly Dictionary<string, string> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Assembly"] = "Оправа", ["Blade"] = "Клинок", ["Brass"] = "Латунь", ["Cloth"] = "Ткань", ["Cloth1"] = "Ткань 1", ["Cloth2"] = "Ткань 2",
        ["Custom"] = "Отделка", ["Gem"] = "Камень", ["Gemstone"] = "Камень", ["Grip"] = "Рукоять", ["Grip 2"] = "Рукоять 2", ["Grip 3"] = "Рукоять 3",
        ["Haft"] = "Древко", ["Hide"] = "Кожа", ["Metal"] = "Металл", ["Ornament"] = "Украшение", ["Wood"] = "Дерево",
    };

    /// <summary>A slot's name; one the kit does not know — as the recipe has it.</summary>
    public static string Slot(string name) => Slots.GetValueOrDefault(name.Trim(), name);
    public static string Group(string name) => Groups.GetValueOrDefault(name.Trim(), name);

    /// <summary>
    /// The materials offered for a layer: every look once (10 and 15 repeat 9 and 13); the stone needs a surface of its
    /// own in the game (it is seen through), so only where it is now. <paramref name="now"/> — the one the layer has.
    /// </summary>
    public static List<(int Id, string Name)> Materials(int now) =>
        ProcMaterials.All.Values.Where(m => m.Id == now || m.Id is not (10 or 15 or 23)).OrderBy(m => m.Id).Select(m => (m.Id, m.Name)).ToList();
}
