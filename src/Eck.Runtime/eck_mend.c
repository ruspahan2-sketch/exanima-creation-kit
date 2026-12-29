/*
 * Faults of the game's own code that end it now and then, put right while it runs (0.9.71).
 *
 * The pictures of people. A picture lives while somebody needs it: +0x48 counts them. Whoever needs one looks for it by its name in the library's list and counts himself, both under the lock of the
 * library (FUN_100072300, FUN_100072210). Whoever has done with it takes himself off the count without that lock (FUN_100070e20), and when he was the last, the picture is destroyed, and only then does it
 * leave the list (FUN_1000733a0, FUN_1000724b0). When a level comes, its people are dressed by two threads at once: one finds the pictures of the next one, the other has painted the last one with the
 * same pictures and lets them go. So a picture may be found after its last user has gone, and be destroyed in the hands of who has found it: the game goes on with memory that is somebody else's by then.
 * SEEN: in the game without any module, on one way of some sixty from level to level, an exception at an address that is no code (0x43F, 0x3D1, 0x11C), and now and then the end of the game
 * (research/evidence/level_change_report.md).
 * Now the last one takes the picture off the list under the lock, together with the count: nobody finds it any more.
 *
 * The people of a level that goes. They are dressed by a thread of its own (FUN_10025bd50), one after another, the nearest first, long after the player has come: seventy of them take ten seconds. What it
 * has done goes back to the main thread, once a frame. When the level goes meanwhile (FUN_10007d4a0 takes it apart), nobody asks what that thread is about: it goes on with somebody whose memory has been
 * taken back, and what it has done for the old level comes to the new one. SEEN: exceptions in both threads where a level was left some seconds after it had come, and «Error moving to new map» with the
 * game standing still for good where it was left at once.
 * Now, before the way into another level (FUN_100180920) and before the end of a game (FUN_1001258d0) touch anything, nobody of those who wait is begun any more, the piece of work in hand comes to its
 * end, and what has been done goes where it belongs: some hundredths of a second in the dark. (Later is too late: a piece of work that comes in when the level is half apart ends the game at once.)
 * The thread that finds how the light falls goes through the objects of the level as well (SEEN: it read one that was no more): the level waits for it too.
 *
 * The lamps of a cell (0.9.75). The light from above is reckoned cell by cell out of the lamps that reach it: a cell keeps a list of them, twelve at most (200 bytes: how many, then sixteen for each).
 * FUN_1001f6160 takes them over into a list of twelve on its stack, and under a sky the sun goes in first (+0x159 of the manager): a cell with twelve lamps writes one of them over what comes after the
 * list. SEEN: a chapel under an open sky with its own lamps and four braziers - an exception in every frame from there on and no picture any more. Now a cell under the sun gives eleven.
 *
 * The parts of a record (0.9.75). A record of a thing or a person is a row of parts: a word that tells what it is, its length with these eight bytes, what it holds. FUN_100103a90 looks for one of them and
 * goes on by the length: a part without a length has it go round for ever. SEEN once in some twenty runs of the island: the thread that dresses the people stood still so, and whoever was still to come
 * would never have come (level_design_report.md). What makes such a record is not known. Now the search ends there, as if there were no such part, and the log tells of the record.
 *
 * The reach of a hand (0.9.76). Whether he can take what lies under the pointer, and whether a thing may be put down where the pointer is, two functions say (FUN_10011e6f0, FUN_10011e5e0): not
 * farther from him than three metres, and not higher than 245 cm - over the zero of the level, where the game's levels have their floors (levers and doors: 300 cm). A third one lets no corner of a
 * thing that is put down be higher than 280 cm (FUN_1001178c0). On the ground of a hill and on the second floor of a house everything is higher than that: nothing can be picked up there, put down or
 * opened. SEEN: on the hills of the island. Now all three are counted from the ground he stands on, where that is above zero.
 *
 * What the physics says of itself (0.9.78). Where a joint is 80 cm out of its place the physics brings it back by degrees and says so by the writer of the game's messages: «Excessive constraint delta:
 * Skeleton L : 18LHand», «Excessive pivot delta.» (FUN_10015da80) and the like of what bodies meet (FUN_100084ff0). They are its maker's notes for himself, there is nothing for a player to do about them, but
 * they stand over the picture for some seconds as if something were broken (the user's point 87). Now they go into the module's log, the first twenty of a run. Why they came is another matter
 * (eck_ground.c, Astray).
 *
 * The end of a sound (0.9.78). Many times a second the thread of the sounds goes through the channels of every mixer (FUN_1000cee30), and each has the number of the source it sounds from. Whoever ends a sound in
 * another thread (FUN_1000cd690: a blow that is over, water left behind, a level that goes) sets that number to -1 whatever the thread of the sounds is about, and it reads far outside of the row of sources
 * then; so do those who change what a level sounds like (FUN_1000ce7b0, FUN_1000ce830). The game catches that, says «Error: Error processing audio environment.» over the picture, and what would have been
 * heard is late. SEEN in a run of the user's (25.12.2026); with a thread that begins and ends sounds without a pause four times in half a minute, always at that number. Now a sound ends between two rounds
 * of the thread of the sounds.
 *
 * Sparks, flames, dust (0.9.79). Before a picture every cloud of particles is told how far the world has gone since its last step: the steps of the world less those of the cloud, and the part of one
 * (FUN_10008b850). The picture's thread reads the first number, and waits for the world's thread after that; when it has waited for two steps or more, the cloud is ahead of it and the number below nought. A
 * particle that is just born has not lived a negative time then, and its colour is looked for before the first one of its row (FUN_1000f76f0): 16 GB away from it. SEEN once in some thirty runs over the island:
 * an exception in every picture from there on, and the world stood still. Now the number is no less than what the first colour is good for.
 *
 * The step that is still being made (0.9.79). Whoever takes something away from the world - a level, a character, the things of a trader - stops it first (0x499860 above 0) and waits 13 ms for the step that is
 * being made to end (FUN_1001277f0, FUN_100180920, FUN_100125270, FUN_100186d20, FUN_100188250). But the thread of the steps (FUN_10008bce0) looks at that number only after a step: when it waits for the next
 * one already, it makes that one too, up to 12 ms later - and a step with fifty people under a sky takes longer than the millisecond that is left. SEEN on the island: loading a save again and again ended the
 * game at the fifth, sixth, twelfth time, in each of five runs: the queue of the main thread asked for people whose memory had been taken back, the heap was broken. Now that wait ends when the thread has come
 * by twice with the number above 0: from then on it makes no step till the number is 0 again.
 *
 * The row of what the frames and the steps have to do (0.9.79). A ring of 128 places: one thread puts a function and what it is about at its end, another does them all from the beginning (FUN_10001ac10), once a
 * frame or before a step; one that answers «not yet» keeps its place. Where the ring goes over its end the first of them alone is done, and the rest wait for the next frames; when that one says «not yet», all of
 * them wait for as long as it says so. SEEN: the row emptied before a level is taken apart was not empty then, and what was left asked for people who were no more; such a piece of work never ended, an
 * exception in every frame. Now all of them are done whatever place they have, and one that ends in an exception is off the row too.
 *
 * A lock let go twice (0.9.79). The threads that wait for work (pictures: FUN_1000710a0; the dressing of people, the light, the sounds go the same way) let go of the lock of their row when it is empty, sleep, and
 * go round again - out of the middle of a «try … finally» that lets go of it once more. By then it may be another thread's, who has just put something there: the lock is taken out of its hands, or - on a
 * Windows that looks who lets go (SEEN: 11, build 26300) - the thread that loads pictures ends in an exception, and whoever waits for a picture waits for ever: the screen stays black. SEEN three times in some
 * forty loads of a save on the island, and in the kit of 0.9.78 as well. Now only who holds a lock lets go of it.
 *
 * The grass of a ground that goes (0.9.79). Each of the blocks of the ground has its grass in a buffer on the card (+0x1FAB8, FUN_1001b3030). When the ground is taken apart (FUN_1001b78f0) that buffer is given
 * back only if the block holds something at +0x1FAC0 as well - and nothing in the game ever puts anything there. SEEN on the island: 51 buffers, 654 MB on the card, and as much again of the computer's memory,
 * stayed behind with every load of a save: 26 GB after fourteen of them. Now they are given back first.
 *
 * The light and who leaves (0.9.81). The thread that finds how the light falls gets a row of the parts of all that stands in its piece of the level (FUN_1001f45b0) and goes through it for some hundredths of a second
 * (FUN_1001f2010). What is taken out of the scene meanwhile - a coat that is taken off, a body, a thing - is destroyed at the end of the next picture (FUN_10005b170), and nobody asks that thread. SEEN: a guest
 * came to a host and twenty people were given other clothes while the light of the level was still being found: the end of the game at 0x1F4F76. Now a part of what leaves is destroyed only when the thread has
 * come to the end of its row; mostly it has nothing of the kind there and nobody waits.
 *
 * Who comes to a level senseless (0.9.81). What one who faints held falls out of his hands and stays behind, so the next level gives it to him again and counts it to what he has in them (FUN_100120420). But bare hands
 * do not fall: they are still there and are given to him once more. Four of them are counted then where there are places for two, and the third place holds a number and no address: his every step ended in an
 * exception from there on (0x16B6ED), and he lay there for ever. SEEN with a hero who fell in one level and was taken to the next one. Now who has something in his hands already is given nothing. And whoever loses
 * his senses gives his sounds back, those of his feet and hands, and gets them again when he comes to himself (FUN_10014f070): here he is on his feet at once and has none, and every step he took on them ended in an
 * exception too (0xCD05D). Now he gets them here.
 *
 * The light on a busy computer (0.9.84). The thread that finds how the light falls runs with the lowest priority there is (-15, FUN_1001f2360): only when nobody else wants the processor. Where another program
 * takes all of it, or the game itself does on a weak computer, that thread does not come on at all, and whoever waits for it waits in vain. SEEN: two games beside a program that took ten cores; the way into
 * another level waited for its three seconds, the level was taken apart, and the thread read what was no more (0x1F4D8F): the end of the host's game. Now it runs as fast as anybody while somebody waits for it -
 * who leaves a level, who leaves the scene, and the game's own wait for it (FUN_1001f22d0) - and they wait longer than that before they give up.
 *
 * Who is asked for as the level goes (0.9.84). When the thread that dresses has come to rest, the row of what the main thread has to do is emptied once more, right before the level is taken apart (FUN_100180920) - and
 * one of those jobs may ask for somebody. SEEN: the kit's own did, a guest's game asked for the host's body in the level they were leaving («made at 0 -1 0»), and the thread dressed him with what was no more (0x1ECB09).
 * Now nobody of the kit's is asked for from then on (LevelGoes), and whom the game itself has asked for in that moment is waited for as well.
 *
 * What was on its way into the physics as a level went (0.9.85). Whatever is put into the scene waits in a list of its space (+0x50, +0x58) for the thread of the steps, which comes by every 11 ms, also while the world
 * stands, and takes it into the physics (FUN_10007f990, FUN_10007f8c0). When a level is taken apart, the mark that says there is something in the list is wiped out (FUN_10007d4a0, 0x87E30) and the rows of the bodies are
 * emptied (FUN_100087d60) - the list is not. What came in at the last moment, the clothes of somebody who was dressed just then, stays in it and is destroyed with the level. The next level puts its own things behind it,
 * and the thread of the steps begins with what is no more: an exception (0x8053E, 0x80812), or a body that does not exist gets into the rows and the game ends elsewhere, some levels later. SEEN: once in some fifteen ways
 * beside a program that took the whole computer (0.9.84); one of three games gone in a walk through all levels, and once in four hundred ways after that, with the threads held at random (work/tools/slow/chaos.c). 0.9.84
 * took it for a thing that was still being put together, and left out what gave an exception: a cure for what one saw of it. Now the list is emptied with the rows.
 * And (read in the code, never SEEN) the thread may have gone past a space when it is told that the level goes: it comes to the end of its round, finds the word for the whole level (+0xF8, 0x20000), wipes it out and has emptied nothing, and the main
 * thread destroys what is still in the rows. Now a round that finds this word empties all spaces before it wipes it out.
 *
 * Who was leaving as a level went (0.9.85). Who leaves the scene for good is destroyed at the end of a later picture (FUN_10005b170, the list +0x1BE4, +0x1BF0): when the thread of the steps has let go of him, and his mark says so (0x2000000).
 * When a level is taken apart the rows of the physics are emptied at one blow and the marks stay as they are: at the last step of the old level he still seems to be in the physics, is left in the list, is destroyed with the level - and nobody
 * empties this list either. The next level asks for him and destroys him once more (0x50B95). SEEN at the first way, with things taken out of the scene right before it and the letting go made a second and a half long (work/tools/slow/late.c);
 * without that nobody was just leaving in any of 76 levels that went. Now nobody whose rows are empty is said to be in the physics: the last step of the old level destroys him, as it was meant to.
 *
 * Who leaves a game together (0.9.84). The world stands while a level is taken apart, for the menu that led there had stopped it. In a game together an open menu stops nothing: the thread of the steps went on in a level
 * that was being taken apart. Now the world is told to stand before that, whoever leaves and wherever to.
 *
 * The rows of the physics (0.9.85). For every picture the main thread goes through the rows of all bodies and of all cloth (FUN_10008b850, FUN_10008b400) and holds a lock meanwhile. Whoever is taken out of them is
 * taken out under the same lock; whoever comes into them (FUN_10007f440, FUN_100080410, in the thread of the steps: a level that is read, somebody who wakes, a thing that is dropped) is not: he is counted first, and the
 * row is made longer after that. A picture that falls between the two reads what lies behind the row. And the lock stays in the hands of the main thread, for the exception goes past the place where it is let go: the
 * next thing that leaves the scene waits for it for ever, and the world stands still while the picture goes on. SEEN in a check of this version, two games together: a fault at 8B9D9 as a guest arrived, and fourteen
 * seconds later, when a Shell ended, the host's world stood. With that moment made two milliseconds long neither of two games came through the reading of a level (work/tools/slow). Now whoever comes in comes in under
 * the lock as well, and a picture that ends in an exception all the same lets go of it.
 *
 * Who is in the physics already (0.9.85). The mind of a creature far from everybody takes it out of the world, and puts it in again when somebody comes near; either is a word for the thread of the steps, which does the
 * first before the second at the beginning of its round and asks the minds only after both. So nobody comes in twice, as long as both words are heard in the same round. The game says so if it happens all the same
 * («Duplicate RBD grid insertion»), and goes on with him twice in the rows: taken out once he stays in the list of a cell of the ground after he is no more, or the list bites its own tail and the thread goes round in it
 * for ever. SEEN with the second word held back for most of a second (work/tools/slow/late.c): a world that stood for good as a level went, and exceptions at 0x8A9BF. Now who has his place in the rows is not given another.
 *
 * The map of the ways (0.9.85). Where one can walk in a level is a map of small cells (scene +0x328). Whatever bars a way marks the piece of it where it stands as it comes into the physics (FUN_1000c2fc0, the thread of
 * the steps), and after each step the marked pieces are looked over again (FUN_1000c3860). As a level is read its things are handed to that thread, and right after that the main thread forgets all marks (FUN_1000c2f50)
 * and gives the map the size of the new level (FUN_1000ca450), without a word to the other one: a thing that comes in between those two is marked in the numbers of the level before. Where that one was larger, the first
 * step writes behind the map, into what belongs to somebody else, and reads beyond the end of the world's cells. The exception is caught («Invalid pathfinder binding»), but the marks stay, and each step begins with the
 * same ones three cells wider: an exception in every step from there on, nothing that moves in that level gets into the map any more, and the end of the game somewhere later. SEEN: once in some five hundred ways of two
 * games together (exanima07 to exanima04); alone too, at the first way from a large level to a small one, with the moment between those two made 40 ms long (work/tools/slow/map.c): 206 of 219 marks outside. Now nothing
 * comes into the physics while the map is made; before the marks are looked over they are cut off at the edges the map has; and such as have ended in an exception all the same are not tried again: the whole map is
 * looked over instead, at once, and should that not do either, some seconds later.
 *
 * What hangs on what (0.9.85). Every thing and everybody of a level hangs on its scene: a list (+0x120) and the number of its last one (+0x118). FUN_100050170 hangs somebody on, FUN_100050230 takes one off (the rest of
 * the list goes one place down, and then the number is made less by one), FUN_100050a60 does the same with one who ends; none of them asks for a lock. As the people of a level are being dressed two threads do so at once:
 * the one that dresses them takes what a man holds off the scene and puts it into his hand, the main one hangs the man himself on the scene and takes off what stood for him till then. SEEN: twelve microseconds from one
 * to the other, some ten times in thirteen levels (work/tools/slow/tree.c). A large level comes in parts, too, while its people are being dressed, and FUN_100148280 gives each thing of a part to the room it lies in, or to
 * the scene, by a way of its own (one part of a level has something for the scene itself). Where one comes into the midst of the other the last of the list is there twice from then on, and whoever was just hung on is not there at all.
 * He is seen and fights like the others (the picture goes by the rooms); but as the level goes there is a name in the list of one who is no more («Error moving to new map», «matrix hierarchy error»): the player does not get
 * out of that level, or the game stands still. SEEN once by itself; with two milliseconds between the list and the number (work/tools/slow/wide.c) at the fifth and the sixth level, for good. Now those lists are changed one
 * after another, under a lock that is asked for nowhere else and inside of which nobody asks for another.
 *
 * What the game catches. An exception in its own code the game mostly catches and goes on, with a line that does not say where it was: the module's log has the place now, the first twelve of a run.
 */
#define WIN32_LEAN_AND_MEAN
#include <stdio.h>
#include <windows.h>
#include <intrin.h>
#include <string.h>
#include "eck_game.h"
#include "eck_mend.h"
#include "eck_net.h"
#include "eck_open.h"

#define LIBRARY_LOCK 0x49B7A0
/* of a picture */
#define USERS 0x48
#define LIBRARY 0x50            /* whose list it is in; 0 — in none */

static const Site Pictures[] = {
    {"LetPictureGo", 0x70E20, 24, "53 48 8D 64 24 E0 48 89 CB 48 83 3B 00 74 20 90 48 8B 03 83 68 48 01 48"},
    {"OffTheList", 0x724B0, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 8B 0D D5"},
    {"Destroy", 0xBF60, 24, "48 8D 64 24 D8 48 89 C8 48 85 C9 74 0F 48 89 C1 BA 01 00 00 00 48 8B 00"},
    {"Lock", 0x1A410, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 4F 6F FE FF 90 48 8D 64 24"},
    {"Unlock", 0x1A430, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 3F 6F FE FF 90 48 8D 64 24"},
};

#define LIGHT 0x56B2C0          /* the thread that finds how the light falls: +0x58, 2 — it waits for work; +0x48 — how many objects it goes through */
#define WORKER 0x5B3B20         /* the thread that dresses: +0x50 — how many of the level's people there are for it, +0x60 — whose turn it is, +0x28 — its state: from 8 on it runs, of the bits 0x30 only 0x10 —
                                   it has nothing to do and sleeps (FUN_10001a690) */
static const Site Level[] = {
    {"ToAnother", 0x180920, 24, "55 48 89 E5 48 8D A4 24 30 FF FF FF 48 89 9D 58 FF FF FF 48 89 BD 60 FF"},
    {"GameEnds", 0x1258D0, 24, "53 56 48 8D 64 24 D8 48 C7 05 3E A7 3C 00 00 00 00 00 B1 01 E8 47 3B 01"},
    {"Worker", 0x25BD50, 24, "55 48 89 E5 48 8D A4 24 B0 FE FF FF 48 89 9D D8 FE FF FF 48 89 4D F8 31"},
    {"JobsDone", 0x1AC10, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 48 89 D8 8B 10 3B 50 04 0F"},
    {"WorkDone", 0x25ACD0, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E0 C6 45 FC 01 EB 52 0F 1F 44 00 00"},
    {"PicturesDone", 0x1E5EA0, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E0 C6 45 FC 01 C6 05 58 51 38 00 01"},
};

/* of a tile of the volume of light: its first cell, the manager, the scene; of the manager: whether the sun is up; of the scene: the lists of its cells, how many cells there are across and down */
#define TILE_COLUMN 0x10
#define TILE_ROW 0x14
#define TILE_MANAGER 0xA8
#define TILE_SCENE 0xB0
#define SUN_IS_UP 0x159
#define CELL_LAMPS 0x2E0
#define CELLS_ACROSS 0x2E8
#define CELLS_DOWN 0x2EC
#define LAMPS_SIZE 200
#define LAMPS_UNDER_SUN 11
static const Site Lamps[] = {{"LampsOfCells", 0x1F6160, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 10 FF FF FF 66 0F 7F B4 24"}};
typedef __int64 (*LampsFn)(BYTE *tile);
static LampsFn g_lamps;

/* in the place of FUN_1001f6160: for as long as it runs a cell under the sun has eleven lamps */
static __int64 LampsOfCells(BYTE *tile)
{
    BYTE *manager = PTRAT(tile, TILE_MANAGER), *scene = PTRAT(tile, TILE_SCENE), *lists = scene ? PTRAT(scene, CELL_LAMPS) : NULL;
    int was[64], i;
    __int64 answer;
    static int said;
    if (!manager || !lists || !manager[SUN_IS_UP])
        return g_lamps(tile);
    for (i = 0; i < 64; i++)
    {
        int c = (int)U32AT(tile, TILE_COLUMN) + i % 8, r = (int)U32AT(tile, TILE_ROW) + i / 8;
        BYTE *cell = c >= 0 && r >= 0 && c < (int)U32AT(scene, CELLS_ACROSS) && r < (int)U32AT(scene, CELLS_DOWN) ? lists + ((size_t)r * U32AT(scene, CELLS_ACROSS) + c) * LAMPS_SIZE : NULL;
        was[i] = 0;
        if (cell && (int)U32AT(cell, 0) > LAMPS_UNDER_SUN)
        {
            was[i] = (int)U32AT(cell, 0);
            U32AT(cell, 0) = LAMPS_UNDER_SUN;
            if (!said++)
                Log("mend twelve lamps under the sun at cell %d %d", c, r);
        }
    }
    answer = g_lamps(tile);
    for (i = 0; i < 64; i++)
        if (was[i])
            U32AT(lists + ((size_t)(U32AT(tile, TILE_ROW) + i / 8) * U32AT(scene, CELLS_ACROSS) + U32AT(tile, TILE_COLUMN) + i % 8) * LAMPS_SIZE, 0) = was[i];
    return answer;
}

/* the game's own, cm: for things and places (0x3127B0), for doors and levers (0x3127B8: for how far from him, too), for the corners of what is put down (0x312338) */
#define REACH 245.0f
#define REACH_DOOR 300.0f
#define REACH_CORNER 280.0f
static const Site Reach[] = {
    {"ReachPlace", 0x11E612, 9, "F3 44 0F 10 0D 95 41 1F 00"},
    {"ReachThing", 0x11E77B, 9, "F3 44 0F 10 0D 2C 40 1F 00"},
    {"ReachDoor", 0x11E81B, 9, "F3 44 0F 10 0D 94 3F 1F 00"},
    {"ReachCorner", 0x117987, 7, "0F 2F 05 AA A9 1F 00"},
    {"MayPut", 0x11E5E0, 24, "53 48 8D 64 24 90 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 66 44 0F 7F 4C"},
    {"MayTake", 0x11E6F0, 24, "53 57 56 48 8D A4 24 50 FF FF FF 66 0F 7F B4 24 80 00 00 00 66 44 0F 7F"},
};
typedef char (*MayPutFn)(const float *place);
typedef char (*MayTakeFn)(BYTE *control);
static MayPutFn g_may_put;
static MayTakeFn g_may_take;
static float *g_reach;          /* how high he reaches now: things and places, doors and levers, corners */

/* one of the instructions that take a height (movss xmm9, [so many bytes from here]; comiss xmm0, [the same]) takes it from ours; `operand` — where in it that is said */
static int ReachFrom(DWORD rva, int operand, const float *ours)
{
    BYTE *at = GAME(rva) + operand;
    __int64 way = (const BYTE *)ours - (at + 4);
    DWORD old;
    if (way != (int)way || !VirtualProtect(at, 4, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    *(int *)at = (int)way;
    VirtualProtect(at, 4, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 4);
    return 1;
}

/* before the game asks, in the main thread */
static void FromGround(void)
{
    BYTE *who = PTRAT(GAME(PLAYER), 0), *node = who ? PTRAT(who, 0x18) : NULL, *sector = node ? PTRAT(node, 0x130) : NULL;
    float ground = sector ? F32AT(who, 0xA60) + F32AT(sector, 0x68) : 0;       /* (how high the floor under him is) */
    if (!(ground > 0) || ground > 100000)
        ground = 0;
    g_reach[0] = REACH + ground;
    g_reach[1] = REACH_DOOR + ground;
    g_reach[2] = REACH_CORNER + ground;
}

static char MayPut(const float *place)
{
    FromGround();
    return g_may_put(place);
}

static char MayTake(BYTE *control)
{
    FromGround();
    return g_may_take(control);
}

static int ReachStart(void)
{
    BYTE *near_ = NearBlock(sizeof(float) * 3);
    if (!near_)
        return 0;
    g_reach = (float *)near_;
    /* (the game's own numbers till all of them look here) */
    g_reach[0] = REACH;
    g_reach[1] = REACH_DOOR;
    g_reach[2] = REACH_CORNER;
    if (!ReachFrom(0x11E612, 5, g_reach) || !ReachFrom(0x11E77B, 5, g_reach) || !ReachFrom(0x11E81B, 5, g_reach + 1) || !ReachFrom(0x117987, 3, g_reach + 2))
        return 0;
    g_may_put = (MayPutFn)Detour(0x11E5E0, 6, (void *)MayPut);
    g_may_take = (MayTakeFn)Detour(0x11E6F0, 11, (void *)MayTake);
    return g_may_put && g_may_take;
}

static const Site Parts[] = {{"PartOfRecord", 0x103A90, 24, "31 C0 4C 8B 09 44 8B 41 08 4C 03 01 EB 15 66 90 41 3B 11 75 07 4C 89 C8"}};

/* in the place of FUN_100103a90. record: where it lies, its size */
static BYTE *PartOfRecord(BYTE **record, DWORD what)
{
    BYTE *at = record[0], *end = at + *(DWORD *)(record + 1);
    static volatile LONG said;
    while (at < end)
    {
        DWORD length;
        if (*(DWORD *)at == what)
            return at;
        length = *(DWORD *)(at + 4);
        if (!length)
        {
            if (InterlockedIncrement(&said) <= 8)
                Log("mend a record without an end: %p, %u bytes, part %X at %u, looked for %X, by %p", record[0], *(DWORD *)(record + 1), *(DWORD *)at, (DWORD)(at - record[0]), what, _ReturnAddress());
            return NULL;
        }
        at += length;
    }
    return NULL;
}

/* in the place of FUN_10001a430. lock: +8 the critical section of Windows, which says who holds it */
typedef void (*UnlockFn)(BYTE *lock);
static volatile UnlockFn g_unlock;
static void Unlock(BYTE *lock)
{
    while (!g_unlock)
        Sleep(0);
    if ((DWORD)(ULONG_PTR)((CRITICAL_SECTION *)(lock + 8))->OwningThread == GetCurrentThreadId())
        g_unlock(lock);
}

/* in the place of FUN_100070e20 */
static void LetPictureGo(BYTE **whose)
{
    BYTE *picture = *whose, *lock = PTRAT(GAME(LIBRARY_LOCK), 0);
    int last;
    if (!picture)
        return;
    if (lock)
        ((void (*)(BYTE *))GAME(0x1A410))(lock);
    last = InterlockedDecrement((volatile LONG *)(picture + USERS)) == 0;
    if (last && PTRAT(picture, LIBRARY))
    {
        ((void (*)(BYTE *, BYTE *))GAME(0x724B0))(PTRAT(picture, LIBRARY), picture);
        PTRAT(picture, LIBRARY) = NULL;
    }
    if (lock)
        ((void (*)(BYTE *))GAME(0x1A430))(lock);
    /* (not under the lock: it takes others) */
    if (last)
        ((void (*)(BYTE *))GAME(0xBF60))(picture);
    *whose = NULL;
}

/* a thread of the game: +8 its handle, +0x2C the priority it is to have. While somebody waits for it it does not stand behind the threads of other programs */
#define NO_LONGER 12000         /* so long anybody waits here at most: what does not end by then never will */
static void Hurry(const BYTE *thread, int on)
{
    HANDLE its = thread ? (HANDLE)PTRAT(thread, 8) : NULL;
    if (its)
        SetThreadPriority(its, on ? THREAD_PRIORITY_HIGHEST : *(const int *)(thread + 0x2C));
}

static volatile DWORD g_hurried;
void LightHurries(void)
{
    Hurry(PTRAT(GAME(LIGHT), 0), 1);
    g_hurried = GetTickCount() | 1;
}

/* who leaves the scene waits in a ring of 256 (whom, whose he was, how), then in a list of the main thread; a part of an object knows whose it is */
#define LEAVE_FROM 0x3D0
#define LEAVE_TO 0x3D4
#define LEAVE_RING 0x3D8
#define LEAVE_HOW 0x10          /* of a place in either: 1 - to be destroyed */
#define LEAVE_COUNT 0x1BE4
#define LEAVE_LIST 0x1BF0
#define PART_OF 0x128
#define HANGS 0x118             /* the number of the last one that hangs on it, -1 - none; +8 their list */
#define IN_PHYSICS 0x2000000u   /* a mark (+8) */
static const Site Leaves[] = {
    {"SceneStep", 0x5B170, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D A0 48 89 7D A8 48 89 75 B0"},
    {"LightRow", 0x1F45B0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 B0 66 0F 7F 74 24 40 48 89"},
    {"LightGoes", 0x1F4F6B, 24, "48 8B 45 F8 48 8B 80 D0 01 00 00 48 8B 00 80 B8 0A 01 00 00 00 74 12 F3"},
    {"LastStep", 0x7D72F, 24, "48 8D 54 24 20 48 89 D9 E8 34 DA FD FF 8B 83 D8 01 00 00 83 E8 01 85 C0"},
};
typedef void (*SceneFn)(BYTE *scene, BYTE *all);
static SceneFn g_scene_step;

/* 1 — the thread of the light still has this one, or a part of him, before it */
static int InLight(const BYTE *whom, BYTE *const *row, int count)
{
    int i, up;
    for (i = 0; i < count; i++)
    {
        const BYTE *part = row[i];
        for (up = 0; part && up < 12; up++, part = PTRAT(part, PART_OF))
            if (part == whom)
                return 1;
    }
    return 0;
}

static int LightHas(const BYTE *scene, const BYTE *light)
{
    BYTE *const *row = (BYTE *const *)PTRAT(light, 0x50);
    const BYTE *list = PTRAT(scene, LEAVE_LIST);
    int count = *(volatile int *)(light + 0x48), i;
    if (count <= 0 || !row)
        return 0;
    for (i = (int)U32AT(scene, LEAVE_FROM) & 255; i != ((int)U32AT(scene, LEAVE_TO) & 255); i = (i + 1) & 255)
        if (InLight(PTRAT(scene, LEAVE_RING + i * 0x18), row, count))
            return 1;
    for (i = 0; list && i < (int)U32AT(scene, LEAVE_COUNT); i++)
        if (InLight(PTRAT(list, i * 0x18), row, count))
            return 1;
    return 0;
}

/* the main thread, once a picture: the scene goes on, and who has left it is destroyed at the end */
static void SceneStep(BYTE *scene, BYTE *all)
{
    static int told;
    BYTE *light = PTRAT(GAME(LIGHT), 0);
    if (g_hurried && GetTickCount() - g_hurried > 1000)
    {
        g_hurried = 0;
        Hurry(light, 0);
    }
    __try
    {
        if (light && *(volatile int *)(light + 0x48) > 0 && LightHas(scene, light))
        {
            DWORD began = GetTickCount();
            Hurry(light, 1);
            while (*(volatile int *)(light + 0x48) > 0 && GetTickCount() - began < NO_LONGER)
                Sleep(1);
            Hurry(light, 0);
            if (told++ < 12)
                Log("mend who leaves waited for the light ms=%lu%s", GetTickCount() - began, *(volatile int *)(light + 0x48) > 0 ? " in vain" : "");
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("mend fault leaves");
    }
    g_scene_step(scene, all);
}

/* neither he nor what hangs on him is in the physics any more; 1 - one of them was said to be */
static int OutOfPhysics(BYTE *node, int deep)
{
    int i, last = (int)U32AT(node, HANGS), was = (U32AT(node, 8) & IN_PHYSICS) != 0;
    U32AT(node, 8) &= ~IN_PHYSICS;
    for (i = 0; i <= last && deep < 32; i++)
        was |= OutOfPhysics(PTRAT(PTRAT(node, HANGS + 8), i * 8), deep + 1);
    return was;
}

/* the last step of the scene of a level that is taken apart (FUN_10007d4a0): the rows of the physics are empty already */
static void LastStep(BYTE *scene, BYTE *all)
{
    static int said;
    BYTE *list = PTRAT(scene, LEAVE_LIST);
    int i, n = 0, left;
    __try
    {
        for (i = (int)U32AT(scene, LEAVE_FROM) & 255; i != ((int)U32AT(scene, LEAVE_TO) & 255); i = (i + 1) & 255)
            if (U32AT(scene, LEAVE_RING + i * 0x18 + LEAVE_HOW) == 1)
                n += OutOfPhysics(PTRAT(scene, LEAVE_RING + i * 0x18), 0);
        for (i = 0; list && i < (int)U32AT(scene, LEAVE_COUNT); i++)
            if (U32AT(list, i * 0x18 + LEAVE_HOW) == 1)
                n += OutOfPhysics(PTRAT(list, i * 0x18), 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("mend fault last step");
    }
    SceneStep(scene, all);
    left = (int)U32AT(scene, LEAVE_COUNT);
    /* (whoever is there all the same goes with the level: the next one is not to ask for him) */
    if (left > 0)
        U32AT(scene, LEAVE_COUNT) = 0;
    if ((n > 0 || left > 0) && said++ < 40)
        Log("mend a level went with %d who were leaving it%s", n, left > 0 ? ", not all of them destroyed" : "");
}

typedef void (*AnotherFn)(void *name, __int64 b, __int64 c);
typedef void (*EndsFn)(void);
static volatile AnotherFn g_another;
static volatile EndsFn g_ends;

/* 1 — it has something in its hands, or somebody has asked for clothes, a character, a thing; or the light is being found */
static int Works(const BYTE *worker)
{
    static const DWORD Asked[] = {0x5B3A60, 0x5B39C0, 0x5B3A00};
    const BYTE *light = PTRAT(GAME(LIGHT), 0);
    int i;
    if (light && (!(*(volatile DWORD *)(light + 0x58) & 2) || *(volatile DWORD *)(light + 0x48)))
        return 1;
    for (i = 0; i < 3; i++)
        if (*(volatile int *)GAME(Asked[i]) != *(volatile int *)GAME(Asked[i] + 4))
            return 1;
    return U32AT(worker, 0x28) >= 8 && (*(volatile DWORD *)(worker + 0x28) & 0x30) != 0x10;
}

/* what the main thread does once a frame with the work that is done: it puts the clothes on, and paints the pictures of people */
static void Done(void)
{
    ((char (*)(void))GAME(0x25ACD0))();
    ((char (*)(void))GAME(0x1E5EA0))();
}

/* the level is about to go: in the main thread, the world stands still, the screen is black */
static void Settle(void)
{
    BYTE *worker = PTRAT(GAME(WORKER), 0), *light = PTRAT(GAME(LIGHT), 0);
    DWORD began = GetTickCount(), took;
    int waiting;
    if (!worker)
        return;
    waiting = (int)U32AT(worker, 0x50) - (int)U32AT(worker, 0x60);
    U32AT(worker, 0x50) = 0;
    Hurry(light, 1);
    Hurry(worker, 1);
    __try
    {
        /* (not for ever: what would not end is left as the game leaves it) */
        while (Works(worker) && GetTickCount() - began < NO_LONGER)
        {
            Done();
            Sleep(1);
        }
        Done();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("mend fault settle");
    }
    Hurry(light, 0);
    Hurry(worker, 0);
    took = GetTickCount() - began;
    if (took > 15 || waiting > 0)
        Log("mend level goes: %d not dressed yet, waited ms=%lu%s", max(waiting, 0), took, Works(worker) ? " in vain" : "");
}

/* The thread of the steps comes by here after every step, and every 11 ms while the world is to stand. How often it has while it was to stand; who it is */
#define PAUSES 0x499860
static const Site Steps[] = {
    {"StepIsOver", 0x8C0D0, 24, "80 C6 80 59 01 00 00 00 E8 83 FB FF FF 80 3D 6C E2 40 00 00 75 0E 48 8D"},
    {"Stands", 0x8BD10, 24, "EB 6A 66 0F 1F 44 00 00 E8 43 FF FF FF 8B 05 0D 05 41 00 67 8D 58 FF 85"},
    {"ComesBy", 0x8BC60, 24, "31 D2 EB 6B 0F 1F 40 00 48 8B 0D D1 05 41 00 48 63 C2 48 8B 04 C1 48 8B"},
};
#define GAME_SLEEPS 0x5BF8DC    /* the pointer to what lets a thread of the game sleep */
typedef VOID (WINAPI *SleepFn)(DWORD ms);
static SleepFn g_sleep;
static volatile LONG g_stood;
static volatile DWORD g_steps;
static int g_counts;

static void LastJobs(void);
static void WaysLookedOver(void);

static void ComesBy(void)
{
    g_steps = GetCurrentThreadId();
    WaysLookedOver();
    if (*(volatile LONG *)GAME(PAUSES) > 0)
    {
        LastJobs();
        InterlockedIncrement(&g_stood);
    }
    ((void (*)(void))GAME(0x8BC60))();
}

void WorldStands(void)
{
    LONG was = g_stood;
    DWORD began = GetTickCount(), took;
    static volatile LONG said;
    if (!g_counts || *(volatile LONG *)GAME(PAUSES) < 1 || GetCurrentThreadId() == g_steps)
    {
        Sleep(13);
        return;
    }
    /* (not for ever: a thread that is not there does not come by; on a busy computer it has taken half a second: SEEN) */
    while (g_stood - was < 2 && GetTickCount() - began < (g_steps ? 3000u : 700u))
        Sleep(1);
    took = GetTickCount() - began;
    if (took > 40 && InterlockedIncrement(&said) <= 20)
        Log("mend the step of the world took ms=%lu%s", took, g_stood - was < 2 ? " in vain" : "");
}

/* where the main thread waits for the thread of the light, asking again and again (FUN_1001f22d0): what comes after the call */
#define WAITS_FOR_LIGHT 0x1F22E7

static VOID WINAPI GameSleeps(DWORD ms)
{
    if (ms == 13)
        WorldStands();
    else if (!ms && (BYTE *)_ReturnAddress() == GAME(WAITS_FOR_LIGHT))
    {
        BYTE *light = PTRAT(GAME(LIGHT), 0);
        Hurry(light, 1);
        g_sleep(1);
        Hurry(light, 0);
    }
    else
        g_sleep(ms);
}

static int StepsStart(void)
{
    void **at = (void **)GAME(GAME_SLEEPS);
    DWORD old;
    g_sleep = (SleepFn)*at;
    if ((FARPROC)g_sleep != GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "Sleep"))
        return 0;
    if (!Lead(0x8C0D8, 0x8BC60, (void *)ComesBy) || !Lead(0x8BD18, 0x8BC60, (void *)ComesBy))
        return 0;
    g_counts = 1;
    if (!VirtualProtect(at, 8, PAGE_READWRITE, &old))
        return 0;
    InterlockedExchangePointer(at, (void *)GameSleeps);
    VirtualProtect(at, 8, old, &old);
    return 1;
}

/* the row: where it begins, where it ends, the places, its lock */
#define JOBS 128
typedef struct { DWORD first, end; struct { JobFn fn; void *data; } job[JOBS]; BYTE *lock; } Row;
typedef void (*RowFn)(Row *row);
static volatile RowFn g_jobs;

static void Locked(Row *row, int on)
{
    if (row->lock)
        ((void (*)(BYTE *))GAME(on ? 0x1A410 : 0x1A430))(row->lock);
}

/* a place becomes free: those before it move up, the row begins one place later (whoever adds to it only writes at its end) */
static void Off(Row *row, DWORD at)
{
    Locked(row, 1);
    for (; at != row->first; at = (at - 1) & (JOBS - 1))
        row->job[at] = row->job[(at - 1) & (JOBS - 1)];
    row->first = (row->first + 1) & (JOBS - 1);
    Locked(row, 0);
}

/* The jobs of the thread of the worlds are done before a step, and what they ask of the world goes to the one stepped last (0x49B940: only FUN_10008bce0 sets it, right before a step). In a level that has not made a
   step yet that is the world of the level before, and it is gone (SEEN: whoever was put onto his floor there met a fault at 0x150903). So one of those there are is set, and what goes with it, as that thread does */
#define STEPPED 0x49B940
#define WORLDS 0x49C230         /* how many, +0x10 their list */
static void WorldOfJobs(void)
{
    int n = (int)U32AT(GAME(WORLDS), 0), i;
    BYTE **all = (BYTE **)PTRAT(GAME(WORLDS), 0x10), *now = PTRAT(GAME(STEPPED), 0), *to;
    if (!now || n < 1 || n > 64 || !all)
        return;
    for (i = 0; i < n; i++)
        if (all[i] == now)
            return;
    if ((to = all[0]) == NULL || !PTRAT(to, 0x48))
        return;
    PTRAT(GAME(0x49B950), 0) = PTRAT(to, 0x48);
    PTRAT(GAME(0x4EEBD0), 0) = PTRAT(PTRAT(to, 0x48), 0x1DF0);
    PTRAT(GAME(STEPPED), 0) = to;
}

static DWORD g_main;             /* the main thread */
/* 1 — the way into another level, or the end of a game, has begun; 2 — the jobs before it are done, the level is being taken apart. In which thread */
static volatile LONG g_goes;
static DWORD g_goes_in;
int LevelGoes(void) { return g_goes != 0; }

/* What the thread of the world has still to do as a level goes. Its row is emptied only while the world does not stand, and the last jobs of the main thread may ask it for something after that: a weapon into somebody's
   hand, a thing to be let go. Till 0.9.84 that was done in the first step of the next level, with bodies that were no more. SEEN: a guest's game ended as he came in (0x1558CD): a friend had been given his weapon in
   the last moment of the level before. So it is done while all of it is there, by the thread whose work it is, and then what that asks of the main thread. The game's own alone: those of the kit go round for ever, and
   ask for themselves whether there is a level */
enum { EMPTY_NOT, EMPTY_ASKED, EMPTY_GOES, EMPTY_DONE };
static volatile LONG g_empties;

static int OfTheGame(Row *row, int only_look)
{
    DWORD at = row->first;
    int left = (int)((row->end - at) & (JOBS - 1)), n = 0;
    for (; left > 0; left--, at = (at + 1) & (JOBS - 1))
    {
        JobFn fn;
        void *data;
        int over = 1;
        Locked(row, 1);
        fn = row->job[at].fn;
        data = row->job[at].data;
        Locked(row, 0);
        if ((BYTE *)fn < GAME(0x1000) || (BYTE *)fn >= GAME(0x2AA000))
            continue;
        n++;
        if (only_look)
            continue;
        __try
        {
            over = !fn(data);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("mend fault a last job %llX", (unsigned long long)((BYTE *)fn - GAME(0)));
        }
        if (over)
            Off(row, at);
    }
    return n;
}

/* the thread of the steps, while the world stands */
static void LastJobs(void)
{
    if (InterlockedCompareExchange(&g_empties, EMPTY_GOES, EMPTY_ASKED) != EMPTY_ASKED)
        return;
    WorldOfJobs();
    OfTheGame((Row *)GAME(SIM_QUEUE), 0);
    InterlockedExchange(&g_empties, EMPTY_DONE);
}

/* the main thread, in the last moment of a level */
static void Empties(void)
{
    int round, worlds = 0, own = 0;
    for (round = 0; round < 6; round++)
    {
        int n = g_counts && g_steps ? OfTheGame((Row *)GAME(SIM_QUEUE), 1) : 0, m;
        if (n)
        {
            DWORD began = GetTickCount();
            InterlockedExchange(&g_empties, EMPTY_ASKED);
            /* (not for ever: a thread that does not come by is not there) */
            while (g_empties != EMPTY_DONE && GetTickCount() - began < 3000)
                Sleep(1);
            /* (one that is in the middle of it is waited for) */
            while (InterlockedCompareExchange(&g_empties, EMPTY_NOT, EMPTY_ASKED) == EMPTY_GOES && GetTickCount() - began < NO_LONGER)
                Sleep(1);
            worlds += n;
        }
        m = OfTheGame((Row *)GAME(MAIN_QUEUE), 0);
        own += m;
        if (!n && !m)
            break;
    }
    if (worlds || own)
        Log("mend last jobs: %d of the world, %d of the main thread", worlds, own);
}

/* in the place of FUN_10001ac10: those that are there now, each off the row when it is over (whoever has asked for it may be waiting for that) — or when it has ended in an exception */
static void JobsDone(Row *row)
{
    DWORD at = row->first;
    int left = (int)((row->end - at) & (JOBS - 1));
    if (row == (Row *)GAME(SIM_QUEUE))
        WorldOfJobs();
    for (; left > 0; left--, at = (at + 1) & (JOBS - 1))
    {
        JobFn fn;
        void *data;
        int over = 1;
        Locked(row, 1);
        fn = row->job[at].fn;
        data = row->job[at].data;
        Locked(row, 0);
        __try
        {
            over = !fn(data);
        }
        __finally
        {
            if (over)
                Off(row, at);
        }
    }
    if (row == (Row *)GAME(MAIN_QUEUE))
        g_main = GetCurrentThreadId();
    if (g_goes == 1 && row == (Row *)GAME(MAIN_QUEUE) && GetCurrentThreadId() == g_goes_in)
    {
        g_goes = 2;
        NetLevelGoes(0);
        Settle();
        Empties();
        Settle();
        NetLevelGoes(1);
    }
}

/* The world of a level that is taken apart stands: the number of pauses is 1 at least. (The game sees to it «if there is none» and has counted them all itself; but in a game together the pause of an open menu is taken
   away, and the menu takes its own back when it is shut: there may be none, or one less than none) */
static void Stands(void)
{
    volatile LONG *pauses = (volatile LONG *)GAME(PAUSES);
    if (*pauses < 1)
    {
        Log("mend the world was still going, pauses %ld", *pauses);
        *pauses = 1;
    }
}

/* (either place is taken a moment before it is known what stood there) */
static void ToAnother(void *name, __int64 b, __int64 c)
{
    while (!g_another)
        Sleep(0);
    g_goes_in = GetCurrentThreadId();
    g_goes = 1;
    Stands();
    __try
    {
        Settle();
        g_another(name, b, c);
    }
    __finally
    {
        g_goes = 0;
    }
}

static void GameEnds(void)
{
    while (!g_ends)
        Sleep(0);
    g_goes_in = GetCurrentThreadId();
    g_goes = 1;
    Stands();
    __try
    {
        Settle();
        /* (what is to be done with them in the main thread, too: on the way into another level the game does it itself) */
        WorldStands();
        ((void (*)(void *))GAME(0x1AC10))(GAME(MAIN_QUEUE));
        g_ends();
    }
    __finally
    {
        g_goes = 0;
    }
}

/* the pointer of the writer of messages is set once, as the game begins; the second place is one that calls it: both name it by its distance, so it stands where it is looked for */
#define WRITER 0x2AB6B0
static const Site Reports[] = {
    {"WriterIsSet", 0x26D6F, 7, "48 89 05 3A 49 28 00"},
    {"PivotSays", 0x15E1AA, 6, "FF 15 00 D5 14 00"},
};
typedef void (*WriterFn)(int kind, const char *title, const char *text);
static WriterFn g_writer;

static void Writer(int kind, const char *title, const char *text)
{
    static volatile LONG count;
    if (kind == 4 && text && (!strncmp(text, "Excessive ", 10) || !strncmp(text, "Invalid constraint", 18) || !strncmp(text, "Error processing audio", 22)))
    {
        if (InterlockedIncrement(&count) <= 20)
            Log("game: %s", text);
        return;
    }
    g_writer(kind, title, text);
}

static int WriterStart(void)
{
    WriterFn now = (WriterFn)PTRAT(GAME(WRITER), 0);
    /* (till the game has set its own there is one that does nothing) */
    if ((BYTE *)now == GAME(0x187F0))
        return 0;
    g_writer = now;
    PTRAT(GAME(WRITER), 0) = (BYTE *)Writer;
    return 1;
}

static const Site Sounds[] = {
    {"SoundsGo", 0xCEE30, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 75 C0 48 89 4D F8 48 89 C8"},
    {"SoundEnds", 0xCD690, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E8 48 89 4D F8 48 89 CA 48 8D 05 55"},
    {"SilentLevel", 0xCE7B0, 24, "53 48 8D 64 24 E0 48 89 CB 48 83 BB 80 00 00 00 00 74 0D 48 8D 8B 80 00"},
    {"LevelSounds", 0xCE830, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 5D 88 48 89 7D 90 48 89 75 98"},
};
typedef void (*SoundsFn)(void *of);
typedef void (*LevelSoundsFn)(BYTE *mixer, const char *name, float loud);
static volatile SoundsFn g_sounds_go, g_sound_ends, g_level_silent;
static volatile LevelSoundsFn g_level_sounds;
static CRITICAL_SECTION g_sounds;

/* (one thread may come in again: the round of the sounds ends some of them itself) */
static void One(volatile SoundsFn *what, void *of)
{
    while (!*what)
        Sleep(0);
    EnterCriticalSection(&g_sounds);
    __try
    {
        (*what)(of);
    }
    __finally
    {
        LeaveCriticalSection(&g_sounds);
    }
}

static void SoundsGo(void *mixer) { One(&g_sounds_go, mixer); }
static void SoundEnds(void *channel) { One(&g_sound_ends, channel); }
static void LevelSilent(void *mixer) { One(&g_level_silent, mixer); }

static void LevelSounds(BYTE *mixer, const char *name, float loud)
{
    while (!g_level_sounds)
        Sleep(0);
    EnterCriticalSection(&g_sounds);
    __try
    {
        g_level_sounds(mixer, name, loud);
    }
    __finally
    {
        LeaveCriticalSection(&g_sounds);
    }
}

static int SoundsStart(void)
{
    InitializeCriticalSection(&g_sounds);
    g_sound_ends = (SoundsFn)Detour(0xCD690, 9, (void *)SoundEnds);
    g_level_silent = (SoundsFn)Detour(0xCE7B0, 6, (void *)LevelSilent);
    g_level_sounds = (LevelSoundsFn)Detour(0xCE830, 12, (void *)LevelSounds);
    g_sounds_go = (SoundsFn)Detour(0xCEE30, 9, (void *)SoundsGo);
    return g_sounds_go && g_sound_ends && g_level_silent && g_level_sounds;
}

static const Site Arrival[] = {
    {"Arrives", 0x120420, 24, "53 56 48 8D 64 24 C8 48 89 CB C7 43 7C 00 00 00 00 48 83 3D 27 04 3D 00"},
    {"HasSounds", 0x14F070, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 8B 83 20 09 00 00 67 8D 70 FF 85 F6 7C"},
};
typedef char (*ArrivesFn)(BYTE *about);
static volatile ArrivesFn g_arrives;

static char Arrives(BYTE *about)
{
    BYTE *me = PTRAT(GAME(PLAYER), 0), *held[2] = {NULL, NULL};
    int senseless = me && U32AT(me, 0xDF4) == 0xA00, whole = senseless && (int)U32AT(me, 0x920) > 0, i;
    char done;
    while (!g_arrives)
        Sleep(0);
    for (i = 0; whole && i < 2; i++)
        held[i] = PTRAT(me, 0x938 + 8 * i), PTRAT(me, 0x938 + 8 * i) = NULL;
    done = g_arrives(about);
    for (i = 0; whole && i < 2; i++)
        PTRAT(me, 0x938 + 8 * i) = held[i];
    if (senseless)
    {
        ((void (*)(BYTE *))GAME(0x14F070))(me);
        Log("mend came senseless, hands=%d whole=%d", (int)U32AT(me, 0x920), whole);
    }
    return done;
}

static const Site Clouds[] = {{"CloudPicture", 0xF5C20, 24, "53 56 48 8D A4 24 58 FF FF FF 66 0F 7F B4 24 90 00 00 00 48 89 4C 24 28"}};
typedef void (*CloudFn)(BYTE *cloud, float since);
static volatile CloudFn g_cloud;

static void CloudPicture(BYTE *cloud, float since)
{
    while (!g_cloud)
        Sleep(0);
    if (since < 0)
    {
        /* (its colours: how many, then they; so many steps lives a particle of it) */
        const BYTE *colours = PTRAT(cloud, 0x150);
        float least = colours && colours[0] && (int)U32AT(cloud, 0x114) > 0 ? -0.99f * (int)U32AT(cloud, 0x114) / colours[0] : 0;
        since = max(since, least);
    }
    g_cloud(cloud, since);
}

static const Site Grass[] = {{"GroundGoes", 0x1B78F0, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 D8 48 89 CB 8B 43 70 67 8D 70 FF"}};
#define DELETE_BUFFERS 0x498BC0     /* glDeleteBuffers in the game's table */
#define BLOCKS 0x70                 /* of a ground: how many blocks, +8 their list */
#define GRASS_BUFFER 0x1FAB8
#define GRASS_ELSE 0x1FAC0
typedef void (*GroundFn)(BYTE *ground);
static volatile GroundFn g_ground_goes;

/* in the thread that draws */
static void GroundGoes(BYTE *ground)
{
    void (APIENTRY *give)(int, const DWORD *) = *(void (APIENTRY **)(int, const DWORD *))GAME(DELETE_BUFFERS);
    int n = (int)U32AT(ground, BLOCKS), i;
    BYTE **blocks = (BYTE **)PTRAT(ground, BLOCKS + 8);
    while (!g_ground_goes)
        Sleep(0);
    for (i = 0; give && blocks && i < n; i++)
        if (blocks[i] && U32AT(blocks[i], GRASS_BUFFER) && !PTRAT(blocks[i], GRASS_ELSE))
        {
            give(1, &U32AT(blocks[i], GRASS_BUFFER));
            U32AT(blocks[i], GRASS_BUFFER) = 0;
        }
    g_ground_goes(ground);
}

extern IMAGE_DOS_HEADER __ImageBase;
#define GAME_CODE 0x2AA000
__declspec(thread) int g_guess;

static const Site Bodies[] = {{"IntoPhysics", 0x80510, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D A8 48 89 4D F0 48 89 55 F8"}};
typedef void (*IntoFn)(BYTE *space, BYTE *thing);
static volatile IntoFn g_into;

/* in the place of FUN_100080510, in the thread of the steps (now and then in the main one): a thing of the scene and, one by one, by this same way, all that hangs on it */
static void IntoPhysics(BYTE *space, BYTE *thing)
{
    static __declspec(thread) BYTE *on;     /* what this one hangs on */
    static volatile LONG said;
    BYTE *was = on;
    int left_out = !thing;
    while (!g_into)
        Sleep(0);
    if (thing)
    {
        on = thing;
        __try
        {
            g_into(space, thing);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            left_out = 1;
        }
        on = was;
    }
    if (left_out && InterlockedIncrement(&said) <= 12)
        __try
        {
            Log("mend a thing without a body: %p of %p, kind %X, so many hang on that %d", thing, was, was ? U32AT(was, 8) : 0, was ? (int)U32AT(was, 0x118) + 1 : 0);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("mend a thing without a body: %p of %p", thing, was);
        }
}

/* the rows of the bodies and of the cloth, and whoever goes through them for a picture */
#define ROWS_LOCK 0x49C1F0          /* where its lock is: +8 the critical section of Windows; 0 — there has been no world yet */
static const Site Rows[] = {
    {"BodyInto", 0x7F440, 24, "55 48 89 E5 48 8D 64 24 80 48 89 5D B8 48 89 4D F0 48 89 55 F8 48 C7 45"},
    {"ClothInto", 0x80410, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 48 89 D6 83 83 80 00 00 00 01 48 63 83"},
    {"Shown", 0x8B850, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 C0 66 0F 7F 74 24 30 49 89"},
    {"ShownAt", 0x8B400, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 D0 66 0F 7F 74 24 20 49 89"},
};
typedef char (*ShownFn)(BYTE *world);
typedef void (*ShownAtFn)(BYTE *world, DWORD time, float part);
static volatile IntoFn g_body_into, g_cloth_into;
static volatile ShownFn g_shown;
static volatile ShownAtFn g_shown_at;

static CRITICAL_SECTION *RowsLock(void)
{
    BYTE *lock = PTRAT(GAME(ROWS_LOCK), 0);
    return lock ? (CRITICAL_SECTION *)(lock + 8) : NULL;
}

static void IntoRow(IntoFn into, BYTE *space, BYTE *what)
{
    CRITICAL_SECTION *lock = RowsLock();
    if (lock)
        EnterCriticalSection(lock);
    __try
    {
        into(space, what);
    }
    __finally
    {
        if (lock)
            LeaveCriticalSection(lock);
    }
}

/* the rows of a space: how many there are, +8 their list; a body knows its place in it */
#define BODIES 0x60
#define CLOTHS 0x80
#define PLACE 0x48
static int HasPlace(const BYTE *space, const BYTE *body)
{
    BYTE *const *row = (BYTE *const *)PTRAT(space, BODIES + 8);
    int at = *(const short *)(body + PLACE);
    return row && at >= 0 && at < (int)U32AT(space, BODIES) && row[at] == body;
}

static int HasPlaceCloth(const BYTE *space, const BYTE *cloth)
{
    BYTE *const *row = (BYTE *const *)PTRAT(space, CLOTHS + 8);
    int i, n = (int)U32AT(space, CLOTHS);
    for (i = 0; row && i < n; i++)
        if (row[i] == cloth)
            return 1;
    return 0;
}

static void SaysTwice(const BYTE *what)
{
    static volatile LONG said;
    const BYTE *node = PTRAT(what, 0x18);
    if (node && InterlockedIncrement(&said) <= 24)
        Log("mend %.15s is in the physics already", node + 0x140);
}

/* in the place of FUN_10007f440 and of FUN_100080410 */
static void BodyInto(BYTE *space, BYTE *body)
{
    while (!g_body_into)
        Sleep(0);
    if (HasPlace(space, body))
        SaysTwice(body);
    else
        IntoRow(g_body_into, space, body);
}

static void ClothInto(BYTE *space, BYTE *cloth)
{
    while (!g_cloth_into)
        Sleep(0);
    if (HasPlaceCloth(space, cloth))
        SaysTwice(cloth);
    else
        IntoRow(g_cloth_into, space, cloth);
}

/* how many times this thread has it */
static int Holds(const CRITICAL_SECTION *lock)
{
    return lock && (DWORD)(ULONG_PTR)lock->OwningThread == GetCurrentThreadId() ? lock->RecursionCount : 0;
}

static void HalfShown(CRITICAL_SECTION *lock, int had)
{
    static volatile LONG said;
    while (Holds(lock) > had)
        LeaveCriticalSection(lock);
    if (InterlockedIncrement(&said) <= 5)
        Log("mend a picture without all of its bodies");
}

/* in the place of FUN_10008b850 and of FUN_10008b400, in the main thread: all bodies are put where they are at the moment of the picture */
static char Shown(BYTE *world)
{
    CRITICAL_SECTION *lock = RowsLock();
    int had = Holds(lock);
    char done = 1;
    while (!g_shown)
        Sleep(0);
    __try
    {
        done = g_shown(world);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        HalfShown(lock, had);
    }
    return done;
}

static void ShownAt(BYTE *world, DWORD time, float part)
{
    CRITICAL_SECTION *lock = RowsLock();
    int had = Holds(lock);
    while (!g_shown_at)
        Sleep(0);
    __try
    {
        g_shown_at(world, time, part);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        HalfShown(lock, had);
    }
}

static int RowsStart(void)
{
    g_body_into = (IntoFn)Detour(0x7F440, 9, (void *)BodyInto);
    g_cloth_into = (IntoFn)Detour(0x80410, 8, (void *)ClothInto);
    g_shown = (ShownFn)Detour(0x8B850, 7, (void *)Shown);
    g_shown_at = (ShownAtFn)Detour(0x8B400, 7, (void *)ShownAt);
    return g_body_into && g_cloth_into && g_shown && g_shown_at;
}

/* the spaces of the physics as a level goes */
#define NEW_LOCK 0x49C1E0           /* where the lock of the lists of new things is; 0 — there has been no world yet */
#define NEW_THINGS 0x50             /* of a space: how many things wait for the thread of the steps, +8 their list */
#define SPACES 0x90                 /* of a world of the physics: how many spaces, +8 their list */
static const Site Spaces[] = {
    {"SpaceGoes", 0x87D60, 24, "53 48 8D 64 24 D0 48 89 CB C7 43 60 00 00 00 00 48 C7 44 24 20 00 00 00"},
    {"AllGo", 0x8BC40, 24, "48 89 D9 E8 28 7B FF FF 81 A3 F8 00 00 00 FF FF FD FF 66 90 90 48 8D 64"},
    {"NewThings", 0x7F990, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 44 89 C7 48 8B 0D 38 C8 41 00"},
    {"FreeMem", 0xEDD0, 24, "48 8D 64 24 D8 FF 15 45 C7 29 00 90 48 8D 64 24 28 C3 00 00 00 00 00 00"},
};
typedef void (*SpaceFn)(BYTE *space);
static volatile SpaceFn g_space_goes;

/* in the place of FUN_100087d60: a space of a level that goes, or one that ends itself, forgets all it has */
static void SpaceGoes(BYTE *space)
{
    static volatile LONG said;
    BYTE *lock = PTRAT(GAME(NEW_LOCK), 0);
    CRITICAL_SECTION *rows = RowsLock();
    int left;
    while (!g_space_goes)
        Sleep(0);
    if (rows)
        EnterCriticalSection(rows);
    __try
    {
        g_space_goes(space);
    }
    __finally
    {
        if (rows)
            LeaveCriticalSection(rows);
    }
    if (lock)
        EnterCriticalSection((CRITICAL_SECTION *)(lock + 8));
    left = (int)U32AT(space, NEW_THINGS);
    if (left > 0)
    {
        ((void (*)(BYTE *))GAME(0xEDD0))(PTRAT(space, NEW_THINGS + 8));
        PTRAT(space, NEW_THINGS + 8) = NULL;
    }
    U32AT(space, NEW_THINGS) = 0;
    if (lock)
        LeaveCriticalSection((CRITICAL_SECTION *)(lock + 8));
    if (left > 0 && InterlockedIncrement(&said) <= 40)
        Log("mend a level went with %d things on their way into the physics", left);
}

/* in the place of FUN_100083770 at the end of a round of the thread of the steps that has found the word for the whole level */
static void AllGo(BYTE *world)
{
    BYTE **all = (BYTE **)PTRAT(world, SPACES + 8);
    int n = (int)U32AT(world, SPACES), i;
    for (i = 0; all && i < n; i++)
        if (all[i])
            SpaceGoes(all[i]);
    ((void (*)(BYTE *))GAME(0x83770))(world);
}

static int SpacesStart(void)
{
    g_space_goes = (SpaceFn)Detour(0x87D60, 9, (void *)SpaceGoes);
    return g_space_goes && Lead(0x8BC43, 0x83770, (void *)AllGo);
}

/* the map of the ways */
#define WAYS 0x328                  /* of the scene: its map */
#define LOOKED_OVER 0x49C200        /* the map that is to be looked over after this step; 0 — it has been */
#define MARKS 0xC8                  /* of the map: how many pieces are marked, +4 how many the list has room for, +8 the list, four numbers for each */
#define MARKED_BY_HAND 0xD8         /* ... and sixteen more in a ring, for what the hand puts down: how far they have been taken over, +4 how far there are any */
#define ALL_OF_IT 0x1E0             /* ... so many rounds till the whole map is looked over; 0 — only what is marked */
static const Site Ways[] = {
    {"MapOfWays", 0xCB000, 24, "53 48 8D 64 24 E0 48 89 CB 48 83 BB 28 03 00 00 00 74 3F 48 8B 93 28 03"},
    {"ForgetsMarks", 0xC2F98, 24, "00 00 C7 80 C8 00 00 00 00 00 00 00 48 89 C1 E8 34 7F 00 00 90 48 8D 64"},
    {"LookedOver", 0x8C07D, 24, "48 83 3D 7B 01 41 00 00 74 46 48 8B 0D 72 01 41 00 48 8B 05 6B 01 41 00"},
    {"ByHand", 0xC36D8, 24, "4C 89 C7 44 8B A3 DC 00 00 00 49 63 C4 48 83 C0 01 48 99 B9 10 00 00 00"},
    {"AllOfIt", 0xC3888, 24, "8C 24 80 00 00 00 48 89 C8 83 B8 E0 01 00 00 00 0F 8E A9 01 00 00 48 8B"},
    {"LookOver", 0xC3860, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 20 FF FF FF 66 0F 7F B4 24"},
};
typedef void (*MapFn)(BYTE *scene);
static volatile MapFn g_map_of_ways, g_look_over;
static int g_ways;
static volatile DWORD g_all_due;    /* when the whole map is to be looked over; 0 — it need not be */

/* in the place of FUN_1000cb000, in the main thread, the last thing as a level is read: its map of the ways is made */
static void MapOfWays(BYTE *scene)
{
    BYTE *lock = PTRAT(GAME(NEW_LOCK), 0), *map;
    while (!g_map_of_ways)
        Sleep(0);
    if (lock)
        EnterCriticalSection((CRITICAL_SECTION *)(lock + 8));
    __try
    {
        g_map_of_ways(scene);
        g_all_due = 0;
        map = PTRAT(scene, WAYS);
        if (map)
            U32AT(map, MARKED_BY_HAND) = U32AT(map, MARKED_BY_HAND + 4);
    }
    __finally
    {
        if (lock)
            LeaveCriticalSection((CRITICAL_SECTION *)(lock + 8));
    }
}

/* a mark (from here to there) within a map of so many cells, as the game cuts it off when it makes one; 0 — nothing of it is in the map */
static int WithinMap(int *mark, int across, int down)
{
    mark[0] = max(mark[0], 3);
    mark[1] = max(mark[1], 3);
    mark[2] = min(mark[2], across - 4);
    mark[3] = min(mark[3], down - 4);
    return mark[0] <= mark[2] && mark[1] <= mark[3];
}

/* in the place of FUN_1000c3860, the thread of the steps: the marked pieces of the map are looked over */
static void LookOver(BYTE *map)
{
    static const int None[4] = {3, 3, 2, 2};
    static volatile LONG said;
    int *marks = (int *)PTRAT(map, MARKS + 8), many = (int)U32AT(map, MARKS), across = (int)U32AT(map, 0x10), down = (int)U32AT(map, 0x14), i, out = 0;
    while (!g_look_over)
        Sleep(0);
    for (i = 0; marks && i < many; i++)
        if (marks[i * 4 + 2] > across - 4 || marks[i * 4 + 3] > down - 4)
        {
            out++;
            if (!WithinMap(marks + i * 4, across, down))
                memcpy(marks + i * 4, None, sizeof None);
        }
    for (i = (int)U32AT(map, MARKED_BY_HAND) & 15; i != ((int)U32AT(map, MARKED_BY_HAND + 4) & 15); i = (i + 1) & 15)
    {
        int *mark = (int *)(map + 0xE0) + i * 4;
        if (mark[2] > across - 4 || mark[3] > down - 4)
        {
            out++;
            if (!WithinMap(mark, across, down))
                memcpy(mark, None, sizeof None);
        }
    }
    if (out && InterlockedIncrement(&said) <= 12)
        Log("mend %d marks outside the map of the ways, %d x %d", out, across, down);
    g_look_over(map);
}

/* the thread of the steps, right after a step: a map that is still to be looked over has ended in an exception */
static void WaysLookedOver(void)
{
    static const DWORD Later_[] = {0, 1000, 10000, 60000};
    static volatile LONG said;
    static BYTE *of;                /* the map that did, when last, how often lately */
    static DWORD last;
    static int often;
    BYTE *map = g_ways ? PTRAT(GAME(LOOKED_OVER), 0) : NULL;
    DWORD now = GetTickCount();
    __try
    {
        if (map)
        {
            const int *first = (const int *)PTRAT(map, MARKS + 8);
            int many = (int)U32AT(map, MARKS);
            PTRAT(GAME(LOOKED_OVER), 0) = NULL;
            if (InterlockedIncrement(&said) <= 12)
                Log("mend the map of the ways: %d marks could not be looked over, the first %d %d to %d %d, the map has %d x %d", many, first && many > 0 ? first[0] : 0, first && many > 0 ? first[1] : 0,
                    first && many > 0 ? first[2] : 0, first && many > 0 ? first[3] : 0, (int)U32AT(map, 0x10), (int)U32AT(map, 0x14));
            U32AT(map, MARKS) = 0;
            U32AT(map, MARKED_BY_HAND) = U32AT(map, MARKED_BY_HAND + 4);
            often = of == map && now - last < 90000 ? min(often + 1, 3) : 0;
            of = map;
            last = now;
            g_all_due = (now + Later_[often]) | 1;
        }
        if (g_all_due && of && (int)(now - g_all_due) >= -1 && PTRAT(of, MARKS + 8) && (int)U32AT(of, MARKS + 4) > 0)
        {
            g_all_due = 0;
            U32AT(of, ALL_OF_IT) = 1;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_all_due = 0;
        Log("mend fault ways");
    }
}

static int WaysStart(void)
{
    g_map_of_ways = (MapFn)Detour(0xCB000, 9, (void *)MapOfWays);
    g_look_over = (MapFn)Detour(0xC3860, 11, (void *)LookOver);
    g_ways = g_map_of_ways && g_look_over;
    return g_ways;
}

/* what hangs on what */
#define HANGS_ON 0x128              /* of a node: what it hangs on */
static const Site Tree[] = {
    {"Hang", 0x50170, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 8B 86 28 01 00 00 48 3B 05 55"},
    {"TakeOff", 0x50230, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 45 30 E4 8B BB 18 01 00"},
    {"HangAll", 0x7D270, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E8 48 89 75 F0 48 89 CB 48 89 55 F8"},
    {"OneEnds", 0x50C15, 24, "48 89 E9 E8 E3 FD FF FF 8B 45 F8 83 E0 01 0F 85 D7 00 00 00 48 8B 45 F0"},
    {"LetsGo", 0x50A00, 24, "55 48 89 CD 48 8D 64 24 E0 48 8B 45 F0 48 8B 80 38 01 00 00 48 8D 88 B8"},
    {"HangPart", 0x148280, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 D0 49 89 CF 48 89 54 24 28"},
    {"OffParent", 0x50950, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 83 28 01 00 00 8B B8 18 01 00 00"},
};
typedef void (*HangFn)(BYTE *on, BYTE *what);
typedef ULONG_PTR (*TakeOffFn)(BYTE *of, BYTE *what);
typedef void (*HangPartFn)(BYTE *rooms, BYTE **things, int count);
typedef void (*OffParentFn)(BYTE *what);
static volatile HangFn g_hang, g_hang_all;
static volatile TakeOffFn g_take_off;
static volatile HangPartFn g_hang_part;
static volatile OffParentFn g_off_parent;
static CRITICAL_SECTION g_tree;     /* (whoever has it asks for no other) */

/* in the place of FUN_100050170 */
static void Hang(BYTE *on, BYTE *what)
{
    while (!g_hang)
        Sleep(0);
    EnterCriticalSection(&g_tree);
    __try
    {
        g_hang(on, what);
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
}

/* in the place of FUN_10007d270: all things of a level that has been read */
static void HangAll(BYTE *on, BYTE *list)
{
    while (!g_hang_all)
        Sleep(0);
    EnterCriticalSection(&g_tree);
    __try
    {
        g_hang_all(on, list);
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
}

/* in the place of FUN_100148280: a part of a level that has come, each of its things to its room or to the scene */
static void HangPart(BYTE *rooms, BYTE **things, int count)
{
    while (!g_hang_part)
        Sleep(0);
    EnterCriticalSection(&g_tree);
    __try
    {
        g_hang_part(rooms, things, count);
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
}

/* in the place of FUN_100050950: off whatever it hangs on */
static void OffParent(BYTE *what)
{
    while (!g_off_parent)
        Sleep(0);
    EnterCriticalSection(&g_tree);
    __try
    {
        g_off_parent(what);
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
}

/* in the place of FUN_100050230 */
static ULONG_PTR TakeOff(BYTE *of, BYTE *what)
{
    ULONG_PTR was = 0;
    while (!g_take_off)
        Sleep(0);
    EnterCriticalSection(&g_tree);
    __try
    {
        was = g_take_off(of, what);
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
    return was;
}

/* in FUN_100050a60, where one who ends has let go of the lock of his room and is taken off what he hangs on (frame — of that function: −0x10 he, −8 how he ends; the first bit of it — he is not to be taken off): it is done
   here, and the game's own way of it is passed over */
static void OneEnds(BYTE *frame)
{
    BYTE *what = PTRAT(frame, -0x10), *on;
    ((void (*)(BYTE *))GAME(0x50A00))(frame);
    if (*(DWORD *)(frame - 8) & 1)
        return;
    EnterCriticalSection(&g_tree);
    __try
    {
        on = PTRAT(what, HANGS_ON);
        if (on)
        {
            BYTE **list = (BYTE **)PTRAT(on, HANGS + 8);
            int last = (int)U32AT(on, HANGS), i;
            for (i = 0; list && i <= last; i++)
                if (list[i] == what)
                {
                    memmove(list + i, list + i + 1, (size_t)(last - i) * 8);
                    U32AT(on, HANGS) = (DWORD)(last - 1);
                    break;
                }
        }
        *(DWORD *)(frame - 8) |= 1;
    }
    __finally
    {
        LeaveCriticalSection(&g_tree);
    }
}

static int TreeStart(void)
{
    InitializeCriticalSectionAndSpinCount(&g_tree, 2000);
    if (!Lead(0x50C18, 0x50A00, (void *)OneEnds))
        return 0;
    g_take_off = (TakeOffFn)Detour(0x50230, 5, (void *)TakeOff);
    g_hang = (HangFn)Detour(0x50170, 7, (void *)Hang);
    g_hang_all = (HangFn)Detour(0x7D270, 9, (void *)HangAll);
    g_hang_part = (HangPartFn)Detour(0x148280, 11, (void *)HangPart);
    g_off_parent = (OffParentFn)Detour(0x50950, 8, (void *)OffParent);
    return g_take_off && g_hang && g_hang_all && g_hang_part && g_off_parent;
}

/* 1 — this place in the code comes right after a call: a function called from there comes back to it */
static int AfterCall(const BYTE *at)
{
    static const BYTE Lengths[] = {2, 3, 4, 6, 7};
    int i;
    if (at[-5] == 0xE8)
        return 1;
    for (i = 0; i < 5; i++)
        if (at[-Lengths[i]] == 0xFF && (at[1 - Lengths[i]] & 0x38) == 0x10)
            return 1;
    return 0;
}

/* who called whom: the places the stack names, the nearest first, the module's own with an m before them */
static void Names(const BYTE *const *at, const BYTE *const *end, char *to, size_t size)
{
    const BYTE *mine = (const BYTE *)&__ImageBase, *game = GAME(0);
    DWORD all = ((const IMAGE_NT_HEADERS *)(mine + __ImageBase.e_lfanew))->OptionalHeader.SizeOfCode;
    size_t used = 0;
    int found = 0;
    to[0] = 0;
    for (end = min(end, at + 1500); at < end && found < 20 && used + 12 < size; at++)
    {
        int own = *at > mine + 0x1010 && *at < mine + 0x1000 + all;
        if ((own || (*at > game + 0x1010 && *at < game + GAME_CODE)) && AfterCall(*at))
        {
            used += (size_t)_snprintf_s(to + used, size - used, _TRUNCATE, own ? " m%X" : " %X", (DWORD)(*at - (own ? mine : game)));
            found++;
        }
    }
}

static void Callers(const CONTEXT *c, char *to, size_t size)
{
    Names((const BYTE *const *)(c->Rsp & ~(DWORD64)7), (const BYTE *const *)((const NT_TIB *)NtCurrentTeb())->StackBase, to, size);
}

/* what the main thread is about just now, for a fault in another one: two threads at one thing is what most of them come from */
static void MainIsAt(char *to, size_t size)
{
    static const BYTE *kept[1500];
    static volatile LONG taken;
    HANDLE main = g_main && g_main != GetCurrentThreadId() ? OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION, FALSE, g_main) : NULL;
    size_t n = 0;
    to[0] = 0;
    if (!main)
        return;
    if (!InterlockedExchange(&taken, 1))
    {
        CONTEXT c;
        MEMORY_BASIC_INFORMATION in;
        memset(&c, 0, sizeof c);
        c.ContextFlags = CONTEXT_CONTROL;
        /* (nothing here but looking and copying: it may hold any lock) */
        if (SuspendThread(main) != (DWORD)-1)
        {
            if (GetThreadContext(main, &c) && VirtualQuery((const void *)c.Rsp, &in, sizeof in) && in.State == MEM_COMMIT)
            {
                n = min(sizeof kept, (size_t)((BYTE *)in.BaseAddress + in.RegionSize - (BYTE *)(c.Rsp & ~(DWORD64)7))) / sizeof kept[0];
                memcpy((void *)kept, (const void *)(c.Rsp & ~(DWORD64)7), n * sizeof kept[0]);
            }
            ResumeThread(main);
        }
        if (n)
            Names((const BYTE *const *)kept, (const BYTE *const *)kept + n, to, size);
        InterlockedExchange(&taken, 0);
    }
    CloseHandle(main);
}

static LONG CALLBACK Caught(EXCEPTION_POINTERS *what)
{
    static volatile LONG count;
    const EXCEPTION_RECORD *r = what->ExceptionRecord;
    ULONG_PTR at = (ULONG_PTR)r->ExceptionAddress - (ULONG_PTR)GAME(0), own = (ULONG_PTR)r->ExceptionAddress - (ULONG_PTR)&__ImageBase;
    if (r->ExceptionCode == EXCEPTION_ACCESS_VIOLATION && (at < GAME_CODE || (own < 0x200000 && !g_guess)) && r->NumberParameters >= 2 && InterlockedIncrement(&count) <= 24)
    {
        char from[256], other[256];
        Callers(what->ContextRecord, from, sizeof from);
        MainIsAt(other, sizeof other);
        Log("%s fault at %X %s %llX from%s", at < GAME_CODE ? "game" : "module", (DWORD)(at < GAME_CODE ? at : own), r->ExceptionInformation[0] ? "writing" : "reading",
            (unsigned long long)r->ExceptionInformation[1], from);
        if (other[0])
            Log("%s fault, the main thread is at%s", at < GAME_CODE ? "game" : "module", other);
    }
    return EXCEPTION_CONTINUE_SEARCH;
}

/* called once from the module's thread, after all the others: they look at the same places (eck_saves.c), and these are others from here on */
void MendStart(BYTE *image)
{
    int pictures = PlacesRight(image, Pictures, sizeof Pictures / sizeof Pictures[0], "mend") && Detour(0x70E20, 6, (void *)LetPictureGo), locks, last_step = 0;
    if (pictures)
        g_unlock = (UnlockFn)Detour(0x1A430, 5, (void *)Unlock);
    locks = g_unlock != NULL;
    if (PlacesRight(image, Level, sizeof Level / sizeof Level[0], "mend"))
    {
        g_another = (AnotherFn)Detour(0x180920, 12, (void *)ToAnother);
        g_ends = (EndsFn)Detour(0x1258D0, 7, (void *)GameEnds);
        g_jobs = (RowFn)Detour(0x1AC10, 7, (void *)JobsDone);
    }
    AddVectoredExceptionHandler(1, Caught);
    if (PlacesRight(image, Lamps, 1, "mend"))
        g_lamps = (LampsFn)Detour(0x1F6160, 5, (void *)LampsOfCells);
    if (PlacesRight(image, Arrival, sizeof Arrival / sizeof Arrival[0], "mend"))
        g_arrives = (ArrivesFn)Detour(0x120420, 7, (void *)Arrives);
    if (PlacesRight(image, Clouds, 1, "mend"))
        g_cloud = (CloudFn)Detour(0xF5C20, 10, (void *)CloudPicture);
    if (PlacesRight(image, Grass, 1, "mend"))
        g_ground_goes = (GroundFn)Detour(0x1B78F0, 5, (void *)GroundGoes);
    if (PlacesRight(image, Leaves, sizeof Leaves / sizeof Leaves[0], "mend"))
    {
        g_scene_step = (SceneFn)Detour(0x5B170, 12, (void *)SceneStep);
        last_step = g_scene_step && Lead(0x7D737, 0x5B170, (void *)LastStep);
    }
    if (PlacesRight(image, Bodies, 1, "mend"))
        g_into = (IntoFn)Detour(0x80510, 12, (void *)IntoPhysics);
    Log("mend on bodies=%d rows=%d spaces=%d pictures=%d people=%d lamps=%d clouds=%d parts=%d reach=%d says=%d sounds=%d steps=%d locks=%d grass=%d leaves=%d last=%d ways=%d tree=%d", g_into != NULL,
        PlacesRight(image, Rows, sizeof Rows / sizeof Rows[0], "mend") && RowsStart(), PlacesRight(image, Spaces, sizeof Spaces / sizeof Spaces[0], "mend") && SpacesStart(), pictures, g_another != NULL && g_ends != NULL, g_lamps != NULL, g_cloud != NULL,
        PlacesRight(image, Parts, 1, "mend") && Detour(0x103A90, 5, (void *)PartOfRecord) != NULL,
        PlacesRight(image, Reach, sizeof Reach / sizeof Reach[0], "mend") && ReachStart(), PlacesRight(image, Reports, sizeof Reports / sizeof Reports[0], "mend") && WriterStart(),
        PlacesRight(image, Sounds, sizeof Sounds / sizeof Sounds[0], "mend") && SoundsStart(), PlacesRight(image, Steps, sizeof Steps / sizeof Steps[0], "mend") && StepsStart(), locks, g_ground_goes != NULL, g_scene_step != NULL, last_step,
        PlacesRight(image, Ways, sizeof Ways / sizeof Ways[0], "mend") && WaysStart(), PlacesRight(image, Tree, sizeof Tree / sizeof Tree[0], "mend") && TreeStart());
}
