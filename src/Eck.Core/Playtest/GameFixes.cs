namespace Eck.Core.Playtest;

/// <summary>An error of the game's own code and how the kit mends it in a test copy.</summary>
/// <param name="Title">What went wrong in the game, for the user.</param>
/// <param name="Cause">Why, for whoever asks: the function and what it did not check.</param>
public sealed record GameFix(string Id, string Title, string Cause, IReadOnlyList<ExePatch> Patches);

/// <summary>
/// Errors of the game's own code that stop its fights (0.9.50), mended in the exe of the kit's test copy and of the copies the
/// mod installer makes for players; build V 0.9.5.2g only, the game's own exe is never touched. Each was first made to happen in the game (the fights of every race with every
/// kind of weapon, <c>research/scripts/gamebox/fights.py</c>: the place, the registers, the call chain), then found in the code
/// (Ghidra), mended, and fought again.
/// <para>
/// One such error stops more than its creature: the game walks all the creatures of the level in one loop with one handler round
/// it (FUN_100080cd0, «Error processing motiles.»), so whoever comes after the faulty one is not moved any more — the player too.
/// </para>
/// </summary>
public static class GameFixes
{
    public static IReadOnlyList<GameFix> All { get; } =
    [
        // FUN_100157dc0 begins the blow with both hands (pose 0xB): the race's word +0x1C bit 8 says "with both", and the code
        // then takes the second thing the blow is made with (+0x930) without looking whether there is one. A Harvester
        // fighting with its claws has two; with anything held — one thing for both hands — there is none:
        // FUN_100157220 reads +0x430 of nothing. The blow stays half begun (two things, the second empty), and from then on
        // every step of the world fails in FUN_100166580 and FUN_100179ee0. Now the second is taken only when it is there:
        // mov rax,[rsi+AF8]; test byte [rax+1C],8; jz out; mov rcx,[rsi+930]; jrcxz out; mov byte [rsi+970],2; call; mov [rsi+980],rax
        new("both-hands", "Жнец (Harvester) с оружием в руках: бой останавливался («Error processing combat AI», «Error processing motiles»)",
            "FUN_100157dc0: удар двумя руками брал вторую руку, не проверяя, что она пуста",
            [
                new ExePatch("G1", 0x15726c, "both-hands blow: only when there is a second thing to strike with (FUN_100157dc0)",
                    Hex("48 8b 86 f8 0a 00 00 8b 40 1c 83 e0 08 76 1d c7 86 70 09 00 00 02 00 00 00 48 8b 8e 30 09 00 00 e8 8f f3 ff ff 48 89 86 80 09 00 00"),
                    Hex("48 8b 86 f8 0a 00 00 f6 40 1c 08 74 1f 48 8b 8e 30 09 00 00 e3 16 c6 86 70 09 00 00 02 e8 92 f3 ff ff 48 89 86 80 09 00 00 0f 1f 00")),
            ]),

        // FUN_100080cd0 walks the creatures and everything else that moves (vmt +0x158) in one try: the handler told the log and left
        // the loop. Two bytes after it take it back to the loop's end (cmp [rbp-20],0; jg next), and both ways out go one byte
        // further: the one at the loop's end and the one before it for a level where nothing moves (the main menu: without G4 it
        // came into the middle of the new jump, «Error running sector simulation» at every step). The list and the index are in
        // rbx and on the stack, both as they were at the call. Found while mending the first one: whatever else may still fail in
        // a creature stops that creature only.
        new("one-of-many", "Сбой одного существа останавливал всех: никто в уровне больше не двигался, и игрок тоже",
            "FUN_100080cd0: один обработчик ошибок на всех; после него обход существ не продолжался",
            [
                new ExePatch("G2", 0x80399, "the loop of the moving goes on after an error: the way out past the new jump (FUN_100080cd0)", Hex("1f"), Hex("20")),
                new ExePatch("G4", 0x8033a, "the loop of the moving goes on after an error: the way past an empty loop (FUN_100080cd0)", Hex("7b"), Hex("7c")),
                new ExePatch("G3", 0x803b8, "the loop of the moving goes on after an error: from the handler to the next one (FUN_100080cd0)", Hex("90 90"), Hex("eb d6")),
            ]),

        // Each sector of a scene has a table by material (+0x210), as long as the scene's library has materials; FUN_10005a810 makes
        // it longer when there are new ones, and only FUN_10005a420 («append content») calls it. The smoke of a summoning and the
        // demon come in the middle of the game, and their materials after they have been put into the scene, so the first update of
        // the frame (FUN_10005b170) moves them into a sector whose table has no place for them: FUN_100055960 reads past the end,
        // «Error appending traversal» on the screen, the update of that frame is left where it was, and what has the new materials
        // is in no list - the smoke was not drawn at all (seen in the game, before and after). Now the update itself makes the
        // tables longer first (nothing new - one comparison). Room for the call: the same code without its repeated loads.
        new("new-materials", "Призыв демона: при каждом призыве ошибка на экране («Error appending traversal»), дым призыва не рисовался",
            "FUN_10005b170: таблицы материалов у частей уровня не удлинялись, когда существо появилось посреди игры",
            [
                new ExePatch("G5", 0x5a5a1, "the update of a scene takes in new materials before anything moves (FUN_10005b170 calls FUN_10005a810)",
                    Hex("48 8b 45 f0 48 89 05 54 01 44 00 48 8b 45 f0 c6 80 78 1d 00 00 01 48 8b 45 f0 48 83 b8 50 1e 00 00 00 74 1b 48 8b 45 f0 48 8b 88 58 1e 00 00 48 8b 55 f0 48 8b 45 f0 ff 90 50 1e 00 00 66 90 83 3d 79 e6 43 00 00 7f 0b 48 8b 4d f0 e8 1e ee ff ff 66 90 90"),
                    Hex("48 8b 45 f0 48 89 05 54 01 44 00 c6 80 78 1d 00 00 01 48 83 b8 50 1e 00 00 00 74 10 48 8b 88 58 1e 00 00 48 89 c2 ff 90 50 1e 00 00 48 8b 4d f0 e8 3a f6 ff ff 83 3d 83 e6 43 00 00 7f 09 48 8b 4d f0 e8 28 ee ff ff 66 0f 1f 84 00 00 00 00 00 0f 1f 40 00")),
            ]),

        // FUN_1000ae2e0 finds what the player's blow is aimed at: the opponent's head or one of its two legs, whichever is nearest to
        // the cursor. The legs are a list of their own (+0x9E0), and a Wraith has none: it hangs in the air. The code read the list
        // without looking, «Error processing player target» at every step of a blow at a Wraith, and the rest of what the player
        // does in that step was left out - the blow did not follow the cursor. Now without legs the head alone is taken. Room for the
        // look: the same code with its place for the leg taken once.
        new("no-legs", "Бой с Призраком (Wraith): во время каждого вашего удара ошибка («Error processing player target»), удар не шёл за курсором",
            "FUN_1000ae2e0: цель удара искалась и среди ног, а у Призрака их нет",
            [
                new ExePatch("G7", 0xad8af, "the aim of the player's blow: the legs only when the opponent has them (FUN_1000ae2e0)",
                    Hex("48 8b 83 38 0e 00 00 48 8b 80 e0 09 00 00 48 8b 00 48 8b 90 40 03 00 00 48 8b 42 3c 48 89 85 5c ff ff ff 8b 42 44 89 85 64 ff ff ff 48 8b 45 f8 48 8b 80 98 08 00 00 48 8b 80 c0 01 00 00 4c 8d 40 40 48 8d 95 5c ff ff ff 48 8d 8d 5c ff ff ff"),
                    Hex("48 8b 83 38 0e 00 00 48 8b 80 e0 09 00 00 48 85 c0 0f 84 62 01 00 00 48 8b 00 48 8b 90 40 03 00 00 48 8b 42 3c 48 8d 8d 5c ff ff ff 48 89 01 8b 42 44 89 41 08 48 89 ca 48 8b 45 f8 48 8b 80 98 08 00 00 48 8b 80 c0 01 00 00 4c 8d 40 40 66 90")),
            ]),

        // FUN_100250010 moves the arms of smoke of a power. Each arm is a ring of eight points and a number of the newest one; when
        // the smoke has grown it sets the newest and the one before it, and "before" the point 0 it took the point -1 instead of 7.
        new("smoke-ring", "Дымные щупальца сил тьмы: ошибка в журнале («Error integrating tendril effect»)",
            "FUN_100250010: перед точкой 0 кольца из восьми точек бралась точка −1, а не 7",
            [
                new ExePatch("G6", 0x24f82f, "the point before the first of the ring is the last (FUN_100250010)",
                    Hex("83 6d e8 01 48 8b 45 f0 f3 0f 10 98 5c 01 00 00 48 8b 45 f0 4c 8d 80 50 01 00 00 8b 45 e8 48 6b c0 34 48 8d 54 06 10 8b 45 e8 48 6b c0 34 48 8d 4c 06 04"),
                    Hex("8b 45 e8 ff c8 83 e0 07 89 45 e8 48 8b 45 f0 f3 0f 10 98 5c 01 00 00 4c 8d 80 50 01 00 00 8b 45 e8 48 6b c0 34 48 8d 54 06 10 48 8d 4c 06 04 0f 1f 40 00")),
            ]),
    ];

    /// <summary>The changes of all the fixes, or of the one asked for (<paramref name="id"/>: to see in the game what each does alone).</summary>
    public static List<ExePatch> Patches(string? id = null) => All.Where(f => id == null || f.Id == id).SelectMany(f => f.Patches).ToList();

    private static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", ""));
}
