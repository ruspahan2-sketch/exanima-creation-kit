using System.Buffers.Binary;
using Eck.Core.Formats.Rdb;

namespace Eck.Core.Items;

/// <summary>How a stored number is shown to the user.</summary>
public enum ItemStatKind
{
    /// <summary>The byte (or u16) as it is.</summary>
    Number,

    /// <summary>A byte where 127 means zero: shown as byte − 127.</summary>
    Bias,

    /// <summary>The value u16: low 14 bits × {1, 12, 144, 1440} by bits 14–15 (FUN_100101740 / encoder FUN_1001016d0); shown in the smallest coins.</summary>
    Money,

    /// <summary>A byte chosen from a list (<see cref="ItemStat.Choices"/>).</summary>
    Choice,
}

/// <summary>
/// One number of an item record of <c>objdb.rdb</c> that the editor offers: the part it lives in, where, how wide,
/// how it is shown and its range in shown units. Research: work/research/r7/REPORT.md, docs/ITEMS.md.
/// </summary>
public sealed record ItemStat(string Key, uint Part, int Offset, int Size, string Label, string Tip, ItemStatKind Kind = ItemStatKind.Number,
    int Min = 0, int Max = 255, IReadOnlyList<string>? Choices = null)
{
    /// <summary>The group the field is shown in.</summary>
    public string Group => IsBodyPart ? "Что закрывает на теле, %" : Part switch
    {
        RdbPart.Weapon => "Оружие",
        RdbPart.Apparel => "Одежда и броня",
        RdbPart.Shield => "Щит",
        _ => "Предмет",
    };

    /// <summary>How much of a part of the body a garment covers (0.9.49).</summary>
    public bool IsBodyPart => Key.StartsWith("part_", StringComparison.Ordinal);

    /// <summary>Only for a weapon that can be turned round (+58 ≠ 0): its second strike zone.</summary>
    public bool NeedsFlip => Key.StartsWith("flip_", StringComparison.Ordinal);

    /// <summary>The stored number as the user sees it.</summary>
    public int Shown(int raw) => Kind switch
    {
        ItemStatKind.Bias => raw - 127,
        ItemStatKind.Money => ItemStats.DecodeMoney(raw),
        _ => raw,
    };

    /// <summary>The number to store for a shown one (money: the nearest the game can hold).</summary>
    public int Raw(int shown) => Kind switch
    {
        ItemStatKind.Bias => shown + 127,
        ItemStatKind.Money => ItemStats.EncodeMoney(shown),
        _ => shown,
    };

    /// <summary>A shown number as the game will hold it (money rounds to its multiplier).</summary>
    public int Normalize(int shown) => Shown(Raw(shown));
}

/// <summary>
/// The editable numbers of item records. Offsets of the stats — after the community loader Hearth (MIT,
/// external/thirdparty/Hearth_Loader/src/content.c) and checked in the game's code by research r7
/// (work/research/r7/REPORT.md: tooltip FUN_10010c230 / FUN_10010c9e0 / FUN_10010d160, combat FUN_100165ad0, scaling
/// FUN_1001efad0 / FUN_1001ef7c0). Weapon part 96 bytes in all 208 weapons, apparel 548 in all 388, shield 80.
/// </summary>
public static class ItemStats
{
    public const int WeaponPartSize = 96;
    public const int ApparelPartSize = 548;
    public const int ShieldPartSize = 80;
    public const int FlipZoneAt = 58;

    /// <summary>The largest value the game can hold: 16 383 × 1440.</summary>
    public const int MoneyMax = 0x3FFF * 1440;

    private static readonly int[] Multipliers = [1, 12, 144, 1440];

    public static readonly IReadOnlyList<string> HitSounds =
    [
        "0 — меч (WH_SwordA)", "1 — булава (WH_MaceMA)", "2 — топор (WH_AxeA)", "3 — дубина (WH_ClubMW)",
        "4 — булава, второй (WH_MaceMA)", "5 — дубина, второй (WH_ClubMW)", "6 — дерево (WH_WoodA)", "7 — когти (WH_ClawsL)",
    ];

    private const string Damage = "игра обрезает урон до 160; у оружия из деталей («@» в модели) это основа: игра прибавит бонусы деталей и умножит на качество";
    private const string ForNew = "для новых копий предмета: у уже созданных (в сохранении) своё число";

    /// <summary>The parts of the body in the order they are shown: the names, the numbers of the right (or only) and the left one (the pieces of humanbase.rfc).</summary>
    public static readonly IReadOnlyList<(string Title, int Right, int Left)> BodyParts =
    [
        ("Голова", 10, 0), ("Грудь", 9, 0), ("Живот", 8, 0), ("Таз", 1, 0), ("Плечи", 11, 14), ("Руки выше локтя", 12, 15), ("Предплечья", 13, 16), ("Кисти", 17, 18),
        ("Бёдра", 2, 5), ("Голени", 3, 6), ("Ступни", 4, 7),
    ];

    /// <summary>Offset of the covers in the apparel part: u32 per cent for body parts 1…20 (18 are used).</summary>
    public const int CoversAt = 336;

    /// <summary>
    /// How much of each part of the body a garment covers: u32, per cent. The game takes it as the chance that a blow there meets
    /// the garment's protection, layer over layer [VERIFIED: code FUN_1000eca40, char part +0x6a8].
    /// </summary>
    private static IEnumerable<ItemStat> Covers()
    {
        foreach (var (title, right, left) in BodyParts)
        {
            yield return Cover(right, left == 0 ? title : $"{title}: правая сторона");
            if (left != 0)
                yield return Cover(left, $"{title}: левая сторона");
        }
        static ItemStat Cover(int part, string title) => new($"part_{part}", RdbPart.Apparel, CoversAt + 4 * (part - 1), 4, title,
            "0 — открыто, 100 — закрыто целиком: с такой вероятностью удар сюда встретит защиту вещи", Max: 100);
    }

    public static readonly IReadOnlyList<ItemStat> All =
    [
        new("value", RdbPart.Item, 30, 2, "Цена (в мелких монетах)",
            "Монеты 1 : 12 : 144. Игра хранит 14 бит числа и множитель ×1, ×12, ×144 или ×1440: большое число округлится до кратного; " +
            "цену при продаже игра считает от этой с учётом износа", ItemStatKind.Money, 0, MoneyMax),

        new("load", RdbPart.Item, 28, 1, "Тяжесть ноши",
            "Сколько вещь занимает из того, что человек может унести: кинжал 5, меч 20, большой меч 40, щит 30, нагрудник 40. Обычный человек несёт 400, хилый — 240, крупный — 600"),
        new("weight", RdbPart.Weapon, 48, 1, "Вес (weight)", "0…100; игра делит на 100 (не килограммы: кинжал 15, меч 50, молот 85)", Max: 100),
        new("balance", RdbPart.Weapon, 49, 1, "Баланс (balance)", "0…100; чем больше, тем меньше удар от веса", Max: 100),
        new("impact", RdbPart.Weapon, 50, 1, "Поправка удара (impact)",
            "0 — без поправки; удар = 0,6·(1 − баланс/100) + 0,4·вес/100 + 0,1 + поправка/100", ItemStatKind.Bias, -127, 128),
        new("thrust", RdbPart.Weapon, 51, 1, "Укол (thrust)", "Урон уколом; " + Damage, Max: 160),
        new("slash", RdbPart.Weapon, 55, 1, "Рубящий (slash)", "Рубящий урон; " + Damage, Max: 160),
        new("crush", RdbPart.Weapon, 56, 1, "Дробящий (crush)", "Дробящий урон; " + Damage, Max: 160),
        new("pierce", RdbPart.Weapon, 57, 1, "Колющий (pierce)", "Колющий урон; " + Damage, Max: 160),
        new("flip_slash", RdbPart.Weapon, 61, 1, "Обратной стороной: рубящий", "Урон, когда оружие перевёрнуто («Flip weapon»); " + Damage, Max: 160),
        new("flip_crush", RdbPart.Weapon, 62, 1, "Обратной стороной: дробящий", "Урон, когда оружие перевёрнуто; " + Damage, Max: 160),
        new("flip_pierce", RdbPart.Weapon, 63, 1, "Обратной стороной: колющий", "Урон, когда оружие перевёрнуто; " + Damage, Max: 160),
        new("sound", RdbPart.Weapon, 65, 1, "Звук удара", "Набор звуков попадания (таблица игры 0x1002babf0)", ItemStatKind.Choice, 0, 7, HitSounds),
        new("quality", RdbPart.Weapon, 12, 1, "Качество (quality)",
            "0…255, в процентах — число/2,55: 128 — «mediocre», 159 — «fairly well made», 191 — «well made», 223 — «extremely well made»; " + ForNew),
        new("wear", RdbPart.Weapon, 13, 1, "Износ (wear)", "0 — новое, 64 — «in good condition», 255 — изношено до предела; " + ForNew),

        new("a_impact", RdbPart.Apparel, 416, 1, "Защита: удар (impact)", "Игра обрезает до 160 и умножает на качество", Max: 160),
        new("a_slash", RdbPart.Apparel, 417, 1, "Защита: рубящий (slash)", "Игра обрезает до 160 и умножает на качество", Max: 160),
        new("a_crush", RdbPart.Apparel, 418, 1, "Защита: дробящий (crush)", "Игра обрезает до 160 и умножает на качество", Max: 160),
        new("a_pierce", RdbPart.Apparel, 419, 1, "Защита: колющий (pierce)", "Игра обрезает до 160 и умножает на качество", Max: 160),
        new("coverage", RdbPart.Apparel, 420, 1, "Покрытие (coverage)", "Первая полоса подсказки одежды; игра умножает на (0,7 + 0,3·качество)"),
        new("encumbrance", RdbPart.Apparel, 421, 1, "Нагрузка (encumbrance)", "Насколько стесняет; игра показывает от 6 до 160", Max: 160),
        new("a_quality", RdbPart.Apparel, 432, 1, "Качество (quality)", "0…255, в процентах — число/2,55; " + ForNew),
        new("a_wear", RdbPart.Apparel, 433, 1, "Износ (wear)", "0 — новое; " + ForNew),
        .. Covers(),

        new("s_weight", RdbPart.Shield, 4, 1, "Вес (weight)", "0…100; игра делит на 100", Max: 100),
        new("s_impact", RdbPart.Shield, 5, 1, "Удар (impact)", "Полоса «Impact» подсказки щита (×0,05)"),
        new("s_encumbrance", RdbPart.Shield, 6, 1, "Нагрузка (encumbrance)", "Полоса «Encumbrance» подсказки щита; 0 убирает её"),
    ];

    public static ItemStat? Find(string key) => All.FirstOrDefault(s => s.Key == key);

    /// <summary>The fields a record has: its part is there and of the known size; flip-side damage only on a weapon that can be turned.</summary>
    public static IEnumerable<ItemStat> Of(byte[] record) => All.Where(s => Read(record, s) != null);

    /// <summary>The stored number (raw), null when the record has no such field.</summary>
    public static int? Read(byte[] record, ItemStat stat)
    {
        int at = Where(record, stat);
        if (at < 0)
            return null;
        return stat.Size switch
        {
            1 => record[at],
            4 => (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(at)), int.MaxValue),
            _ => BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(at)),
        };
    }

    /// <summary>The number as the user sees it, null when the record has no such field.</summary>
    public static int? ReadShown(byte[] record, ItemStat stat) => Read(record, stat) is { } raw ? stat.Shown(raw) : null;

    /// <summary>Writes a shown number into the record in place (its size stays).</summary>
    public static void Write(byte[] record, ItemStat stat, int shown)
    {
        if (shown < stat.Min || shown > stat.Max)
            throw new ArgumentOutOfRangeException(null, $"{stat.Label}: {shown} вне {stat.Min}…{stat.Max}");
        int at = Where(record, stat);
        if (at < 0)
            throw new InvalidDataException($"В записи нет поля «{stat.Label}»");
        int raw = stat.Raw(shown);
        if (stat.Size == 1)
            record[at] = (byte)raw;
        else if (stat.Size == 4)
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(at), (uint)raw);
        else
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(at), (ushort)raw);
    }

    /// <summary>Coins of a stored value: low 14 bits × the multiplier in bits 14–15.</summary>
    public static int DecodeMoney(int raw) => (raw & 0x3FFF) * Multipliers[(raw >> 14) & 3];

    /// <summary>The stored value for coins: the smallest multiplier that holds the number; not a multiple — the nearest one.</summary>
    public static int EncodeMoney(int coins)
    {
        coins = Math.Clamp(coins, 0, MoneyMax);
        for (int k = 0; k < Multipliers.Length; k++)
        {
            int m = Multipliers[k];
            int n = (int)Math.Round(coins / (double)m, MidpointRounding.AwayFromZero);
            if (n <= 0x3FFF)
                return (k << 14) | n;
        }
        return (3 << 14) | 0x3FFF;
    }

    /// <summary>Offset of the field in the record, or −1.</summary>
    private static int Where(byte[] record, ItemStat stat)
    {
        int at = PartAt(record, stat.Part, out int data);
        if (at < 0)
            return -1;
        bool fits = stat.Part switch
        {
            RdbPart.Weapon => data == WeaponPartSize && (!stat.NeedsFlip || record[at + FlipZoneAt] != 0),
            RdbPart.Apparel => data == ApparelPartSize,
            // four shields of the game keep leftover text in +0..+15 (r7 §5): left alone
            RdbPart.Shield => data == ShieldPartSize && record.AsSpan(at + 9, 7).IndexOfAnyExcept((byte)0) < 0,
            _ => stat.Offset + stat.Size <= data,
        };
        return fits ? at + stat.Offset : -1;
    }

    /// <summary>Where the data of a part starts in the record (−1 when there is none) and its length.</summary>
    internal static int PartAt(byte[] record, uint part, out int length)
    {
        length = 0;
        for (int o = 0; o + 8 <= record.Length;)
        {
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(o));
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(o + 4));
            if (len < 8 || o + len > record.Length)
                return -1;
            if (kind == part)
            {
                length = len - 8;
                return o + 8;
            }
            o += len;
        }
        return -1;
    }

    /// <summary>A weapon made from a recipe (model "@Name"): its damage numbers are a base the game adds part bonuses to.</summary>
    public static bool IsFactoryMade(byte[] record) =>
        PartAt(record, RdbPart.Item, out int n) is var at and >= 0 && n >= 1 && record[at] == (byte)'@';

    /// <summary>What kind of item a record is, for lists: weapon, apparel, shield or other.</summary>
    public static string KindOf(byte[] record)
    {
        if (PartAt(record, RdbPart.Weapon, out int w) >= 0 && w == WeaponPartSize)
            return "оружие";
        if (PartAt(record, RdbPart.Apparel, out int a) >= 0 && a == ApparelPartSize)
            return "одежда";
        return PartAt(record, RdbPart.Shield, out _) >= 0 ? "щит" : "предмет";
    }
}
