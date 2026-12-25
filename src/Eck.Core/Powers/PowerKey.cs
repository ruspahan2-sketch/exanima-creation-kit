namespace Eck.Core.Powers;

/// <summary>Thaumaturgy domain of a power (byte 1 of its key). Files exist for mind, force, energy, displacement.</summary>
public enum PowerDomain
{
    Mind = 1,
    Force = 2,
    Body = 3,
    Energy = 4,
    Light = 5,
    Displace = 6,
}

/// <summary>How a power binds (low two bits of byte 2): frame of the icon; continuous needs the Continuity technique.</summary>
public enum PowerBinding
{
    Instant = 0,
    Sustained = 1,
    Continuous = 2,
}

/// <summary>
/// The 32-bit key of a power-tree node (research pwr, REPORT §4, VERIFIED-code):
/// <list type="bullet">
/// <item>b0 — power number in the domain, also the icon cell b0−1 of the domain's icon atlas;</item>
/// <item>b1 — <see cref="PowerDomain"/>;</item>
/// <item>b2 — <see cref="PowerBinding"/> in the low bits; the high nibble is runtime only (selected bar slot) and must be 0;</item>
/// <item>b3 high nibble — Insight technique needed to study it (<see cref="Techniques"/>; 7 Revelation = the tree never offers it);</item>
/// <item>b3 low nibble — a variant node drawn half size (2 «Mass», 3 «Directed»; bit 0 is not part of the identity).</item>
/// </list>
/// The identity the exe uses (cast tables, power bar, Revelation) is <c>key &amp; 0x0E0FFFFF</c>.
/// </summary>
public readonly record struct PowerKey(uint Value)
{
    public const uint IdentityMask = 0x0E0FFFFF;

    public int Number => (int)(Value & 0xFF);
    public PowerDomain Domain => (PowerDomain)((Value >> 8) & 0xFF);
    public int DomainByte => (int)((Value >> 8) & 0xFF);
    public PowerBinding Binding => (PowerBinding)((Value >> 16) & 0x3);
    /// <summary>Bits of byte 2 that are not the binding (the runtime bar bit among them): must be 0 in a file.</summary>
    public int Byte2Rest => (int)((Value >> 16) & 0xFC);
    public int Technique => (int)(Value >> 28);
    public int Variant => (int)((Value >> 24) & 0xF);
    public uint Identity => Value & IdentityMask;
    /// <summary>What a character's saved progress is matched by (FUN_1001dd9b0): two nodes with the same are learned together.</summary>
    public uint ProgressKey => Value & 0xFF0FFFFF;
    /// <summary>The tree never offers it (Insight technique 7, Revelation): it shows only once learned.</summary>
    public bool Hidden => Technique == 7;

    public static PowerKey Make(PowerDomain domain, int number, PowerBinding binding, int technique = 0, int variant = 0) =>
        new((uint)(number & 0xFF) | (uint)((int)domain & 0xFF) << 8 | (uint)((int)binding & 0x3) << 16
            | (uint)(variant & 0xF) << 24 | (uint)(technique & 0xF) << 28);

    public PowerKey WithNumber(int number) => new((Value & ~0xFFu) | (uint)(number & 0xFF));
    public PowerKey WithBinding(PowerBinding binding) => new((Value & ~0x30000u) | (uint)((int)binding & 0x3) << 16);
    public PowerKey WithTechnique(int technique) => new((Value & 0x0FFFFFFF) | (uint)(technique & 0xF) << 28);
    public PowerKey WithVariant(int variant) => new((Value & 0xF0FFFFFF) | (uint)(variant & 0xF) << 24);

    public override string ToString() => Value.ToString("X8");

    // ---------------------------------------------------------------- names (Russian first, the game's English second)

    public static string DomainName(PowerDomain d) => Language.Tongue.English && d is >= PowerDomain.Mind and <= PowerDomain.Displace ? d switch
    {
        // (the game's own words: «Сила» is Force here, not somebody's strength)
        PowerDomain.Displace => "Displacement",
        _ => d.ToString(),
    } : d switch
    {
        PowerDomain.Mind => "Разум",
        PowerDomain.Force => "Сила",
        PowerDomain.Body => "Тело",
        PowerDomain.Energy => "Энергия",
        PowerDomain.Light => "Свет",
        PowerDomain.Displace => "Перемещение",
        _ => $"домен {(int)d}",
    };

    /// <summary>The domain's file in Resource.rpk (the exe's table at 0x1002e8800).</summary>
    public static string FileName(PowerDomain d) => d switch
    {
        PowerDomain.Mind => "pwr_mind.pwr",
        PowerDomain.Force => "pwr_force.pwr",
        PowerDomain.Body => "pwr_body.pwr",
        PowerDomain.Energy => "pwr_energy.pwr",
        PowerDomain.Light => "pwr_light.pwr",
        PowerDomain.Displace => "pwr_displace.pwr",
        _ => throw new ArgumentOutOfRangeException(nameof(d)),
    };

    /// <summary>The domain's icon atlas (cell <see cref="Number"/>−1), Resource.rpk.</summary>
    public static string IconAtlas(PowerDomain d) => d switch
    {
        PowerDomain.Mind => "thmmndico1.rfi",
        PowerDomain.Force => "thmfrcico1.rfi",
        PowerDomain.Body => "thmbdyico1.rfi",
        PowerDomain.Energy => "thmnrgico1.rfi",
        PowerDomain.Light => "thmlgtico1.rfi",
        PowerDomain.Displace => "thmdspico1.rfi",
        _ => throw new ArgumentOutOfRangeException(nameof(d)),
    };

    /// <summary>The domains the game has a tree file for.</summary>
    public static IReadOnlyList<PowerDomain> FileDomains { get; } = [PowerDomain.Mind, PowerDomain.Force, PowerDomain.Energy, PowerDomain.Displace];

    public static string BindingName(PowerBinding b) => b switch
    {
        PowerBinding.Instant => "мгновенная",
        PowerBinding.Sustained => "удерживаемая",
        PowerBinding.Continuous => "длительная",
        _ => $"вид {(int)b}",
    };

    /// <summary>
    /// Insight techniques by the key's nibble (skill 4 of the character, slot = nibble). 1–5 and 7 match the game's
    /// «Requires …» texts and the code; 6 by the order of the exe's strings (hypothesis).
    /// </summary>
    public static IReadOnlyList<string> Techniques { get; } =
    [
        "нет",
        "Инверсия (Inversion)",
        "Расширение (Expansion)",
        "Схождение (Convergence)",
        "Единение (Union)",
        "Когерентность (Coherence)",
        "Итерация (Iteration)",
        "Откровение (Revelation) — дерево не предлагает",
    ];

    public static string TechniqueName(int t) => t >= 0 && t < Techniques.Count ? Techniques[t] : $"техника {t}";

    /// <summary>Variant nibble: 0 a power, 1 a variant of the power, 2 «Mass», 3 «Directed» (drawn half size).</summary>
    public static IReadOnlyList<string> Variants { get; } = ["обычная", "вариант (половинный значок)", "«Массовая»", "«Направленная»"];

    public static string VariantName(int v) => v >= 0 && v < Variants.Count ? Variants[v] : $"вариант {v}";
}
