using System.Text.Json.Serialization;
using Eck.Core.Powers;

namespace Eck.Core.Abilities;

public enum AbilityKind
{
    /// <summary>Used, works once.</summary>
    Instant,
    /// <summary>Used, works again and again until it is used a second time or the focus is gone.</summary>
    Lasting,
    /// <summary>Works by itself while it is known.</summary>
    Passive,
}

/// <summary>What begins an ability (0.9.63): a technique of the body needs no place on the bar of powers.</summary>
public enum AbilityStart
{
    /// <summary>Its place on the bar: C, then the digit.</summary>
    Bar,
    /// <summary>Alt with the left button of the mouse, in the place of the game's thrust.</summary>
    AltClick,
    /// <summary>The same with empty hands; with a weapon the thrust stays.</summary>
    AltClickUnarmed,
    /// <summary>He was knocked down: it goes in the place of the way the game makes him rise.</summary>
    Fallen,
    /// <summary>He has just been wounded, and less than a third of his health is left: it works by itself, whatever he does (0.9.65).</summary>
    Hurt,

    // --- close combat (0.9.77, the user's point 76)

    /// <summary>Two quick clicks of the left button: in the place of the blow the first one has begun.</summary>
    DoubleClick,
    /// <summary>A plain click: now and then in the place of the game's blow, among the others.</summary>
    Blow,
    /// <summary>Alt with the left button while he sits down (the key X).</summary>
    AltCrouchClick,
    /// <summary>By itself: somebody's leg is about to land on him.</summary>
    Kicked,
    /// <summary>By itself: somebody strikes at him and he does nothing.</summary>
    Guard,
    /// <summary>Two quick clicks while somebody strikes at him.</summary>
    Counter,
    /// <summary>He lies on his belly and the key A or D is pressed.</summary>
    Prone,
}

/// <summary>Where an ability is learned (0.9.77, the user's point 76: «in the tree of powers there is only magic»).</summary>
public enum AbilityHome
{
    /// <summary>As the kit takes it: a move of the body — among the techniques of close combat, magic — in the tree.</summary>
    Auto,
    /// <summary>The tree of powers (the key P).</summary>
    Powers,
    /// <summary>The window of skills (the key K), Close Combat.</summary>
    CloseCombat,
}

/// <summary>A block of an ability with its numbers and where the ways out of it lead (0 — nowhere: the ability ends).</summary>
public sealed class AbilityNode
{
    public int Id { get; set; }
    /// <summary><see cref="AbilityBlock.Key"/>.</summary>
    public string Kind { get; set; } = "";
    /// <summary>On the target, not on the one who uses it (<see cref="AbilityBlock.OnWhom"/>).</summary>
    public bool OnTarget { get; set; } = true;
    public int Next { get; set; }
    /// <summary>The second way: «нет», «ещё раз».</summary>
    public int Other { get; set; }
    public SortedDictionary<string, float> Values { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string>? Texts { get; set; }
    /// <summary>Its place on the sheet of the window.</summary>
    public float X { get; set; }
    public float Y { get; set; }

    [JsonIgnore]
    public int Who => OnTarget ? 1 : 0;

    [JsonIgnore]
    public float this[string key]
    {
        get => Values.TryGetValue(key, out float v) ? v : AbilityBlocks.Find(Kind)?.Param(key)?.Default ?? 0;
        set => Values[key] = value;
    }

    public int Int(string key) => (int)MathF.Round(this[key]);

    public string Text(string key) => Texts != null && Texts.TryGetValue(key, out var s) ? s : AbilityBlocks.Find(Kind)?.Param(key)?.DefaultText ?? "";

    public void SetText(string key, string text) => (Texts ??= new(StringComparer.Ordinal))[key] = text;

    public AbilityNode Clone() => new()
    {
        Id = Id, Kind = Kind, OnTarget = OnTarget, Next = Next, Other = Other, Values = new(Values, StringComparer.Ordinal),
        Texts = Texts == null ? null : new(Texts, StringComparer.Ordinal), X = X, Y = Y,
    };
}

/// <summary>
/// An ability of the project's own (ТЗ §8; <c>abilities/&lt;domain&gt;-&lt;number&gt;.json</c>, one file each): a power of a number the game does not
/// have, with a name, an icon and a place in the tree of powers, that does what its blocks say. In the game it is run by the kit's module
/// (<c>src/Eck.Runtime/eck_abilities.c</c>), learned, put on the bar and used as the game's own.
/// </summary>
public sealed class OwnAbility : BlockScript
{
    public const int CurrentFormat = 1;
    /// <summary>Numbers in a domain: the game's own powers end at 15, its icons have sixteen places; more rows of icons are heavy.</summary>
    public const int FirstNumber = 17, LastNumber = 40;

    public int Format { get; set; } = CurrentFormat;
    public PowerDomain Domain { get; set; } = PowerDomain.Force;
    public int Number { get; set; } = FirstNumber;
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public AbilityKind Kind { get; set; }
    /// <summary>What begins it; one that works by itself asks nobody.</summary>
    public AbilityStart By { get; set; }
    /// <summary>
    /// With <see cref="AbilityStart.Fallen"/>: only when he has come down on his back (0.9.68, the user's point 54); from his belly or his side he rises as the
    /// game has it. Abilities made before have it too.
    /// </summary>
    public bool OnBack { get; set; } = true;
    /// <summary>
    /// Whether it works with a weapon that is held by both hands — a great sword, a halberd (0.9.72, the user's point 63). Null — as the kit has it: a technique of Alt and the button does not (there is
    /// no turning round for a kick with such a one), everything else does. Abilities made before have it too.
    /// </summary>
    public bool? TwoHanded { get; set; }
    /// <summary>It works with a weapon for two hands.</summary>
    [JsonIgnore]
    public bool WithTwoHanded => TwoHanded ?? By is not (AbilityStart.AltClick or AbilityStart.AltCrouchClick);
    /// <summary>
    /// Only when both his hands are empty (0.9.77). Null — as the kit has it: a move of the fists is, everything else is not.
    /// </summary>
    public bool? BareHands { get; set; }
    [JsonIgnore]
    public bool OnlyBareHands => BareHands ?? By is AbilityStart.DoubleClick or AbilityStart.Blow or AbilityStart.Guard or AbilityStart.Counter;
    /// <summary>Where it is learned.</summary>
    public AbilityHome Home { get; set; }
    /// <summary>It is learned among the techniques of close combat (the window K), and the tree of powers does not have it.</summary>
    [JsonIgnore]
    public bool IsMove => Home == AbilityHome.CloseCombat || Home == AbilityHome.Auto && LooksLikeMove;

    /// <summary>
    /// Nothing of magic in it: no hands that weave it, no power of the game, no bolt, no leap through the air; what begins by a blow, a fall, a wound is of the body in any case.
    /// </summary>
    [JsonIgnore]
    public bool LooksLikeMove => Nodes.All(n => n.Kind is not ("bolt" or "power" or "dash" or "hands" or AbilityBlocks.Weather or AbilityBlocks.Hour or "script" or "item" or "level")) &&
        (Kind == AbilityKind.Instant ? By != AbilityStart.Bar || Hands == 0 && Technique == 0 : Kind == AbilityKind.Lasting && By != AbilityStart.Bar);
    /// <summary>What it takes, % of the focus.</summary>
    public float Cost { get; set; } = 10;
    /// <summary>What a lasting one keeps for itself while it works, % of the focus.</summary>
    public float Upkeep { get; set; } = 20;
    /// <summary>How long the hands make it ready, seconds; he can be disturbed all that time.</summary>
    public float Windup { get; set; } = 0.8f;
    /// <summary>How the hands move meanwhile (<see cref="AbilityBlocks.Hands"/>).</summary>
    public int Hands { get; set; } = 36;
    /// <summary>Not again sooner than after so many seconds.</summary>
    public float Cooldown { get; set; } = 1;
    /// <summary>A lasting or a passive one works once in so many seconds.</summary>
    public float Period { get; set; } = 1;
    /// <summary>
    /// A new character has it already, in this place of the bar (1…10; for one that has no place there — any number but 0); 0 — it has to be learned in the tree.
    /// </summary>
    public int Slot { get; set; } = 3;
    /// <summary>The Insight technique it takes to learn it (<see cref="PowerKey.Techniques"/>).</summary>
    public int Technique { get; set; }
    /// <summary>How a creature that has it uses it in a fight: the longest it rests from it, seconds; 0 — never (<see cref="AbilityUse"/>).</summary>
    public float Creatures { get; set; } = AbilityUse.Always;
    /// <summary>«power:201» — the icon of a power of the game, else a picture of the project (<c>abilities/icons/…</c>).</summary>
    public string Icon { get; set; } = "power:201";
    /// <summary>Its place in the tree of powers; null — the kit finds one.</summary>
    public float? TreeX { get; set; }
    public float? TreeY { get; set; }
    /// <summary>It is put on the bar of powers and used from there.</summary>
    [JsonIgnore]
    public bool OnBar => Kind != AbilityKind.Passive && By == AbilityStart.Bar;
    [JsonIgnore]
    public PowerKey Key => PowerKey.Make(Domain, Number, Kind == AbilityKind.Lasting ? PowerBinding.Continuous : PowerBinding.Instant, Technique);

    /// <summary>What the game knows it by: on the bar, in a creature's powers, in the module.</summary>
    [JsonIgnore]
    public uint Identity => Key.Identity;

    [JsonIgnore]
    public string FileName => $"{Domain.ToString().ToLowerInvariant()}-{Number}.json";

    public OwnAbility Clone()
    {
        var c = (OwnAbility)MemberwiseClone();
        CopyNodes(c);
        return c;
    }
}

/// <summary>
/// How often a creature that has an ability uses it in a fight (0.9.74, the user's point 66). The author chooses one of four; what is written are seconds — the longest it rests from it, as the projects have
/// had them: six were what the kit wrote by itself, and now mean «whenever it can». How much shorter the rest is, says the creature's combat skill: a master is at it again like the player, a breath after it is
/// ready; who cannot fight takes his time (eck_abilities.c, Rest).
/// </summary>
public static class AbilityUse
{
    public const float Always = 6, Sometimes = 15, Seldom = 40, Never = 0;

    public static IReadOnlyList<(float Seconds, string Title)> Choices { get; } = [(Always, "при каждой возможности"), (Sometimes, "иногда"), (Seldom, "редко"), (Never, "никогда")];

    /// <summary>Which of the choices a number of seconds is (the module takes up to eight for the first).</summary>
    public static int Of(float rest) => rest <= 0 ? 3 : rest <= 8 ? 0 : rest <= 25 ? 1 : 2;
}

/// <summary>Something wrong with an ability: it cannot go into the game (<see cref="Fatal"/>) or will not work as meant.</summary>
public sealed record AbilityProblem(bool Fatal, string Text, AbilityNode? Node = null);
