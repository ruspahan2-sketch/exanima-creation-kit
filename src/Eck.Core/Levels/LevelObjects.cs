using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>What an object of the level database is, by its template (docs/RESEARCH.md §4.8).</summary>
public enum LevelObjectKind
{
    Item,
    Container,
    Weapon,
    Apparel,
    Shield,
    Door,
    Mechanism,
    Trigger,
    /// <summary>No model and no trigger part (pure logic), or a template that was not found.</summary>
    Logic,
}

/// <summary>Purpose of a trigger, from its flags (matched against names and scripts of all 141 triggers of the game).</summary>
public enum TriggerKind
{
    /// <summary>Flags 0x1120 / 0x1121: exit to another level (template name ">level").</summary>
    Exit,
    /// <summary>Flags 0x1040 / 0x40: where the player appears coming from the level in the name.</summary>
    Arrival,
    /// <summary>Flags 0x1110: script on entering — the checkpoint (CheckpointSave), dialog zones.</summary>
    Script,
    /// <summary>Flags 0x1210: a "memory" event (GameEvent).</summary>
    Memory,
    /// <summary>Flags 0x1102: alarm.</summary>
    Alarm,
    Other,
}

/// <summary>
/// Trigger part 0x8000AC07 of a template: <c>u16 sx, sy, sz, 0; u32 flags; u32 a; u32 b; u32 length; char script[length]</c>.
/// </summary>
public sealed record LevelTrigger(Vector3 Size, uint Flags, uint A, uint B, string Script)
{
    public TriggerKind Kind =>
        (Flags & 0x20) != 0 ? TriggerKind.Exit :
        (Flags & 0x40) != 0 ? TriggerKind.Arrival :
        (Flags & 0x200) != 0 ? TriggerKind.Memory :
        (Flags & 0x10) != 0 ? TriggerKind.Script :
        (Flags & 0x2) != 0 ? TriggerKind.Alarm : TriggerKind.Other;

    public static LevelTrigger? Parse(byte[]? part)
    {
        if (part == null || part.Length < 24)
            return null;
        var s = part.AsSpan();
        var size = new Vector3(BinaryPrimitives.ReadUInt16LittleEndian(s), BinaryPrimitives.ReadUInt16LittleEndian(s[2..]),
                               BinaryPrimitives.ReadUInt16LittleEndian(s[4..]));
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
        uint a = BinaryPrimitives.ReadUInt32LittleEndian(s[12..]);
        uint b = BinaryPrimitives.ReadUInt32LittleEndian(s[16..]);
        int len = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(s[20..]), (uint)(part.Length - 24));
        var script = RdbStrings.Cp1252(s.Slice(24, len)).TrimEnd('\0');
        return new LevelTrigger(size, flags, a, b, script);
    }
}

/// <summary>One object of a level's database (chunk 0xDBC0) with what its template says about it.</summary>
public sealed class LevelObject
{
    /// <summary>Position in the level's instance list (the editor renumbers it after an object is added or removed).</summary>
    public required int Index { get; set; }
    public required RfcObjectInstance Instance { get; init; }
    /// <summary>Template name ("Chest A01", "&gt;exanima02"); "?" when the template was not found.</summary>
    public required string Name { get; set; }
    /// <summary>Model in Objects.rpk; "@…" — built from parts (Factories.rpk); null — no model.</summary>
    public string? Model { get; set; }
    /// <summary>Name shown in the game, from the string libraries ("Letter"), when there is one.</summary>
    public string? Title { get; set; }
    /// <summary>Template kind as stored in the index (what the game reads for doors and mechanisms).</summary>
    public uint Kind { get; set; }
    public LevelObjectKind Category { get; set; }
    /// <summary>Mechanism class and the like, in Russian; null when nothing more is known.</summary>
    public string? Detail { get; init; }
    /// <summary>The trigger part; the editor puts the new one here when the trigger's template is changed.</summary>
    public LevelTrigger? Trigger { get; set; }
    public bool TemplateFound { get; set; }
    /// <summary>For the level's own templates: the objdb.rdb template it was copied from (0 — unknown).</summary>
    public uint SourceTemplate { get; set; }

    /// <summary>What another reading of the same instance says: its template changed (an own item of the project, 0.9.49).</summary>
    public void Take(LevelObject fresh) =>
        (Name, Model, Title, Kind, Category, TemplateFound, SourceTemplate, Trigger) =
        (fresh.Name, fresh.Model, fresh.Title, fresh.Kind, fresh.Category, fresh.TemplateFound, fresh.SourceTemplate, fresh.Trigger);

    public bool BuiltFromParts => Model?.StartsWith('@') == true;
    public bool HasModel => !string.IsNullOrEmpty(Model) && !BuiltFromParts;
    public AssetPath? ModelPath => HasModel ? new AssetPath(LevelObjects.Library, Model!) : null;
    public Vector3 Position => Instance.Position;
    public Matrix4x4 Matrix => Instance.LocalMatrix;

    public string CategoryText => LevelObjects.CategoryText(Category);

    /// <summary>Short label: the trigger purpose, else the in-game name or the template name.</summary>
    public string Label => Trigger is { } t ? LevelObjects.TriggerText(t, Name) : Title ?? Name;

    public override string ToString() => $"{Index}: {Name} ({CategoryText}) @ {Position}";
}

/// <summary>
/// Reads a level's object database for display: templates of the level (0xDBDB) and of objdb.rdb, names from
/// objstrings.rdb and the level's strings (0xDBCD). Read-only — the level keeps the chunk as it is.
/// </summary>
public static class LevelObjects
{
    /// <summary>Package of the models of database objects (checked: 14 062 of the 14 598 instances; the rest are "@…" or none).</summary>
    public const string Library = "Objects.rpk";

    public static readonly AssetPath GlobalDatabase = new("Resource.rpk", "objdb.rdb");
    public static readonly AssetPath GlobalStrings = new("Resource.rpk", "objstrings.rdb");

    /// <summary>Global templates and strings of the game, read once per <see cref="GameData"/> by the caller.</summary>
    public sealed record Globals(RdbDatabase Database, RdbStrings? Strings)
    {
        public static Globals Load(GameData game)
        {
            var own = game.OwnItems;
            var db = RdbDatabase.Parse(own?.Base ?? game.Read(GlobalDatabase));
            RdbStrings? strings = null;
            try
            {
                strings = RdbStrings.Parse(own?.Texts ?? game.Read(GlobalStrings));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                Log.Warn("objdb", $"Строки объектов не прочитаны: {ex.Message}");
            }
            return new Globals(db, strings);
        }
    }

    public static List<LevelObject> Read(RfcFile level, Globals globals)
    {
        var list = new List<LevelObject>();
        if (level.ObjectDb is not { } odb)
            return list;
        var local = TryParse(odb.Templates, RdbDatabase.Parse, "шаблоны уровня");
        var localStrings = TryParse(odb.Strings, RdbStrings.Parse, "строки уровня");
        for (int i = 0; i < odb.Instances.Count; i++)
            list.Add(Describe(odb.Instances[i], i, local, localStrings, globals));
        return list;
    }

    /// <summary>One instance of a level (e.g. just added in the editor) with what its template says.</summary>
    public static LevelObject Describe(RfcFile level, RfcObjectInstance inst, Globals globals)
    {
        var odb = level.ObjectDb;
        var local = odb == null ? null : TryParse(odb.Templates, RdbDatabase.Parse, "шаблоны уровня");
        var localStrings = odb == null ? null : TryParse(odb.Strings, RdbStrings.Parse, "строки уровня");
        return Describe(inst, odb?.Instances.IndexOf(inst) ?? -1, local, localStrings, globals);
    }

    private static LevelObject Describe(RfcObjectInstance inst, int index, RdbDatabase? local, RdbStrings? localStrings, Globals globals)
    {
        var db = inst.UsesLevelTemplate ? local : inst.UsesOtherBase ? null : globals.Database;
        uint id = inst.TemplateId;
        if (db == null || !db.Contains(id))
            return new LevelObject { Index = index, Instance = inst, Name = "?", Category = LevelObjectKind.Logic };
        uint kind = db.KindOf(id);
        var trigger = LevelTrigger.Parse(db.Part(id, RdbPart.Trigger));
        uint source = inst.UsesLevelTemplate && db.Part(id, RdbPart.Base) is { Length: >= 24 } b
            ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;
        // a level template linked to a source gets the source's model when the game loads the level (FUN_100101d90
        // copies the item part where both have one, LevelTemplates.Standalone); one without a source keeps its own
        var model = source != 0 && db.Part(id, RdbPart.Item) != null && globals.Database.Part(source, RdbPart.Item) != null
            ? globals.Database.Model(source)
            : db.Model(id);
        var title = TitleOf(db, id, localStrings, globals);
        if (title == null && source != 0 && globals.Database.Contains(source))
            title = TitleOf(globals.Database, source, localStrings, globals);
        var category = Classify(kind, model, trigger != null);
        return new LevelObject
        {
            Index = index,
            Instance = inst,
            Name = db.Name(id) ?? $"#{id}",
            Model = string.IsNullOrEmpty(model) ? null : model,
            Title = title,
            Kind = kind,
            Category = category,
            Detail = category == LevelObjectKind.Mechanism ? MechanismText(db.Part(id, RdbPart.Operative)) : null,
            Trigger = trigger,
            TemplateFound = true,
            SourceTemplate = source,
        };
    }

    /// <summary>
    /// Templates of objdb.rdb whose model is <paramref name="model"/> (an Objects.rpk entry name without ".rfc"),
    /// by id: what «Добавить в уровень» can put for a model of the resource browser.
    /// </summary>
    public static List<(uint Id, string Name)> TemplatesWithModel(Globals globals, string model)
    {
        var db = globals.Database;
        return db.Entries
            .Where(e => string.Equals(db.Model(e.Id), model, StringComparison.OrdinalIgnoreCase))
            .Select(e => (e.Id, db.Name(e.Id) ?? $"#{e.Id}"))
            .ToList();
    }

    /// <summary>A template a creature holds or wears: its reference, name, title in the game and kind.</summary>
    public sealed record ItemTemplate(uint Ref, string Name, string? Title, LevelObjectKind Category, bool Found, bool IsTable = false, int Size = 0)
    {
        /// <summary>"Long Sword (G231)": the game's title when there is one, else the template's name.</summary>
        public string Label => IsTable ? $"случайная вещь из таблицы «{Name}» ({CharacterRecord.Code(Ref)})" : $"{Title ?? Name} ({CharacterRecord.Code(Ref)})";
    }

    /// <summary>
    /// What a reference of a character record is (a hand, a worn thing): bit 31 — a template of the level (its
    /// table 0xDBDB), bit 30 — another base (not read here), else objdb.rdb.
    /// </summary>
    public static ItemTemplate DescribeRef(uint reference, RfcFile level, Globals globals)
    {
        uint id = reference & 0x3FFFFFFF;
        bool local = (reference & 0x80000000) != 0;
        var db = local ? TryParse(level.ObjectDb?.Templates, RdbDatabase.Parse, "шаблоны уровня")
            : (reference & 0x40000000) != 0 ? null : globals.Database;
        if (db == null || !db.Contains(id))
            return new ItemTemplate(reference, CharacterRecord.Code(reference), null, LevelObjectKind.Logic, false);
        var strings = local ? TryParse(level.ObjectDb?.Strings, RdbStrings.Parse, "строки уровня") : null;
        uint source = local && db.Part(id, RdbPart.Base) is { Length: >= 24 } b ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;
        var title = TitleOf(db, id, strings, globals);
        if (title == null && source != 0 && globals.Database.Contains(source))
            title = TitleOf(globals.Database, source, strings, globals);
        return new ItemTemplate(reference, db.Name(id) ?? $"#{id}", title, Classify(db.KindOf(id), db.Model(id), false), true,
                                IsTable: db.Part(id, RdbPart.LootTable) != null, Size: ItemPart.SizeClass(db.Part(id, RdbPart.Item)));
    }

    /// <summary>Keys: the level's own (L) first, then those of objdb.rdb (G) — templates whose operative part is class 1, subclass 0 or 1.</summary>
    public static List<ItemTemplate> Keys(RfcFile level, Globals globals)
    {
        var list = new List<ItemTemplate>();
        if (TryParse(level.ObjectDb?.Templates, RdbDatabase.Parse, "шаблоны уровня") is { } local)
        {
            foreach (var e in local.Entries.Where(e => OperativePart.IsKey(local.Part(e.Id, RdbPart.Operative))))
                list.Add(DescribeRef(RfcObjectInstance.LevelTemplateBit | e.Id, level, globals));
        }
        var db = globals.Database;
        foreach (var e in db.Entries.Where(e => OperativePart.IsKey(db.Part(e.Id, RdbPart.Operative))))
            list.Add(new ItemTemplate(e.Id, db.Name(e.Id) ?? $"#{e.Id}", TitleOf(db, e.Id, null, globals), LevelObjectKind.Mechanism, true));
        return list;
    }

    /// <summary>
    /// Things an alarm (flags 0x1102) can take as its pass, field b: the keys and tokens of objdb.rdb (templates named
    /// "Key…" with an item part; exanima06's alarms take the tokens G474–479 "Key Tkn UB5 A–F"), by name. The game
    /// compares b with the reference of each thing in the player's bag and in bags inside it (FUN_1001367d0), so any
    /// thing of objdb.rdb can be a pass (<see cref="IsAlarmPass"/>); the list holds the ones the game made for opening.
    /// The level's own keys (L) are not offered: the game's alarms name only things of objdb.rdb, and which reference a
    /// bag keeps for a thing picked up in a level is not known.
    /// </summary>
    public static List<ItemTemplate> AlarmPasses(Globals globals)
    {
        var db = globals.Database;
        return db.Entries
            .Where(e => db.Part(e.Id, RdbPart.Item) != null && (db.Name(e.Id) ?? "").StartsWith("Key", StringComparison.OrdinalIgnoreCase))
            .Select(e => new ItemTemplate(e.Id, db.Name(e.Id) ?? $"#{e.Id}", TitleOf(db, e.Id, null, globals), LevelObjectKind.Item, true))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Whether field b of an alarm names a thing of objdb.rdb with an item part (or is 0 — no pass).</summary>
    public static bool IsAlarmPass(uint b, Globals globals) =>
        b == 0 || (b & 0xC0000000) == 0 && globals.Database.Contains(b) && globals.Database.Part(b, RdbPart.Item) != null;

    /// <summary>"Key Tkn UB5 A — Token (G474)": the template's name first (the game's titles of keys and tokens repeat).</summary>
    public static string PassLabel(ItemTemplate t) =>
        t.Title != null && !string.Equals(t.Title, t.Name, StringComparison.OrdinalIgnoreCase)
            ? $"{t.Name} — {t.Title} ({CharacterRecord.Code(t.Ref)})"
            : $"{t.Name} ({CharacterRecord.Code(t.Ref)})";

    /// <summary>What an alarm's field b means, for the panel and the events table.</summary>
    public static string AlarmPassText(uint b, RfcFile level, Globals globals)
    {
        if (b == 0)
            return "без пропуска";
        var t = DescribeRef(b, level, globals);
        return t.Found ? $"пропуск «{PassLabel(t)}»" : $"пропуск {CharacterRecord.Code(b)} — такой вещи в игре нет";
    }

    /// <summary>Loot tables (part 0x200, the game rolls one into a thing when the level loads): the level's own (L) first, then those of objdb.rdb (G).</summary>
    public static List<ItemTemplate> LootTables(RfcFile level, Globals globals)
    {
        var list = new List<ItemTemplate>();
        if (TryParse(level.ObjectDb?.Templates, RdbDatabase.Parse, "шаблоны уровня") is { } local)
        {
            foreach (var e in local.Entries.Where(e => local.Part(e.Id, RdbPart.LootTable) != null))
                list.Add(DescribeRef(RfcObjectInstance.LevelTemplateBit | e.Id, level, globals));
        }
        var db = globals.Database;
        list.AddRange(db.Entries.Where(e => db.Part(e.Id, RdbPart.LootTable) != null)
            .Select(e => new ItemTemplate(e.Id, db.Name(e.Id) ?? $"#{e.Id}", null, LevelObjectKind.Item, true, IsTable: true))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>
    /// Things of objdb.rdb a container can take: weapons (those put together of pieces too, 0.9.49), shields, apparel, items
    /// and keys with a model, of a size class up to <paramref name="largest"/> (the container's own limit), by title.
    /// </summary>
    /// <param name="used">Also what is used and carried: salves, crystals, a compass. They are of the kind of levers and lamps; those have no name for the player.</param>
    public static List<ItemTemplate> ContainerItems(Globals globals, int largest, bool used = false)
    {
        var db = globals.Database;
        var list = new List<ItemTemplate>();
        foreach (var e in db.Entries)
        {
            var item = db.Part(e.Id, RdbPart.Item);
            var model = db.Model(e.Id);
            if (item == null || string.IsNullOrEmpty(model))
                continue;
            var category = Classify(e.Kind, model, false);
            bool key = OperativePart.IsKey(db.Part(e.Id, RdbPart.Operative));
            if (!key && category is not (LevelObjectKind.Weapon or LevelObjectKind.Shield or LevelObjectKind.Apparel or LevelObjectKind.Item) &&
                !(used && category == LevelObjectKind.Mechanism && TitleOf(db, e.Id, null, globals) != null))
                continue;
            int size = ItemPart.SizeClass(item);
            if (size > largest)
                continue;
            list.Add(new ItemTemplate(e.Id, db.Name(e.Id) ?? $"#{e.Id}", TitleOf(db, e.Id, null, globals), category, true, Size: size));
        }
        return list.OrderBy(t => t.Title ?? t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Ref).ToList();
    }

    /// <summary>Templates of objdb.rdb of the given kinds that have a model, by title: a file's or one the game puts together («@…»).</summary>
    public static List<ItemTemplate> GlobalTemplates(Globals globals, params LevelObjectKind[] kinds)
    {
        var db = globals.Database;
        var list = new List<ItemTemplate>();
        foreach (var e in db.Entries)
        {
            var model = db.Model(e.Id);
            if (string.IsNullOrEmpty(model))
                continue;
            var category = Classify(e.Kind, model, false);
            if (!kinds.Contains(category))
                continue;
            list.Add(new ItemTemplate(e.Id, db.Name(e.Id) ?? $"#{e.Id}", TitleOf(db, e.Id, null, globals), category, true));
        }
        return list.OrderBy(t => t.Title ?? t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Ref).ToList();
    }

    /// <summary>
    /// The game decides by the index kind (FUN_10013fb60): bit 0x10000 — mechanism, else bit 0x40000 — door; the
    /// model and the trigger are found by part.
    /// </summary>
    public static LevelObjectKind Classify(uint kind, string? model, bool trigger) =>
        trigger ? LevelObjectKind.Trigger :
        (kind & RdbPart.Operative) != 0 ? LevelObjectKind.Mechanism :
        (kind & RdbPart.Door) != 0 ? LevelObjectKind.Door :
        (kind & RdbPart.Weapon) != 0 ? LevelObjectKind.Weapon :
        (kind & RdbPart.Apparel) != 0 ? LevelObjectKind.Apparel :
        (kind & RdbPart.Shield) != 0 ? LevelObjectKind.Shield :
        (kind & RdbPart.Container) != 0 ? LevelObjectKind.Container :
        !string.IsNullOrEmpty(model) ? LevelObjectKind.Item : LevelObjectKind.Logic;

    public static string CategoryText(LevelObjectKind k) => k switch
    {
        LevelObjectKind.Item => "предмет",
        LevelObjectKind.Container => "хранилище (сундук, шкаф)",
        LevelObjectKind.Weapon => "оружие",
        LevelObjectKind.Apparel => "одежда или броня",
        LevelObjectKind.Shield => "щит или крышка",
        LevelObjectKind.Door => "дверь, решётка, ворота",
        LevelObjectKind.Mechanism => "механизм",
        LevelObjectKind.Trigger => "триггер (невидимый объём)",
        _ => "логика без модели",
    };

    public static string TriggerText(LevelTrigger t, string name) => t.Kind switch
    {
        TriggerKind.Exit => $"Выход → {name.TrimStart('>')}",
        TriggerKind.Arrival => $"Прибытие из {name}",
        TriggerKind.Script when t.Script.Contains("CheckpointSave", StringComparison.OrdinalIgnoreCase) => "Контрольная точка",
        TriggerKind.Script => $"Скрипт: {name}",
        TriggerKind.Memory => $"Воспоминание: {name}",
        TriggerKind.Alarm => $"Тревога: {name}",
        _ => $"Триггер: {name}",
    };

    /// <summary>
    /// Level numbers of exits and arrivals (field b): the locale ids of locales.rdb (read by FUN_1001caf70;
    /// work/research/r2/REPORT.md, docs/GAMEPLAY_LOGIC.md). 1 is "Exanima", 15 "Exanima11", 16 "Exanima12" and
    /// 17 "Arak_Ar" have no level files of their own, so they get no name here.
    /// </summary>
    public static string? LevelName(uint number) => number switch
    {
        2 => "exanima01",
        3 => "exanima02",
        4 => "exanima03",
        5 => "exanimac1",
        6 => "exanima04",
        7 => "exanima05",
        8 => "exanima06",
        9 => "exanima05_sw",
        10 => "exanima07",
        11 => "exanima07_sw",
        12 => "exanima08",
        13 => "exanima67",
        14 => "exanima67_c1",
        _ => null,
    };

    /// <summary>What a mechanism is, in a few words, by its class and subclass (docs/GAMEPLAY_LOGIC.md §2).</summary>
    public static string? MechanismText(byte[]? operative) => operative is not { Length: > 0 } p ? null : (p[0], p.Length > 1 ? p[1] : 0) switch
    {
        (0, 1) => "тайный рычажок",
        (0, 7) => "люк или приставная лестница",
        (0, _) => "устройство",
        (1, 0 or 1) => "ключ",
        (1, _) => "расходуемый предмет",
        (2, 0) => "надпись по щелчку",
        (2, 4) => "журнал",
        (2, 15) => "телепорт",
        (2, _) => "устройство",
        (3, 6) => "лампа с выключателем",
        (3, _) => "рычаг",
        (4, 11) => "компас",
        (4, _) => "кристалл силы",
        (5, _) => (OperativeFields.Flags(p) & 4) != 0 ? "нажимная плита" : "кнопка",
        (6, 13) => "электричество по сигналу",
        (6, _) => "огонь по сигналу",
        (7, _) => "логика сигналов",
        (8, _) => "огонь, горит всегда",
        _ => $"механизм класса {p[0]}",
    };

    /// <summary>
    /// Name string of the item part (+20): a number from 1 in objstrings.rdb, or 0x80000000 + i — string i of the
    /// level (0xDBCD); 0 and 0x80000000 — none.
    /// </summary>
    private static string? TitleOf(RdbDatabase db, uint id, RdbStrings? levelStrings, Globals globals)
    {
        if (db.Part(id, RdbPart.Item) is not { Length: >= 24 } item)
            return null;
        uint t = BinaryPrimitives.ReadUInt32LittleEndian(item.AsSpan(20));
        if (t == 0 || t == 0x80000000)
            return null;
        var text = (t & 0x80000000) != 0 ? levelStrings?.Text(t & 0x7FFFFFFF) : globals.Strings?.Text(t);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static T? TryParse<T>(byte[]? raw, Func<byte[], T> parse, string what) where T : class
    {
        if (raw == null)
            return null;
        try
        {
            return parse(raw);
        }
        catch (InvalidDataException ex)
        {
            Log.Warn("objdb", $"{what}: {ex.Message}");
            return null;
        }
    }
}
