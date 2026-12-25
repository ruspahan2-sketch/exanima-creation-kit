namespace Eck.Editor.Ui;

/// <summary>
/// What the library calls the game's doors, chests and mechanisms (0.9.50): a word of the user's language over the game's own name
/// («Рычаг / Lever A01»). The game has no names for most of them, only the developers' ones.
/// </summary>
public static class TileNames
{
    /// <summary>A door by its name: «PortCullis UWA» — a gate that runs aside, «Pit Door» — a trap in the floor…</summary>
    public static string Door(string name) =>
        Has(name, "portcullis") ? "Решётка"
        : Has(name, "secret") ? "Тайная дверь"
        : Has(name, "pit door", "trapdoor") ? "Люк"
        : Has(name, "prison", "gate cell", "firecell") ? "Решётка камеры"
        : Has(name, "gate") ? "Ворота"
        : Has(name, "doorarch") ? "Арка с дверью"
        : "Дверь";

    private static readonly Dictionary<string, string> Chests = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Box"] = "Шкатулка", ["Bundle"] = "Узел", ["Cabinet"] = "Шкаф", ["Carrier"] = "Заплечный короб", ["Case"] = "Футляр", ["Chest"] = "Сундук",
        ["Chest of drawers"] = "Комод", ["Counter"] = "Прилавок", ["Cupboard"] = "Буфет", ["Desk"] = "Стол", ["Drawer"] = "Ящик", ["Latrine"] = "Отхожее место",
        ["Pouch"] = "Мешочек", ["Purse"] = "Кошель", ["Reinforced Chest"] = "Окованный сундук", ["Satchel"] = "Сумка", ["Stone Chest"] = "Каменный сундук",
        ["Storage"] = "Хранилище", ["Strongbox"] = "Сейф", ["Trunk"] = "Сундук", ["Wardrobe"] = "Гардероб", ["Wicker Chest"] = "Корзина", ["Workbench"] = "Верстак",
    };

    /// <summary>A chest by its title in the game («Chest of drawers»).</summary>
    public static string Chest(string? title) => title != null && Chests.TryGetValue(title.Trim(), out var word) ? word : "Хранилище";

    /// <summary>A mechanism by what it is (<see cref="Eck.Core.Levels.LevelObjects.MechanismText"/>), its name and title; and its place in the section: what is linked first.</summary>
    public static (string Word, int Order) Mechanism(string what, string name, string? title) => what switch
    {
        "рычаг" => ("Рычаг", 0),
        "нажимная плита" => ("Плита", 1),
        "кнопка" => ("Кнопка", 2),
        "тайный рычажок" => ("Тайный рычаг", 3),
        "лампа с выключателем" => ("Лампа", 4),
        "огонь, горит всегда" => ("Огонь", 5),
        "огонь по сигналу" => ("Огонь по сигналу", 6),
        "электричество по сигналу" => ("Молния", 7),
        "люк или приставная лестница" => (Has(name, "ladder") ? "Лестница" : "Люк", 8),
        "ключ" => ("Ключ", 9),
        "кристалл силы" => ("Кристалл", 10),
        "телепорт" => ("Телепорт", 11),
        "надпись по щелчку" => ("Печать", 12),
        "компас" => ("Компас", 13),
        "расходуемый предмет" => (title switch { "Bottle" => "Эликсир", "Brush" => "Щётка", "Jar" => "Мазь", "Orb" => "Сфера починки", _ => "Прибор" }, 14),
        _ => ("Прибор", 15),
    };

    private static bool Has(string name, params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
}
