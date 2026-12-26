using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;

namespace Eck.Core.Trade;

/// <summary>The traders of a level where the level is in a copy of the game: the file of the game it stands in, its number there.</summary>
public sealed record PlacedTraders(AssetPath Target, uint Locale, IReadOnlyList<Trader> Traders);

/// <summary>The traders of a project: its file, what they have on sale, and what the game gets of them.</summary>
public static class TradeEdits
{
    public const string RelativePath = "trade/traders.json", ModuleFile = "eck_trade.txt";
    /// <summary>The number a phrase of a talk opens the trade by, an event the game has not (src/Eck.Runtime/eck_trade.h, TRADE_EVENT): without the module nothing happens.</summary>
    public const string Event = "EC7ADE", Script = "Actor[0].LeaveDialogue;\r\nGameEvent(" + Event + ");";
    /// <summary>As many traders as the module holds (MAX_TRADERS).</summary>
    public const int MaxTraders = 64;

    public static readonly IReadOnlyList<(Goods Of, string Title, string Help)> GoodsNames =
    [
        (Goods.OneHanded, "Одноручное оружие", "Мечи, булавы, топоры, ножи"),
        (Goods.TwoHanded, "Двуручное и древковое", "Двуручные мечи, секиры, алебарды, копья"),
        (Goods.Armour, "Доспехи", "От стёганых до латных"),
        (Goods.Clothes, "Одежда", "Рубахи, штаны, обувь, плащи, шляпы"),
        (Goods.Shields, "Щиты", "Круглые, треугольные, баклеры"),
        (Goods.Supplies, "Припасы", "Целебная мазь, факелы, изредка компас; своя еда и питьё проекта"),
    ];

    public static readonly IReadOnlyList<string> RankNames = ["Любые", "Простые", "Добротные", "Лучшие"], AmountNames = ["Мало: 8–11", "Обычно: 18–20", "Много: 28–33"];

    /// <summary>
    /// Supplies: how many he always has, else how often one comes; what they cost where the game has given them no price (its shop does not sell them). The salve, a torch, a compass.
    /// </summary>
    private static readonly (uint Id, int Price, int Always, int Weight)[] SuppliesOf = [(18, 96, 2, 0), (31, 6, 3, 0), (115, 288, 0, 40)];

    /// <summary>The silver coin that lies about in the game as a thing: worth itself, whoever has it.</summary>
    public const uint Coin = 258;
    public const int Silver = 12, Gold = 144;

    /// <summary>«4 золотых 2 серебряных 5 медных»: twelve coppers are a silver coin, twelve of those — a gold one, as the game counts.</summary>
    public static string Money(int coppers)
    {
        if (coppers <= 0)
            return "ничего";
        var parts = new List<string>();
        void Add(int n, string word)
        {
            if (n > 0)
                parts.Add($"{n} {word}");
        }
        Add(coppers / Gold, "зол.");
        Add(coppers % Gold / Silver, "сер.");
        Add(coppers % Silver, "мед.");
        return string.Join(" ", parts);
    }

    // ---------------------------------------------------------------- the project's file

    public static TradeFile Load(EckProject? project)
    {
        if (project?.ScenePath(RelativePath) is not { } path || !File.Exists(path))
            return new TradeFile();
        try
        {
            return Checked(EckJson.Load<TradeFile>(path));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Log.Warn("trade", $"Торговцы ({RelativePath}) не прочитаны: {ex.Message}");
            return new TradeFile();
        }
    }

    private static TradeFile Checked(TradeFile f)
    {
        if (f.Format > TradeFile.CurrentFormat)
            throw new InvalidDataException($"формат {f.Format} новее, чем знает комплект ({TradeFile.CurrentFormat})");
        f.Start = Math.Clamp(f.Start, 0, Trader.MostPurse);
        f.Levels = (f.Levels ?? []).Where(l => l is { Level: not null, Traders: not null }).ToList();
        foreach (var l in f.Levels)
            l.Traders = l.Traders.Where(t => t is { Number: > 0, Name: not null }).Select(t => t.Bounded()).DistinctBy(t => t.Number).ToList();
        return f;
    }

    public static void Save(EckProject project, TradeFile file)
    {
        file.Levels.RemoveAll(l => l.Traders.Count == 0);
        var path = project.ScenePath(RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EckJson.Save(path, file, project.BackupDirectory);
    }

    private static LevelTraders? LevelIn(TradeFile file, AssetPath level) => file.Levels.FirstOrDefault(l => l.Level.Equals(level.ToString(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The trader a creature of a level is; null — it does not trade.</summary>
    public static Trader? Find(EckProject? project, AssetPath level, uint creature) => creature == 0 ? null : LevelIn(Load(project), level)?.Traders.FirstOrDefault(t => t.Number == creature);

    public static IReadOnlyList<Trader> Of(EckProject? project, AssetPath level) => LevelIn(Load(project), level)?.Traders ?? [];

    /// <summary>Keeps a trader (by his <see cref="Trader.Number"/>), or with null forgets that the creature trades.</summary>
    public static void Keep(EckProject project, AssetPath level, uint creature, Trader? trader)
    {
        var file = Load(project);
        var there = LevelIn(file, level);
        if (there == null && trader == null)
            return;
        if (there == null)
            file.Levels.Add(there = new LevelTraders { Level = level.ToString() });
        int at = there.Traders.FindIndex(t => t.Number == creature);
        if (trader == null)
        {
            if (at < 0)
                return;
            there.Traders.RemoveAt(at);
        }
        else
        {
            var mine = Of(trader, creature);
            if (at < 0)
                there.Traders.Add(mine);
            else
                there.Traders[at] = mine;
        }
        Save(project, file);
    }

    public static void KeepStart(EckProject project, int coppers)
    {
        var file = Load(project);
        file.Start = Math.Clamp(coppers, 0, Trader.MostPurse);
        Save(project, file);
    }

    /// <summary>These trade in a level now, by the numbers of their creatures, and nobody else does.</summary>
    public static void KeepLevel(EckProject project, AssetPath level, IReadOnlyDictionary<uint, Trader> traders)
    {
        var file = Load(project);
        file.Levels.RemoveAll(l => l.Level.Equals(level.ToString(), StringComparison.OrdinalIgnoreCase));
        file.Levels.Add(new LevelTraders { Level = level.ToString(), Traders = traders.OrderBy(t => t.Key).Select(t => Of(t.Value.Number == 0 ? t.Value : t.Value.Under(t.Key), t.Key)).ToList() });
        file.Levels.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Level, b.Level));
        Save(project, file);
    }

    /// <summary>A trader as the project's file has him: his creature's number, nothing that is reckoned.</summary>
    private static Trader Of(Trader trader, uint creature)
    {
        var mine = trader.Bounded();
        (mine.Number, mine.Talks) = (creature, false);
        return mine;
    }

    // ---------------------------------------------------------------- what he has on sale

    /// <summary>
    /// How often each thing of the game comes to him: as the shop of the game's arenas reckons it (exe FUN_10019ae50) — the likelier the more common it is, weapons and shields half as often as garments —
    /// of the kinds and the ranks he sells. What that shop does not sell (it has no mark for it) he does not either.
    /// </summary>
    public static List<(uint Id, int Weight)> Common(RdbDatabase things, Trader trader)
    {
        var list = new List<(uint, int)>();
        var (from, to) = trader.Ranks;
        foreach (var e in things.Entries)
        {
            if (KindOf(things, e.Id) is not { } kind || !trader.Goods.HasFlag(kind.Of) || kind.Rank < from || kind.Rank > to)
                continue;
            var item = things.Part(e.Id, RdbPart.Item)!;
            float seldom = item[29] * 0.01f, often = 1 - seldom;
            if (often <= 0.005f)
                continue;
            int weight = (int)MathF.Round(MathF.Pow(often * 10, 1 + often) * 10);
            if (kind.Of is Goods.OneHanded or Goods.TwoHanded or Goods.Shields)
                weight >>= 1;
            if (weight > 0)
                list.Add((e.Id, weight));
        }
        if (trader.Goods.HasFlag(Goods.Supplies))
            list.AddRange(SuppliesOf.Where(s => s.Weight > 0 && things.Contains(s.Id)).Select(s => (s.Id, s.Weight)));
        return list;
    }

    /// <summary>What a thing the game's shop sells is, and its rank; null — that shop has none of it.</summary>
    public static (Goods Of, int Rank)? KindOf(RdbDatabase things, uint id)
    {
        if (things.Part(id, RdbPart.Base) is not { Length: >= 24 } own || things.Part(id, RdbPart.Item) is not { Length: >= 40 } item)
            return null;
        uint W(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
        // the bit 2 of the base part — not for sale; the last two words of the item — the shop's marks; a model; a price
        if ((W(own, 16) & 2) != 0 || W(item, 32) == 0 || W(item, 36) == 0 || item[0] == 0 || BinaryPrimitives.ReadUInt16LittleEndian(item.AsSpan(30)) == 0)
            return null;
        if (things.Model(id) is { } model && ItemWords.OgreMade(null, things.Name(id), model))
            return null;
        if (things.Part(id, RdbPart.Apparel) is { Length: > 427 } cut)
            return cut[427] >> 5 is var rank && rank >= 2 ? (Goods.Armour, rank) : (Goods.Clothes, rank);
        if (things.Part(id, RdbPart.Weapon) is { Length: > 66 } weapon)
            return (WeaponKinds.ForBoth(weapon) ? Goods.TwoHanded : Goods.OneHanded, weapon[66] >> 5);
        if (things.Part(id, RdbPart.Shield) is { Length: > 8 } shield)
            return (Goods.Shields, shield[8] >> 5);
        return null;
    }

    /// <summary>The kit's word for a thing the game calls by its vessel («Jar» — the salve in it); null — the game's word will do.</summary>
    public static string? NameOf(uint id) => id is 18 or 834 ? "Целебная мазь" : null;

    /// <summary>What a thing costs in the game, coppers: its own price, that of a supply its shop does not sell; 0 — nothing.</summary>
    public static int PriceOf(RdbDatabase things, uint id)
    {
        if (id == Coin)
            return Silver;
        int own = things.Part(id, RdbPart.Item) is { Length: >= 32 } item ? ItemStats.DecodeMoney(BinaryPrimitives.ReadUInt16LittleEndian(item.AsSpan(30))) : 0;
        return own > 0 ? own : SuppliesOf.FirstOrDefault(s => s.Id == id).Price;
    }

    /// <summary>What the project has made food and drink of.</summary>
    public static List<uint> Food(EckProject? project) => project == null ? [] : ItemEdits.Load(project).Items.Where(i => i.Food != null).Select(i => i.Id).ToList();

    /// <summary>What he has whatever comes: supplies, the project's food, his own list.</summary>
    public static List<(uint Id, int Count)> Always(RdbDatabase things, Trader trader, IEnumerable<uint> food)
    {
        var all = new List<(uint Id, int Count)>();
        if (trader.Goods.HasFlag(Goods.Supplies))
        {
            all.AddRange(SuppliesOf.Where(s => s.Always > 0).Select(s => (s.Id, s.Always)));
            all.AddRange(food.Take(8).Select(f => (f, 2)));
        }
        foreach (var a in trader.Always ?? [])
        {
            all.RemoveAll(x => x.Id == a.Item);
            all.Add((a.Item, a.Count));
        }
        return all.Where(a => things.Contains(a.Id) && !string.IsNullOrEmpty(things.Model(a.Id))).ToList();
    }

    /// <summary>A few things of his, as they might lie before the player: for the editor to show. Always the same for a <paramref name="seed"/>.</summary>
    public static List<uint> Sample(RdbDatabase things, Trader trader, IEnumerable<uint> food, int seed)
    {
        var dice = new Random(seed);
        var list = Always(things, trader, food).SelectMany(a => Enumerable.Repeat(a.Id, a.Count)).ToList();
        var common = Common(things, trader);
        int want = dice.Next(trader.Things.Least, trader.Things.Most + 1);
        while (list.Count < want && common.Count > 0)
        {
            var left = common.Select(c => Math.Max(1, c.Weight / (int)Math.Pow(3, Math.Min(4, list.Count(x => x == c.Id))))).ToList();
            int at = dice.Next(left.Sum()), k = 0;
            while ((at -= left[k]) >= 0)
                k++;
            list.Add(common[k].Id);
        }
        return list;
    }

    // ---------------------------------------------------------------- the creature

    /// <summary>
    /// The record of a creature that is to trade: one that would attack the player keeps the peace now, does not go for people and stays where it stands. Another one comes back as it is.
    /// </summary>
    public static byte[] Calm(CharacterRoles roles, byte[] record)
    {
        if (CharacterRecord.Roles(record) is not { } list || list.Any(e => !roles.Has(e.Id)))
            return record;
        var next = record;
        if (roles.Attitude(list, roles.PlayerRoles).Disposition < 0 || PlayerTies.Of(list) == PlayerTie.Enemy)
            next = PlayerTies.Give(roles, next, PlayerTie.Neutral);
        list = CharacterRecord.Roles(next)!;
        if (CharacterRoles.ActivityOf(list) == 0)
            next = CharacterRecord.WithRoles(next, roles.WithActivity(list, StandsStill));
        // a fighter of the arenas attacks whoever comes near, whatever he thinks of him
        if (CreatureAi.Traits(next) is { Aggression: > -50 } && PlayerTies.Of(CharacterRecord.Roles(next)!) is not (PlayerTie.Ally or PlayerTie.Companion))
            next = CreatureAi.WithTraits(next, courage: 0, aggression: -100);
        return next.AsSpan().SequenceEqual(record) ? record : next;
    }

    private const uint StandsStill = 33;

    /// <summary>How a ready trader looks: a man past forty with a beard, well fed.</summary>
    public static readonly CharacterLook Look = CharacterLook.Plain with { Tone = 0x6000, Shade = 0x9000, Build = new BodyBuild(0.7f, 0.7f, 0.1f, 0.45f, 0, false), Hair = new HairLook(3, false, 24, 96, 70, 2) };
    /// <summary>What he wears: a tunic, trousers, boots, a belt, a hat.</summary>
    public static readonly IReadOnlyList<uint> Wears = [319, 249, 54, 57, 692];

    /// <summary>The record of a ready trader made of a human's one: his look, his clothes, empty hands and bag, peace (<see cref="Calm"/>).</summary>
    public static byte[] Ready(CharacterRoles roles, byte[] record)
    {
        var r = CharacterRecord.WithWorn(CharacterRecord.WithInventory(CharacterRecord.WithHeld(CharacterRecord.WithHeld(record, 0, 0), 1, 0), []), Wears);
        r = Look.Hair.Write(Look.Build.Write(CharacterLook.WithTone(r, Look.Tone / 65535f, Look.Shade / 65535f)));
        return Calm(roles, r);
    }

    /// <summary>Why nobody could trade with a creature; null — nothing is wrong.</summary>
    public static string? WhyNot(CharacterRoles roles, byte[] record)
    {
        if (CharacterRecord.Roles(record) is not { } list || list.Any(e => !roles.Has(e.Id)))
            return null;
        return roles.Attitude(list, roles.PlayerRoles).Disposition < -10 || PlayerTies.Of(list) == PlayerTie.Enemy ? "он враг игроку и нападёт, а не станет торговать"
            : CreatureAi.Traits(record) is { Aggression: >= 50 } && PlayerTies.Of(list) is not (PlayerTie.Ally or PlayerTie.Companion) ? "он нападает на всех, кто подойдёт" : null;
    }

    /// <summary>Whether a phrase of a talk opens the trade.</summary>
    public static bool Opens(OwnTalk talk) => talk.Topics.SelectMany(t => t.AllLines()).Any(Opens);
    public static bool Opens(TalkLine line) => line.Do.Contains($"GameEvent({Event}", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- into the game

    /// <summary>
    /// The traders of the project where their levels are in a copy: a level put in the place of another one brings its traders there; one nobody has changed — as in the game. What cannot be is told in
    /// <paramref name="problems"/>.
    /// </summary>
    public static List<PlacedTraders> Place(GameData game, EckProject project, IReadOnlyList<BuiltLevel> levels, List<string> problems)
    {
        var placed = new List<PlacedTraders>();
        var talks = TalkEdits.Any(project) ? TalkEdits.Load(project).Where(Opens).Select(t => t.Id).ToHashSet() : [];
        foreach (var set in Load(project).Levels)
        {
            if (!AssetPath.TryParse(set.Level, out var path))
                continue;
            string name = RuleEdits.LevelName(set.Level);
            var there = levels.Where(l => l.IsLevel && (l.From ?? l.Target).ToString().Equals(set.Level, StringComparison.OrdinalIgnoreCase)).Select(l => (l.Target, l.Data)).ToList();
            if (there.Count == 0 && !StartRoomLevel.IsProjectSource(path) && !levels.Any(l => l.Target.Equals(path)) && game.FindEntry(path) != null)
                there.Add((path, game.Read(path)));
            foreach (var (target, data) in there)
            {
                if (TriggerTemplates.LocaleOfLevel(target.Entry) is not { } at)
                {
                    problems.Add($"{name}: у этого уровня в игре нет номера — торговцы в нём работают только при запуске из редактора");
                    continue;
                }
                var level = RfcReader.Parse(data);
                var people = LevelCreatures.BaseChunk(level) is { } head ? CreatureBase.Parse(head) : null;
                var here = LevelCreatures.Records(level).Select(RuleEdits.NumberOf).ToHashSet();
                var ready = new List<Trader>();
                foreach (var t in set.Traders)
                {
                    if (!here.Contains(t.Number))
                    {
                        problems.Add($"{name}: торговца «{(t.Name.Length > 0 ? t.Name : t.Creature)}» в уровне больше нет");
                        continue;
                    }
                    var one = t.Bounded();
                    // (a number that is somebody else's in the level now does not mean him)
                    one.Was = one.Was?.Where(w => !here.Contains(new Trader { Creature = w }.Number)).ToList() is { Count: > 0 } was ? was : null;
                    one.Talks = talks.Count > 0 && people?.Record(t.Number & 0x3FFFFFFF) is { } record && CharacterRecord.Roles(record) is { } roles && talks.Contains(TalkEdits.TalkOf(roles));
                    ready.Add(one);
                }
                if (ready.Count > 0)
                    placed.Add(new(target, at.Id, ready));
            }
        }
        if (placed.Sum(p => p.Traders.Count) is > MaxTraders and var all)
            problems.Add($"Торговцев {all}: больше {MaxTraders} игра не получит");
        return placed;
    }

    /// <summary>
    /// The module's file (<c>src/Eck.Runtime/eck_trade.c</c>, «Load»), Windows-1251; null — nobody trades. <paramref name="things"/> — the base of things the copy has, <paramref name="food"/> — what can
    /// be eaten in it. <paramref name="told"/>: more goes to the log; without <paramref name="russian"/> (the copy has no Russian letters) the module's own words are English.
    /// </summary>
    public static byte[]? Text(IEnumerable<PlacedTraders> placed, int start, RdbDatabase things, IReadOnlyCollection<uint> food, bool told = false, bool russian = true)
    {
        var all = placed.SelectMany(p => p.Traders.Select(t => (p.Locale, Trader: t.Bounded()))).Take(MaxTraders).ToList();
        if (all.Count == 0)
            return null;
        var t = new StringBuilder("eck-trade 1\n");
        foreach (var (name, ours, english) in Words)
            t.Append(russian ? $"say {name} {ours}\nen say {name} {english}\n" : $"say {name} {english}\n");
        t.Append(CultureInfo.InvariantCulture, $"start {start}\n");
        if (told)
            t.Append("told 1\n");
        foreach (var s in SuppliesOf)
            t.Append(CultureInfo.InvariantCulture, $"price {s.Id} {s.Price}\n");
        t.Append(CultureInfo.InvariantCulture, $"coin {Coin} {Silver}\n");
        foreach (var (locale, trader) in all)
        {
            var (least, most) = trader.Things;
            var always = Always(things, trader, food);
            var common = Common(things, trader);
            // with nothing but a list of his own he has what is in it
            if (common.Count == 0)
                least = most = Math.Max(1, always.Sum(a => a.Count));
            t.Append(CultureInfo.InvariantCulture, $"trader {locale} id {trader.Number:x8} talks {(trader.Talks ? 1 : 0)} things {least} {most} asks {trader.Asks:0.###} gives {trader.Gives:0.###} ")
                .Append(CultureInfo.InvariantCulture, $"purse {trader.Purse} every {trader.Minutes * 60} name {trader.Name}\n");
            foreach (uint before in trader.Before)
                t.Append(CultureInfo.InvariantCulture, $"was {before:x8}\n");
            foreach (var row in common.Chunk(200))
                t.Append("common ").AppendJoin(' ', row.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}:{c.Weight}"))).Append('\n');
            foreach (var (id, count) in always)
                t.Append(CultureInfo.InvariantCulture, $"always {id} {count}\n");
        }
        return GameText.Encode(t.ToString()) ?? throw new InvalidDataException($"{ModuleFile}: знаков нет в шрифте игры");
    }

    private static readonly (string Name, string Russian, string English)[] Words =
    [
        ("trade", "Двойной щелчок: торговать", "Double click: trade"),
        ("far", "Подойдите к торговцу ближе", "Come closer to the trader"),
        ("busy", "Торговцу сейчас не до торговли", "The trader has no time for that now"),
        ("body", "В чужом теле торговать нельзя", "You cannot trade in someone else's body"),
        ("less", "У него только:", "He has only:"),
        ("broke", "Денег у него нет", "He has no money"),
        ("gold", "зол.", "gold"),
        ("silver", "сер.", "silver"),
        ("copper", "мед.", "copper"),
    ];

    /// <summary>The files of the module with the traders among them; as they were, when nobody trades.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? traders) =>
        traders == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = traders };

    /// <summary>What a test copy gets of the project's traders: the module's file; null — nobody trades in it.</summary>
    public static byte[]? ForCopy(GameData game, EckProject? project, IReadOnlyList<BuiltLevel> levels, List<string> problems, bool told = false)
    {
        if (project == null || Load(project) is not { Levels.Count: > 0 } file)
            return null;
        return Text(Place(game, project, levels, problems), file.Start, Hero.ThingsOf(game, levels), Food(project), told);
    }

    /// <summary>«Торговцы: стартовая комната — 2» — for lists of changes.</summary>
    public static string Title(IEnumerable<LevelTraders> levels) => $"Торговцы: {string.Join("; ", levels.Select(l => $"{RuleEdits.LevelName(l.Level)} — {l.Traders.Count}"))}";
}
