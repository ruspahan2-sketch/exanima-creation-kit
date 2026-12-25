using System.Text.RegularExpressions;
using Eck.Core.Formats.Rdb;
using Eck.Core.IO;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Physics;

namespace Eck.Core.Assets;

/// <summary>Where a model stands in a level of the game: how many times and as what (обстановка, объект шаблона).</summary>
public sealed record AssetUse(string Level, int Count, string How);

/// <summary>
/// Which levels of the game use a model (ТЗ §12.1 «поиск зависимостей», the reverse side; the forward side — a model's
/// materials and their textures — the preview shows from the model itself): <c>Objlib.rpk</c> models by the names of
/// the placements, <c>Objects.rpk</c> models by the templates (the level's own or objdb.rdb) of the objects of its
/// database. Since 0.9.30 also the things that lie in the storages (the container part of a chest's template) and that
/// the creatures hold, wear or carry (their records in the level's creature base), and who uses a sound: the weapons of
/// a hit-sound set, the surfaces of a physical material, the creatures of a voice. Built once from all levels (about a
/// second).
/// </summary>
public sealed class AssetUsage
{
    private readonly Dictionary<string, List<AssetUse>> _uses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<AssetUse>> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, int>> _voices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, List<string>> _hitSets = new();

    public int Levels { get; private set; }
    /// <summary>Storages read (placed chests and the like with a container part).</summary>
    public int Storages { get; private set; }
    /// <summary>Creatures read (of the levels' own creature bases).</summary>
    public int Creatures { get; private set; }

    /// <summary>How a held thing is used.</summary>
    public const string InStorage = "в хранилищах", OnCreature = "у существ";

    public static AssetUsage Build(GameData game)
    {
        var u = new AssetUsage();
        RdbDatabase? globals = null;
        try
        {
            globals = RdbDatabase.Parse(game.Read(new AssetPath("Resource.rpk", "objdb.rdb")));
        }
        catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException)
        {
        }
        foreach (var path in LevelScene.FindLevels(game))
        {
            RfcFile level;
            try
            {
                level = RfcReader.Parse(game.Read(path));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException)
            {
                continue;
            }
            u.Levels++;
            string name = Path.GetFileNameWithoutExtension(path.Entry);
            var counts = new Dictionary<(string Package, string Model), int>();
            foreach (var p in level.Chunks.OfType<RfcPlacementsChunk>().SelectMany(c => c.Items))
                Add(counts, LevelScene.Library, p.Name.Text);
            var stored = new Dictionary<(string, string), int>();
            var carried = new Dictionary<(string, string), int>();
            RdbDatabase? own = null;
            if (level.ObjectDb is { } odb)
            {
                try
                {
                    own = odb.Templates is { } t ? RdbDatabase.Parse(t) : null;
                }
                catch (Exception ex) when (ex is EckFormatException or InvalidDataException or ArgumentException)
                {
                }
                foreach (var i in odb.Instances)
                {
                    if (ModelOf(i, own, globals) is { Length: > 0 } model && !model.StartsWith('@'))
                        Add(counts, LevelObjects.Library, model);
                    // a storage: what its template's container part holds
                    var db = i.UsesLevelTemplate ? own : i.UsesOtherBase ? null : globals;
                    if (db?.Part(i.TemplateId, RdbPart.Container) is not { } part || !ContainerPart.IsValid(part))
                        continue;
                    u.Storages++;
                    foreach (var e in ContainerPart.Entries(part).Where(e => !e.IsEmpty))
                    {
                        if (ModelOfRef(e.Ref, own, globals) is { Length: > 0 } held && !held.StartsWith('@'))
                            Add(stored, LevelObjects.Library, held);
                    }
                }
            }
            // the creatures of the level's own base: two hands, what they wear, what they carry
            try
            {
                var creatures = LevelCreatures.Records(level);
                var cbase = creatures.Count > 0 && LevelCreatures.BaseChunk(level) is { } chunk ? CreatureBase.Parse(chunk) : null;
                foreach (var c in creatures.Where(c => c.FromLevelBase))
                {
                    if (cbase?.Record(c.Template) is not { } r || !CharacterRecord.IsValid(r))
                        continue;
                    u.Creatures++;
                    var voice = CharacterRecord.Voice(r).Trim();
                    if (voice.Length > 0)
                    {
                        if (!u._voices.TryGetValue(voice, out var byLevel))
                            u._voices[voice] = byLevel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        byLevel[name] = byLevel.GetValueOrDefault(name) + 1;
                    }
                    var refs = new List<uint> { CharacterRecord.Hand(r, 0), CharacterRecord.Hand(r, 1) };
                    refs.AddRange(CharacterRecord.Worn(r));
                    refs.AddRange(CharacterRecord.Inventory(r).Select(e => e.Ref));
                    foreach (var reference in refs.Where(x => x != 0))
                    {
                        if (ModelOfRef(reference, own, globals) is { Length: > 0 } held && !held.StartsWith('@'))
                            Add(carried, LevelObjects.Library, held);
                    }
                }
            }
            catch (Exception ex) when (ex is EckFormatException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
            }
            Put(u._uses, counts, name, package => package == LevelScene.Library ? "обстановка" : "объект");
            Put(u._held, stored, name, _ => InStorage);
            Put(u._held, carried, name, _ => OnCreature);
        }
        // the weapons of objdb.rdb by their hit-sound set (the field «Звук удара»)
        if (globals != null && ItemStats.All.FirstOrDefault(st => st.Key == "sound") is { } soundStat)
        {
            foreach (var e in globals.Entries)
            {
                if (globals.Record(e.Id) is not { } record || ItemStats.Read(record, soundStat) is not { } set)
                    continue;
                if (!u._hitSets.TryGetValue(set, out var list))
                    u._hitSets[set] = list = [];
                list.Add(globals.Name(e.Id) ?? $"#{e.Id}");
            }
        }
        return u;

        static void Put(Dictionary<string, List<AssetUse>> into, Dictionary<(string, string), int> counts, string level, Func<string, string> how)
        {
            foreach (var ((package, model), n) in counts)
            {
                var key = Key(package, model);
                if (!into.TryGetValue(key, out var list))
                    into[key] = list = [];
                list.Add(new AssetUse(level, n, how(package)));
            }
        }

        // a reference of a container entry or a creature record: bit 31 — the level's template, bit 30 — another base
        static string? ModelOfRef(uint reference, RdbDatabase? own, RdbDatabase? globals)
        {
            if ((reference & 0x40000000) != 0)
                return null;
            bool local = (reference & 0x80000000) != 0;
            var db = local ? own : globals;
            uint id = reference & 0x3FFFFFFF;
            if (db == null || !db.Contains(id))
                return null;
            uint source = local && db.Part(id, RdbPart.Base) is { Length: >= 24 } b
                ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;
            return source != 0 && globals != null && db.Part(id, RdbPart.Item) != null && globals.Part(source, RdbPart.Item) != null
                ? globals.Model(source)
                : db.Model(id);
        }

        // as LevelObjects.Describe: a level template linked to a source template takes the source's model when the
        // game loads the level (exanima01's torches are such templates), one without a source keeps its own
        static string? ModelOf(RfcObjectInstance i, RdbDatabase? own, RdbDatabase? globals)
        {
            var db = i.UsesLevelTemplate ? own : i.UsesOtherBase ? null : globals;
            uint id = i.TemplateId;
            if (db == null || !db.Contains(id))
                return null;
            uint source = i.UsesLevelTemplate && db.Part(id, RdbPart.Base) is { Length: >= 24 } b
                ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)) : 0;
            return source != 0 && globals != null && db.Part(id, RdbPart.Item) != null && globals.Part(source, RdbPart.Item) != null
                ? globals.Model(source)
                : db.Model(id);
        }

        static void Add(Dictionary<(string, string), int> counts, string package, string model)
        {
            var k = (package, Path.GetFileNameWithoutExtension(model));
            counts[k] = counts.GetValueOrDefault(k) + 1;
        }
    }

    /// <summary>The levels a model of <c>Objlib.rpk</c> or <c>Objects.rpk</c> stands in, most uses first.</summary>
    public IReadOnlyList<AssetUse> Of(AssetPath model) =>
        _uses.TryGetValue(Key(model.Package, model.Name), out var list)
            ? list.OrderByDescending(x => x.Count).ThenBy(x => x.Level, StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>The held things («objects.rpk/…» keys), for a look over all of them.</summary>
    public IReadOnlyCollection<string> HeldModels => _held.Keys;

    /// <summary>The creature voices met in the levels' creature bases (as stored) and how many creatures have each.</summary>
    public IReadOnlyDictionary<string, int> Voices => _voices.ToDictionary(v => v.Key, v => v.Value.Values.Sum(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a thing of <c>Objects.rpk</c> lies in storages or is held, worn, carried by creatures, most first.</summary>
    public IReadOnlyList<AssetUse> Held(AssetPath model) =>
        _held.TryGetValue(Key(model.Package, model.Name), out var list)
            ? list.OrderBy(x => x.How == InStorage ? 0 : 1).ThenByDescending(x => x.Count).ThenBy(x => x.Level, StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>
    /// «В уровнях игры» of a model: where it stands, then where it lies in storages and who holds it. One line per way;
    /// «Ни в одном…» when nowhere.
    /// </summary>
    public string ModelText(AssetPath model)
    {
        var lines = new List<string>();
        void Way(string how, IReadOnlyList<AssetUse> uses)
        {
            if (uses.Count > 0)
                lines.Add($"{how}: {uses.Count} из {Levels} уровней, всего {uses.Sum(x => x.Count)} раз — " +
                          string.Join(", ", uses.Select(x => $"{x.Level} ×{x.Count}")));
        }
        var placed = Of(model);
        Way(placed.Count > 0 ? placed[0].How : "стоит", placed);
        var held = Held(model);
        Way("лежит в хранилищах", held.Where(x => x.How == InStorage).ToList());
        Way("у существ (в руках, надето, в сумке)", held.Where(x => x.How == OnCreature).ToList());
        if (lines.Count > 0 && Path.GetFileNameWithoutExtension(model.Name).Equals("droptable", StringComparison.OrdinalIgnoreCase))
            lines.Add("Модель droptable — у таблиц добычи: при загрузке уровня игра кладёт вместо такой записи случайную вещь из таблицы.");
        return lines.Count == 0 ? $"Ни в одном из {Levels} уровней игры не стоит, не лежит в хранилищах и нет у существ." : string.Join("\n", lines);
    }

    private static readonly Regex Impact = new(@"^(?<code>[a-z]+)col\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Hit = new(@"^wh_(?<set>[a-z]+)\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Voice = new(@"^v(?<voice>[a-z]+\d+)_(?<what>grunts|groans|groanh)\d*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Who uses a sound of <c>Sound.rpk</c>, from its name: a hit-sound set (the weapons whose «Звук удара» picks it —
    /// the set names are the game's table), an impact sound of a physical material (the names match the codes one to
    /// one — PARTIALLY VERIFIED), a creature voice (the creatures keep voice numbers vi01…vi09, which files a number picks
    /// is UNKNOWN); else the data the kit reads do not name it.
    /// </summary>
    public string SoundText(AssetPath sound)
    {
        var stem = Path.GetFileNameWithoutExtension(sound.Name);
        if (Hit.Match(stem) is { Success: true } h)
        {
            var set = h.Groups["set"].Value;
            // the game's table names a set once or twice (1 and 4 — WH_MaceMA, 3 and 5 — WH_ClubMW)
            var values = Enumerable.Range(0, ItemStats.HitSounds.Count)
                .Where(k => ItemStats.HitSounds[k].Contains($"(WH_{set})", StringComparison.OrdinalIgnoreCase)).ToList();
            if (values.Count == 0)
                return $"Звук попадания «WH_{set}»: в таблице наборов звуков удара оружия его нет (там — " +
                       string.Join(", ", ItemStats.HitSounds.Select(x => x[(x.IndexOf('(') + 1)..^1]).Distinct()) +
                       "); какое действие его играет — UNKNOWN.";
            var weapons = values.SelectMany(k => _hitSets.GetValueOrDefault(k) ?? []).ToList();
            var named = ItemStats.HitSounds[values[0]];
            named = named[(named.IndexOf('(') + 1)..^1];
            var head = $"Набор звуков удара {named} (значение поля «Звук удара» {string.Join(" или ", values)})";
            return weapons.Count == 0
                ? head + ": в базе objdb.rdb это значение не стоит ни у одного шаблона (оружие существ, например когти, задаётся не там) — кто его выбирает, UNKNOWN."
                : head + $": у {weapons.Count} шаблонов базы objdb.rdb — " + string.Join(", ", weapons.Take(12)) +
                  (weapons.Count > 12 ? $" и ещё {weapons.Count - 12}" : "") + ".";
        }
        if (Impact.Match(stem) is { Success: true } m)
        {
            var info = PhysicsMaterials.Of(m.Groups["code"].Value);
            return $"Звук удара поверхности с физическим материалом «{info.Title}»: имена звуков удара совпадают с кодами материалов " +
                   "(PARTIALLY VERIFIED); какие модели с ним — окно «Физика предметов».";
        }
        if (Voice.Match(stem) is { Success: true })
        {
            // the creatures keep a voice number (vi01…vi09); which set of files a number and a body pick is not in the data
            var voices = Voices.OrderByDescending(x => x.Value).Select(x => $"{x.Key} ×{x.Value}").ToList();
            return "Голос существа (стоны и крики; по имени звука). Существа уровней хранят голос номером" +
                   (voices.Count > 0 ? $" ({string.Join(", ", voices)} у {Creatures} существ)" : "") +
                   ", а не именем набора: какой номер и какое тело выбирают этот набор, — UNKNOWN.";
        }
        return "В уровнях и базе предметов, которые читает комплект, этот звук не назван: его выбирает код игры (шаги, одежда, " +
               "двери, окружение…) — откуда именно, UNKNOWN.";
    }

    private static string Key(string package, string model) =>
        Path.GetFileName(package).ToLowerInvariant() + "/" + Path.GetFileNameWithoutExtension(model).ToLowerInvariant();
}
