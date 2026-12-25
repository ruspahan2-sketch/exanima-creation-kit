using System.Buffers.Binary;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Core.Ai;

/// <summary>
/// What the game's AI does with a creature's data, as the code of Exanima.exe 0.9.5.2g reads (research ai,
/// <c>research/evidence/ai_report.md</c> §3–4). Distances in game units: 100 = 1 m.
/// </summary>
public static class AiRules
{
    /// <summary>Notice radius (DAT_1002b3a00, FUN_1000ab060); a sleeping creature sees half of it.</summary>
    public const float DetectionUnits = 1200;

    /// <summary>A noticed target is kept until this much farther (DAT_10030a180).</summary>
    public const float KeepMarginUnits = 600;

    /// <summary>Height difference above which a target is not evaluated (DAT_10030a160).</summary>
    public const float VerticalUnits = 150;

    public const float SleepFactor = 0.5f;

    /// <summary>Hostility build per tick (DAT_10030a5b8) and its decay per tick (DAT_10030a5d0).</summary>
    public const double HostilityRate = 5e-5, HostilityDecay = 0.999;

    /// <summary>Engage threshold 2 + c + 7c² (FUN_1000b2160; 7 — DAT_10030a600).</summary>
    public const float EngageBase = 2, EngageSquare = 7;

    /// <summary>Flee: fear excess above 3 with threat above 0.75, or concern above 8 − fear excess.</summary>
    public const float FleeFear = 3, FleeThreat = 0.75f, FleeConcern = 8;

    /// <summary>NPC power cool-downs (FUN_1000b7e20): weak choice, scored low, empty or useless slot (seconds).</summary>
    public const int CooldownShort = 3, CooldownWeak = 6, CooldownLong = 30;

    // --- losing, looking for and closing in on a target (research 0.9.43, research/evidence/ai_search_approach.md)

    /// <summary>What perceived danger leaves behind, «тревога» (concern), per step (DAT_10030a5c8; only FUN_1000b17b0 reads it).</summary>
    public const double ConcernDecay = 0.9997;

    /// <summary>
    /// Alarm: 40 when the current target went out of range (DAT_10030a188, FUN_1000ab060), ×0.995 per step
    /// (DAT_10030a658); the creature stands and looks around while it is at least 0.2 (DAT_10030a1e8, FUN_1000b7060).
    /// </summary>
    public const double AlarmDecay = 0.995;
    public const float LostAlarm = 40, LookAroundAlarm = 0.2f;

    /// <summary>A target out of sight is kept while hostility + concern &gt; 2 + fear + threat − courage (FUN_1000b37e0).</summary>
    public const float KeepUnseen = 2;

    /// <summary>
    /// Where footwork ends and running after the target along a path begins (FUN_1000b8440): 600 + rand(200) units to a
    /// target that stands, 200 + rand(100) to one that walks, 400 to one that lies; × 0.75 when the creature walks
    /// itself. Also when the target is 150 units higher or lower, or there is no straight way to it.
    /// </summary>
    public const float ChaseStillUnits = 600, ChaseStillSpread = 200, ChaseMovingUnits = 200, ChaseMovingSpread = 100, ChaseDownUnits = 400;

    /// <summary>A target the path does not reach (its end over 150 units off) is not chased or attacked for 3…6 s (FUN_1000b7600).</summary>
    public const float GiveUpSeconds = 3, GiveUpSpread = 3;

    /// <summary>How far beyond its reach a creature strikes: 100 units, + (1 − skill) · 200 (FUN_1000ad420).</summary>
    public const float StrikeUnits = 100, StrikeUnskilledUnits = 200;

    /// <summary>How long a creature that lost its target far off looks around, seconds.</summary>
    public static double LookAroundSeconds => GameTime.SecondsToFall(LostAlarm, LookAroundAlarm, AlarmDecay);

    /// <summary>Concern's decay per step when it lasts <paramref name="memory"/> times longer.</summary>
    public static double ConcernDecayOf(float memory) => Math.Pow(ConcernDecay, 1.0 / memory);

    /// <summary>The courage a creature without fear and threat settles at: 0.5 + p1/100, not below 0 (FUN_1000b4570).</summary>
    public static double RestCourage(int courage) => Math.Max(0, 0.5 + courage / 100.0);

    /// <summary>Seconds a seen, disliked character needs to be attacked by dislike alone; null when it never is.</summary>
    public static double? SecondsToAttack(double limit, double threshold) =>
        limit > threshold ? GameTime.Seconds(Math.Log(1 - threshold / limit) / Math.Log(HostilityDecay)) : null;

    /// <summary>Seconds a hostility of <paramref name="hostility"/> alone keeps a target that went out of sight.</summary>
    public static double SecondsKept(double hostility, int courage) =>
        GameTime.SecondsToFall(hostility, KeepUnseen - RestCourage(courage), HostilityDecay);

    /// <summary>
    /// How the engine notices, loses, looks for and closes in on a target, in the user's words, at the game's or the
    /// project's numbers. Read in the code; not checked in the running game.
    /// </summary>
    public static IReadOnlyList<(string Title, string Text)> Rules(AiEngineSettings? engine = null)
    {
        var game = AiEngineSettings.Game;
        float detect = engine?.DetectionMetres ?? game.Detection, lost = detect + (engine?.KeepMetres ?? game.Keep);
        float still = engine?.ChaseStillMetres ?? game.ChaseStill, moving = engine?.ChaseMovingMetres ?? game.ChaseMoving;
        double concern = GameTime.HalfLife(ConcernDecayOf(engine?.MemoryFactor ?? game.Memory));
        return
        [
            ("Замечает", $"до {detect:0.#} м (спящее — до {detect * SleepFactor:0.#} м), только при прямой видимости и разнице высот до 1,5 м."),
            ("Цель ушла далеко", $"дальше {lost:0.#} м — теряет: ≈ {LookAroundSeconds:0} с стоит и осматривается, потом возвращается к своему занятию."),
            ("Цель скрылась", "начатую погоню продолжает — туда, где цель сейчас; новую к невидимой не начинает. Помнит её, пока " +
                              $"враждебность + тревога > 2 + страх − смелость: враждебность гаснет вдвое за {GameTime.HalfLife(HostilityDecay):0} с, тревога — за {Time(concern)}. " +
                              "Искать на месте, где видело цель в последний раз, движок не умеет."),
            ("Погоня", $"бежит по пути, если цель стоит дальше {still:0.#}–{still + ChaseStillSpread / 100:0.#} м, идёт дальше {moving:0.#}–{moving + ChaseMovingSpread / 100:0.#} м " +
                       $"или лежит дальше {ChaseDownUnits / 100:0.#} м (само уже идёт — на четверть ближе), а ещё если цель на 1,5 м выше или ниже или прямо к ней не пройти."),
            ("Сближение", $"ближе — шагами боя: держит цель на длине своего оружия и бьёт, когда до неё не больше {StrikeUnits / 100:0.#} м сверх этой длины " +
                          $"(при умении 0 — до {(StrikeUnits + StrikeUnskilledUnits) / 100:0.#} м)."),
            ("Не дойти", $"путь кончается дальше 1,5 м от цели — {GiveUpSeconds:0}–{GiveUpSeconds + GiveUpSpread:0} с не гонится и не нападает."),
        ];
    }

    /// <summary>«28 с», «4,6 мин».</summary>
    private static string Time(double seconds) => seconds < 90 ? $"{(seconds < 10 ? Math.Round(seconds, 1) : Math.Round(seconds))} с" : $"{seconds / 60:0.#} мин";

    public static float Metres(float units) => units / 100f;

    public static float EngageThreshold(float restraint, float square = EngageSquare) => EngageBase + restraint + square * restraint * restraint;

    /// <summary>Temper AI+0x1cc = (6 + p2/100 + p1/100) / 8 (FUN_1000afbb0).</summary>
    public static double Temper(int courage, int aggression) => (6 + aggression / 100.0 + courage / 100.0) / 8;

    /// <summary>
    /// Hostility added per AI tick toward a disliked, seen character (FUN_1000b17b0, no Calm):
    /// (−d)·(1 + p2/100)·rate·temper; 0 when d ≥ 0.
    /// </summary>
    public static double HostilityPerTick(float disposition, int courage, int aggression, double rate = HostilityRate) =>
        disposition >= 0 ? 0 : -disposition * (1 + aggression / 100.0) * rate * Temper(courage, aggression);

    /// <summary>Where the hostility settles (per-tick gain / (1 − decay)).</summary>
    public static double HostilityLimit(float disposition, int courage, int aggression, double rate = HostilityRate) =>
        HostilityPerTick(disposition, courage, aggression, rate) / (1 - HostilityDecay);

    /// <summary>How fast hostility builds compared with a creature of courage 0 and aggression 0.</summary>
    public static double HostilitySpeed(int courage, int aggression) => (1 + aggression / 100.0) * Temper(courage, aggression) / Temper(0, 0);

    /// <summary>
    /// What the code makes of a creature toward the player on a fresh level: the deciding relation, where dislike alone
    /// takes the hostility and the engage threshold. Concern and threat (not data) can still start a fight.
    /// </summary>
    public static AiJudgement Judge(CharacterRoles roles, IReadOnlyList<RoleEntry> list, AiTraits t, AiEngineSettings? engine = null)
    {
        var a = roles.Attitude(list, roles.PlayerRoles);
        float factor = engine?.HostilityFactor ?? 1;
        double limit = HostilityLimit(a.Disposition, t.Courage, t.Aggression, HostilityRate * factor);
        float threshold = EngageThreshold(a.Restraint, engine?.RestraintSquare ?? EngageSquare);
        var verdict = a.By == 0 || a.Disposition >= 0 ? AiVerdict.NotHostile
            : limit <= 0 ? AiVerdict.NoHostilityBuilds
            : limit > threshold ? AiVerdict.Attacks
            : AiVerdict.NeedsAlarm;
        return new AiJudgement(verdict, a, limit, threshold, HostilitySpeed(t.Courage, t.Aggression) * factor);
    }

    /// <summary>
    /// A creature's attitude toward the player on a fresh level, in words: the role that decides, how fast hostility
    /// builds and whether dislike alone reaches the engage threshold. What else makes it attack (concern, threat) is
    /// not data — said so.
    /// </summary>
    public static string Outlook(CharacterRoles roles, IReadOnlyList<RoleEntry>? list, AiTraits t, AiEngineSettings? engine = null)
    {
        if (list == null)
            return "Отношение к игроку: роли записи старой версии не читаются.";
        var j = Judge(roles, list, t, engine);
        var a = j.Attitude;
        if (a.By == 0)
            return "К игроку нейтрально: ни одна роль не задаёт отношения. Само не нападёт; если ударить — ответит.";
        string by = $"роль «{roles.Name(a.By)}» → «{roles.Name(a.Toward)}»";
        if (j.Verdict == AiVerdict.NotHostile)
            return $"К игроку {(a.Disposition > 0 ? "дружелюбно" : "нейтрально")} ({a.Disposition:+0;-0;0}, {by}). Само не нападёт; если ударить — ответит.";
        string head = $"К игроку враждебно ({a.Disposition:0}, {by}).";
        if (j.Verdict == AiVerdict.NoHostilityBuilds)
            return head + " Агрессия −100: от неприязни враждебность не копится — само не нападёт, если не встревожить; если ударить — ответит.";
        return head + $" Враждебность копится ×{j.Speed:0.##} от обычной и дойдёт до {j.Limit:0.#} при пороге нападения {j.Threshold:0.#}" +
               (j.Verdict == AiVerdict.Attacks
                   ? $": нападёт, заметив игрока, — от одной неприязни за {Time(SecondsToAttack(j.Limit, j.Threshold)!.Value)}, близость и вид врага ускоряют."
                   : ": одной неприязни не хватает — нападение решат ещё тревога и угроза (по коду игры).") +
               (SecondsKept(j.Limit, t.Courage) is > 0 and var kept ? $" Скрывшегося помнит до {Time(kept)} по одной враждебности, с тревогой — дольше." : "");
    }

    /// <summary>The verdict in a few words (the table of the AI window).</summary>
    public static string Short(AiVerdict v) => v switch
    {
        AiVerdict.NotHostile => "не нападёт первым",
        AiVerdict.NoHostilityBuilds => "не нападёт первым (агрессия −100)",
        AiVerdict.Attacks => "нападёт, заметив",
        _ => "нападёт, если встревожится",
    };
}

/// <summary>What the code makes of a creature toward the player (<see cref="AiRules.Judge"/>).</summary>
public enum AiVerdict
{
    /// <summary>Neutral or friendly by its roles: hostility does not build.</summary>
    NotHostile,
    /// <summary>Hostile by roles but aggression −100: hostility does not build from dislike.</summary>
    NoHostilityBuilds,
    /// <summary>Dislike alone takes hostility over the engage threshold.</summary>
    Attacks,
    /// <summary>Dislike alone stays under the threshold: concern or threat must add the rest.</summary>
    NeedsAlarm,
}

/// <param name="Limit">Where the hostility from dislike settles.</param>
/// <param name="Threshold">The engage threshold 2 + c + 7c².</param>
/// <param name="Speed">How fast hostility builds compared with a creature of courage 0 and aggression 0 (× the project's factor).</param>
public readonly record struct AiJudgement(AiVerdict Verdict, RoleAttitude Attitude, double Limit, float Threshold, double Speed);

/// <summary>
/// The project's changes of the AI's own numbers in the test copy's Exanima.exe (<c>ai/engine.json</c>; build
/// V 0.9.5.2g only; a mod cannot carry them). Only numbers that the AI alone reads are changed, or the AI's own loads
/// are pointed at a new number (the notice radius 1200 is shared with powers: the four AI loads of it are moved to the
/// unused padding right after it, so powers keep 1200). Null — the game's value.
/// </summary>
public sealed class AiEngineSettings
{
    public const int CurrentFormat = 1;
    public const string File = "ai/engine.json";

    public int Format { get; set; } = CurrentFormat;

    /// <summary>Notice radius, metres (game: 12).</summary>
    public float? DetectionMetres { get; set; }

    /// <summary>How much farther a noticed target is kept, metres (game: 6).</summary>
    public float? KeepMetres { get; set; }

    /// <summary>Multiplier of the hostility build rate (game: 1 = 5e-5 per tick).</summary>
    public float? HostilityFactor { get; set; }

    /// <summary>The c² factor of the engage threshold (game: 7).</summary>
    public float? RestraintSquare { get; set; }

    /// <summary>How many times longer concern about an enemy lasts, also about one out of sight (game: 1 = halves in 28 s).</summary>
    public float? MemoryFactor { get; set; }

    /// <summary>A standing target farther than this is run after, metres (game: 6, and up to 2 more at random).</summary>
    public float? ChaseStillMetres { get; set; }

    /// <summary>A walking target farther than this is run after, metres (game: 2, and up to 1 more at random).</summary>
    public float? ChaseMovingMetres { get; set; }

    public const float MinDetection = 1, MaxDetection = 60, MinKeep = 0, MaxKeep = 60, MinFactor = 0, MaxFactor = 100, MinSquare = 0, MaxSquare = 100;
    public const float MinMemory = 0.1f, MaxMemory = 100, MinChase = 0.5f, MaxChase = 60;

    public bool IsEmpty => DetectionMetres == null && KeepMetres == null && HostilityFactor == null && RestraintSquare == null &&
                           MemoryFactor == null && ChaseStillMetres == null && ChaseMovingMetres == null;

    /// <summary>The game's numbers.</summary>
    public static readonly (float Detection, float Keep, float Factor, float Square, float Memory, float ChaseStill, float ChaseMoving) Game =
        (AiRules.DetectionUnits / 100, AiRules.KeepMarginUnits / 100, 1, AiRules.EngageSquare, 1, AiRules.ChaseStillUnits / 100, AiRules.ChaseMovingUnits / 100);

    /// <summary>A copy to change (the window edits a copy, then saves it).</summary>
    public AiEngineSettings Clone() => (AiEngineSettings)MemberwiseClone();

    /// <summary>Drops values equal to the game's and checks the ranges (throws ArgumentOutOfRangeException).</summary>
    public void Normalize()
    {
        DetectionMetres = Check(DetectionMetres, MinDetection, MaxDetection, Game.Detection, "Дистанция обнаружения, м");
        KeepMetres = Check(KeepMetres, MinKeep, MaxKeep, Game.Keep, "Запас до потери цели, м");
        HostilityFactor = Check(HostilityFactor, MinFactor, MaxFactor, Game.Factor, "Скорость враждебности, ×");
        RestraintSquare = Check(RestraintSquare, MinSquare, MaxSquare, Game.Square, "Множитель сдержанности");
        MemoryFactor = Check(MemoryFactor, MinMemory, MaxMemory, Game.Memory, "Память о враге, ×");
        ChaseStillMetres = Check(ChaseStillMetres, MinChase, MaxChase, Game.ChaseStill, "Гонится, если враг стоит дальше, м");
        ChaseMovingMetres = Check(ChaseMovingMetres, MinChase, MaxChase, Game.ChaseMoving, "Гонится, если враг идёт дальше, м");
    }

    private static float? Check(float? v, float min, float max, float game, string what)
    {
        if (v is not { } x)
            return null;
        if (float.IsNaN(x) || x < min || x > max)
            throw new ArgumentOutOfRangeException(null, $"{what}: {x:0.###} вне {min:0.###}…{max:0.###}");
        return MathF.Abs(x - game) < 1e-6f ? null : x;
    }

    public static AiEngineSettings Load(EckProject project)
    {
        var path = project.ScenePath(File);
        if (!System.IO.File.Exists(path))
            return new AiEngineSettings();
        var s = EckJson.Load<AiEngineSettings>(path);
        if (s.Format > CurrentFormat)
            throw new InvalidDataException($"{File}: формат {s.Format} новее, чем знает комплект ({CurrentFormat})");
        return s;
    }

    /// <summary>Writes the settings (the old file goes to backups); the game's values everywhere remove the file.</summary>
    public static void Save(EckProject project, AiEngineSettings s)
    {
        s.Normalize();
        var path = project.ScenePath(File);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(project.BackupDirectory);
        if (s.IsEmpty)
        {
            if (System.IO.File.Exists(path))
            {
                EckJson.Save(path, s, project.BackupDirectory);
                System.IO.File.Delete(path);
            }
            return;
        }
        EckJson.Save(path, s, project.BackupDirectory);
        Log.Info("ai", $"Числа ИИ сохранены в проект «{project.Name}»: {Describe(s)}");
        project.Note($"ИИ: числа движка сохранены ({Describe(s)})");
    }

    public static string Describe(AiEngineSettings s)
    {
        var parts = new List<string>();
        if (s.DetectionMetres is { } d)
            parts.Add($"обнаружение {d:0.#} м");
        if (s.KeepMetres is { } k)
            parts.Add($"запас {k:0.#} м");
        if (s.HostilityFactor is { } f)
            parts.Add($"враждебность ×{f:0.##}");
        if (s.RestraintSquare is { } q)
            parts.Add($"сдержанность ×{q:0.##}");
        if (s.MemoryFactor is { } m)
            parts.Add($"память ×{m:0.##}");
        if (s.ChaseStillMetres is { } still)
            parts.Add($"погоня за стоящим от {still:0.##} м");
        if (s.ChaseMovingMetres is { } moving)
            parts.Add($"погоня за идущим от {moving:0.##} м");
        return parts.Count == 0 ? "как в игре" : string.Join(", ", parts);
    }

    // file offsets in Exanima.exe 0.9.5.2g (research ai §6; bytes checked by AiTests against the game's exe)
    private const long DetectionSlot = 0x2b2004;                 // VA 0x1002b3a04: zero padding after 1200 (0x1002b3a00)
    private static readonly (long Offset, byte[] Original)[] DetectionLoads =
    [
        (0xaa567, [0xf3, 0x44, 0x0f, 0x10, 0x0d, 0x90, 0x88, 0x20, 0x00]),  // 0x1000ab167 MOVSS XMM9,[1200]  FUN_1000ab060
        (0xaa70c, [0xf3, 0x0f, 0x5e, 0x35, 0xec, 0x86, 0x20, 0x00]),        // 0x1000ab30c DIVSS XMM6,[1200]  FUN_1000ab060
        (0xb1bcb, [0xf3, 0x44, 0x0f, 0x10, 0x05, 0x2c, 0x12, 0x20, 0x00]),  // 0x1000b27cb MOVSS XMM8,[1200]  FUN_1000b26b0 (golem suit)
        (0xb1c6e, [0xf3, 0x0f, 0x5e, 0x35, 0x8a, 0x11, 0x20, 0x00]),        // 0x1000b286e DIVSS XMM6,[1200]  FUN_1000b26b0
    ];
    private const long KeepAt = 0x307b80, RateAt = 0x307fb8, SquareAt = 0x308000;
    private const long ConcernAt = 0x307fc8;                    // VA 0x10030a5c8, both reads in FUN_1000b17b0

    /// <summary>ADD RAX, imm32 of the chase threshold in FUN_1000b8440: a standing target or none (two places), a walking one.</summary>
    private static readonly long[] ChaseStillAt = [0xb7ed2, 0xb7f07];       // 0x1000b8ad2, 0x1000b8b07
    private static readonly long[] ChaseMovingAt = [0xb7e9d];               // 0x1000b8a9d

    /// <summary>The exe changes for a test copy (empty — the game's numbers).</summary>
    public List<ExePatch> Patches()
    {
        Normalize();
        var list = new List<ExePatch>();
        if (DetectionMetres is { } d)
        {
            list.Add(new ExePatch("AI-detect", DetectionSlot, $"AI notice radius {AiRules.DetectionUnits:0} -> {d * 100:0}", new byte[4], F32(d * 100)));
            foreach (var (offset, original) in DetectionLoads)
            {
                var patched = (byte[])original.Clone();
                int disp = patched.Length - 4;
                BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(disp), BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(disp)) + 4);
                list.Add(new ExePatch($"AI-detect-{offset:x}", offset, "AI notice radius: own copy", original, patched));
            }
        }
        if (KeepMetres is { } k)
            list.Add(new ExePatch("AI-keep", KeepAt, $"AI keep margin {AiRules.KeepMarginUnits:0} -> {k * 100:0}", F32(AiRules.KeepMarginUnits), F32(k * 100)));
        if (HostilityFactor is { } f)
            list.Add(new ExePatch("AI-hostility", RateAt, $"AI hostility rate x{f:0.###}", F64(AiRules.HostilityRate), F64(AiRules.HostilityRate * f)));
        if (RestraintSquare is { } q)
            list.Add(new ExePatch("AI-restraint", SquareAt, $"AI engage c^2 factor {AiRules.EngageSquare:0} -> {q:0.###}", F32(AiRules.EngageSquare), F32(q)));
        if (MemoryFactor is { } m)
            list.Add(new ExePatch("AI-memory", ConcernAt, $"AI concern decay x{m:0.###} longer", F64(AiRules.ConcernDecay), F64(AiRules.ConcernDecayOf(m))));
        Chase(ChaseStillMetres, ChaseStillAt, AiRules.ChaseStillUnits, "standing");
        Chase(ChaseMovingMetres, ChaseMovingAt, AiRules.ChaseMovingUnits, "walking");
        return list;

        void Chase(float? metres, long[] places, float game, string what)
        {
            if (metres is not { } v)
                return;
            foreach (long at in places)
                list.Add(new ExePatch($"AI-chase-{at:x}", at, $"AI runs after a {what} target from {game:0} -> {v * 100:0}", AddRax((int)game), AddRax((int)MathF.Round(v * 100))));
        }
    }

    /// <summary>ADD RAX, imm32.</summary>
    private static byte[] AddRax(int value)
    {
        byte[] b = [0x48, 0x05, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(2), value);
        return b;
    }

    /// <summary>The project's AI exe changes (empty when none or the file does not read — then <paramref name="problems"/> says why).</summary>
    public static List<ExePatch> Build(EckProject project, List<string>? problems = null)
    {
        try
        {
            return Load(project).Patches();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            problems?.Add($"{File}: {ex.Message}");
            return [];
        }
    }

    private static byte[] F32(float v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, v);
        return b;
    }

    private static byte[] F64(double v)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(b, v);
        return b;
    }

    /// <summary>Whether every original byte of these patches is in <paramref name="exe"/> (null — yes; else why not).</summary>
    public static string? CheckAgainst(byte[] exe, IReadOnlyList<ExePatch> patches) => ExePatching.Check(exe, patches);
}
