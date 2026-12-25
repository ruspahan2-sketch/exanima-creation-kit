using System.Globalization;
using System.Text.Json.Serialization;

namespace Eck.Core.Trade;

/// <summary>What a trader has on sale.</summary>
[Flags, JsonConverter(typeof(JsonStringEnumConverter<Goods>))]
public enum Goods
{
    None = 0,
    OneHanded = 1,
    /// <summary>Two-handed weapons and everything on a pole.</summary>
    TwoHanded = 2,
    /// <summary>Garments that protect: from the padded ones to plate.</summary>
    Armour = 4,
    Clothes = 8,
    Shields = 16,
    /// <summary>Salve, torches, now and then a compass; the project's food and drink.</summary>
    Supplies = 32,
    All = 63,
}

/// <summary>How good his things are: the rank the game gives every weapon, garment and shield, 0…5.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GoodsRank>))]
public enum GoodsRank
{
    Any,
    /// <summary>What peasants and guards wear: 0–2.</summary>
    Simple,
    /// <summary>Of a soldier: 2–4.</summary>
    Good,
    /// <summary>4 and 5.</summary>
    Best,
}

[JsonConverter(typeof(JsonStringEnumConverter<GoodsAmount>))]
public enum GoodsAmount
{
    Few,
    /// <summary>As the shop of the game's arenas has it: 18–20.</summary>
    Usual,
    Many,
}

/// <summary>A thing a trader always has, so many of it.</summary>
public sealed class TraderThing
{
    /// <summary>Its number in the game's base of things (or of the project's own).</summary>
    public uint Item { get; set; }
    public int Count { get; set; } = 1;
}

/// <summary>
/// A creature of a level that trades (0.9.72, the user's points 60 and 62): the player buys and sells in the game's own window of the shop of its arenas, the things change as time goes. The kit's
/// module does it (<c>src/Eck.Runtime/eck_trade.c</c>; research/evidence/trade_report.md).
/// </summary>
public sealed class Trader
{
    /// <summary>The number of the creature in its level (<see cref="Rules.RuleEdits.NumberOf"/>), hexadecimal: 8000002D.</summary>
    public string Creature { get; set; } = "";
    /// <summary>The numbers he had before an edit gave him another: a save made then has the level with him under the old one, and he trades in it all the same. The latest last.</summary>
    public List<string>? Was { get; set; }
    /// <summary>What stands over his head and on the window of the trade; empty — the creature's own name.</summary>
    public string Name { get; set; } = "";
    public Goods Goods { get; set; } = Goods.All;
    public GoodsRank Rank { get; set; }
    public GoodsAmount Amount { get; set; } = GoodsAmount.Usual;
    /// <summary>What he asks for a thing and what he gives for one, parts of its price in the game.</summary>
    public float Asks { get; set; } = 1;
    public float Gives { get; set; } = UsualGives;
    /// <summary>How much money he has, coppers; 0 — as much as is needed. What he has spent comes back when his things change.</summary>
    public int Purse { get; set; } = 720;
    /// <summary>His things change after so many minutes of play; 0 — never.</summary>
    public int Minutes { get; set; } = 15;
    /// <summary>Things he always has beside the others; null — none.</summary>
    public List<TraderThing>? Always { get; set; }
    /// <summary>A phrase of his own talk opens the trade (<see cref="TradeEdits.Event"/>); else a double click does. Reckoned when a copy or a mod is made.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Talks { get; set; }

    /// <summary>The game's shop gives a quarter of the price.</summary>
    public const float UsualGives = 0.25f;
    public const int NameMax = 30, MostMinutes = 1440, MostPurse = 1_000_000, MostAlways = 24, MostOfOne = 20, MostWas = 8;
    public const float LeastPart = 0.05f, MostPart = 10;

    [JsonIgnore]
    public uint Number
    {
        get => NumberOf(Creature);
        set => Creature = value.ToString("X8", CultureInfo.InvariantCulture);
    }

    private static uint NumberOf(string? text) => uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint n) ? n : 0;

    /// <summary>The numbers he had before (<see cref="Was"/>).</summary>
    [JsonIgnore]
    public IEnumerable<uint> Before => (Was ?? []).Select(NumberOf).Where(n => n != 0 && n != Number);

    /// <summary>The same trader under another number of his creature; the one he had is remembered.</summary>
    public Trader Under(uint number)
    {
        if (number == Number)
            return this;
        var next = Bounded();
        var had = Before.Append(Number).Where(n => n != 0 && n != number).Distinct().TakeLast(MostWas).Select(n => n.ToString("X8", CultureInfo.InvariantCulture)).ToList();
        next.Number = number;
        next.Was = had.Count > 0 ? had : null;
        return next;
    }

    /// <summary>What the numbers must be to mean something: a file written by hand may hold anything.</summary>
    public Trader Bounded()
    {
        static float Part(float v, float usual) => float.IsFinite(v) ? Math.Clamp(v, LeastPart, MostPart) : usual;
        return new Trader
        {
            Creature = Creature, Was = Was is { Count: > 0 } ? Was.TakeLast(MostWas).ToList() : null, Name = Name.Trim() is { Length: > NameMax } n ? n[..NameMax] : Name.Trim(), Goods = Goods & Goods.All, Rank = Enum.IsDefined(Rank) ? Rank : GoodsRank.Any,
            Amount = Enum.IsDefined(Amount) ? Amount : GoodsAmount.Usual, Asks = Part(Asks, 1), Gives = Part(Gives, UsualGives), Purse = Math.Clamp(Purse, 0, MostPurse), Minutes = Math.Clamp(Minutes, 0, MostMinutes),
            Always = Always?.Where(a => a != null && a.Item != 0).Take(MostAlways).Select(a => new TraderThing { Item = a.Item, Count = Math.Clamp(a.Count, 1, MostOfOne) }).ToList() is { Count: > 0 } always ? always : null,
            Talks = Talks,
        };
    }

    /// <summary>The same trader with something changed; this one stays as it is.</summary>
    public Trader With(Action<Trader> change)
    {
        var next = Bounded();
        change(next);
        return next.Bounded();
    }

    /// <summary>How many things he has after a change: from, to.</summary>
    [JsonIgnore]
    public (int Least, int Most) Things => Amount switch { GoodsAmount.Few => (8, 11), GoodsAmount.Many => (28, 33), _ => (18, 20) };

    /// <summary>The ranks he takes: from, to.</summary>
    [JsonIgnore]
    public (int From, int To) Ranks => Rank switch { GoodsRank.Simple => (0, 2), GoodsRank.Good => (2, 4), GoodsRank.Best => (4, 5), _ => (0, 5) };

    /// <summary>In words: «мечи и доспехи, 18–20 вещей, меняются каждые 15 мин».</summary>
    public string Describe()
    {
        var t = Bounded();
        string goods = t.Goods == Goods.All ? "торгует всем понемногу"
            : t.Goods == Goods.None ? "" : "торгует: " + string.Join(", ", TradeEdits.GoodsNames.Where(g => t.Goods.HasFlag(g.Of)).Select(g => g.Title.ToLowerInvariant()));
        var parts = new List<string> { goods.Length > 0 ? goods : t.Always != null ? "торгует вещами из своего списка" : "торговать ему нечем" };
        if (goods.Length > 0)
            parts.Add($"вещей {t.Things.Least}–{t.Things.Most}");
        if (t.Always != null)
            parts.Add($"всегда есть {t.Always.Sum(a => a.Count)}");
        parts.Add(t.Minutes == 0 ? "товар не меняется" : $"товар меняется каждые {t.Minutes} мин");
        return string.Join(", ", parts);
    }
}

/// <summary>The traders of one level.</summary>
public sealed class LevelTraders
{
    /// <summary>The level: the game's file («Resource.rpk/exanima02.rfc») or the start room («ECK.rpk/startroom.rfc»).</summary>
    public string Level { get; set; } = "";
    public List<Trader> Traders { get; set; } = [];
}

/// <summary>All traders of a project (<c>trade/traders.json</c>).</summary>
public sealed class TradeFile
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    /// <summary>How much money the character of a new story has, coppers.</summary>
    public int Start { get; set; } = UsualStart;
    public List<LevelTraders> Levels { get; set; } = [];

    /// <summary>A silver coin or so: something to begin with, the rest is to be found and sold.</summary>
    public const int UsualStart = 60;
}
