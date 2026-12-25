using System.Buffers.Binary;
using System.Globalization;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Projects;

namespace Eck.Core.Characters;

/// <summary>One number of a race's record in races.rdb, as the user sees it.</summary>
/// <param name="Key">The key in the project's file and in the CLI.</param>
/// <param name="Offset">f32 of the record (the race object in memory points at the record: the code reads the same offsets).</param>
/// <param name="Scale">Record value = shown value × scale (centimetres for metres).</param>
/// <param name="Help">What the game's code does with it.</param>
public sealed record RaceField(string Key, string Title, string Unit, int Offset, float Scale, float Min, float Max, float Step, string Help)
{
    /// <summary>A speed: where the pace of its step animation is (frames a second); it follows the speed, so feet do not slide.</summary>
    public int Pace { get; init; }

    /// <summary>The highest value the code takes from the record (0 — no limit).</summary>
    public float CodeMax { get; init; }

    public string Show(float value) => value.ToString("0.##", CultureInfo.CurrentCulture) + (Unit.Length == 0 ? "" : Unit == "×" ? "" : " " + Unit);
}

/// <summary>A race with its numbers as they work in the game (what the code puts over the record is taken into account).</summary>
public sealed record RaceNumbers(int Id, string Name, IReadOnlyDictionary<string, float> Values)
{
    public float this[string key] => Values[key];

    /// <summary>«Скелет (Skeleton)».</summary>
    public string Title => RaceStats.TitleOf(Id, Name);
}

/// <summary>Changed numbers of one race; <see cref="Name"/> only helps reading the file.</summary>
public sealed class RaceEdit
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public SortedDictionary<string, float> Values { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>The project's changes of races (<c>characters/races.json</c>): only what differs from the game.</summary>
public sealed class RaceEditSet
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    public List<RaceEdit> Races { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Races.All(r => r.Values.Count == 0);

    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => Races.Sum(r => r.Values.Count);

    /// <summary>The project's value, null when the race keeps the game's.</summary>
    public float? Get(int race, string key) => Races.FirstOrDefault(r => r.Id == race)?.Values.TryGetValue(key, out float v) == true ? v : null;

    /// <summary>
    /// Sets a number (null or the game's own value — back to the game's). Throws <see cref="ArgumentOutOfRangeException"/>
    /// outside the field's limits. True when something changed.
    /// </summary>
    public bool Set(RaceNumbers game, string key, float? value)
    {
        var field = RaceStats.Find(key) ?? throw new ArgumentException($"Нет характеристики «{key}»");
        if (value is { } v)
        {
            if (float.IsNaN(v) || v < field.Min || v > field.Max)
                throw new ArgumentOutOfRangeException(null, $"{field.Title}: {v:0.###} вне {field.Min:0.##}…{field.Max:0.##}");
            if (MathF.Abs(v - game[key]) < 5e-4f)
                value = null;
        }
        var edit = Races.FirstOrDefault(r => r.Id == game.Id);
        if (value == null)
        {
            if (edit?.Values.Remove(key) != true)
                return false;
            if (edit.Values.Count == 0)
                Races.Remove(edit);
            return true;
        }
        if (edit == null)
        {
            edit = new RaceEdit { Id = game.Id, Name = game.Name };
            Races.Add(edit);
            Races.Sort((a, b) => a.Id.CompareTo(b.Id));
        }
        if (edit.Values.TryGetValue(key, out float old) && old == value.Value)
            return false;
        edit.Values[key] = value.Value;
        return true;
    }

    /// <summary>Forgets every change of a race. True when it had any.</summary>
    public bool Reset(int race) => Races.RemoveAll(r => r.Id == race) > 0;
}

/// <summary>
/// Characteristics of the game's races (<c>Resource.rpk/races.rdb</c>, 18 records of 624 bytes): speeds, health,
/// strength, mass, balance… Read in the code of Exanima.exe 0.9.5.2g (<c>research/evidence/races_report.md</c>): the
/// character is set up from its race's record by FUN_100173230 and FUN_1000e7850, the four gaits by FUN_10024e620. They
/// belong to a race as a whole — every creature of it in every level, and Human is the player too. For some races the
/// code puts its own health or balance over the record (<see cref="Overrides"/>): in the test copy the kit switches that
/// instruction off, and so does the installer in the copy with a mod (0.9.51, <see cref="Mods.ModNumbers"/>).
/// </summary>
public static class RaceStats
{
    public const string File = "characters/races.json";
    public static readonly AssetPath Target = RaceTable.Path;

    /// <summary>The player's race.</summary>
    public const int Human = 1;

    public static readonly IReadOnlyList<RaceField> Fields =
    [
        new("walk", "Шаг", "м/с", 0x94, 100, 0.1f, 10, 0.1f, "Спокойный шаг: дозор, прогулка. Анимация шага ускоряется вместе со скоростью.") { Pace = 0xa0 },
        new("run", "Бег", "м/с", 0xa8, 100, 0.2f, 20, 0.1f, "Погоня и сближение.") { Pace = 0xb4 },
        new("sprint", "Рывок", "м/с", 0xbc, 100, 0.2f, 30, 0.1f, "Самый быстрый бег. Гниющие люди до него не разгоняются: чем сильнее разложение, тем ближе к обычному бегу.") { Pace = 0xc8 },
        new("back", "Назад", "м/с", 0xd0, 100, 0.1f, 10, 0.1f, "Отступает спиной вперёд.") { Pace = 0xdc },
        new("health", "Здоровье", "×", 0xe4, 1, 0.05f, 100, 0.25f, "Обе полосы: здоровье и силы (кончатся силы — потеряет сознание). У человека 1."),
        new("strength", "Сила", "×", 0x68, 1, 0.3f, 1.5f, 0.1f, "Сила рук и ног: крепче ведёт оружие и удерживает себя. Больше 1,5 игра не берёт.") { CodeMax = 1.5f },
        new("tempo", "Быстрота ударов", "×", 0x5c, 1, 0.2f, 4, 0.1f, "С какой скоростью идут удары и другие движения боя."),
        new("mass", "Масса", "×", 0x70, 1, 0.2f, 10, 0.1f, "Во сколько раз тяжелее всё тело: тяжёлого труднее сдвинуть."),
        new("size", "Размер в расчётах", "×", 0x64, 1, 0.5f, 3, 0.1f, "По нему игра считает массу (как куб), дистанцию боя и шаги. Сама модель не растёт."),
        new("balance", "Равновесие", "", 0x74, 1, 0, 5, 0.25f, "Чем больше, тем труднее вывести из равновесия и повалить."),
        new("stiffness", "Собранность тела", "", 0x78, 1, 0.2f, 1.4f, 0.05f, "Насколько жёстко тело держит позу стоя. Меньше — мягче, «тряпичнее»."),
        new("grip", "Упор ног", "×", 0x60, 1, 0.2f, 4, 0.05f, "Насколько крепко ступни держат пол."),
        new("reach", "Дальность без оружия", "м", 0x84, 100, 0.2f, 5, 0.1f, "С какого расстояния ИИ этой расы бьёт голыми руками и насколько близко к ней опасно (руки длиннее не станут)."),
    ];

    public static RaceField? Find(string key) => Fields.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static readonly Dictionary<int, string> Russian = new()
    {
        [1] = "Человек", [2] = "Скелет", [3] = "Древний", [4] = "Огр", [5] = "Сэр", [6] = "Фаэль", [7] = "Гуль", [8] = "Гуль H", [9] = "Пожиратель",
        [10] = "Манипулятор", [11] = "Жнец", [12] = "Демон", [15] = "Призрак", [17] = "Голем-страж", [18] = "Голем-вожак", [19] = "Голем-доспех",
        [20] = "Голем BAM", [21] = "Голем BAF",
    };

    /// <summary>«Скелет (Skeleton)»; the Russian names are the kit's, the game has none.</summary>
    public static string TitleOf(int id, string name) => !Language.Tongue.English && Russian.TryGetValue(id, out var r) ? $"{r} ({name})" : name;

    /// <summary>
    /// What FUN_100173230 puts over the record's number for some races: a store into the character's max health (+0x103c)
    /// or balance (+0xb10) after the record was read. Without the store the record's number stays.
    /// </summary>
    /// <param name="Code">The value it stores, in the record's units.</param>
    /// <param name="At">File offset of the store in Exanima.exe 0.9.5.2g.</param>
    public sealed record Override(string Key, int[] Races, float Code, long At, byte[] Store);

    private static readonly byte[] HealthXmm = [0xf3, 0x0f, 0x11, 0x86, 0x3c, 0x10, 0x00, 0x00]; // MOVSS [RSI+103c],XMM0
    private static readonly byte[] HealthEax = [0x89, 0x86, 0x3c, 0x10, 0x00, 0x00];             // MOV [RSI+103c],EAX
    private static readonly byte[] BalanceEax = [0x89, 0x86, 0x10, 0x0b, 0x00, 0x00];            // MOV [RSI+b10],EAX

    public static readonly IReadOnlyList<Override> Overrides =
    [
        new("health", [3], 1.5f, 0x173287, HealthXmm),              // 0x100173e87 Ancient
        new("health", [4], 6, 0x172f88, HealthEax),                 // 0x100173b88 Ogre (1.5 = 6 · 0.25)
        new("health", [5], 4, 0x172f64, HealthEax),                 // 0x100173b64 Sir
        new("health", [6], 3, 0x173385, HealthXmm),                 // 0x100173f85 Fael
        new("health", [7], 1.5f, 0x1734ac, HealthXmm),              // 0x1001740ac Ghoul
        new("health", [8], 2, 0x17347a, HealthXmm),                 // 0x10017407a Ghoul H
        new("health", [9], 2, 0x17358c, HealthXmm),                 // 0x10017418c Gobbler
        new("health", [10], 1.5f, 0x173600, HealthXmm),             // 0x100174200 Manipulator (the record says 1)
        new("health", [18], 4, 0x172e3c, HealthEax),                // 0x100173a3c Golem Boss
        new("health", [17, 19, 20, 21], 2, 0x172e56, HealthEax),    // 0x100173a56 the other golems
        new("balance", [6], 2, 0x173363, BalanceEax),               // 0x100173f63 Fael (the record says 1.5)
        new("balance", [7, 8], 2, 0x1734ba, BalanceEax),            // 0x1001740ba ghouls (the record says 1.5)
        new("balance", [9], 1.5f, 0x173576, BalanceEax),            // 0x100174176 Gobbler
    ];

    /// <summary>Whether the code of the game sets this number for the race itself: the change works in the test copy only.</summary>
    public static bool SetByCode(int race, string key) => OverrideOf(race, key) != null;

    private static Override? OverrideOf(int race, string key) => Overrides.FirstOrDefault(o => o.Key == key && o.Races.Contains(race));

    // --- reading

    /// <summary>The races of a races.rdb with their numbers as they work in the game, by id.</summary>
    public static IReadOnlyList<RaceNumbers> Read(byte[] rdb)
    {
        var names = RaceTable.Parse(rdb);
        var list = new List<RaceNumbers>();
        foreach (var (id, at, size) in Records(rdb))
        {
            if (size < Fields.Max(f => f.Offset) + 4 || !names.TryGetValue(id, out var info))
                continue;
            var values = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var f in Fields)
                values[f.Key] = Working(id, f, BinaryPrimitives.ReadSingleLittleEndian(rdb.AsSpan(at + f.Offset)));
            list.Add(new RaceNumbers(id, info.Name, values));
        }
        return list.OrderBy(r => r.Id).ToList();
    }

    /// <summary>A record's number as the game uses it: the code's own value or limit over it, in the shown units.</summary>
    private static float Working(int race, RaceField f, float record)
    {
        if (OverrideOf(race, f.Key) is { } o)
            record = o.Code;
        if (f.CodeMax > 0)
            record = MathF.Min(record, f.CodeMax);
        return MathF.Round(record / f.Scale, 4);
    }

    private static IEnumerable<(int Id, int At, int Size)> Records(byte[] rdb)
    {
        int index = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(4));
        for (int i = 0; i < index / 16 - 1; i++)
        {
            int e = 8 + 16 * i;
            int id = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(e)), off = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(e + 8)),
                size = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(e + 12));
            int at = 8 + index + off;
            if (size > 0 && at + size <= rdb.Length)
                yield return (id, at, size);
        }
    }

    // --- the project

    public static RaceEditSet Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new RaceEditSet();
        var set = EckJson.Load<RaceEditSet>(path);
        if (set.Format > RaceEditSet.CurrentFormat)
            throw new InvalidDataException($"{File}: формат {set.Format} новее, чем знает комплект ({RaceEditSet.CurrentFormat})");
        Check(set);
        return set;
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when a number is not known or outside its limits.</summary>
    public static void Check(RaceEditSet set)
    {
        foreach (var (key, value) in set.Races.SelectMany(r => r.Values))
        {
            if (Find(key) is not { } f)
                throw new InvalidDataException($"{File}: нет характеристики «{key}»");
            if (float.IsNaN(value) || value < f.Min || value > f.Max)
                throw new InvalidDataException($"{File}: {f.Title} {value:0.###} вне {f.Min:0.##}…{f.Max:0.##}");
        }
    }

    /// <summary>Writes the changes (the old file goes to backups); no changes — no file.</summary>
    public static void Save(EckProject project, RaceEditSet set)
    {
        set.Races.RemoveAll(r => r.Values.Count == 0);
        var path = project.ScenePath(File);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        EckJson.Save(path, set, project.BackupDirectory);
        if (set.IsEmpty)
            System.IO.File.Delete(path);
        Log.Info("races", $"Характеристики рас в проекте «{project.Name}»: {Describe(set)}");
    }

    /// <summary>«Скелет (Skeleton): бег 5 м/с, здоровье 3; …».</summary>
    public static string Describe(RaceEditSet set) => set.IsEmpty ? "как в игре"
        : string.Join("; ", set.Races.Where(r => r.Values.Count > 0).Select(r => $"{TitleOf(r.Id, r.Name ?? $"раса {r.Id}")}: " +
                            string.Join(", ", Fields.Where(f => r.Values.ContainsKey(f.Key)).Select(f => $"{Lower(f.Title)} {f.Show(r.Values[f.Key])}"))));

    private static string Lower(string s) => char.ToLower(s[0], CultureInfo.CurrentCulture) + s[1..];

    // --- building

    /// <summary>
    /// A copy of <paramref name="rdb"/> with the project's numbers written in place (nothing moves). For the test copy
    /// (<paramref name="withExe"/>) also what the code sets itself: its stores are switched off by <see cref="Patches"/>,
    /// so races that share such a store and are not changed get the code's value in their record. Without the exe those
    /// numbers are left out and named in <paramref name="left"/>.
    /// </summary>
    public static byte[] Apply(byte[] rdb, RaceEditSet set, bool withExe, List<string>? left = null)
    {
        var copy = (byte[])rdb.Clone();
        var records = Records(rdb).ToDictionary(r => r.Id, r => (r.At, r.Size));
        void Write(int race, RaceField f, float record) => BinaryPrimitives.WriteSingleLittleEndian(copy.AsSpan(records[race].At + f.Offset), record);
        foreach (var edit in set.Races)
        {
            if (!records.TryGetValue(edit.Id, out var place))
            {
                left?.Add($"расы {edit.Id} «{edit.Name}» в игре нет");
                continue;
            }
            foreach (var (key, value) in edit.Values)
            {
                var f = Find(key)!;
                if (f.Offset + 4 > place.Size || f.Pace + 4 > place.Size)
                {
                    left?.Add($"{TitleOf(edit.Id, edit.Name ?? "")}: в записи игры нет места для «{f.Title}»");
                    continue;
                }
                if (!withExe && SetByCode(edit.Id, key))
                {
                    left?.Add($"{TitleOf(edit.Id, edit.Name ?? "")}: «{f.Title}» этой расы задаёт код игры — в этот файл правка не входит");
                    continue;
                }
                float now = BinaryPrimitives.ReadSingleLittleEndian(rdb.AsSpan(place.At + f.Offset)), next = value * f.Scale;
                Write(edit.Id, f, next);
                // a speed takes the pace of its steps with it
                if (f.Pace > 0 && now > 0)
                    BinaryPrimitives.WriteSingleLittleEndian(copy.AsSpan(place.At + f.Pace),
                        BinaryPrimitives.ReadSingleLittleEndian(rdb.AsSpan(place.At + f.Pace)) * next / now);
            }
        }
        if (withExe)
        {
            foreach (var o in Active(set))
                foreach (int race in o.Races.Where(r => set.Get(r, o.Key) == null && records.ContainsKey(r)))
                    Write(race, Find(o.Key)!, o.Code);
        }
        return copy;
    }

    private static IEnumerable<Override> Active(RaceEditSet set) => Overrides.Where(o => o.Races.Any(r => set.Get(r, o.Key) != null));

    /// <summary>The test copy's exe changes: the stores that would put the code's own number over a changed one are switched off.</summary>
    public static List<ExePatch> Patches(RaceEditSet set) => Active(set)
        .Select(o => new ExePatch($"Race-{o.Key}-{o.At:x}", o.At, $"race {string.Join(",", o.Races)}: {o.Key} from races.rdb, not from the code", o.Store,
                                  o.Store.Length == 8 ? [0x0f, 0x1f, 0x84, 0x00, 0x00, 0x00, 0x00, 0x00] : [0x66, 0x0f, 0x1f, 0x44, 0x00, 0x00]))
        .ToList();

    /// <summary>
    /// The project's races.rdb for the test copy (<paramref name="withExe"/>; then <see cref="Patches"/> go into its exe)
    /// or for a mod (there too since 0.9.51: <see cref="Mods.ModNumbers"/>); empty when nothing changed. What does not read or does not fit is named in <paramref name="problems"/>.
    /// </summary>
    public static List<BuiltLevel> Build(GameData game, EckProject project, bool withExe, List<string>? problems = null)
    {
        RaceEditSet set;
        try
        {
            set = Load(project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            problems?.Add(ex.Message.StartsWith(File, StringComparison.Ordinal) ? ex.Message : $"{File}: {ex.Message}");
            return [];
        }
        if (set.IsEmpty)
            return [];
        var original = game.Read(Target);
        var data = Apply(original, set, withExe, problems);
        if (data.AsSpan().SequenceEqual(original))
            return [];
        return [new BuiltLevel(File, Target, data, set.Races.Count) { Title = $"Характеристики рас ({string.Join(", ", set.Races.Select(r => TitleOf(r.Id, r.Name ?? "")))})" }];
    }

    /// <summary>The exe changes of the project's races for the test copy (empty when the file does not read: <see cref="Build"/> says why).</summary>
    public static List<ExePatch> BuildPatches(EckProject project)
    {
        try
        {
            return Patches(Load(project));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
