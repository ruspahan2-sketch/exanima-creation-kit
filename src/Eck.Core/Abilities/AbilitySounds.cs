using Eck.Core.Assets;

namespace Eck.Core.Abilities;

/// <summary>A set of the game's sounds: «thmfrc_blt» is thmfrc_blt01, 02… — the game takes one of them at random.</summary>
public sealed record AbilitySound(string Set, string Title);

/// <summary>The sounds a block «Звук» offers: those that suit an ability first, in the user's words, then every other set of the game by its name.</summary>
public static class AbilitySounds
{
    /// <summary>As long as a name of a set may be for the game to look it up (FUN_1000ccb60: up to 14 letters and two digits).</summary>
    public const int NameMax = 14;

    public static IReadOnlyList<AbilitySound> Known { get; } =
    [
        new("thmfrc_blt", "Сила: болт"), new("thmfrc_bb", "Сила: взрыв"), new("thmfrc_wav", "Сила: волна"), new("thmfrc_throw", "Сила: бросок"), new("thmfrc_swing", "Сила: удар с размаху"),
        new("thmfrc_shi", "Сила: щит принял удар"), new("thmfrc_brf", "Сила: барьер"), new("thmfrc_bi", "Сила: пузырь принял удар"), new("thmfrc_ss", "Сила: оболочка"), new("thmfrc_knsst", "Сила: схватил издали"),
        new("thmnrg_shock", "Энергия: разряд"), new("thmnrg_chrga", "Энергия: заряд"), new("elechit", "Энергия: удар током"), new("electricity", "Энергия: треск тока"),
        new("thmdsp_apr", "Перемещение: появился"), new("thmdsp_vns", "Перемещение: исчез"), new("thmdsp_phs", "Перемещение: сместился"), new("thmdsp_smn", "Перемещение: призыв"), new("teleportc", "Перемещение: телепорт вблизи"),
        new("teleportf", "Перемещение: телепорт вдали"), new("portal", "Портал"), new("portaluse", "Прошёл в портал"),
        new("thmmnd_a", "Разум: первый"), new("thmmnd_b", "Разум: второй"), new("thmmnd_c", "Разум: третий"), new("thmmnd_e", "Разум: четвёртый"), new("thmmnd_f", "Разум: пятый"), new("thmmnd_r", "Разум: шестой"),
        new("thmmnd_s", "Разум: седьмой"), new("thmmnd_t", "Разум: восьмой"), new("thmmnd_ctrl_", "Разум: власть"),
        new("thaumsel", "Сила выбрана"), new("thaumfail", "Не вышло"), new("thaumchnl", "Течёт сила"), new("skillshow_", "Новый навык"), new("stmheal", "Здоровье вернулось"),
        new("golem_act", "Голем проснулся"), new("golem_stp", "Шаг голема"), new("skelhit", "Удар по скелету"), new("vsm_wail", "Вой призрака"), new("vhm05_scream", "Крик"), new("vhm_exert", "Усилие"),
        new("wh_sworda", "Взмах меча"), new("wh_axea", "Взмах топора"), new("wh_clawsl", "Взмах когтей"), new("hitplt", "Удар по латам"), new("hitchn", "Удар по кольчуге"), new("hithbr", "Удар по телу"),
        new("wnd_crush", "Хруст костей"), new("wndfls", "Рана"), new("flscol", "Тело об пол"), new("fires", "Огонь вспыхнул"), new("firel", "Огонь горит"), new("firesizzlea", "Шипение огня"),
        new("thunder", "Гром"), new("drum", "Барабан"), new("glscol", "Стекло"), new("mtlcol", "Железо"), new("stncol", "Камень"), new("wodcol", "Дерево"),
        new("doora_slm", "Хлопнула дверь"), new("levera_mov", "Рычаг"), new("stnswtch", "Каменная плита"), new("pitdeath", "Падение в пропасть"),
    ];

    /// <summary>Every set the game can find by its name (its first sound ends with 01), the known ones first.</summary>
    public static List<AbilitySound> Of(GameData game)
    {
        var sets = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in game.Package("Sound.rpk").Entries)
            if (e.Name.EndsWith("01", StringComparison.Ordinal) && e.Name.Length is > 2 and <= NameMax + 2)
                sets.Add(e.Name[..^2]);
        var list = Known.Where(k => sets.Contains(k.Set)).ToList();
        list.AddRange(sets.Where(s => list.All(k => !k.Set.Equals(s, StringComparison.OrdinalIgnoreCase))).Select(s => new AbilitySound(s, s)));
        return list;
    }

    public static string Title(string set) => Known.FirstOrDefault(k => k.Set.Equals(set, StringComparison.OrdinalIgnoreCase))?.Title ?? set;

    /// <summary>The first sound of a set, to listen to; null — the game has no such set.</summary>
    public static byte[]? First(GameData game, string set)
    {
        var path = new AssetPath("Sound.rpk", set + "01");
        return game.FindEntry(path) == null ? null : game.Read(path);
    }
}
