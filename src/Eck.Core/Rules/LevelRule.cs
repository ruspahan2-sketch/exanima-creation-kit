using System.Text.Json.Serialization;
using Eck.Core.Abilities;

namespace Eck.Core.Rules;

/// <summary>How often an event of a level happens.</summary>
public enum RuleOnce
{
    /// <summary>Once in a game: the game's save remembers it.</summary>
    Game,
    /// <summary>Once every time the player comes to the level (and after a save is loaded).</summary>
    Visit,
    /// <summary>Every time, not sooner than after <see cref="LevelRule.Rest"/>.</summary>
    Never,
}

/// <summary>
/// An event of a level of the author's own (ТЗ §11, 0.9.53): when something happens in the game — somebody died, a thing was taken, a door opened — what
/// its blocks say is done. The kit's module in the game watches for it (src/Eck.Runtime/eck_abilities.c, «Rules»). In the blocks «на игрока» is the
/// player, «на цель» — the one the event is about.
/// </summary>
public sealed class LevelRule : BlockScript
{
    public const int CurrentFormat = 1;

    /// <summary>Its own number, never another's: the save of the game and the block «Другое событие» know it by that.</summary>
    public uint Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary><see cref="RuleEvent.Key"/>.</summary>
    public string Event { get; set; } = "start";
    public SortedDictionary<string, float> Values { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string>? Texts { get; set; }
    public RuleOnce Once { get; set; }
    /// <summary>When every time: not sooner than after so many seconds.</summary>
    public float Rest { get; set; } = 5;
    /// <summary>Switched off: it stays in the project and does not go into the game.</summary>
    public bool Off { get; set; }

    [JsonIgnore]
    public RuleEvent Kind => RuleEvents.Find(Event) ?? RuleEvents.All[0];

    [JsonIgnore]
    public override string Beginning => RuleEvents.Say(this);

    /// <summary>What a creature is, not what happens (<see cref="RuleEvents.Being"/>).</summary>
    [JsonIgnore]
    public bool IsBeing => Event == RuleEvents.Being;

    [JsonIgnore]
    public override string Self => "игрок";

    [JsonIgnore]
    public float this[string key]
    {
        get => Values.TryGetValue(key, out float v) ? v : Kind.Params.FirstOrDefault(p => p.Key == key)?.Default ?? 0;
        set => Values[key] = value;
    }

    public int Int(string key) => (int)MathF.Round(this[key]);

    public string Text(string key) => Texts != null && Texts.TryGetValue(key, out var s) ? s : Kind.Params.FirstOrDefault(p => p.Key == key)?.DefaultText ?? "";

    public void SetText(string key, string text) => (Texts ??= new(StringComparer.Ordinal))[key] = text;

    /// <summary>A new number for an event of its own (a new one, a copy).</summary>
    public static uint NewId() => (uint)Random.Shared.Next(1, int.MaxValue);

    public LevelRule Clone()
    {
        var c = (LevelRule)MemberwiseClone();
        c.Values = new(Values, StringComparer.Ordinal);
        c.Texts = Texts == null ? null : new(Texts, StringComparer.Ordinal);
        CopyNodes(c);
        return c;
    }
}

/// <summary>The events of one level: <c>rules/&lt;level&gt;.json</c>.</summary>
public sealed class LevelRuleSet
{
    public int Format { get; set; } = LevelRule.CurrentFormat;
    /// <summary>«Resource.rpk/exanima02.rfc», «ECK.rpk/startroom.rfc».</summary>
    public string Level { get; set; } = "";
    public List<LevelRule> Rules { get; set; } = [];
}
