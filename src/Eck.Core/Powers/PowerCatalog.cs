using System.Buffers.Binary;
using System.Security.Cryptography;
using Eck.Core.Playtest;

namespace Eck.Core.Powers;

/// <summary>
/// A power the exe can cast: a row of its domain's cast table (research pwr, REPORT §3, VERIFIED-code; rows dumped by
/// <c>research/scripts/pwr_tables.py</c>). <see cref="Cost"/> is the share of the character's focus the power takes
/// (some powers ask a multiple of it to be available: Blast and Bolt ×1.2, Barrier ×2 — in the cast code).
/// </summary>
/// <param name="Identity">Key &amp; 0x0E0FFFFF — what a tree node must have to cast this power.</param>
/// <param name="English">The game's own name (its tree text, or the exe class for the hidden ones).</param>
/// <param name="Russian">The russifier's name where it has one, else ours.</param>
/// <param name="RowOffset">File offset of the table row in Exanima.exe V 0.9.5.2g; the cost is at +8.</param>
/// <param name="Npc">NPCs pick it in combat (the domain's AI table has it; mind powers never).</param>
/// <param name="InTree">The game's own tree offers it.</param>
/// <param name="NameIsGuess">The name comes from the exe's class name only (the game shows no name for it).</param>
public sealed record PowerInfo(uint Identity, string English, string Russian, float Cost, long RowOffset, bool Npc, bool InTree,
    bool NameIsGuess = false)
{
    public PowerKey Key => new(Identity);
    public PowerDomain Domain => Key.Domain;
    public long CostOffset => RowOffset + 8;
    public string Title => NameIsGuess ? $"{Russian} ({English}?)" : $"{Russian} ({English})";
}

/// <summary>The powers of the exe's four cast tables, build V 0.9.5.2g only (<see cref="QuickStart.ExeSha256"/>).</summary>
public static class PowerCatalog
{
    public static string ExeSha256 => QuickStart.ExeSha256;

    private const long Mind = 0x2e6fd0, Force = 0x2ea820, Energy = 0x2ef630, Displace = 0x2eb610;

    public static IReadOnlyList<PowerInfo> All { get; } =
    [
        new(0x00101, "Sense Minds", "Осязание разумов", 0.13f, Mind + 0 * 32, false, true),
        new(0x20101, "Mind Sense", "Осознание", 0.27f, Mind + 1 * 32, false, true),
        new(0x00102, "Mask Mind", "Маскировка", 0.12f, Mind + 2 * 32, false, true),
        new(0x20102, "Mind Mask", "Маскировка (длительная)", 0.24f, Mind + 3 * 32, false, true),
        new(0x10106, "Spirit Form", "Духовная форма", 0.025f, Mind + 4 * 32, false, true),
        new(0x00103, "Calm", "Покой", 0.14f, Mind + 5 * 32, false, true),
        new(0x00104, "Enrage", "Ярость", 0.16f, Mind + 6 * 32, false, true),
        new(0x00105, "Confusion", "Замешательство", 0.17f, Mind + 7 * 32, false, true),
        new(0x00109, "Trust", "Вера", 0.19f, Mind + 8 * 32, false, true),
        new(0x2010a, "Loyalty", "Преданность", 0.29f, Mind + 9 * 32, false, true),
        new(0x0010b, "Suspicion", "Подозрение", 0.19f, Mind + 10 * 32, false, true),
        new(0x2010c, "Possession", "Одержимость", 0.35f, Mind + 11 * 32, false, true),
        new(0x2010d, "Command Dead", "Управление трупами", 0.25f, Mind + 12 * 32, false, true),
        new(0x00107, "Fear", "Страх", 0.18f, Mind + 13 * 32, false, true),
        new(0x00108, "Embolden", "Ободрение", 0.18f, Mind + 14 * 32, false, true),
        new(0x0010f, "Raise Dead", "Воскрешение", 0.30f, Mind + 15 * 32, false, true),

        new(0x00201, "Blast", "Взрыв", 0.10f, Force + 0 * 32, true, true),
        new(0x00202, "Bolt", "Болт", 0.10f, Force + 1 * 32, false, true),
        new(0x10203, "Torrent", "Поток", 0.10f, Force + 2 * 32, false, true),
        new(0x00204, "Wave", "Волна", 0.20f, Force + 3 * 32, false, true),
        new(0x10205, "Barrier", "Барьер", 0.07f, Force + 4 * 32, true, true),
        new(0x20206, "Barricade", "Баррикада", 0.25f, Force + 5 * 32, false, true),
        new(0x20207, "Bubble", "Пузырь", 0.25f, Force + 6 * 32, false, true),
        new(0x20208, "Shell", "Оболочка", 0.35f, Force + 7 * 32, true, true),
        new(0x10209, "Kinesis", "Кинезис", 0.02f, Force + 8 * 32, false, true),
        new(0x0020a, "Throw", "Бросок", 0.10f, Force + 9 * 32, false, true),
        new(0x2020b, "Strikes", "Удары", 0.30f, Force + 10 * 32, true, true),

        new(0x00401, "Shock", "Шок", 0.10f, Energy + 0 * 32, true, true),
        new(0x2040b, "Shock Weapons", "Шоковое оружие", 0.30f, Energy + 1 * 32, true, false, NameIsGuess: true),

        new(0x10601, "Vanish", "Исчезновение", 0.10f, Displace + 0 * 32, false, true),
        new(0x00602, "Long Door", "Дальняя дверь", 0.20f, Displace + 1 * 32, true, false, NameIsGuess: true),
        new(0x20603, "Constant Displacement", "Постоянное смещение", 0.35f, Displace + 2 * 32, true, false, NameIsGuess: true),
        new(0x00604, "Summon Demon", "Призыв демона", 0.35f, Displace + 3 * 32, true, false, NameIsGuess: true),
    ];

    /// <summary>The castable power with this identity (key &amp; 0x0E0FFFFF), null when the exe has none.</summary>
    public static PowerInfo? Find(uint identity) => All.FirstOrDefault(p => p.Identity == (identity & PowerKey.IdentityMask));

    public static PowerInfo? Find(PowerKey key) => Find(key.Identity);

    public static IEnumerable<PowerInfo> Of(PowerDomain domain) => All.Where(p => p.Domain == domain);

    /// <summary>
    /// The costs as the given exe holds them, by identity; null when it is not build V 0.9.5.2g (another version keeps
    /// its tables elsewhere — nothing is read then). Each row's identity is checked.
    /// </summary>
    public static Dictionary<uint, float>? ReadCosts(byte[] exe)
    {
        if (!IsKnownBuild(exe))
            return null;
        var costs = new Dictionary<uint, float>();
        foreach (var p in All)
        {
            if (p.RowOffset + 12 > exe.Length || BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan((int)p.RowOffset)) != p.Identity)
                return null;
            costs[p.Identity] = BinaryPrimitives.ReadSingleLittleEndian(exe.AsSpan((int)p.CostOffset));
        }
        return costs;
    }

    /// <summary>
    /// True for the exe of build V 0.9.5.2g, also when the kit already changed it in a test copy: the quick start's
    /// patches and the power costs are put back in memory before hashing (any other change — not the build). A translated
    /// game is the build too: its code is the same (<see cref="Game.GameCode"/>), and every change checks its own bytes.
    /// </summary>
    public static bool IsKnownBuild(byte[] exe)
    {
        if (Hash(exe) == ExeSha256 || Game.GameCode.Is(exe))
            return true;
        var copy = (byte[])exe.Clone();
        if (!QuickStart.TakeBack(copy))
            return false;
        foreach (var p in All)
        {
            if (p.RowOffset + 12 > copy.Length || BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan((int)p.RowOffset)) != p.Identity)
                return false;
            BinaryPrimitives.WriteSingleLittleEndian(copy.AsSpan((int)p.CostOffset), p.Cost);
        }
        return Hash(copy) == ExeSha256 || Game.GameCode.Is(copy);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>
    /// The exe change that sets a power's cost: 12 bytes (identity, a zero word, the cost) so the check of the original
    /// bytes also proves the row is the power's.
    /// </summary>
    public static ExePatch CostPatch(PowerInfo power, float cost)
    {
        var original = new byte[12];
        var patched = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(original, power.Identity);
        BinaryPrimitives.WriteSingleLittleEndian(original.AsSpan(8), power.Cost);
        original.CopyTo(patched, 0);
        BinaryPrimitives.WriteSingleLittleEndian(patched.AsSpan(8), cost);
        return new ExePatch($"P{power.Identity:X5}", power.RowOffset, $"{power.English}: focus cost {power.Cost:0.###} -> {cost:0.###}", original, patched);
    }

    public const float MinCost = 0f, MaxCost = 1f;
}
