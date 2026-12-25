using System.Globalization;

namespace Eck.Core.Abilities;

/// <summary>
/// Something that stands in a level, as a block or an event keeps it: the number the game knows it by (a creature — its template in the level's base,
/// an object — its template; the kit gives a template of its own to what is chosen) and its name for people: «80000011 Zombie01».
/// </summary>
public readonly record struct LevelRef(uint Id, string Name)
{
    public static LevelRef Of(string? text)
    {
        var s = (text ?? "").Trim();
        int gap = s.IndexOf(' ');
        return uint.TryParse(gap < 0 ? s : s[..gap], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id) ? new(id, gap < 0 ? id.ToString("X") : s[(gap + 1)..]) : default;
    }

    public override string ToString() => Id == 0 ? "" : $"{Id:X} {Name}";
}

/// <summary>A place of a level: the floor under what stands there, cm, and its name: «1200;0;-350 Дверь».</summary>
public sealed record LevelPlace(float X, float Y, float Z, string Name)
{
    public static LevelPlace? Of(string? text)
    {
        var s = (text ?? "").Trim();
        int gap = s.IndexOf(' ');
        var numbers = (gap < 0 ? s : s[..gap]).Split(';');
        if (numbers.Length != 3)
            return null;
        var at = new float[3];
        for (int i = 0; i < 3; i++)
            if (!float.TryParse(numbers[i], NumberStyles.Float, CultureInfo.InvariantCulture, out at[i]) || !float.IsFinite(at[i]) || Math.Abs(at[i]) > 1e6f)
                return null;
        return new LevelPlace(at[0], at[1], at[2], gap < 0 ? "место" : s[(gap + 1)..]);
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X:0.#};{Y:0.#};{Z:0.#} {Name}");
}

/// <summary>
/// Who appears in a level: one of the game's actors by the name in <c>actors.rpk</c> («opponent01»), or another one like a creature of the level
/// («@80000011 Zombie01»): the copy gets its record as an actor of its own.
/// </summary>
public static class LevelActor
{
    /// <summary>The game's list: the name in actors.rpk and what it is.</summary>
    public static IReadOnlyList<(string Name, string Title)> Known { get; } =
    [
        .. Enumerable.Range(1, 16).Select(i => ($"opponent{i:00}", $"Боец арены {i}")), ("demon a01", "Демон"), ("villager", "Житель"), ("proctor", "Распорядитель арены"), ("arenashpkp", "Торговец арены"), ("xac_derrin", "Деррин"),
    ];

    /// <summary>The creature of the level it is like; null — an actor of the game's.</summary>
    public static LevelRef? Like(string text) => text.StartsWith('@') && LevelRef.Of(text[1..]) is { Id: > 0 } r ? r : null;

    public static string Title(string text) => Like(text) is { } r ? $"такой же, как {r.Name}" : Known.FirstOrDefault(k => k.Name == text).Title ?? text;

    /// <summary>The name in actors.rpk (up to 16 letters).</summary>
    public static string Entry(string text, uint locale) => Like(text) is { } r ? $"ek{locale:x2}{r.Id:x8}" : text;
}
