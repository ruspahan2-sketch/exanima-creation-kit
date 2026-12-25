using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Eck.Core.Ai;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Core.Characters;

/// <summary>A power of the game's he has: its key, its place on the bar (1…10 — the keys 1…9 and 0); 0 — learned, not on the bar.</summary>
public readonly record struct HeroPower(uint Key, int Slot);

/// <summary>
/// The character the player begins a new story with (0.9.61, the user's point 24): what he wears, holds and carries, his powers and what he has learned, his
/// body, race and name — a character record of the game's own kind (<see cref="CharacterRecord"/>), the same as a creature's. The project keeps it
/// (<c>characters/hero.json</c>); in the game the kit's module has it read by the game's own reader where a new story makes its character
/// (<c>src/Eck.Runtime/eck_hero.c</c>, research/evidence/hero_report.md). In the test copy all of it counts; a player of a mod makes the body and the name
/// himself, and gets the things, the powers and the techniques.
/// </summary>
public static class Hero
{
    public const string RelativePath = "characters/hero.json";

    /// <summary>What the module of the game reads, beside the exe of a copy.</summary>
    public const string ModuleFile = "eck_hero.bin";

    /// <summary>The name of the character of a quick start (<see cref="Playtest.QuickStart"/>), and the loincloth every new one wears (G8, «Braies_A»).</summary>
    public const string PlainName = "Tester";
    public const uint Loincloth = 8;
    public const int NameMax = 15, BarSlots = NpcPowers.BarSlots;

    /// <summary>The bit of the place of the bar that is chosen (the game sets it on the first one).</summary>
    private const uint Chosen = 0x100000;
    private const uint ModuleMagic = 0x31524845; // EHR1
    private const uint Nature = 0x510000;

    /// <summary>What <c>characters/hero.json</c> holds: the record, and for whoever opens the file what is in it.</summary>
    public sealed class Sheet
    {
        public int Format { get; set; } = 1;
        public string About { get; set; } = "";
        /// <summary>The bytes of the record, base64.</summary>
        public string Record { get; set; } = "";
    }

    /// <summary>
    /// The record of a new character as the game makes it (FUN_100112480, FUN_10012be10, FUN_10012dba0): a man of middling build in a loincloth, with two powers;
    /// written as the game writes records (FUN_1001140a0).
    /// </summary>
    public static byte[] Plain()
    {
        var w = new ByteWriter(256);
        void Name16(string s) => w.Bytes([.. Encoding.ASCII.GetBytes(s), .. new byte[16 - s.Length]]);
        w.U32(CharacterRecord.Version7);
        w.U32(0);
        Name16(PlainName);
        Name16("");
        w.F32(0.5f);          // fat
        w.F32(0.5f);          // soft
        w.F32(0);             // height
        w.F32(0);             // age
        w.U16(0x8000);        // the skin's tint and shade
        w.U16(0x8000);
        w.U32(0);             // no hair; its colours
        w.U32(0x408040);
        w.U16(0);
        w.U16(0);
        Name16("vi01");
        w.F32(1);
        w.U32(0);             // a man, a human
        w.U32(0);
        w.Bytes(new byte[32]); // nothing in the hands
        w.U32(1);
        w.U32(Loincloth);
        w.U32(0);
        w.F32(0);
        w.U32(0xFFFFFFFF);
        w.U32(0xFFFFFFFF);
        w.U32(0);
        w.U32(0);
        w.Bytes([100, 100, 100, 100]);
        w.U32(0);
        w.U32(0);
        w.U32(Nature);
        w.U32(0);             // skills
        w.U32(0);             // the bag
        w.U32(0);             // roles: the game gives them itself
        w.U32(0);
        w.U32(0);             // whom he remembers
        w.U32(0);
        w.U32(0);
        var r = w.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(4), r.Length - 8);
        return WithPowers(r, [new(0x101, 1), new(0x201, 2)]);
    }

    /// <summary>Whether the project's character is the game's own new one: the game needs nothing of the kit for him.</summary>
    public static bool IsPlain(byte[]? record) => record == null || record.AsSpan().SequenceEqual(Plain());

    /// <summary>Why bytes cannot be the player's character; null — they can.</summary>
    public static string? Problem(byte[] r)
    {
        if (!CharacterRecord.IsValid(r) || CharacterRecord.Type(r) != CharacterRecord.Version7 || CharacterRecord.Locate(r) == null || CreatureAi.SubChunks(r) == null)
            return "это не запись персонажа игры";
        if (CreatureAi.WhyNoPowers(r) is { } why)
            return why;
        return Things(r).Any(t => (t & 0xC0000000) != 0) ? "в записи есть вещи какого-то уровня: у персонажа игрока бывают только вещи игры и проекта" : null;
    }

    /// <summary>All things he has: in the hands, worn, in the bag (each reference as often as it stands there).</summary>
    public static IEnumerable<uint> Things(byte[] r) =>
        new[] { CharacterRecord.Hand(r, 0), CharacterRecord.Hand(r, 1) }.Concat(CharacterRecord.Worn(r)).Concat(CharacterRecord.Inventory(r).Select(i => i.Ref)).Where(t => t != 0);

    /// <summary>
    /// A free place in his bag for the i-th thing: five by three over the panel (seen in the game: 780 × 340 of its units, the middle at 118; bigger things are pulled
    /// inside by the game).
    /// </summary>
    public static (short X, short Y) PlaceFor(IReadOnlyList<InventoryEntry> items)
    {
        for (int k = 0; ; k++)
        {
            short x = (short)(-260 + 170 * (k % 5)), y = (short)(-130 + 170 * (k / 5 % 3) + 20 * (k / 15));
            if (k >= 60 || !items.Any(e => !e.InHand && e.X == x && e.Y == y))
                return (x, y);
        }
    }

    // ---------------------------------------------------------------- the name

    /// <summary>Why a name does not suit the game; null — it does.</summary>
    public static string? NameProblem(string name) => GameText.Problem(name, NameMax, lines: false) is { } p
        ? p == "пустой текст" ? "у персонажа должно быть имя" : p : null;

    /// <summary>His name as the record has it: Russian letters are the ones of the game's font with them (Windows-1251).</summary>
    public static string Name(byte[] r)
    {
        var s = r.AsSpan(8, 16);
        int zero = s.IndexOf((byte)0);
        s = zero < 0 ? s : s[..zero];
        return GameText.PageOf(s).GetString(s);
    }

    public static byte[] WithName(byte[] r, string name)
    {
        name = name.Trim();
        if (NameProblem(name) is { } why)
            throw new ArgumentException(why);
        var c = (byte[])r.Clone();
        c.AsSpan(8, 16).Clear();
        GameText.Encode(name)!.CopyTo(c, 8);
        return c;
    }

    // ---------------------------------------------------------------- the powers

    /// <summary>The powers he knows: those of the bar in its order, then the rest.</summary>
    public static List<HeroPower> Powers(byte[] r)
    {
        if (CreatureAi.Powers(r) is not { } p)
            return [];
        var list = p.Bar.Select((k, i) => new HeroPower(k & ~Chosen, i + 1)).Where(x => x.Key != 0).ToList();
        list.AddRange(p.Entries.Where(e => (e.State & 0x1000) != 0 && list.All(x => !Same(x.Key, e.Key))).Select(e => new HeroPower(e.Key, 0)));
        return list;
    }

    public static bool Same(uint one, uint other) => (one & PowerKey.IdentityMask & ~Chosen) == (other & PowerKey.IdentityMask & ~Chosen);

    /// <summary>
    /// What the powers take of him while they are ready, as the tree of the game counts it (FUN_1001dd440): two for the mind and the force — the nature of a new
    /// character, <c>+0x180</c> — and four for the others; he begins with room for four.
    /// </summary>
    public static float Capacity(IEnumerable<uint> keys) => Math.Max(4, keys.Sum(k => new PowerKey(k).Domain is PowerDomain.Mind or PowerDomain.Force ? 2f : 4f));

    /// <summary>A copy that knows exactly these powers, each ready for use; a place of the bar holds one, a second one for it is only learned.</summary>
    public static byte[] WithPowers(byte[] r, IReadOnlyList<HeroPower> powers)
    {
        var p = new NpcPowers { Capacity = Capacity(powers.Select(x => x.Key)) };
        foreach (var x in powers)
        {
            if (p.Entries.Any(e => Same(e.Key, x.Key)))
                continue;
            if (x.Slot is >= 1 and <= BarSlots && p.Bar[x.Slot - 1] == 0)
                p.Bar[x.Slot - 1] = x.Key & ~Chosen;
            p.Entries.Add(new NpcPowerEntry(x.Key & ~Chosen, NpcPowers.KnownState, []));
        }
        int first = Array.FindIndex(p.Bar, k => k != 0);
        if (first >= 0)
            p.Bar[first] |= Chosen;
        return CreatureAi.WithPowers(r, p);
    }

    /// <summary>A lasting power takes the technique Continuity: without it the game lets nobody hold one.</summary>
    public static bool NeedsContinuity(byte[] r) =>
        Powers(r).Any(p => new PowerKey(p.Key).Binding == PowerBinding.Continuous) && !CharacterSkills.Knows(r, CharacterSkills.Concentration, CharacterSkills.Continuity);

    // ---------------------------------------------------------------- the project

    /// <summary>The project's character; null — it has none of its own (or the file does not read).</summary>
    public static byte[]? Load(EckProject? project)
    {
        var path = project?.ScenePath(RelativePath);
        if (path == null || !File.Exists(path))
            return null;
        try
        {
            var r = Convert.FromBase64String(EckJson.Load<Sheet>(path).Record);
            if (Problem(r) is { } why)
                throw new InvalidDataException(why);
            return r;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or FormatException)
        {
            Log.Warn("hero", $"Персонаж игрока ({RelativePath}) не прочитан: {ex.Message}");
            return null;
        }
    }

    /// <summary>Keeps the project's character (the old file goes to backups); the game's own new one needs no file.</summary>
    public static void Keep(EckProject project, byte[]? record, RdbDatabase? things = null)
    {
        var path = project.ScenePath(RelativePath);
        if (IsPlain(record))
        {
            if (!File.Exists(path))
                return;
            EckJson.Backup(path, project.BackupDirectory, "hero.json");
            File.Delete(path);
            project.Note("Персонаж игрока: снова новый персонаж игры");
            return;
        }
        if (Problem(record!) is { } why)
            throw new InvalidDataException(why);
        if (File.Exists(path) && Load(project) is { } there && there.AsSpan().SequenceEqual(record))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EckJson.Save(path, new Sheet { About = Describe(record!, things), Record = Convert.ToBase64String(record!) }, project.BackupDirectory);
    }

    /// <summary>«Человек «Tester»: в руках Falchion; надето 5; в сумке 2; сил 3; приёмов 4» — for the file, the log and the description of a mod.</summary>
    public static string Describe(byte[] r, RdbDatabase? things = null, bool body = true)
    {
        string Called(uint t) => things?.Name(t) is { Length: > 0 } n ? n : CharacterRecord.Code(t);
        var look = CharacterLook.Read(r);
        var hands = new[] { CharacterRecord.Hand(r, 0), CharacterRecord.Hand(r, 1) }.Where(t => t != 0).Select(Called).ToList();
        var parts = new List<string>();
        if (hands.Count > 0)
            parts.Add("в руках: " + string.Join(", ", hands));
        var worn = CharacterRecord.Worn(r);
        parts.Add(worn.Count == 0 ? "ничего не надето" : "надето: " + string.Join(", ", worn.Select(Called)));
        int bag = CharacterRecord.Inventory(r).Count(i => !i.InHand && i.Ref != 0), skills = CharacterRecord.Skills(r)?.Sum(s => s.Techniques.Length) ?? 0;
        if (bag > 0)
            parts.Add($"в сумке вещей: {bag}");
        if (Powers(r) is { Count: > 0 } powers)
            parts.Add($"сил: {powers.Count}");
        if (skills > 0)
            parts.Add($"приёмов: {skills}");
        return (body ? $"«{Name(r)}», раса {look?.RaceId ?? 1}; " : "") + string.Join("; ", parts);
    }

    // ---------------------------------------------------------------- the game

    /// <summary>
    /// The file of the module. <paramref name="look"/> — the body, the race and the name count too (the test copy); <paramref name="things"/> — the base of things
    /// of that game: what it does not have is left out (<paramref name="missing"/> gets it).
    /// </summary>
    public static byte[] ForGame(byte[] record, bool look, RdbDatabase? things = null, List<uint>? missing = null)
    {
        if (Problem(record) is { } why)
            throw new InvalidDataException(why);
        var r = record;
        if (things != null)
        {
            bool There(uint t) => t == 0 || things.Contains(t);
            foreach (var t in Things(r).Where(t => !There(t)).Distinct().ToList())
            {
                missing?.Add(t);
                Log.Warn("hero", $"Вещи {CharacterRecord.Code(t)} нет в базе предметов: у персонажа её не будет");
            }
            for (int hand = 0; hand < 2; hand++)
                if (!There(CharacterRecord.Hand(r, hand)))
                    r = CharacterRecord.WithHand(r, hand, 0);
            r = CharacterRecord.WithWorn(r, CharacterRecord.Worn(r).Where(There).ToList());
            r = CharacterRecord.WithInventory(r, CharacterRecord.Inventory(r).Where(i => There(i.Ref)).ToList());
        }
        // the roles are the story's to give
        r = CharacterRecord.WithRoles(r, []);
        var w = new ByteWriter(r.Length + 16);
        w.U32(ModuleMagic);
        w.U32(look ? 1u : 0u);
        w.F32(Capacity(Powers(r).Select(p => p.Key)));
        w.U32((uint)r.Length);
        w.Bytes(r);
        return w.ToArray();
    }

    /// <summary>The base of things of a copy: the game's, or as the project's items make it.</summary>
    public static RdbDatabase ThingsOf(GameData game, IEnumerable<BuiltLevel> built) =>
        RdbDatabase.Parse(built.LastOrDefault(b => b.Target.Equals(Items.ItemEdits.Target))?.Data ?? game.Read(Items.ItemEdits.Target));

    /// <summary>The files of the kit's own for a copy, with this one among them; the same ones when the character is the game's own.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? record, bool look, RdbDatabase? things = null, List<uint>? missing = null) =>
        IsPlain(record) ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = ForGame(record!, look, things, missing) };
}
