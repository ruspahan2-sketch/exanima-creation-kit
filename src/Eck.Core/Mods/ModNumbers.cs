using System.Text.Json.Serialization;
using Eck.Core.Ai;
using Eck.Core.Characters;
using Eck.Core.Physics;
using Eck.Core.Playtest;
using Eck.Core.Powers;
using Eck.Core.Projects;

namespace Eck.Core.Mods;

/// <summary>
/// The numbers of the game's own code a mod changes (0.9.51): what the powers cost, the mind of creatures, the physics of the world,
/// and the race numbers the code puts over <c>races.rdb</c>. Named values within the limits of the kit, never code: the changes of
/// <c>Exanima.exe</c> are made by the installer itself, in the player's copy, the same as in a test copy (F5) and with every byte
/// checked first — of the build it knows; another build plays with the game's numbers.
/// </summary>
public sealed class ModNumbers
{
    public PowerCosts? Powers { get; set; }
    public AiEngineSettings? Ai { get; set; }
    public WorldPhysics? World { get; set; }
    /// <summary>Only the race numbers the code sets itself (<see cref="RaceStats.SetByCode"/>); the rest is in the mod's races.rdb.</summary>
    public RaceEditSet? Races { get; set; }

    [JsonIgnore]
    public bool IsEmpty => Powers is not { Costs.Count: > 0 } && Ai is not { IsEmpty: false } && World is not { IsEmpty: false } && Races is not { IsEmpty: false };

    /// <summary>The project's numbers; null — it changes none. A file that does not read is named in <paramref name="problems"/> and left out.</summary>
    public static ModNumbers? Of(EckProject project, List<string>? problems = null)
    {
        T? Read<T>(string what, Func<T> load) where T : class
        {
            try
            {
                return load();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
            {
                problems?.Add($"{what}: {ex.Message}");
                return null;
            }
        }
        var races = Read("Расы", () => RaceStats.Load(project));
        var byCode = new RaceEditSet
        {
            Races = (races?.Races ?? []).Select(r => new RaceEdit { Id = r.Id, Name = r.Name, Values = new(r.Values.Where(v => RaceStats.SetByCode(r.Id, v.Key)).ToDictionary()) })
                .Where(r => r.Values.Count > 0).ToList(),
        };
        var numbers = new ModNumbers
        {
            Powers = Read("Стоимость сил", () => PowerEdits.LoadCosts(project)) is { Costs.Count: > 0 } p ? p : null,
            Ai = Read("Числа ИИ", () => Normal(AiEngineSettings.Load(project))) is { IsEmpty: false } a ? a : null,
            World = Read("Физика мира", () => Normal(WorldPhysics.Load(project))) is { IsEmpty: false } w ? w : null,
            Races = byCode.IsEmpty ? null : byCode,
        };
        return numbers.IsEmpty ? null : numbers;
    }

    private static AiEngineSettings Normal(AiEngineSettings s)
    {
        s.Normalize();
        return s;
    }

    private static WorldPhysics Normal(WorldPhysics s)
    {
        s.Normalize();
        return s;
    }

    /// <summary>What of it is wrong, in words; null — nothing: a mod file comes from the internet, its numbers are looked at before use.</summary>
    public string? Wrong()
    {
        try
        {
            var unknown = new List<string>();
            Powers?.Patches(unknown);
            if (unknown.Count > 0)
                return unknown[0];
            Ai?.Clone().Normalize();
            World?.Clone().Normalize();
            if (Races != null)
                RaceStats.Check(Races);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    /// <summary>The changes of the exe that give the copy these numbers.</summary>
    public List<ExePatch> Patches() =>
    [
        .. Powers?.Patches() ?? [], .. Ai?.Clone().Patches() ?? [], .. World?.Clone().Patches() ?? [], .. Races != null ? RaceStats.Patches(Races) : [],
    ];

    /// <summary>One line for each kind, for people.</summary>
    public IEnumerable<string> Lines()
    {
        if (Powers is { Costs.Count: > 0 } p)
            yield return "Стоимость сил: " + string.Join(", ", p.Costs.Take(6).Select(c => $"{PowerCatalog.Find(c.Identity)?.Russian ?? c.Name} {c.Cost * 100:0.#} %")) +
                         (p.Costs.Count > 6 ? $" и ещё {p.Costs.Count - 6}" : "");
        if (Ai is { IsEmpty: false } a)
            yield return "Разум существ: " + AiEngineSettings.Describe(a);
        if (World is { IsEmpty: false } w)
            yield return "Физика мира: " + WorldPhysics.Describe(w);
        if (Races is { IsEmpty: false } r)
            yield return "Характеристики, которые задаёт код игры: " + RaceStats.Describe(r);
    }

    /// <summary>
    /// Takes over the numbers of a mod installed after the ones already here: where both change the same number the later one wins, as with
    /// items, and <paramref name="warnings"/> says so.
    /// </summary>
    public void Take(ModNumbers other, string mod, Dictionary<string, string> owners, List<string> warnings)
    {
        void Put(string key, string label, float? was, float? value, Action<float> set)
        {
            if (value is not { } v)
                return;
            if (was is { } old && old != v && owners.TryGetValue(key, out var first))
                warnings.Add($"{label}: меняют {first} и {mod} — взято из {mod} (последний в списке).");
            owners[key] = mod;
            set(v);
        }
        if (other.Powers != null)
        {
            Powers ??= new PowerCosts();
            foreach (var c in other.Powers.Costs)
                Put($"power {c.Identity:X}", $"Стоимость силы «{PowerCatalog.Find(c.Identity)?.Russian ?? c.Name}»", Powers.Get(c.Identity), c.Cost, v => Powers.Set(c.Identity, v));
        }
        if (other.Ai is { } ai)
        {
            Ai ??= new AiEngineSettings();
            Put("ai detection", "Дистанция обнаружения", Ai.DetectionMetres, ai.DetectionMetres, v => Ai.DetectionMetres = v);
            Put("ai keep", "Запас до потери цели", Ai.KeepMetres, ai.KeepMetres, v => Ai.KeepMetres = v);
            Put("ai hostility", "Скорость враждебности", Ai.HostilityFactor, ai.HostilityFactor, v => Ai.HostilityFactor = v);
            Put("ai restraint", "Множитель сдержанности", Ai.RestraintSquare, ai.RestraintSquare, v => Ai.RestraintSquare = v);
            Put("ai memory", "Память о враге", Ai.MemoryFactor, ai.MemoryFactor, v => Ai.MemoryFactor = v);
            Put("ai chase", "Погоня за стоящим", Ai.ChaseStillMetres, ai.ChaseStillMetres, v => Ai.ChaseStillMetres = v);
            Put("ai chase moving", "Погоня за идущим", Ai.ChaseMovingMetres, ai.ChaseMovingMetres, v => Ai.ChaseMovingMetres = v);
        }
        if (other.World is { } world)
        {
            World ??= new WorldPhysics();
            Put("gravity", "Тяжесть", World.Gravity, world.Gravity, v => World.Gravity = v);
            Put("resistance", "Сопротивление", World.Resistance, world.Resistance, v => World.Resistance = v);
            Put("friction", "Трение", World.Friction, world.Friction, v => World.Friction = v);
        }
        if (other.Races != null)
        {
            // two mods that change races change one file, races.rdb, and are not installed together: there is nothing to settle here
            Races ??= new RaceEditSet();
            Races.Races.AddRange(other.Races.Races);
        }
    }
}
