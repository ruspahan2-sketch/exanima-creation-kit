using System.Globalization;
using System.Text;
using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Language;
using Eck.Core.Projects;

namespace Eck.Core.Characters;

/// <summary>The four bodies a human goes between (the user's point 39): two measures, the muscles and the fat, each from none to all.</summary>
public enum BodyKind
{
    Frail,
    Fat,
    Strong,
    Large,
}

/// <summary>
/// What a body can do. The first six — how many times more than the game's own number (balance — so much is added to it); <paramref name="Carries"/> — the weight of
/// all he has, in the game's units (a sword is 20…40, a cuirass 40; the game lets everybody carry 400), <paramref name="OneThing"/> — the heaviest thing that goes into
/// his bag (the game: 50), <paramref name="Lifts"/> — kilograms of a thing of the level he takes with the mouse (the game: 12.5).
/// </summary>
public sealed record BodyPowers(float Health, float Speed, float Tempo, float Strength, float Balance, float Burden, int Carries, int OneThing, int Lifts);

/// <summary>One of the four: how it is called, how the record has it (<see cref="BodyBuild"/>), what it can do.</summary>
public sealed record BodyType(BodyKind Kind, string Title, string Hint, float Fat, float Soft, BodyPowers Powers);

/// <summary>
/// The bodies (0.9.64). The game keeps two numbers of a human's build — fat and softness — sets them once, where the character is made, and only draws by them
/// [VERIFIED: code; research/evidence/body_report.md]. The kit reads them as muscles m = 1 − softness, and the fat f above what muscles alone weigh: the fat of the
/// record = m/2 + f·(1 − m/2) (a strong body without fat is the game's middling one all of muscles). One leaner than his muscles, the game's «wiry», has f below 0,
/// down to −1: the fat of the record = m/2·(1 + f); he can what one without fat can.
/// </summary>
public static class BodyTypes
{
    /// <summary>By <see cref="BodyKind"/>. The numbers of the four meet so that the game's own new character — in the middle of them — is as the game has him.</summary>
    public static readonly IReadOnlyList<BodyType> All =
    [
        new(BodyKind.Frail, "Хилый", "Худой и слабый: бьёт немногим лучше зомби, легко падает, мало несёт. Так начинают", 0, 1, new(0.7f, 0.94f, 0.88f, 0.65f, -0.3f, 1.3f, 240, 40, 10)),
        new(BodyKind.Fat, "Толстый", "Много ест и мало двигается: крепче хилого, но медленный", 1, 1, new(1f, 0.88f, 0.85f, 0.8f, 0.1f, 1.15f, 320, 45, 18)),
        new(BodyKind.Strong, "Сильный", "Постоянно дерётся и двигается: быстрый, сильный, доспехи ему легче", 0.5f, 0, new(1.15f, 1.12f, 1.17f, 1.25f, 0.1f, 0.75f, 500, 55, 35)),
        new(BodyKind.Large, "Крупный", "И движение, и еда: здоровье, сила и вес — сбить его с ног трудно", 1, 0, new(1.3f, 1f, 1.05f, 1.4f, 0.3f, 0.75f, 600, 80, 60)),
    ];

    public static BodyType Of(BodyKind kind) => All[(int)kind];

    /// <summary>The two measures of a build: fat −1…1, muscles 0…1.</summary>
    public static (float Fat, float Muscles) Measures(BodyBuild b)
    {
        float m = 1 - Math.Clamp(b.Soft, 0, 1);
        float over = Math.Clamp(b.Fat, 0, 1) - m / 2;
        return (over >= 0 ? over / (1 - m / 2) : over > -0.0001f || m < 0.001f ? 0 : over / (m / 2), m);
    }

    /// <summary>The same build with these measures.</summary>
    public static BodyBuild With(BodyBuild b, float fat, float muscles)
    {
        fat = Math.Clamp(fat, -1, 1);
        muscles = Math.Clamp(muscles, 0, 1);
        return b with { Fat = fat < 0 ? muscles / 2 * (1 + fat) : muscles / 2 + fat * (1 - muscles / 2), Soft = 1 - muscles };
    }

    /// <summary>The one of the four a build is; null — something between them.</summary>
    public static BodyType? Exactly(BodyBuild b) => All.FirstOrDefault(t => Math.Abs(t.Fat - b.Fat) < 0.02f && Math.Abs(t.Soft - b.Soft) < 0.02f);

    /// <summary>What a build can do: the four, each as much as he is of it.</summary>
    public static BodyPowers Can(BodyBuild b)
    {
        var (f, m) = Measures(b);
        f = Math.Max(0, f);
        float Mix(Func<BodyPowers, float> what) => (1 - f) * (1 - m) * what(All[0].Powers) + f * (1 - m) * what(All[1].Powers) + (1 - f) * m * what(All[2].Powers) + f * m * what(All[3].Powers);
        return new(Mix(p => p.Health), Mix(p => p.Speed), Mix(p => p.Tempo), Mix(p => p.Strength), Mix(p => p.Balance), Mix(p => p.Burden),
            (int)MathF.Round(Mix(p => p.Carries)), (int)MathF.Round(Mix(p => p.OneThing)), (int)MathF.Round(Mix(p => p.Lifts)));
    }
}

/// <summary>What a new story's character begins as.</summary>
public enum BodyBeginning
{
    /// <summary>Frail, whatever he was made as.</summary>
    Frail,
    /// <summary>As he was made: in the project's «Главный герой», in the game's window.</summary>
    AsMade,
}

/// <summary>How soon the body answers to what he does.</summary>
public enum BodyPace
{
    Slow,
    Usual,
    Quick,
}

/// <summary>Something to eat or to drink, for the module: the number of the thing, how much of the whole way to a fat one it gives, its name in the game.</summary>
public readonly record struct FoodLine(uint Id, float Fat, bool Drink, string Name, string? English = null);

/// <summary>
/// How the body of the player's character lives in the project's game (0.9.64, the user's points 37, 39, 40): <c>characters/body.json</c>. Of two one is chosen (0.9.68,
/// point 49): as in the game itself — it is that until somebody chooses the other — or the kit's own, <see cref="Grows"/>, which its module does
/// (<c>src/Eck.Runtime/eck_body.c</c>): the bag laid out anew with a square that shows his body, growth by fights, moving, food and drink, what a body can do.
/// </summary>
public sealed class BodyRules
{
    public const string RelativePath = "characters/body.json";

    /// <summary>What the module of the game reads, beside the exe of a copy.</summary>
    public const string ModuleFile = "eck_body.txt";

    /// <summary>2 — whether it grows was chosen by somebody: up to 0.9.67 it grew in every project that did not say no.</summary>
    public const int CurrentFormat = 2;

    /// <summary>The two, as the windows call them.</summary>
    public const string AsInGame = "Как в игре (ваниль)", Ours = "Наше: растёт от боёв, движения и еды";

    public int Format { get; set; } = CurrentFormat;
    public bool Grows { get; set; }
    public BodyBeginning Begins { get; set; } = BodyBeginning.Frail;
    public BodyPace Pace { get; set; } = BodyPace.Usual;

    /// <summary>How many times quicker than usual.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public float Times => Pace switch { BodyPace.Slow => 0.4f, BodyPace.Quick => 4f, _ => 1f };

    public static BodyRules Load(EckProject? project)
    {
        var path = project?.ScenePath(RelativePath);
        if (path == null || !File.Exists(path))
            return new BodyRules();
        try
        {
            var rules = EckJson.Load<BodyRules>(path);
            if (rules.Format > CurrentFormat)
                throw new InvalidDataException($"формат {rules.Format} новее, чем знает комплект ({CurrentFormat})");
            if (rules.Format < 2)
                rules.Grows = false;
            return rules;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Log.Warn("body", $"Развитие тела ({RelativePath}) не прочитано: {ex.Message}");
            return new BodyRules();
        }
    }

    public void Save(EckProject project)
    {
        var path = project.ScenePath(RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Format = CurrentFormat;
        EckJson.Save(path, this, project.BackupDirectory);
    }

    /// <summary>«Тело растёт обычным шагом, начинает хилым» — for the log and the description of a mod.</summary>
    public string Describe() => !Grows ? "тело как в самой игре (ваниль)"
        : (Pace switch { BodyPace.Slow => "тело растёт медленно", BodyPace.Quick => "тело растёт быстро", _ => "тело растёт обычным шагом" }) + (Begins == BodyBeginning.Frail ? ", герой начинает хилым" : ", герой начинает таким, каким его сделали");

    /// <summary>
    /// The file of the module. <paramref name="trial"/> — the kit's own test copy: the star of the square goes with the mouse, to see every body at once.
    /// Null — nothing: the body is the game's own.
    /// </summary>
    public byte[]? ForGame(IEnumerable<FoodLine>? foods = null, bool trial = false)
    {
        if (!Grows)
            return null;
        var t = new StringBuilder("eck-body 1\nbag 1\nnumbers 1\n");
        void Line(FormattableString s) => t.Append(s.ToString(CultureInfo.InvariantCulture)).Append('\n');
        Line($"trial {(trial ? 1 : 0)}");
        Line($"grow 1 {Times:0.##} {MathF.Sqrt(Times):0.##}");
        if (Begins == BodyBeginning.Frail)
            Line($"start {BodyTypes.Of(BodyKind.Frail).Fat:0.##} {BodyTypes.Of(BodyKind.Frail).Soft:0.##}");
        foreach (var b in BodyTypes.All)
            Line($"body {(int)b.Kind} {b.Powers.Health:0.###} {b.Powers.Speed:0.###} {b.Powers.Tempo:0.###} {b.Powers.Strength:0.###} {b.Powers.Balance:0.###} {b.Powers.Burden:0.###} {b.Powers.Carries} {b.Powers.OneThing} {b.Powers.Lifts}");
        foreach (var f in (foods ?? []).DistinctBy(f => f.Id).Take(MaxFoods))
        {
            Line($"food {f.Id:x} {Math.Clamp(f.Fat, 0, 1):0.####} {(f.Drink ? 1 : 0)} {OneLine(f.Name)}");
            if (f.English is { Length: > 0 } english)
                Line($"en food {f.Id:x} {OneLine(english)}");
        }
        t.Append(Words);
        return GameText.Encode(t.ToString()) ?? throw new InvalidDataException("eck_body.txt: в названии еды есть знаки, которых нет в шрифте игры");
    }

    public const int MaxFoods = 256;

    private static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private const string Words =
        "say title ТЕЛОСЛОЖЕНИЕ\nsay frail Хилый\nsay fat Толстый\nsay strong Сильный\nsay large Крупный\nsay muscles мышцы\nsay fatness жир\n" +
        "say weight Вес: %d / %d\nsay lifts Подъём: %d кг\nsay now Теперь вы: %s\nsay stronger Мышцы окрепли: %d%%\nsay fatter Вы поправились: жир %d%%\nsay thinner Вы похудели: жир %d%%\n" +
        "say ate Съедено: %s\nsay drank Выпито: %s\nsay heavy Слишком тяжело: %d кг, а поднять вы можете до %d кг\n" +
        "en say title PHYSIQUE\nen say frail Frail\nen say fat Fat\nen say strong Strong\nen say large Large\nen say muscles muscles\nen say fatness fat\n" +
        "en say weight Weight: %d / %d\nen say lifts Lifts: %d kg\nen say now You are now: %s\nen say stronger Your muscles have grown: %d%%\nen say fatter You have put on weight: fat %d%%\nen say thinner You have lost weight: fat %d%%\n" +
        "en say ate You ate: %s\nen say drank You drank: %s\nen say heavy Too heavy: %d kg, and you can lift up to %d kg\n";

    /// <summary>The files of the kit's own for a copy, with this one among them.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, BodyRules? rules, IEnumerable<FoodLine>? foods = null, bool trial = false) =>
        rules?.ForGame(foods, trial) is not { } data ? files : new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [ModuleFile] = data };

    /// <summary>What of the items can be eaten, with the names they have in the game.</summary>
    public static List<FoodLine> Foods(ItemEdits? items, RdbDatabase things, Func<uint, string?> gameTitle)
    {
        var list = new List<FoodLine>();
        foreach (var i in items?.Items.Where(i => i.Food != null && things.Contains(i.Id)) ?? [])
        {
            string? own = i.Title, english = gameTitle(items!.OwnOf(i.Id)?.From ?? i.Id);
            list.Add(new(i.Id, i.Food!.Fat / 100, i.Food.Drink, own ?? (english != null ? GameWords.Kit.Russian(english) ?? english : i.Name ?? $"G{i.Id}"), own == null ? english : null));
        }
        return list;
    }
}
