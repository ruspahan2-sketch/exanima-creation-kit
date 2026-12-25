using System.Security.Cryptography;
using Avalonia.Media.Imaging;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// What the long lists of things say of each (0.9.54; <see cref="SearchList"/>): the game has 48 different things called «Helmet». A line has the
/// Russian word and the game's own name of the record, its picture, what it is made of and how it protects; the groups over a list — whom a garment
/// suits, where it is worn, what a weapon is.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The first group of clothes: cut for the body of the creature that is chosen.</summary>
    private const string Suits = "Подходит расе", Ogres = "Огра";

    private readonly Dictionary<(uint Id, int Race), PickRow> _thingRows = new();

    /// <summary>A line for a thing of the game or of the project; <paramref name="race"/> — whom it is for, 0 — nobody in particular.</summary>
    private PickRow ThingRow(LevelObjects.ItemTemplate t, int race, LevelObjects.Globals globals)
    {
        // a key or a table of the level itself: its name says all
        if (t.IsTable || (t.Ref & 0xC0000000) != 0)
            return new PickRow(t.Label, Groups: t.IsTable ? ["Таблицы"] : ["Из уровня"]);
        if (_thingRows.TryGetValue((t.Ref, race), out var ready))
            return ready;
        var db = globals.Database;
        var model = db.Model(t.Ref);
        bool own = t.Ref >= ItemEdits.FirstOwn, ogres = ItemWords.OgreMade(t.Title, t.Name, model);
        string? word = ItemWords.Of(t.Title, t.Name, model);
        // «Шлем · Barbute A»; the project's own thing has its name
        string called = word ?? t.Title ?? t.Name;
        string title = own ? $"★ {t.Title ?? t.Name}" : called + (t.Name.Length > 0 && t.Name != called && !t.Name.Contains("##") ? $" · {t.Name}" : "");
        var part = db.Part(t.Ref, RdbPart.Apparel);
        var cut = Apparel.Read(part);
        var note = new List<string>();
        var groups = new List<string>();
        string words = $"{t.Name} {t.Title} {word} {model}";
        bool faint = false;
        if (cut != null)
        {
            bool suits = race == 0 || ItemWords.Fits(race, t.Title, t.Name, cut.Model);
            faint = !suits;
            if (race != 0 && suits)
                groups.Add(Suits);
            if (ItemWords.WornGroup(t.Title, t.Name, cut) is { } where)
                groups.Add(where);
            if (ItemWords.Stuff(cut) is { Length: > 0 } stuff)
                note.Add(stuff);
            if (ItemWords.Protection(part) is > 0 and var guard)
                note.Add($"защита {guard}");
            if (faint)
                note.Add(ogres ? "сделано на огра" : "сделано на человека");
            words += $" {string.Join(' ', ItemWords.Zones(cut))} броня одежда";
        }
        else
        {
            var kind = LevelObjects.Classify(db.KindOf(t.Ref), model ?? "", false);
            groups.Add(kind switch { LevelObjectKind.Weapon or LevelObjectKind.Shield => ItemWords.GroupOf(t.Title, t.Name) ?? ItemWords.Tools, _ => ItemWords.Tools });
            if (db.Part(t.Ref, RdbPart.Weapon) is { } weapon && kind == LevelObjectKind.Weapon)
            {
                if (WeaponKinds.ForBoth(weapon))
                    note.Add("обе руки");
                words += " оружие";
            }
            if (ogres)
                groups.Add(Ogres);
        }
        if (t.Title is { Length: > 0 } game && game != t.Name && !own)
            note.Add(game);
        note.Add(CharacterRecord.Code(t.Ref));
        return _thingRows[(t.Ref, race)] = new PickRow(title, string.Join(" · ", note), words, groups, ItemPicture(t.Ref, db), faint);
    }

    /// <summary>The picture of a thing, the one its tile in the library has; a garment without a model for the floor — as it is worn; null — the game has neither.</summary>
    private Func<Action<Bitmap?>, Action>? ItemPicture(uint id, RdbDatabase db)
    {
        if (_game is not { } game)
            return null;
        var (key, scene) = ItemScene(game, id, db);
        return scene == null ? null : Pictured(key, scene, keep: id < ItemEdits.FirstOwn);
    }

    /// <summary>What a thing looks like and the word its picture is kept by: the same record, the same picture (an own item changes).</summary>
    private static (string Key, Func<ModelLibrary, Task<StageScene?>>? Scene) ItemScene(GameData game, uint id, RdbDatabase db)
    {
        var model = db.Model(id) ?? "";
        var look = SHA1.HashData([.. db.Part(id, RdbPart.Weapon) ?? [], .. db.Part(id, RdbPart.Apparel) ?? []]);
        string key = $"item|{id}|{model}|{game.OwnStamp(game.ItemModelPath(model))}|{Convert.ToHexString(look)}";
        if (HasModel(game, model))
            return (key, library => StageScene.Item(library, game, db, id));
        return Apparel.Read(db.Part(id, RdbPart.Apparel)) is { } cut && game.FindEntry(cut.ModelPath) != null ? ("worn" + key, library => StageScene.Worn(library, game, id, cut.ModelPath)) : (key, null);
    }

    /// <summary>Clothes for a race: what suits it first, from the head down, by the word.</summary>
    private List<LevelObjects.ItemTemplate> ClothesFor(int race, LevelObjects.Globals globals)
    {
        if (_clothesFor?.Race == race)
            return _clothesFor.Value.Things;
        var list = (_apparel ??= LevelObjects.GlobalTemplates(globals, LevelObjectKind.Apparel)).Select(t => (Thing: t, Row: ThingRow(t, race, globals)))
            .OrderBy(x => x.Row.Faint).ThenBy(x => ItemWords.WornGroups.ToList().IndexOf(x.Row.Groups!.FirstOrDefault(g => g != Suits) ?? "") is var k && k < 0 ? 99 : k)
            .ThenBy(x => x.Row.Title, StringComparer.CurrentCultureIgnoreCase).Select(x => x.Thing).ToList();
        _clothesFor = (race, list);
        return list;
    }

    private (int Race, List<LevelObjects.ItemTemplate> Things)? _clothesFor;

    private PickView ClothesView(IReadOnlyList<LevelObjects.ItemTemplate> things, int race, LevelObjects.Globals globals) =>
        new(() => things.Select(t => ThingRow(t, race, globals)).ToList(), [Suits, .. ItemWords.WornGroups], Suits);

    /// <summary>Things of any kind: weapons by what they are, the rest together. <paramref name="lead"/> — lines before them that are no things («— ничего —»).</summary>
    private PickView ThingsView(IReadOnlyList<LevelObjects.ItemTemplate> things, LevelObjects.Globals globals, IReadOnlyList<string>? lead = null) =>
        new(() => (lead ?? []).Select(l => new PickRow(l)).Concat(things.Select(t => ThingRow(t, 0, globals))).ToList(),
            ["Из уровня", "Таблицы", .. ItemWords.HeldGroups, .. ItemWords.WornGroups, Ogres]);

    /// <summary>The project's things or the game changed: the lines are made anew.</summary>
    private void ForgetThingRows()
    {
        _thingRows.Clear();
        _clothesFor = null;
        _carried = null;
    }

    private Dictionary<uint, LevelObjects.ItemTemplate>? _carried;

    /// <summary>The same lines for the blocks of abilities and events, by the number and the label they have.</summary>
    private PickRow ThingLine(uint id, string label)
    {
        if (_globals is not { } globals)
            return new PickRow(label);
        _carried ??= LevelObjects.ContainerItems(globals, int.MaxValue).GroupBy(t => t.Ref).ToDictionary(g => g.Key, g => g.First());
        return _carried.TryGetValue(id, out var t) ? ThingRow(t, 0, globals) : new PickRow(label);
    }
}
