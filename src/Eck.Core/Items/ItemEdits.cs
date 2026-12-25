using System.Buffers.Binary;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Items;

/// <summary>
/// Changed numbers of one item of objdb.rdb (by its id), as the user sees them (<see cref="ItemStat.Shown"/>: coins,
/// impact bias from 0), and its own name and description in the game; <see cref="Name"/> only helps reading the file.
/// </summary>
public sealed class ItemEdit
{
    public uint Id { get; set; }
    public string? Name { get; set; }
    public SortedDictionary<string, int> Stats { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The item's own name in the game (null — the game's).</summary>
    public string? Title { get; set; }
    /// <summary>The item's own description in the game (null — the game's).</summary>
    public string? Description { get; set; }
    /// <summary>It can be eaten or drunk (0.9.64); null — it cannot.</summary>
    public ItemFood? Food { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public int Texts => (Title != null ? 1 : 0) + (Description != null ? 1 : 0);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Stats.Count == 0 && Texts == 0 && Food == null;
}

/// <summary>
/// Food or drink of the project's game (0.9.64): the player's character eats it from his bag by a double click, or when it is dropped on his figure there, and puts on
/// weight. The game itself has none: the kit's module does it (<see cref="Characters.BodyRules"/>).
/// </summary>
public sealed class ItemFood
{
    public const float MostFat = 50;

    /// <summary>How much fat it gives, per cent of the whole way from a lean man to a fat one.</summary>
    public float Fat { get; set; } = 6;
    /// <summary>It is drunk, not eaten: another sound, another word.</summary>
    public bool Drink { get; set; }
}

/// <summary>
/// The project's changes to the game's items (<c>items/items.json</c>): only the changed numbers, by item id and field
/// key (<see cref="ItemStats"/>), and own names and descriptions. The game's files are never touched:
/// <see cref="Apply"/> makes a changed copy of <c>objdb.rdb</c>, <see cref="ApplyAll"/> also a copy of
/// <c>objstrings.rdb</c> with the new texts after the game's (the item part's name +20 and description +24 then point
/// at them), for the playtest copy (<see cref="Build"/>) and the mod installer. A change is to the item of the game —
/// every such item in every level and on every creature (a level copy linked to it takes its numbers at load,
/// FUN_100101d90).
/// </summary>
public sealed partial class ItemEdits
{
    /// <summary>The newest format: 2 — with own items (0.9.49), 3 — with food (0.9.64); a file without them is written as an older one, for older versions.</summary>
    public const int CurrentFormat = 3;
    public static readonly AssetPath Target = LevelObjects.GlobalDatabase;
    /// <summary>The game's texts of items (names, descriptions).</summary>
    public static readonly AssetPath StringsTarget = LevelObjects.GlobalStrings;
    /// <summary>The longest name and description (the game's longest: 31 and 1 298 letters).</summary>
    public const int TitleMax = 60, DescriptionMax = 2000;
    /// <summary>Where the item part (0x100000) keeps the numbers of its name and description strings.</summary>
    public const int TitleAt = 20, DescriptionAt = 24;

    public int Format { get; set; } = 1;
    public List<ItemEdit> Items { get; set; } = new();

    /// <summary>Changed fields of all items (numbers and texts, what can be eaten), an own item counts for one more.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => Items.Sum(i => i.Stats.Count + i.Texts + (i.Food != null ? 1 : 0)) + OwnCount;

    /// <summary>How many things can be eaten or drunk.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int FoodCount => Items.Count(i => i.Food != null);

    /// <summary>What it is as food; null — it cannot be eaten.</summary>
    public ItemFood? FoodOf(uint id) => Items.FirstOrDefault(i => i.Id == id)?.Food;

    /// <summary>Makes a thing food or drink (null — neither). True when something changed.</summary>
    public bool SetFood(uint id, string? name, ItemFood? food)
    {
        if (food is { } f && !(f.Fat is >= 0 and <= ItemFood.MostFat))
            throw new ArgumentOutOfRangeException(null, $"Сытность: {f.Fat} вне 0…{ItemFood.MostFat}");
        var entry = Items.FirstOrDefault(i => i.Id == id);
        if (entry?.Food?.Fat == food?.Fat && entry?.Food?.Drink == food?.Drink)
            return false;
        if (entry == null)
        {
            entry = new ItemEdit { Id = id, Name = name };
            Items.Add(entry);
            Items.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        entry.Food = food == null ? null : new ItemFood { Fat = food.Fat, Drink = food.Drink };
        if (entry.IsEmpty)
            Items.Remove(entry);
        return true;
    }

    /// <summary>Own names and descriptions of all items.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int TextCount => Items.Sum(i => i.Texts);

    /// <summary>The changed number, null when the field is as in the game.</summary>
    public int? Get(uint id, string key) =>
        Items.FirstOrDefault(i => i.Id == id) is { } e && e.Stats.TryGetValue(key, out int v) ? v : null;

    public bool Has(uint id) => Items.Any(i => i.Id == id && !i.IsEmpty);

    /// <summary>The item's own name (null — the game's).</summary>
    public string? TitleOf(uint id) => Items.FirstOrDefault(i => i.Id == id)?.Title;

    /// <summary>The item's own description (null — the game's).</summary>
    public string? DescriptionOf(uint id) => Items.FirstOrDefault(i => i.Id == id)?.Description;

    /// <summary>Sets the item's own name (null or blank — back to the game's). Throws when the game cannot show it. True when something changed.</summary>
    public bool SetTitle(uint id, string? name, string? title) => SetText(id, name, title, TitleMax, false, e => e.Title, (e, v) => e.Title = v);

    /// <summary>Sets the item's own description (null or blank — back to the game's); line breaks become the game's CRLF.</summary>
    public bool SetDescription(uint id, string? name, string? text) =>
        SetText(id, name, text, DescriptionMax, true, e => e.Description, (e, v) => e.Description = v);

    private bool SetText(uint id, string? name, string? text, int max, bool lines, Func<ItemEdit, string?> get, Action<ItemEdit, string?> set)
    {
        string? value = string.IsNullOrWhiteSpace(text) ? null : GameText.Normalize(text);
        if (value != null && GameText.Problem(value, max, lines) is { } bad)
            throw new ArgumentException(bad);
        var entry = Items.FirstOrDefault(i => i.Id == id);
        if (entry == null)
        {
            if (value == null)
                return false;
            entry = new ItemEdit { Id = id, Name = name };
            Items.Add(entry);
            Items.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        if (get(entry) == value)
            return false;
        set(entry, value);
        if (entry.IsEmpty)
            Items.Remove(entry);
        return true;
    }

    /// <summary>Sets a field (null — back to the game's number). True when something changed.</summary>
    public bool Set(uint id, string? name, string key, int? value)
    {
        if (ItemStats.Find(key) is not { } stat)
            throw new ArgumentException($"Нет поля «{key}»");
        if (value is { } v && (v < stat.Min || v > stat.Max))
            throw new ArgumentOutOfRangeException(null, $"{stat.Label}: {value} вне {stat.Min}…{stat.Max}");
        if (value is { } shown)
            value = stat.Normalize(shown); // money: as the game will hold it
        var entry = Items.FirstOrDefault(i => i.Id == id);
        if (value == null)
        {
            if (entry == null || !entry.Stats.Remove(key))
                return false;
            if (entry.IsEmpty)
                Items.Remove(entry);
            return true;
        }
        if (entry == null)
        {
            entry = new ItemEdit { Id = id, Name = name };
            Items.Add(entry);
            Items.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        if (entry.Stats.TryGetValue(key, out int old) && old == value)
            return false;
        entry.Stats[key] = value.Value;
        return true;
    }

    /// <summary>Forgets every change of an item. True when it had any.</summary>
    public bool Reset(uint id) => Items.RemoveAll(i => i.Id == id) > 0;

    /// <summary>
    /// A copy of <paramref name="objdb"/> with the changes written in place (records keep their size and place). A
    /// change the record cannot take (no such item, no such part) is left out with a warning — listed in
    /// <paramref name="skipped"/>.
    /// </summary>
    public byte[] Apply(byte[] objdb, List<string>? skipped = null)
    {
        var db = RdbDatabase.Parse(objdb);
        var copy = (byte[])objdb.Clone();
        int data = 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(objdb.AsSpan(4));
        foreach (var item in Items)
        {
            var entry = db.Entries.FirstOrDefault(e => e.Id == item.Id);
            if (entry.Size == 0)
            {
                Skip(skipped, $"предмета {item.Id} ({item.Name}) нет в базе игры");
                continue;
            }
            var record = copy.AsSpan(data + entry.Offset, entry.Size).ToArray();
            foreach (var (key, value) in item.Stats)
            {
                if (ItemStats.Find(key) is not { } stat)
                {
                    Skip(skipped, $"{item.Id} ({item.Name}): поле «{key}» неизвестно");
                    continue;
                }
                if (ItemStats.Read(record, stat) == null)
                {
                    Skip(skipped, $"{item.Id} ({item.Name}): у записи нет поля «{stat.Label}»");
                    continue;
                }
                if (value < stat.Min || value > stat.Max)
                {
                    Skip(skipped, $"{item.Id} ({item.Name}): {stat.Label} = {value} вне {stat.Min}…{stat.Max}");
                    continue;
                }
                ItemStats.Write(record, stat, value);
            }
            record.CopyTo(copy.AsSpan(data + entry.Offset));
        }
        return copy;
    }

    /// <summary>
    /// <see cref="Apply"/> and the texts: own names and descriptions go after the game's strings of
    /// <paramref name="strings"/> (objstrings.rdb), the item part points at them. Strings is null when no item has its
    /// own text. An item without an item part of the full size is left out (listed in <paramref name="skipped"/>).
    /// </summary>
    public (byte[] Objdb, byte[]? Strings) ApplyAll(byte[] objdb, byte[] strings, List<string>? skipped = null)
    {
        var copy = Apply(Extend(objdb, skipped), skipped);
        if (TextCount == 0)
            return (copy, null);
        var db = RdbDatabase.Parse(copy);
        var library = RdbStrings.Parse(strings);
        int data = 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(4));
        var texts = new List<byte[]>();
        foreach (var item in Items.Where(i => i.Texts > 0))
        {
            var entry = db.Entries.FirstOrDefault(e => e.Id == item.Id);
            if (entry.Size == 0)
                continue; // told by Apply
            var record = copy.AsSpan(data + entry.Offset, entry.Size);
            int at = ItemStats.PartAt(record.ToArray(), RdbPart.Item, out int length);
            if (at < 0 || length < DescriptionAt + 4)
            {
                Skip(skipped, $"{item.Id} ({item.Name}): у записи нет части предмета — название и описание не меняются");
                continue;
            }
            foreach (var (text, offset) in new[] { (item.Title, TitleAt), (item.Description, DescriptionAt) })
            {
                if (text == null)
                    continue;
                if (GameText.Encode(GameText.ToGame(text)) is not { } bytes)
                {
                    Skip(skipped, $"{item.Id} ({item.Name}): текст «{text}» игра не покажет");
                    continue;
                }
                // the same text twice is one string
                int same = texts.FindIndex(t => t.AsSpan().SequenceEqual(bytes));
                if (same < 0)
                {
                    texts.Add(bytes);
                    same = texts.Count - 1;
                }
                BinaryPrimitives.WriteUInt32LittleEndian(record[(at + offset)..], (uint)(library.Count + 1 + same));
            }
        }
        return (copy, texts.Count > 0 ? RdbStrings.Append(strings, texts) : null);
    }

    private static void Skip(List<string>? skipped, string text)
    {
        Log.Warn("items", "Правка предмета пропущена: " + text);
        skipped?.Add(text);
    }

    // ---------------------------------------------------------------- project file

    public const string RelativePath = "items/items.json";

    public static string PathIn(EckProject project) => project.ScenePath(RelativePath);

    /// <summary>The project's item changes (empty when it has none).</summary>
    public static ItemEdits Load(EckProject project)
    {
        var path = PathIn(project);
        if (!File.Exists(path))
            return new ItemEdits();
        var edits = EckJson.Load<ItemEdits>(path);
        if (edits.Format > CurrentFormat)
            throw new InvalidDataException($"{RelativePath}: формат {edits.Format} новее, чем знает комплект ({CurrentFormat})");
        return edits;
    }

    /// <summary>Writes the changes (the previous file goes to <c>backups/</c>); no changes — the file is removed (kept as a backup).</summary>
    public void Save(EckProject project)
    {
        var path = PathIn(project);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        if (Own is { Count: 0 })
            Own = null;
        Format = FoodCount > 0 ? CurrentFormat : Own != null ? 2 : 1;
        if (Items.Count == 0 && Own == null)
        {
            if (File.Exists(path))
            {
                EckJson.Save(path, this, project.BackupDirectory);
                File.Delete(path);
                project.Note("Предметы: правок не осталось");
            }
            return;
        }
        EckJson.Save(path, this, project.BackupDirectory);
        project.Note($"Предметы: сохранены правки {Items.Count} предметов" + (OwnCount > 0 ? $", своих предметов {OwnCount}" : ""));
        Log.Info("items", $"Правки предметов сохранены в проект «{project.Name}»: {Count - OwnCount} полей у {Items.Count} предметов" +
                          (TextCount > 0 ? $" (своих текстов {TextCount})" : "") + (OwnCount > 0 ? $", своих предметов {OwnCount}" : ""));
    }

    /// <summary>
    /// The changed objdb.rdb (and objstrings.rdb when items have own texts) for a playtest copy of the project, empty
    /// when the project changes no items. Goes into the same list as the levels (one rebuilt Resource.rpk,
    /// <see cref="LevelPlaytest.Overrides"/>).
    /// </summary>
    public static List<BuiltLevel> Build(GameData game, EckProject project)
    {
        var edits = Load(project);
        if (edits.Count == 0)
            return [];
        var skipped = new List<string>();
        var (data, strings) = edits.ApplyAll(game.Read(Target), game.Read(StringsTarget), skipped);
        Log.Info("items", $"Предметы проекта «{project.Name}»: изменено полей {edits.Count - skipped.Count} у {edits.Items.Count} предметов" +
                          (skipped.Count > 0 ? $", пропущено {skipped.Count}" : ""));
        var built = new List<BuiltLevel> { new(RelativePath, Target, data, edits.Items.Count) { Title = edits.OwnCount > 0 ? $"База предметов: своих {edits.OwnCount}, изменённых {edits.Items.Count(i => edits.OwnOf(i.Id) == null)}" : null } };
        if (strings != null)
            built.Add(new BuiltLevel(RelativePath, StringsTarget, strings, edits.TextCount)
            {
                Title = $"Названия и описания предметов ({edits.TextCount})",
            });
        built.AddRange(edits.OwnModelsOfItems(game, project));
        return built;
    }
}
