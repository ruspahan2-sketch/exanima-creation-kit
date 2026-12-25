using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Models;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>
/// The sky and the weather over a level (0.9.69, the user's point 53): the hour, where the sun stands, clouds, fog, rain with thunder, wind, whether the day goes on.
/// A level of the game's story has none; its open arenas have, and all of this is the game's own work (exe FUN_10017d1c0; research/evidence/sky_report.md): the kit's
/// module (<c>eck_sky.c</c>) only gives it the numbers.
/// </summary>
public sealed record LevelSky
{
    /// <summary>The hour the level begins at, 0…24.</summary>
    public float Hour { get; init; } = 12;
    /// <summary>Where the sun stands at noon, degrees: 0 — along +Z, 90 — along +X.</summary>
    public float Turn { get; init; } = 56;
    /// <summary>0 — a clear sky, 1 — all in clouds: the sun hardly shines through.</summary>
    public float Clouds { get; init; } = 0.3f;
    /// <summary>The fog hides everything so many metres from the camera (which hangs some fourteen metres from the character).</summary>
    public float Fog { get; init; } = 400;
    /// <summary>0 — none, 1 — a downpour; from <see cref="Thunder"/> on it thunders.</summary>
    public float Rain { get; init; }
    /// <summary>0 — still, 1 — a storm.</summary>
    public float Wind { get; init; } = 0.4f;
    /// <summary>So many minutes a day takes; 0 — the hour stands.</summary>
    public float DayMinutes { get; init; }
    /// <summary>Birds, crickets and wind instead of the hum of a dungeon, and no echo.</summary>
    public bool OpenAir { get; init; } = true;

    public const float Thunder = 0.76f, LeastRain = 0.3f, NearFog = 20, FarFog = 500;

    /// <summary>What a number must be to mean something: a file written by hand may hold anything.</summary>
    public LevelSky Bounded() => this with
    {
        Hour = Wrap(Hour, 24), Turn = Wrap(Turn, 360), Clouds = In(Clouds, 0, 1), Fog = In(Fog, NearFog, FarFog), Rain = Rain > 0 ? In(Rain, LeastRain, 1) : 0, Wind = In(Wind, 0, 1),
        DayMinutes = DayMinutes > 0 ? In(DayMinutes, 0.5f, 1440) : 0,
    };

    private static float In(float v, float lo, float hi) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : lo;
    private static float Wrap(float v, float all) => float.IsFinite(v) ? v == all && all == 24 ? 0 : v - MathF.Floor(v / all) * all : 0;

    [JsonIgnore]
    public bool IsNight => LevelSkyLight.DayOf(Hour) < 0.5f;

    /// <summary>In words: «день, 12:00, облачно, дождь».</summary>
    public string Describe()
    {
        var s = Bounded();
        int minutes = (int)MathF.Round(s.Hour * 60) % 1440;
        var words = new List<string> { $"{minutes / 60}:{minutes % 60:00}" };
        words.Add(s.Clouds < 0.35f ? "ясно" : s.Clouds < 0.7f ? "облачно" : "пасмурно");
        if (s.Rain >= Thunder)
            words.Add("гроза");
        else if (s.Rain > 0)
            words.Add("дождь");
        if (s.Fog < 60)
            words.Add($"туман, видно на {s.Fog:0} м");
        if (s.DayMinutes > 0)
            words.Add($"сутки идут {s.DayMinutes.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU"))} мин");
        return string.Join(", ", words);
    }

    /// <summary>Ready ones, by their names.</summary>
    public static readonly (string Name, string Tip, LevelSky Sky)[] Presets =
    [
        ("Ясный день", "Полдень, почти без облаков", new() { Hour = 12, Clouds = 0.2f, Fog = 450, Wind = 0.3f }),
        ("Утро", "Солнце только встало, вдали дымка", new() { Hour = 7, Clouds = 0.3f, Fog = 220, Wind = 0.2f }),
        ("Закат", "Низкое красное солнце, длинные тени", new() { Hour = 17.2f, Clouds = 0.35f, Fog = 320, Wind = 0.35f }),
        ("Ночь", "Луна; светят факелы и лампы уровня", new() { Hour = 0.5f, Clouds = 0.3f, Fog = 320, Wind = 0.3f }),
        ("Пасмурно", "Солнца за облаками почти не видно", new() { Hour = 13, Clouds = 0.95f, Fog = 200, Wind = 0.5f }),
        ("Дождь", "Дождь, мокрая земля", new() { Hour = 13, Clouds = 0.8f, Fog = 170, Rain = 0.55f, Wind = 0.5f }),
        ("Гроза", "Ливень, молнии и гром", new() { Hour = 16, Clouds = 1, Fog = 110, Rain = 1, Wind = 0.9f }),
        ("Туман", "Стены вдали теряются в дымке", new() { Hour = 8, Clouds = 0.6f, Fog = 45, Wind = 0.1f }),
    ];
}

/// <summary>The skies of a project's levels (<c>levels/sky.json</c>), and the file of the module.</summary>
public static class LevelSkies
{
    public const string RelativePath = "levels/sky.json", ModuleFile = "eck_sky.txt";

    public sealed class Entry
    {
        public string Level { get; set; } = "";
        public LevelSky Sky { get; set; } = new();
    }

    public static LevelSky? Find(EckProject? project, AssetPath level) => project == null ? null : Load(project).FirstOrDefault(e => Same(e, level))?.Sky.Bounded();

    /// <summary>Keeps the sky of a level; null — there is none, as in the game.</summary>
    public static void Keep(EckProject project, AssetPath level, LevelSky? sky)
    {
        var all = Load(project);
        int at = all.FindIndex(e => Same(e, level));
        if (sky == null && at < 0)
            return;
        if (sky == null)
            all.RemoveAt(at);
        else if (at < 0)
            all.Add(new Entry { Level = level.ToString(), Sky = sky.Bounded() });
        else
            all[at].Sky = sky.Bounded();
        var path = project.ScenePath(RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EckJson.Save(path, all, project.BackupDirectory);
    }

    /// <summary>Every sky of the project with its level.</summary>
    public static List<(AssetPath Level, LevelSky Sky)> All(EckProject project) =>
        Load(project).Select(e => (Ok: AssetPath.TryParse(e.Level, out var level), Level: level, Sky: e.Sky.Bounded())).Where(e => e.Ok).Select(e => (e.Level, e.Sky)).ToList();

    private static bool Same(Entry e, AssetPath level) => string.Equals(e.Level, level.ToString(), StringComparison.OrdinalIgnoreCase);

    private static List<Entry> Load(EckProject project)
    {
        var path = project.ScenePath(RelativePath);
        if (!File.Exists(path))
            return [];
        try
        {
            return EckJson.Load<List<Entry>>(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Log.Warn("level", $"Небо уровней ({RelativePath}) не прочитано: {ex.Message}");
            return [];
        }
    }

    // ---------------------------------------------------------------- the module's file

    /// <summary>
    /// The skies as the game meets them: each under the level of the game it is over. <paramref name="first"/> — the sky of what stands in the place of the first level (the start room, the open
    /// level) when <paramref name="ownFirst"/>; else the first level is itself, with its own. A level the game cannot number has none.
    /// </summary>
    public static List<Entry> ForGame(EckProject? project, bool ownFirst, LevelSky? first)
    {
        var list = new List<Entry>();
        if (ownFirst && first != null)
            list.Add(new Entry { Level = StoryStart.Level.ToString(), Sky = first.Bounded() });
        if (project != null)
            list.AddRange(All(project).Where(s => LocaleOf(s.Level) is { } at && !(ownFirst && at == FirstLocale)).Select(s => new Entry { Level = s.Level.ToString(), Sky = s.Sky }));
        return list;
    }

    private static uint? LocaleOf(AssetPath level) => level.Package.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase) ? TriggerTemplates.LocaleOfLevel(level.Entry)?.Id : null;

    public const uint FirstLocale = 2;

    /// <summary>The open arenas of the game have a sky of their own, another each time: the game throws dice for the hour and the weather (FUN_10017d1c0).</summary>
    public static bool HasItsOwn(AssetPath level) =>
        level.Package.Equals("Resource.rpk", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(level.Entry) is { Length: 7 } n && n.StartsWith("arenao", StringComparison.OrdinalIgnoreCase);

    /// <summary>The module knows this level when the game goes to it; an arena has its sky only when it is begun in («Запустить игру в этой сцене»).</summary>
    public static bool IsOfTheStory(AssetPath level) => StartRoomLevel.IsProjectSource(level) || LocaleOf(level) != null;

    /// <summary>
    /// Blocks about the weather and the hour where there is no sky: they would change nothing. <paramref name="level"/> — whose event it is; null — an ability, which works in any level.
    /// </summary>
    public static AbilityProblem? Missing(EckProject? project, string? level, BlockScript script)
    {
        if (script.Nodes.FirstOrDefault(n => n.Kind is AbilityBlocks.Weather or AbilityBlocks.Hour) is not { } node)
            return null;
        var skies = project == null ? [] : Load(project);
        if (level == null ? skies.Count > 0 : skies.Any(e => string.Equals(e.Level, level, StringComparison.OrdinalIgnoreCase)))
            return null;
        return new AbilityProblem(false, (level == null ? "Погода и час не изменятся: ни у одного уровня проекта нет неба." : "Погода и час не изменятся: у этого уровня нет неба.") + " Его даёт «Сцена → Небо и погода…».", node);
    }

    /// <summary>The lines the module reads: which level (by the game's number of it, 2 — exanima01) has what sky; null — none has.</summary>
    public static byte[]? Text(IEnumerable<Entry> skies)
    {
        var lines = new SortedDictionary<uint, LevelSky>();
        foreach (var e in skies)
            if (AssetPath.TryParse(e.Level, out var level) && LocaleOf(level) is { } at)
                lines[at] = e.Sky;
        if (lines.Count == 0)
            return null;
        var t = new StringBuilder("eck-sky 1\n");
        foreach (var (locale, sky) in lines)
        {
            var s = sky.Bounded();
            t.Append(CultureInfo.InvariantCulture, $"sky {locale} {s.Hour / 24:0.#####} {LevelSkyLight.SideOf(s.Turn):0.#####} {s.Clouds:0.###} {s.Fog:0.#} {s.Rain:0.###} {s.Wind:0.###} {s.DayMinutes * 60:0.#} {(s.OpenAir ? 1 : 0)}\n");
        }
        return Encoding.ASCII.GetBytes(t.ToString());
    }

    /// <summary>The files of the module with the skies among them; as they were, when there is none.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, byte[]? skies) =>
        skies == null ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = skies };
}

/// <summary>What the light of a sky is: the direction of the sun or the moon, its colour, the light from above, the fog.</summary>
/// <param name="Direction">Towards the light.</param>
/// <param name="Sun">Linear colour × how strong it shines.</param>
/// <param name="Base">The light everywhere, linear.</param>
/// <param name="Above">The light from the sky above, linear.</param>
/// <param name="FogAway">The colour of the fog with the light behind one's back, linear.</param>
/// <param name="FogTowards">The same towards the light.</param>
/// <param name="FogMetres">Farther than that nothing is seen.</param>
/// <param name="Soft">How soft the shadows are: 0 — sharp.</param>
/// <param name="Wet">How wet everything is, 0…1.</param>
public sealed record SkyLight(Vector3 Direction, Vector3 Sun, Vector3 Base, Vector3 Above, Vector3 FogAway, Vector3 FogTowards, float FogMetres, float Soft, float Wet);

/// <summary>
/// The game's own reckoning of a sky (exe FUN_10007b4f0, FUN_10007ade0, FUN_10007b250), so that the editor shows what the game will: where the sun goes, and the colours by
/// a table of six moments of the day. The table is the game's and stays in it: it is read out of the exe of the user's own game (V 0.9.5.2g), and is never shipped.
/// Checked against the numbers of the running game to the fourth place.
/// </summary>
public sealed class LevelSkyLight
{
    /// <summary>Where the table lies in the exe of V 0.9.5.2g: six rows of 55 numbers.</summary>
    public const int TableOffset = 0x2B0660 - 0x1A00, Rows = 6, Numbers = 55;
    private const float SunStrength = 4.5f, SkyShare = 0.375f, FogLevel = 0.5f * 2;

    private readonly float[] _table;

    private LevelSkyLight(float[] table) => _table = table;

    /// <summary>Reads the table; null — it is not there (another build of the game).</summary>
    public static LevelSkyLight? Read(byte[] exe)
    {
        if (exe.Length < TableOffset + Rows * Numbers * 4)
            return null;
        var t = new float[Rows * Numbers];
        Buffer.BlockCopy(exe, TableOffset, t, 0, t.Length * 4);
        // the moments go up from the dusk to the noon, the colours are colours
        for (int r = 0; r < Rows; r++)
            if (!(t[r * Numbers] is > 0.3f and < 0.8f) || r > 0 && !(t[r * Numbers] > t[(r - 1) * Numbers]) || Enumerable.Range(8, 18).Any(i => !(t[r * Numbers + i] is >= 0 and <= 1)))
                return null;
        return new LevelSkyLight(t);
    }

    /// <summary>The direction of the noon sun as the game has it: −1…1, half turns.</summary>
    public static float SideOf(float turn)
    {
        float side = -turn / 180;
        return side - 2 * MathF.Floor((side + 1) / 2);
    }

    /// <summary>The frame of the day (FUN_10007afc0): the sun goes round an axis tilted by 45°.</summary>
    private static (Vector3 X, Vector3 Y, Vector3 Z) Frame(float hour, float turn)
    {
        const float tilt = MathF.PI / 4;
        float s0 = MathF.Sin(tilt), c0 = MathF.Cos(tilt), b = hour / 24 * MathF.Tau, s1 = MathF.Sin(b), c1 = MathF.Cos(b), c = -SideOf(turn) * MathF.PI, s2 = MathF.Sin(c), c2 = MathF.Cos(c);
        return (new Vector3(c0 * s1 * s2 + c1 * c2, s0 * s1, c0 * s1 * c2 - s2 * c1), new Vector3(-s0 * s2, c0, -s0 * c2), new Vector3(c0 * c1 * s2 - s1 * c2, s0 * c1, c0 * c1 * c2 + s1 * s2));
    }

    /// <summary>What the game reckons the light by: above 0.5 the sun is up, 0.75 — as high as it goes.</summary>
    public static float DayOf(float hour) => MathF.Asin(Math.Clamp(-Frame(hour, 0).Z.Y, -1, 1)) / MathF.PI + 0.5f;

    /// <summary>Towards the sun, or by night towards the moon; as the game bends it, so that neither lies on the ground.</summary>
    public static Vector3 DirectionOf(float hour, float turn)
    {
        var (x, y, z) = Frame(hour, turn);
        float day = MathF.Asin(Math.Clamp(-z.Y, -1, 1)) / MathF.PI + 0.5f;
        const float up = 8.574f * MathF.PI / 180;
        var d = day >= 0.44f ? -z : y * MathF.Sin(up) + z * MathF.Cos(up);
        if (d.Y < 0.4f)
            d = Vector3.Normalize(d with { Y = d.Y * 0.5f + 0.2f });
        if (day > 0.44f)
            d = Vector3.Normalize(d with { Y = d.Y + (1 - d.Y) * 0.5f });
        return d;
    }

    public SkyLight At(LevelSky sky)
    {
        var s = sky.Bounded();
        float day = DayOf(s.Hour);
        int row = 0;
        while (row < Rows - 2 && day > _table[(row + 1) * Numbers])
            row++;
        float a = _table[row * Numbers], b = _table[(row + 1) * Numbers], u = Math.Clamp((day - a) / (b - a), 0, 1);
        Vector3 C(int i)
        {
            float V(int k) => _table[row * Numbers + i + k] + (_table[(row + 1) * Numbers + i + k] - _table[row * Numbers + i + k]) * u;
            return new Vector3(V(0), V(1), V(2));
        }
        // the numbers of the row: 8 — the sun, 11 — the light everywhere, 14 — from above, 20 and 23 — the fog away from the light and towards it
        Vector3 sun = C(8), all = Srgb.ToLinear(C(11)), above = Srgb.ToLinear(C(14)), away = C(20), towards = C(23);
        float clouds = 0.2f + 2.4f * s.Clouds, grey = Math.Min((clouds - 1.5f) * 0.4f, 0.9f), soft = 0;
        if (grey > 0)
        {
            float left = 1 - grey * grey, k = left * left * 0.8f + 0.2f;
            sun = Grey(sun, grey) * (k * k * k * k);
            all = Grey(all, grey) * k;
            above = Grey(above, grey);
            away = Grey(away, grey) * (k * k);
            towards = Grey(towards, grey) * (k * k);
            soft = grey * 2;
        }
        float dusk = MathF.Abs(day - 0.44f);
        if (dusk < 0.1f)
            soft += 1 - dusk * 10;
        return new SkyLight(DirectionOf(s.Hour, s.Turn), Srgb.ToLinear(sun) * SunStrength, all, above * SkyShare, Srgb.ToLinear(away * FogLevel), Srgb.ToLinear(towards * FogLevel), s.Fog, soft, s.Rain);
    }

    /// <summary>Nearer to its own grey (FUN_10026a3a0).</summary>
    private static Vector3 Grey(Vector3 c, float by) => Vector3.Lerp(c, new Vector3(c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f), by);
}
