using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Core.Items;

/// <summary>
/// An item of the project's own (spec §7.1, 0.9.49): a new record of <c>objdb.rdb</c>, a copy of a game's one with its own
/// number. Its name, description and numbers are changes like those of the game's items (<see cref="ItemEdit"/> with this
/// <see cref="Id"/>); here is what a change of the game's item may not touch: the model, the look, the kind of weapon.
/// </summary>
public sealed class OwnItem
{
    /// <summary>The number in the base: after all of the game's, a block of a hundred for a project (<see cref="ItemEdits.FirstId"/>).</summary>
    public uint Id { get; set; }
    /// <summary>The game's item it is made of.</summary>
    public uint From { get; set; }
    /// <summary>The record's own name, up to 15 Latin letters: the game's scripts and logs know the item by it.</summary>
    public string Name { get; set; } = "";
    /// <summary>Another model: one of the game (<c>Objects.rpk</c>) or an own one of the project; null — the source's.</summary>
    public string? Model { get; set; }
    /// <summary>The kind and hold of a weapon (<see cref="WeaponKinds"/>); null — the source's.</summary>
    public uint? Kind { get; set; }
    /// <summary>The look written out («Вид»): the weapon's or garment's part in Base64, only its look is taken; null — the source's.</summary>
    public string? Look { get; set; }

    [JsonIgnore]
    public byte[]? LookBytes
    {
        get
        {
            if (Look == null)
                return null;
            try { return Convert.FromBase64String(Look); }
            catch (FormatException) { return null; }
        }
        set => Look = value == null ? null : Convert.ToBase64String(value);
    }
}

/// <summary>
/// What a weapon is and how it is held: the low bits of the class word of part 0x4000 (bits 0–2 — edge, head, stick, flail;
/// 4–6 — one hand, two, pole; 8–10 — the long swords). The combinations the game's 208 weapons have [VERIFIED: data;
/// FUN_100152660 makes the stance and the set of blows of it].
/// </summary>
public static class WeaponKinds
{
    public const uint Mask = 0x7FF;

    public static readonly IReadOnlyList<(uint Code, string Title, string Hint)> All =
    [
        (0x011, "Клинок, одной рукой", "Мечи, фальшионы, кинжалы, ножи: рубят и колют; вторая рука свободна для щита"),
        (0x421, "Длинный меч, двумя руками", "Двуручные мечи, Longsword, Grand Falchion"),
        (0x521, "Большой меч, двумя руками", "Greatsword"),
        (0x012, "Топор, булава, молот — одной рукой", "Вес на конце; вторая рука свободна для щита"),
        (0x022, "Топор, булава, молот — двумя руками", "Боевые топоры, кувалды, бердыши"),
        (0x032, "Древковое", "Копья, алебарды, глефы: длинное древко, удары и уколы издали"),
        (0x013, "Палка, дубинка — одной рукой", "Дубинки, трости, жезлы"),
        (0x023, "Брус, большая палка — двумя руками", "Мётлы, брусья, костыли"),
        (0x033, "Посох", "Quarterstaff: держат ближе к середине"),
        (0x014, "Цеп", "Flail: боёк на цепи (у модели без цепи — просто дубинка)"),
    ];

    public static uint Of(ReadOnlySpan<byte> weapon) => weapon.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(weapon) & Mask : 0;

    public static string Title(uint code) => All.FirstOrDefault(k => k.Code == (code & Mask)).Title ?? $"0x{code & Mask:X}";

    /// <summary>One hand is free for a shield, a torch or another weapon.</summary>
    public static bool LeavesHand(uint code) => (code >> 4 & 7) == 1;

    /// <summary>
    /// Why the things of two hands do not go together; null — they do. A weapon for both hands or a pole with something in
    /// the other hand: none of the 195 creatures of the game's levels that hold one has it, all 39 with a shield or a second
    /// weapon hold a one-handed one [VERIFIED: data]. One for both hands in the second hand alone: the game finds no grip for it
    /// and says so in its log at every change of the stance («Invalid weapon grip configuration», FUN_100154530) [VERIFIED: in
    /// the game, 2026-12-23].
    /// </summary>
    public static string? HandsProblem(ReadOnlySpan<byte> right, bool leftTaken, ReadOnlySpan<byte> left = default) =>
        ForBoth(left) ? "Оружие для двух рук — во второй руке: игра не найдёт, как его держать. Дайте его в первую руку («В руке»), вторую оставьте пустой."
        : leftTaken && ForBoth(right) ? "Это оружие держат двумя руками: ни у одного существа игры с таким нет ничего во второй руке. Уберите щит или возьмите одноручное."
        : null;

    /// <summary>A weapon that takes both hands.</summary>
    public static bool ForBoth(ReadOnlySpan<byte> weapon) => weapon.Length >= 4 && Of(weapon) is var code and not 0 && !LeavesHand(code);
}

public sealed partial class ItemEdits
{
    /// <summary>The first number own items may have (the game's go up to 1423), how many numbers a project gets, how many blocks there are — all under 65 536.</summary>
    public const uint FirstOwn = 2000, OwnBlock = 100, OwnBlocks = 630;

    /// <summary>The project's own items; null — none (the file stays readable by older versions).</summary>
    public List<OwnItem>? Own { get; set; }

    [JsonIgnore]
    public int OwnCount => Own?.Count ?? 0;

    public OwnItem? OwnOf(uint id) => Own?.FirstOrDefault(o => o.Id == id);

    /// <summary>The project's first number: the same for the project always, so mods of different authors seldom meet.</summary>
    public static uint FirstId(EckProject project)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(project.Id));
        return FirstOwn + BinaryPrimitives.ReadUInt32LittleEndian(hash) % OwnBlocks * OwnBlock;
    }

    /// <summary>
    /// A new item made of one of the game's (or of an own one: then a copy of it with its changes). The name in the game is
    /// <paramref name="title"/> when the game can show it.
    /// </summary>
    public OwnItem AddOwn(EckProject project, LevelObjects.Globals globals, uint from, string title)
    {
        var source = OwnOf(from);
        uint root = source?.From ?? from;
        if (globals.Database.Part(root, RdbPart.Item) == null)
            throw new ArgumentException($"Предмета {root} в базе игры нет");
        uint id = FirstId(project), last = Math.Max(FirstOwn, globals.Database.Entries.Where(e => OwnOf(e.Id) == null).Select(e => e.Id).DefaultIfEmpty().Max() + 1);
        id = Math.Max(id, last);
        while (globals.Database.Contains(id) || OwnOf(id) != null)
            id++;
        var item = new OwnItem
        {
            Id = id, From = root, Name = OwnName(globals.Database, globals.Database.Name(root) ?? "Item"),
            Model = source?.Model, Kind = source?.Kind, Look = source?.Look,
        };
        Own ??= new();
        Own.Add(item);
        Own.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (source != null && Items.FirstOrDefault(i => i.Id == from) is { } changes)
        {
            Items.Add(new ItemEdit
            {
                Id = id, Name = title, Stats = new(changes.Stats, StringComparer.Ordinal), Title = changes.Title, Description = changes.Description,
                Food = changes.Food == null ? null : new ItemFood { Fat = changes.Food.Fat, Drink = changes.Food.Drink },
            });
            Items.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        SetTitle(id, title, title);
        return item;
    }

    /// <summary>
    /// Why another model cannot be given to an item; null — it can. A weapon of pieces becomes one of a whole model, as sixty
    /// of the game's are: the pieces and their bonuses go, its own numbers stay [VERIFIED: code FUN_1000e66d0,
    /// FUN_1001efe70: only «@…» is put together]. The game reckons the reach from the top of the model over its zero, the
    /// striking zone as a share of it (FUN_100165ad0, part 0x4000 +0x35, +0x36 in halves of a percent).
    /// </summary>
    public static string? CannotHaveModel(RdbDatabase db, OwnItem own) =>
        db.Part(own.From, RdbPart.Apparel) != null ? "У одежды модель — её крой: он сшит под тело. Меняются материалы, краски и износ («Вид»)" :
        string.IsNullOrEmpty(db.Model(own.From)) ? "У исходного предмета нет модели" : null;

    /// <summary>A name nobody has in the base: the source's with a number, 15 letters at most.</summary>
    private string OwnName(RdbDatabase db, string like)
    {
        var taken = new HashSet<string>(db.Entries.Select(e => db.Name(e.Id) ?? ""), StringComparer.OrdinalIgnoreCase);
        foreach (var o in Own ?? [])
            taken.Add(o.Name);
        for (int n = 1; ; n++)
        {
            string tail = $" my{n}";
            string name = like[..Math.Min(like.Length, 15 - tail.Length)].TrimEnd() + tail;
            if (!taken.Contains(name))
                return name;
        }
    }

    /// <summary>Takes an own item out, with its numbers and texts. False — there was none.</summary>
    public bool RemoveOwn(uint id)
    {
        if (Own == null || Own.RemoveAll(o => o.Id == id) == 0)
            return false;
        if (Own.Count == 0)
            Own = null;
        Reset(id);
        return true;
    }

    /// <summary>
    /// The base with the own items added after the game's (the game finds a record by its number, dividing the list in
    /// halves, FUN_100104660): each a copy of its source with its own name, model, kind and look.
    /// </summary>
    public byte[] Extend(byte[] objdb, List<string>? skipped = null)
    {
        foreach (var own in (Own ?? []).OrderBy(o => o.Id))
        {
            var db = RdbDatabase.Parse(objdb);
            if (own.From >= FirstOwn && OwnOf(own.From) == null || db.Part(own.From, RdbPart.Item) == null)
            {
                Skip(skipped, $"«{own.Name}» сделан из предмета {own.From}, а его в базе игры нет");
                continue;
            }
            if (db.Entries.Count > 0 && own.Id <= db.Entries[^1].Id)
            {
                Skip(skipped, $"«{own.Name}»: номер {own.Id} уже занят в базе игры");
                continue;
            }
            objdb = LevelTemplates.Add(objdb, own.Id, db.KindOf(own.From), OwnRecord(db, own, skipped));
        }
        return objdb;
    }

    private static byte[] OwnRecord(RdbDatabase db, OwnItem own, List<string>? skipped)
    {
        var record = db.Record(own.From)!;
        void Change(uint part, Action<byte[]> change)
        {
            if (TemplateRecord.Part(record, part) is not { } data)
                return;
            data = (byte[])data.Clone();
            change(data);
            record = TemplateRecord.WithPart(record, part, data);
        }
        Change(RdbPart.Base, d => Text16(d, own.Name));
        if (own.Model is { } model)
            Change(RdbPart.Item, d => Text16(d, model));
        var look = own.LookBytes;
        if (own.Look != null && look == null)
            Skip(skipped, $"«{own.Name}»: вид записан с ошибкой — взят вид исходного предмета");
        Change(RdbPart.Weapon, d =>
        {
            if (look != null && look.Length == d.Length)
                ThingLook.TakeWeapon(look, d);
            if (own.Kind is { } kind)
                BinaryPrimitives.WriteUInt32LittleEndian(d, BinaryPrimitives.ReadUInt32LittleEndian(d) & ~WeaponKinds.Mask | kind & WeaponKinds.Mask);
        });
        Change(RdbPart.Apparel, d =>
        {
            if (look != null && look.Length == d.Length)
                ThingLook.TakeGarment(look, d);
        });
        return record;
    }

    /// <summary>
    /// The project's own models its own items have, for Objects.rpk of the game: the only place it looks for the model of an
    /// item. A thing of the game always has a body, so a model that stands still becomes as heavy as the source's here.
    /// </summary>
    private IEnumerable<BuiltLevel> OwnModelsOfItems(GameData game, EckProject project)
    {
        if (Own?.Any(o => o.Model != null) != true)
            yield break;
        var set = OwnModels.Load(project);
        var db = RdbDatabase.Parse(game.Read(Target));
        foreach (var own in Own.Where(o => o.Model != null).DistinctBy(o => o.Model, StringComparer.OrdinalIgnoreCase))
        {
            if (set.Find(own.Model!) is not { } model || game.FindEntry(new AssetPath(LevelObjects.Library, own.Model!)) != null)
                continue;
            var thing = model.Clone();
            thing.Mass ??= MassOf(game, project, db.Model(own.From), thing);
            thing.Solid = true;
            yield return new BuiltLevel(OwnModels.File, new AssetPath(LevelObjects.Library, model.Name), Formats.Rfc.RfcWriter.Write(OwnModels.Build(game, project, thing).File), 1)
            {
                Adds = true, Title = $"Модель своего предмета «{model.Title}»",
            };
        }
    }

    /// <summary>
    /// The kilograms of an item with an own model: the source's model weighs that much, or a thing of this size does. A
    /// weapon in the hand gets its mass of its numbers from the game anyway (FUN_100165420).
    /// </summary>
    private static float MassOf(GameData game, EckProject project, string? source, OwnModel model)
    {
        if (source != null && game.FindEntry(new AssetPath(LevelObjects.Library, source)) != null)
        {
            try
            {
                float mass = Physics.PhysicsModel.Read(game.Read(new AssetPath(LevelObjects.Library, source))).TotalMass;
                if (mass >= 0.01f)
                    return mass;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
            {
                Log.Warn("items", $"{source}: масса модели не прочитана: {ex.Message}");
            }
        }
        return OwnModels.UsualMass(model, Models.ModelBuilder.Build(OwnModels.Build(game, project, model).File).Size);
    }

    private static void Text16(byte[] d, string text)
    {
        if (d.Length < 16)
            return;
        Array.Clear(d, 0, 16);
        var bytes = Encoding.Latin1.GetBytes(text.Length > 15 ? text[..15] : text);
        bytes.CopyTo(d, 0);
    }

    /// <summary>
    /// Shows the project's own items in the item base of the game: levels, lists, creatures' hands see them
    /// (<see cref="LevelObjects.Globals.Load"/>) with their names and look; the changed numbers of any item are not there —
    /// they are shown as changes. No project or no own items — the game's base alone. True — something is different now.
    /// </summary>
    public static bool Show(GameData game, ItemEdits? edits)
    {
        var before = game.OwnItems;
        if (edits is not { OwnCount: > 0 })
        {
            game.OwnItems = null;
            return before != null;
        }
        var mine = new ItemEdits { Own = edits.Own };
        mine.Items.AddRange(edits.Items.Where(i => edits.OwnOf(i.Id) != null && i.Texts > 0).Select(i => new ItemEdit { Id = i.Id, Name = i.Name, Title = i.Title, Description = i.Description }));
        var strings = game.Read(StringsTarget);
        var (db, texts) = mine.ApplyAll(game.Read(Target), strings);
        texts ??= strings;
        if (before is { } was && was.Base.AsSpan().SequenceEqual(db) && was.Texts.AsSpan().SequenceEqual(texts))
            return false;
        game.OwnItems = (db, texts);
        return true;
    }

    /// <summary><see cref="Show(GameData, ItemEdits)"/> for a project; its file that cannot be read is told by whoever reads it.</summary>
    public static bool Show(GameData game, EckProject? project)
    {
        ItemEdits? edits = null;
        try
        {
            edits = project == null ? null : Load(project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Warn("items", $"{RelativePath} не читается: {ex.Message}");
        }
        return Show(game, edits);
    }

    /// <summary>Places of the project's levels an own item is at, for the user: «Стартовая комната: 2».</summary>
    public static List<string> UsesOf(GameData game, EckProject project, uint id)
    {
        var uses = new List<string>();
        foreach (var entry in project.Levels)
        {
            var path = project.LevelPath(entry);
            if (entry.SourceRef is not { } source || !File.Exists(path))
                continue;
            int n;
            try
            {
                n = CountIn(Formats.Rfc.RfcReader.Parse(File.ReadAllBytes(path)), id);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
            {
                Log.Warn("items", $"{entry.File} не читается: {ex.Message}");
                continue;
            }
            if (n > 0)
                uses.Add($"{(StartRoomLevel.IsProjectSource(source) ? StartLevels.TitleOf(source) : Path.GetFileNameWithoutExtension(source.Entry))} — {n}");
        }
        return uses;
    }

    /// <summary>How many things of a level are this item: lying in it, linked to it, in chests and on creatures, a key or a pass.</summary>
    public static int CountIn(Formats.Rfc.RfcFile level, uint id)
    {
        int n = 0;
        if (level.ObjectDb is { } odb)
        {
            n += odb.Instances.Count(i => !i.UsesLevelTemplate && !i.UsesOtherBase && i.TemplateId == id);
            if (odb.Templates is { } templates)
            {
                var db = RdbDatabase.Parse(templates);
                foreach (var e in db.Entries)
                    foreach (var (kind, d) in db.Parts(e.Id))
                        n += kind switch
                        {
                            RdbPart.Base => d.Length >= 24 && BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(20)) == id ? 1 : 0,
                            RdbPart.Container => ContainerPart.IsValid(d) ? ContainerPart.Entries(d).Count(c => c.Ref == id) : 0,
                            RdbPart.Door => DoorPart.Key(d) == id ? 1 : 0,
                            RdbPart.Trigger => LevelTrigger.Parse(d) is { Kind: TriggerKind.Alarm } t && t.B == id ? 1 : 0,
                            _ => 0,
                        };
            }
        }
        foreach (var raw in level.Chunks.OfType<Formats.Rfc.RfcRawTopChunk>().Where(c => c.Type == LevelCreatures.Chunk))
        {
            if (CreatureChunk.Parse(raw.Chunk.Data) is not { } chunk || CreatureBase.Parse(chunk.Head) is not { } people)
                continue;
            foreach (var c in chunk.Creatures.Where(c => c.FromLevelBase).Select(c => c.Template).Distinct())
                if (people.Record(c) is { } r && CharacterRecord.IsValid(r))
                    n += (CharacterRecord.Hand(r, 0) == id ? 1 : 0) + (CharacterRecord.Hand(r, 1) == id ? 1 : 0) + CharacterRecord.Worn(r).Count(w => w == id) +
                         // what a hand holds is in the bag's list too, marked so
                         CharacterRecord.Inventory(r).Count(i => i.Ref == id && !i.InHand);
        }
        return n;
    }
}
