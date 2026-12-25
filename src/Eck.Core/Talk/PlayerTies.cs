using Eck.Core.Ai;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;

namespace Eck.Core.Talk;

/// <summary>What a creature is to the player.</summary>
public enum PlayerTie { None, Enemy, Neutral, Ally, Companion }

/// <summary>
/// «Враг, нейтральный, союзник, компаньон» (0.9.55): a creature gets a role of the kit's own (charroles.rdb, like a talk) that says what it thinks of
/// the player's role and of those with such roles; being the first in its list it decides (FUN_1001bb8f0). So whoever is chosen is on one of two sides or
/// on none: foes hold together, friends too. What they think of the rest their own roles say. An ally and a companion of a side that hates people
/// get the side of people, or they would be on both; the companion's role also has the script the game runs when it sees the player — the
/// game's own companion's (XA_Derrin): the roles of travellers, who leads whom, «follow».
/// </summary>
public static class PlayerTies
{
    public const uint FirstId = 58000;

    public sealed record Kind(PlayerTie Tie, uint Id, string Title, string Help);

    public static IReadOnlyList<Kind> All { get; } =
    [
        new(PlayerTie.Enemy, FirstId, "Враг", "Нападает на игрока и его друзей, как только заметит. Другие «враги» ему свои."),
        new(PlayerTie.Neutral, FirstId + 1, "Нейтральный", "Сам не нападает и не помогает; если ударить — ответит."),
        new(PlayerTie.Ally, FirstId + 2, "Союзник", "Дерётся с врагами игрока, но живёт своей жизнью: за игроком не ходит."),
        new(PlayerTie.Companion, FirstId + 3, "Компаньон", "Идёт следом и дерётся рядом. С ним говорят клавишей T: «Жди здесь», «Иди за мной», «Покажи снаряжение»."),
    ];

    public static Kind? Find(PlayerTie tie) => All.FirstOrDefault(k => k.Tie == tie);

    public static Kind? Find(uint role) => All.FirstOrDefault(k => k.Id == role);

    /// <summary>The companion's: once — one who has been told to go his own way is not called back by a look.</summary>
    private static string Meets => "? ! Actor[0].HasRole($1F) : {\r\n" + TalkScripts.Actions.First(a => a.Key == "join").Script + "\r\n}";

    /// <summary>What one thinks of another, −100…100: the player and his friends, their foes, those on no side.</summary>
    public static sbyte Thinks(PlayerTie of, PlayerTie toward)
    {
        static int Side(PlayerTie t) => t switch { PlayerTie.Enemy => -1, PlayerTie.Neutral => 0, _ => 1 };
        int side = Side(of) * Side(toward);
        return (sbyte)(side < 0 ? -100 : side == 0 ? 0 : of == PlayerTie.Enemy ? 60 : 100);
    }

    public static RoleRecord ToRole(Kind kind)
    {
        RoleRelationEntry Entry(uint role, PlayerTie toward) => new()
        {
            // (it takes the most to make those fight who do not dislike each other)
            Target = role, Flags = RoleRelationEntry.RelationBit, Value = Thinks(kind.Tie, toward), Restraint = (byte)(Thinks(kind.Tie, toward) < 0 ? 0 : 100),
        };
        var player = Entry(CharacterRoles.PlayerRole, PlayerTie.None);
        if (kind.Tie == PlayerTie.Companion)
            player.Meet = Meets;
        return new RoleRecord { Name = $"ECK {kind.Tie}", Weight = 100, Entries = [player, .. All.Select(k => Entry(k.Id, k.Tie))] };
    }

    /// <summary>The tie given in the editor, None — the creature is as its own roles make it.</summary>
    public static PlayerTie Of(IReadOnlyList<RoleEntry>? list) => list?.FirstOrDefault(e => e.Direct && Find(e.Id) != null) is { } mine ? Find(mine.Id)!.Tie : PlayerTie.None;

    /// <summary>What it is by its own roles: hostile ones attack, the rest mind their own business (a friendly one is an ally).</summary>
    public static PlayerTie Natural(CharacterRoles roles, IReadOnlyList<RoleEntry> list)
    {
        float d = roles.Attitude(list, roles.PlayerRoles).Disposition;
        return d < 0 ? PlayerTie.Enemy : d >= 50 ? PlayerTie.Ally : PlayerTie.Neutral;
    }

    /// <summary>
    /// The side such creatures have in the game's own levels, by race and rot: 82 of 103 of the human race are corpses, 129 of 151 skeletons are of
    /// the skeletons' side, all demons, ghouls and manipulators of the demons', golems of the golems' (the rest have none).
    /// </summary>
    public static uint SideOf(byte[] record) => CharacterLook.Read(record) switch
    {
        null => 0,
        { RaceId: 1 } look => look.Build.Decay > 0.6f ? 8u : CharacterRoles.HumanRole,
        { RaceId: 2 } => 9,
        { RaceId: 3 } => 10,
        { RaceId: >= 17 } => 12,
        _ => 11,
    };

    /// <summary>The list with a tie in place of another one; None — without any. <paramref name="side"/> — whose he was before he became a friend.</summary>
    public static List<RoleEntry> With(CharacterRoles roles, IReadOnlyList<RoleEntry> list, PlayerTie tie, uint side = 0)
    {
        bool friend = tie is PlayerTie.Ally or PlayerTie.Companion, was = Of(list) is PlayerTie.Ally or PlayerTie.Companion;
        var result = list.ToList();
        foreach (var k in All.Where(k => list.Any(e => e.Id == k.Id)))
            result = roles.Remove(result, k.Id);
        if (friend && roles.Attitude(result, roles.PlayerRoles).Disposition < 0)
            result = roles.WithFaction(result, CharacterRoles.HumanRole);
        else if (!friend && was && side != 0 && side != CharacterRoles.HumanRole && CharacterRoles.FactionOf(result) == CharacterRoles.HumanRole)
            result = roles.WithFaction(result, side);
        return Find(tie) is { } kind ? roles.Add(result, kind.Id) : result;
    }

    /// <summary>
    /// The record with the tie. Dislike alone does not make everybody attack (a villager's aggression is −100): an enemy, and whoever is to
    /// fight for the player, gets as much of it as it takes — and no less than it has.
    /// </summary>
    public static byte[] Give(CharacterRoles roles, byte[] record, PlayerTie tie)
    {
        if (CharacterRecord.Roles(record) is not { } list)
            throw new InvalidOperationException("роли записи старой версии игры не читаются");
        var next = CharacterRecord.WithRoles(record, With(roles, list, tie, SideOf(record)));
        if (tie is PlayerTie.None or PlayerTie.Neutral || CreatureAi.Traits(next) is not { } t)
            return next;
        int courage = Math.Max(t.Courage, 0), aggression = Math.Max(t.Aggression, 50);
        return courage == t.Courage && aggression == t.Aggression ? next : CreatureAi.WithTraits(next, courage: courage, aggression: aggression);
    }

    /// <summary>Whether a creature of the level has one of these roles: then the game needs them in its file.</summary>
    public static bool UsedIn(byte[] level)
    {
        try
        {
            var file = RfcReader.Parse(level);
            if (LevelCreatures.BaseChunk(file) is not { } head || CreatureBase.Parse(head) is not { } people)
                return false;
            return LevelCreatures.Records(file).Where(c => c.FromLevelBase).Select(c => c.Template).Distinct()
                .Any(t => people.Record(t) is { } r && CharacterRecord.Roles(r)?.Any(e => Find(e.Id) != null) == true);
        }
        catch (Exception ex) when (ex is EckFormatException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }
}
