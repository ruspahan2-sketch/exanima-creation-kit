using System.Buffers.Binary;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;

namespace Eck.Core.Items;

/// <summary>
/// What a thing of the game is called in Russian (0.9.54): the game has 48 different things with the name «Helmet» and no Russian names, so a list of
/// them could not be looked through. The words are the kit's own, made of the game's titles; the game itself is not changed by them.
/// </summary>
public static class ItemWords
{
    /// <summary>The groups the lists of things are cut by.</summary>
    public const string Head = "Голова", Torso = "Торс", Arms = "Руки", Hands = "Кисти", Legs = "Ноги", Feet = "Обувь",
        Swords = "Мечи", Knives = "Ножи", Axes = "Топоры", Blunt = "Булавы и молоты", Poles = "Древковое", Shields = "Щиты", Tools = "Утварь";

    /// <summary>The groups of what is worn, from the head down; of what is held.</summary>
    public static IReadOnlyList<string> WornGroups { get; } = [Head, Torso, Arms, Hands, Legs, Feet];
    public static IReadOnlyList<string> HeldGroups { get; } = [Swords, Knives, Axes, Blunt, Poles, Shields, Tools];

    private const char M = 'м', F = 'ж', N = 'с', P = 'п';

    private sealed record Noun(string English, string Russian, char Form, string Group);

    // the longest phrase at the end of the title is taken; the words before it are adjectives
    private static readonly Noun[] Nouns = new Noun[]
    {
        // on the head
        new("helmet", "Шлем", M, Head), new("helm", "Шлем", M, Head), new("arming cap", "Подшлемник", M, Head), new("cap", "Шапка", F, Head), new("hat", "Шляпа", F, Head),
        new("coif", "Капюшон", M, Head), new("bevor", "Бувигер", M, Head), new("mask", "Маска", F, Head), new("kerchief", "Платок", M, Head), new("stage crown", "Сценическая корона", F, Head),
        new("crown", "Корона", F, Head), new("optics", "Очки", P, Head), new("pendant", "Подвеска", F, Torso),
        // on the body
        new("breastplate", "Нагрудник", M, Torso), new("cuirass", "Кираса", F, Torso), new("brigandine", "Бригандина", F, Torso), new("armour", "Доспех", M, Torso), new("ogrearmr", "Доспех", M, Torso), new("arming jack", "Стёганка", F, Torso),
        new("gambeson", "Гамбезон", M, Torso), new("pourpoint", "Пурпуэн", M, Torso), new("doublet", "Дублет", M, Torso), new("chain shirt", "Кольчуга", F, Torso), new("mail shirt", "Кольчуга", F, Torso),
        new("shirt", "Рубаха", F, Torso), new("tunic", "Туника", F, Torso), new("vest", "Жилет", M, Torso), new("waistcoat", "Жилет", M, Torso), new("jacket", "Куртка", F, Torso),
        new("buff leather coat", "Кожаный колет", M, Torso), new("coat", "Кафтан", M, Torso), new("belt", "Пояс", M, Torso), new("sash", "Кушак", M, Torso),
        // on the arms and the hands
        new("arm harness", "Наручи с налокотниками", P, Arms), new("vambraces", "Наручи", P, Arms), new("rerebraces", "Наплечья", P, Arms), new("couters", "Налокотники", P, Arms),
        new("spaulders", "Наплечники", P, Arms), new("pauldrons", "Наплечники", P, Arms), new("bracelet", "Браслет", M, Arms), new("gauntlets", "Рукавицы", P, Hands),
        new("pugilist's gloves", "Перчатки кулачного бойца", P, Hands), new("gloves", "Перчатки", P, Hands), new("mitts", "Рукавицы", P, Hands),
        // on the legs
        new("cuisses", "Набедренники", P, Legs), new("greaves", "Поножи", P, Legs), new("leggings", "Штаны", P, Legs), new("plate leggings", "Латы для ног", P, Legs), new("trousers", "Штаны", P, Legs),
        new("hose", "Чулки", P, Legs), new("thigh boots", "Ботфорты", P, Feet), new("boots", "Сапоги", P, Feet), new("shoes", "Башмаки", P, Feet), new("sandals", "Сандалии", P, Feet),
        new("sabatons", "Сабатоны", P, Feet),
        // blades
        new("greatsword", "Большой двуручный меч", M, Swords), new("longsword", "Длинный меч", M, Swords), new("shortsword", "Короткий меч", M, Swords), new("stage sword", "Сценический меч", M, Swords),
        new("sword", "Меч", M, Swords), new("grand falchion", "Большой фальшион", M, Swords), new("falchion", "Фальшион", M, Swords), new("dagger", "Кинжал", M, Knives), new("knife", "Нож", M, Knives),
        new("cleaver", "Тесак", M, Knives), new("sickle", "Серп", M, Knives),
        // axes, blunt
        new("great axe", "Секира", F, Axes), new("battle axe", "Боевой топор", M, Axes), new("throwing axe", "Метательный топор", M, Axes), new("hatchet", "Топорик", M, Axes),
        new("pick axe", "Кирка", F, Axes), new("pickaxe", "Кирка", F, Axes), new("axe", "Топор", M, Axes), new("war hammer", "Боевой молот", M, Blunt), new("sledgehammer", "Кувалда", F, Blunt),
        new("cobbler's hammer", "Сапожный молоток", M, Blunt), new("blacksmith's hammer", "Кузнечный молот", M, Blunt), new("hammer", "Молот", M, Blunt), new("maul", "Кувалда", F, Blunt),
        new("mallet", "Киянка", F, Blunt), new("flanged mace", "Шестопёр", M, Blunt), new("spiked mace", "Моргенштерн", M, Blunt), new("bar mace", "Палица", F, Blunt), new("mace", "Булава", F, Blunt),
        new("juggling club", "Жонглёрская булава", F, Blunt), new("club", "Дубина", F, Blunt), new("spkclub", "Шипастая дубина", F, Blunt), new("cudgel", "Дубинка", F, Blunt), new("baton", "Дубинка", F, Blunt), new("flail", "Цеп", M, Blunt),
        // on a pole
        new("pole axe", "Полэкс", M, Poles), new("pole hammer", "Молот на древке", M, Poles), new("halberd", "Алебарда", F, Poles), new("bardiche", "Бердыш", M, Poles), new("billhook", "Багор-билль", M, Poles),
        new("guisarme", "Гизарма", F, Poles), new("glaive", "Глефа", F, Poles), new("voulge", "Вульж", M, Poles), new("spetum", "Спетум", M, Poles), new("spear", "Копьё", N, Poles), new("awl pike", "Пика", F, Poles),
        new("pitchfork", "Вилы", P, Poles), new("quarterstaff", "Боевой шест", M, Poles),
        // shields
        new("heater shield", "Треугольный щит", M, Shields), new("round shield", "Круглый щит", M, Shields), new("kite shield", "Каплевидный щит", M, Shields), new("square shield", "Квадратный щит", M, Shields),
        new("buckler", "Баклер", M, Shields), new("shield", "Щит", M, Shields),
        // whatever comes to hand
        new("torch", "Факел", M, Tools), new("candle holder", "Подсвечник", M, Tools), new("chisel", "Долото", N, Tools), new("surgical tool", "Инструмент хирурга", M, Tools), new("tailoring tool", "Инструмент портного", M, Tools),
        new("carpentry tool", "Инструмент плотника", M, Tools), new("tailoring knife", "Нож портного", M, Knives), new("carpentry knife", "Нож плотника", M, Knives), new("wood debris", "Обломок дерева", M, Tools),
        new("bar", "Прут", M, Tools), new("cage bar", "Прут решётки", M, Tools), new("pestle", "Пестик", M, Tools), new("pan", "Сковорода", F, Tools), new("pan lid", "Крышка", F, Shields), new("barrel lid", "Крышка бочки", F, Shields),
        new("hole puncher", "Пробойник", M, Tools), new("broom", "Метла", F, Tools), new("walking stick", "Трость", F, Tools), new("shackles", "Кандалы", P, Tools), new("shovel", "Лопата", F, Tools),
        new("fireplace shovel", "Каминный совок", M, Tools), new("hook", "Крюк", M, Tools), new("fork", "Вилка", F, Tools), new("stake", "Кол", M, Tools), new("trowel", "Мастерок", M, Tools), new("scraper", "Скребок", M, Tools),
        new("sceptre", "Скипетр", M, Tools), new("rake", "Грабли", P, Tools), new("rolling pin", "Скалка", F, Tools), new("rod", "Жезл", M, Tools), new("prosthetic leg", "Деревянная нога", F, Tools),
        new("musical instrument", "Музыкальный инструмент", M, Tools), new("crutch", "Костыль", M, Tools), new("ladel", "Половник", M, Tools), new("hand saw", "Пила", F, Tools), new("hand mirror", "Зеркальце", N, Tools),
        new("hair brush", "Щётка для волос", F, Tools), new("brush", "Щётка", F, Tools), new("fire poker", "Кочерга", F, Tools), new("dolly", "Правило кузнеца", N, Tools), new("book", "Книга", F, Tools), new("bedpan", "Судно", N, Tools),
        // carried
        new("key", "Ключ", M, Tools), new("bottle", "Бутылка", F, Tools), new("orb", "Сфера", F, Tools), new("jar", "Банка", F, Tools), new("letter", "Письмо", N, Tools), new("note", "Записка", F, Tools), new("journal", "Дневник", M, Tools),
        new("map", "Карта", F, Tools), new("compass", "Компас", M, Tools), new("coin", "Монета", F, Tools), new("coins", "Монеты", P, Tools), new("ring", "Кольцо", N, Tools), new("candle", "Свеча", F, Tools), new("lamp", "Лампа", F, Tools),
        new("sack", "Мешок", M, Tools), new("bag", "Сумка", F, Tools), new("backpack", "Заплечный мешок", M, Tools), new("satchel", "Сумка", F, Tools), new("pouch", "Мешочек", M, Tools), new("scroll", "Свиток", M, Tools),
    }.OrderByDescending(n => n.English.Length).ToArray();

    /// <summary>An adjective in its four forms: он, она, оно, они.</summary>
    private static readonly Dictionary<string, string[]> Adjectives = new(StringComparer.OrdinalIgnoreCase)
    {
        ["leather"] = Hard("кожан"), ["plate"] = Hard("латн"), ["mail"] = Hard("кольчужн"), ["cloth"] = Hard("тканев"), ["padded"] = Hard("стёган"), ["quilted"] = Hard("стёган"), ["lamellar"] = Hard("ламеллярн"),
        ["splint"] = Hard("шинн"), ["silk"] = Hard("шёлков"), ["suede"] = Hard("замшев"), ["velvet"] = Hard("бархатн"), ["rusty"] = Hard("ржав"), ["wooden"] = Hard("деревянн"), ["metal"] = Hard("железн"),
        ["spiked"] = Hard("шипаст"), ["two-handed"] = Hard("двуручн"), ["round"] = Hard("кругл"), ["long"] = Hard("длинн"),
        ["large"] = ["большой", "большая", "большое", "большие"], ["short"] = ["короткий", "короткая", "короткое", "короткие"], ["heavy"] = ["тяжёлый", "тяжёлая", "тяжёлое", "тяжёлые"],
    };

    private static string[] Hard(string stem) => [stem + "ый", stem + "ая", stem + "ое", stem + "ые"];

    /// <summary>«Кожаные сапоги», «Ржавый молот огра»; null — the kit has no word for it.</summary>
    public static string? Of(string? title, string? name = null, string? model = null)
    {
        // (in English the game's own titles are the words)
        if (Language.Tongue.English || Find(title) is not { } found && (found = Find(name)!) == null)
            return null;
        var (noun, before) = (found.Noun, found.Before);
        int form = noun.Form switch { M => 0, F => 1, N => 2, _ => 3 };
        var words = before.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Adjectives.GetValueOrDefault(w)?[form]).Where(w => w != null).ToList();
        // «Железный железный» does not happen; «Кольчужная кольчуга» would
        string all = words.Count == 0 ? noun.Russian : char.ToUpper(words[0]![0]) + string.Join(' ', words)[1..] + " " + char.ToLower(noun.Russian[0]) + noun.Russian[1..];
        return OgreMade(title, name, model) ? all + " огра" : all;
    }

    /// <summary>The group of a thing held in a hand, by its name («Мечи»); null — no word for it.</summary>
    public static string? GroupOf(string? title, string? name = null) => (Find(title) ?? Find(name))?.Noun.Group;

    private sealed record Found(Noun Noun, string Before);

    private static Found? Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim().ToLowerInvariant().Replace('_', ' ');
        foreach (var n in Nouns)
        {
            int at = t.IndexOf(n.English, StringComparison.Ordinal);
            // a whole word, not «cap» of «cape»
            while (at >= 0 && (at > 0 && char.IsLetter(t[at - 1]) || at + n.English.Length < t.Length && char.IsLetter(t[at + n.English.Length])))
                at = t.IndexOf(n.English, at + 1, StringComparison.Ordinal);
            if (at >= 0)
                return new Found(n, t[..at]);
        }
        return null;
    }

    /// <summary>Made for the body of an ogre: its armour is eleven models of its own, «OgAr…» (the record has no other sign), its weapons say it in the name.</summary>
    public static bool OgreMade(string? title, string? name, string? model) =>
        model?.StartsWith("OgAr", StringComparison.OrdinalIgnoreCase) == true || Starts(title) || Starts(name);

    private static bool Starts(string? s) => s != null && (s.StartsWith("Ogre", StringComparison.OrdinalIgnoreCase) || s.StartsWith("OGA ", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a garment sits on the body of a race: the ogre's — on an ogre, the others — on everybody else.</summary>
    public static bool Fits(int race, string? title, string? name, string? model) => OgreMade(title, name, model) == (race == OgreRace);

    public const int OgreRace = 4;

    /// <summary>Where a garment is worn by the pieces it has (body parts 1…18, <see cref="Apparel"/>), the groups from the head down: «Торс», «Руки».</summary>
    public static IReadOnlyList<string> Zones(Apparel a)
    {
        bool Any(params int[] parts) => parts.Any(p => a.Pieces[p] != 0);
        var list = new List<string>();
        // a long coat hangs over the thighs, a shirt has cuffs: what a thing is for is where it protects or, a small one, where it lies
        if (Any(10)) list.Add(Head);
        if (Any(8, 9)) list.Add(Torso);
        if (Any(11, 12, 13, 14, 15, 16)) list.Add(Arms);
        if (Any(17, 18)) list.Add(Hands);
        if (Any(2, 3, 5, 6)) list.Add(Legs);
        if (Any(4, 7)) list.Add(Feet);
        return list;
    }

    /// <summary>The group a garment is looked for in: by its word, else the first of its <see cref="Zones"/>; null — it has no pieces.</summary>
    public static string? WornGroup(string? title, string? name, Apparel a)
    {
        var zones = Zones(a);
        return GroupOf(title, name) is { } g && WornGroups.Contains(g) && zones.Contains(g) ? g : zones.FirstOrDefault();
    }

    /// <summary>What it is made of: «сталь доспеха, кожа».</summary>
    public static string Stuff(Apparel a) =>
        string.Join(", ", a.Layers.Select(l => ProcMaterials.All.TryGetValue(l.Material, out var m) ? m.Name.TrimEnd(' ', '1', '2') : "").Where(s => s.Length > 0).Distinct().Take(2));

    /// <summary>How much of a blow a garment takes on the whole, by its four numbers (0…100); null — it is not a garment.</summary>
    public static int? Protection(byte[]? part) => part == null || part.Length < ItemStats.ApparelPartSize ? null
        : (int)MathF.Round((part[0x1A0] + part[0x1A1] + part[0x1A2] + part[0x1A3]) / 4f);
}
