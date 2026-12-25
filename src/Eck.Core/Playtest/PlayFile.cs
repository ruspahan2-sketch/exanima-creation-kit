using System.Globalization;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;

namespace Eck.Core.Playtest;

/// <summary>What the module of the test copy offers whoever tries a level out (<c>src/Eck.Runtime/eck_play.c</c>, 0.9.55).</summary>
/// <param name="Bodies">The key B: into the body of the creature under the cursor and back.</param>
/// <param name="Bars">Bars of health over everybody (the key H), and the player's own as long as he has health.</param>
/// <param name="As">The number of the creature whose body the player gets when the level begins (<c>RuleEdits.NumberOf</c>), 0 — his own.</param>
/// <param name="Talk">A double click on somebody begins a talk with him; the game does it only by the key T.</param>
/// <param name="Time">The keys N and M: slower and slower, to a stop, and back to the usual pace (0.9.58).</param>
/// <param name="Save">The keys F5 and F9: the game is saved, and back to what was saved (0.9.68).</param>
/// <param name="BarsKey">Without <paramref name="Bars"/>: they are hidden till the key H shows them (0.9.68, point 55).</param>
/// <param name="View">The key G: from behind the shoulder, out of the eyes, the game's own view (0.9.72, point 64); in the first two a click of the middle button of the mouse lets the pointer loose and
/// catches it again (0.9.76, point 74).</param>
/// <param name="First">With <paramref name="View"/>: which of them the level begins with.</param>
public sealed record PlayOptions(bool Bodies = true, bool Bars = true, uint As = 0, bool Talk = true, bool Time = false, bool Save = false, bool BarsKey = false, bool View = false, PlayView First = PlayView.Game)
{
    /// <summary>The game has moves of close combat (<see cref="Abilities.KitMoves"/>, 0.9.77): the words of the first seconds name the key they are chosen and learned by.</summary>
    public bool Moves { get; init; }
    /// <summary>A player's copy: the key G and the item of the game's menu are there while the mod of the views is switched on (<see cref="Mods.KitMods.Views"/>, 0.9.78); the view he had last is the one the game begins with.</summary>
    public bool ViewByMod { get; init; }
    public bool Any => Bodies || Bars || As != 0 || Talk || Time || Save || BarsKey || View || ViewByMod;
}

/// <summary>Whence the player sees his character; the numbers are the module's (<c>eck_camera.h</c>).</summary>
public enum PlayView { Game, Behind, Eyes }

/// <summary>The file beside the exe of the copy that the module reads (<c>eck_play.txt</c>, Windows-1251: the letters of the game's font).</summary>
public static class PlayFile
{
    public const string FileName = "eck_play.txt";

    /// <summary>B, H, N, M and G: the game has no use for them (V, which one would think of first, turns its own camera).</summary>
    public const int BodyKey = 'B', BarsKey = 'H', SlowerKey = 'N', UsualKey = 'M', ViewKey = 'G';
    /// <summary>F5 and F9, as in many games of this kind (the numbers Windows gives the keys).</summary>
    public const int SaveKey = 0x74, LoadKey = 0x78;

    /// <summary>Russian words need the letters of the kit in the copy (<see cref="Fonts.RussianLetters"/>); <paramref name="russian"/> false — the races by the game's own names.</summary>
    public static byte[] Write(GameData game, PlayOptions o, bool russian = true)
    {
        var t = new StringBuilder("eck-play 1\n");
        t.Append(CultureInfo.InvariantCulture, $"body {(o.Bodies || o.As != 0 ? BodyKey : 0)}\n");
        bool bars = o.Bars || o.BarsKey;
        t.Append(CultureInfo.InvariantCulture, $"bars {(o.Bars ? 1 : 0)} {(bars ? BarsKey : 0)}\n");
        t.Append(CultureInfo.InvariantCulture, $"hud {(bars ? 1 : 0)}\n");
        t.Append(CultureInfo.InvariantCulture, $"talk {(o.Talk ? 1 : 0)}\n");
        if (o.As != 0)
            t.Append(CultureInfo.InvariantCulture, $"as {o.As:x} locale 2\n");
        if (o.Time)
            t.Append(CultureInfo.InvariantCulture, $"time {SlowerKey} {UsualKey}\n")
                .Append("say pace1 Время вдвое медленнее    N: ещё медленнее    M: как обычно\nsay pace2 Время вчетверо медленнее    N: ещё медленнее    M: как обычно\n")
                .Append("say pace3 Время в десять раз медленнее    N: остановить    M: как обычно\nsay pace4 Время стоит    M: как обычно\n")
                .Append("en say pace1 Time runs two times slower    N: slower still    M: as usual\nen say pace2 Time runs four times slower    N: slower still    M: as usual\n")
                .Append("en say pace3 Time runs ten times slower    N: stop    M: as usual\nen say pace4 Time stands still    M: as usual\n");
        if (o.Save)
            t.Append(CultureInfo.InvariantCulture, $"save {SaveKey} {LoadKey}\n")
                .Append("say saved Игра сохранена    F9: вернуться сюда\nsay notnow Сейчас игру не сохранить\nsay nosave Возвращаться некуда: F5 сохраняет игру\nsay tosave К СОХРАНЕНИЮ\n")
                .Append("en say saved The game is saved    F9: back to here\nen say notnow The game cannot be saved now\nen say nosave Nothing to go back to: F5 saves the game\nen say tosave BACK TO THE SAVE\n");
        // (a copy of a player may have no Russian letters: then the English words are the only ones)
        void Say(string what, string inRussian, string inEnglish) => t.Append(russian ? $"say {what} {inRussian}\nen " : "").Append($"say {what} {inEnglish}\n");
        if (o.View || o.ViewByMod)
        {
            t.Append(CultureInfo.InvariantCulture, $"{(o.View ? "view" : "views")} {ViewKey} {(int)o.First}\n");
            Say("view0", "Вид игры    G: из-за плеча", "The game's view    G: over the shoulder");
            Say("view1", "Вид из-за плеча    G: из глаз    Колесо: ближе, дальше    Средняя кнопка мыши: курсор", "Over the shoulder    G: out of the eyes    Wheel: nearer, farther    Middle mouse button: pointer");
            Say("view2", "Вид из глаз    G: вид игры    Средняя кнопка мыши: курсор", "Out of the eyes    G: the game's view    Middle mouse button: pointer");
            // the same in the menu of the game, whose letters are capitals
            Say("item0", "ВИД ИГРЫ", "GAME VIEW");
            Say("item1", "ВИД ИЗ-ЗА ПЛЕЧА", "OVER THE SHOULDER");
            Say("item2", "ВИД ИЗ ГЛАЗ", "OUT OF THE EYES");
        }
        if (o.Bodies || o.As != 0)
            t.Append("say enter B: вселиться\nsay leave B: вернуться в себя\nsay you Вы\nsay nobody Наведите курсор на существо и нажмите B\n")
                .Append("say silent Говорить не о чем\n")
                .Append("en say enter B: take the body\nen say leave B: back to yourself\nen say you You\nen say nobody Point at a creature and press B\nen say silent There is nothing to talk about\n");
        if (o.Bodies || o.As != 0 || o.Save || o.BarsKey || o.View)
        {
            // what there is to press, for the first seconds of the game
            var (ru, en) = (new List<string>(), new List<string>());
            void Key(bool there, string inRussian, string inEnglish)
            {
                if (!there)
                    return;
                ru.Add(inRussian);
                en.Add(inEnglish);
            }
            Key(o.Bodies || o.As != 0, "B: вселиться", "B: take a body");
            Key(bars, "H: полоски здоровья", "H: health bars");
            Key(o.View, "G: вид", "G: view");
            Key(o.Moves, "K: навыки, приёмы", "K: skills, moves");
            // (in the game's own view that button turns its camera)
            Key(o.View && o.First != PlayView.Game, "Средняя кнопка мыши: курсор", "Middle mouse button: pointer");
            Key(o.Time, "N: замедлить время", "N: slow time");
            Key(o.Save, "F5: сохранить", "F5: save");
            Key(o.Save, "F9: вернуться", "F9: go back");
            Key(o.Talk, "Двойной щелчок: говорить", "Double click: talk");
            t.Append("say hint ").AppendJoin("    ", ru).Append("\nen say hint ").AppendJoin("    ", en).Append('\n');
        }
        else
        {
            // the player of a mod has to learn them: he is told where, for as long as he studies none
            if (o.Moves)
                Say("moves", "Приёмы ближнего боя изучают в навыках: клавиша K", "Moves of close combat are learned among the skills: the key K");
            // and that there are other views, when the game begins with its own
            if (o.ViewByMod)
                Say("views", "G: вид из-за плеча, из глаз", "G: over the shoulder, out of the eyes");
        }
        foreach (var race in RaceTable.Load(game).Values.OrderBy(r => r.Id))
        {
            t.Append(CultureInfo.InvariantCulture, $"race {race.Id} {(russian ? RaceStats.TitleOf(race.Id, race.Name).Split(" (")[0] : race.Name)}\n");
            // (for a player who chooses English in the settings of the game, 0.9.59)
            if (russian)
                t.Append(CultureInfo.InvariantCulture, $"en race {race.Id} {race.Name}\n");
        }
        return GameText.Encode(t.ToString()) ?? throw new InvalidOperationException("eck_play.txt: знаков нет в шрифте игры");
    }

    /// <summary>The files of the kit's own for a copy, with this one among them.</summary>
    public static IReadOnlyDictionary<string, byte[]>? With(IReadOnlyDictionary<string, byte[]>? files, GameData game, PlayOptions? options)
    {
        if (options is not { Any: true })
            return files;
        var all = new Dictionary<string, byte[]>(files ?? new Dictionary<string, byte[]>()) { [FileName] = Write(game, options with { Moves = files?.ContainsKey(Abilities.AbilityEdits.MovesFile) == true }) };
        return all;
    }
}
