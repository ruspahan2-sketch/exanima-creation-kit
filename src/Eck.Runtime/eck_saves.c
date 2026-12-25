/*
 * The game saved by a key, and back to what was saved by another (0.9.68): for whoever tries a level out in the kit's test copy.
 *
 * Both are the game's own doing. It writes the game that is going on (Userdata\Exanima001.rsg) by itself: when its menu opens, at a gate to another level, when
 * it is closed. A copy of that, the checkpoint (.rcp), it makes at a gate and by «CheckpointSave(n);» of a level, and that is what is left when the character
 * dies. The key makes a checkpoint at any moment (FUN_100181dd0); the other one opens it through the game's black screen, by what CONTINUE of the main
 * menu ends in (FUN_1001277f0).
 *
 * Nothing of the game is changed here. The keys and the words are in eck_play.txt (eck_play.c hears them).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include "eck_game.h"

#define STATE 0x4EFF70        /* 3 — in the game, 5 — «You have died», 0 — a black screen between them */
#define MODE 0x2B7540         /* 4 — the story */
#define PAUSES 0x499860       /* above 0 the world stands */
#define SAVES 0x4F0C20        /* the saves of the mode: +0x34 the number of the one that is played */
#define WHICH 0x4F0040        /* what FUN_1001277f0 opens: 2 — the checkpoint, else the game as it was last written */
#define PLAYED 0x4F0C80       /* seconds the save had been played when it was opened */
#define NOT_WRITTEN 0x4F0C70  /* the game writes no save now */

static const Site Places[] = {
    {"Checkpoint", 0x181DD0, 24, "48 8D 64 24 D8 48 83 3D 43 EE 36 00 00 74 19 90 E8 EB 77 FB FF 30 C9 E8"},
    {"Writes", 0x17F7F0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 5D C8 48 89 7D D0 48 89 75 D8 4C 89 65"},
    {"Through", 0x1246D0, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 40 88 D6 44 88 C7 48 83 3D 97 BA 3C 00"},
    {"Ends", 0x1258D0, 24, "53 56 48 8D 64 24 D8 48 C7 05 3E A7 3C 00 00 00 00 00 B1 01 E8 47 3B 01"},
    {"Mode", 0x126B40, 24, "53 57 56 48 8D 64 24 D0 89 CB 48 8D 4C 24 20 45 31 C0 BA 10 00 00 00 E8"},
    {"GoesOn", 0x1277F0, 24, "48 8D 64 24 C8 C6 05 74 94 3C 00 00 48 83 3D 6C 89 3C 00 00 74 16 48 8B"},
    {"BagsRead", 0x1395D0, 24, "53 56 48 8D 64 24 D8 48 83 3D C1 01 36 00 00 0F 84 87 01 00 00 48 8B 05"},
    {"BagsShut", 0x139430, 24, "53 56 48 8D 64 24 D8 40 88 CE 48 83 3D 5E 03 36 00 00 0F 84 84 00 00 00"},
    {"Held", 0x13D7E0, 24, "48 8D 64 24 D8 83 3D A4 2E 3B 00 02 75 0A 83 2D 6B C0 35 00 01 0F 1F 00"},
    {"TalksShut", 0x1BFB60, 24, "53 56 48 8D 64 24 D8 8B 05 E3 A4 3A 00 67 8D 58 FF 85 DB 7C 4F BE FF FF"},
};

/* a copy that goes straight into the game: the button of who has died opens the checkpoint when there is one (E1 of the quick start), so it is called by that */
static const Site Menu[] = {
    {"Back", 0x1243C0, 14, "48 83 EC 28 48 8B 05 65 C4 3C 00 48 85 C0"},
    {"Words", 0x80F0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 3B 33 74 25 66 90 48 85 F6 74"},
    {"Measured", 0x128450, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 05 CE 24 37 00 F2 0F 2A 40 2C F2"},
};
#define DEATH_MENU 0x4F01B0   /* +0x208 what it is for: 2 — he is dead; +0x178 the words of its first button */

typedef void (*PlainFn)(void);
typedef void (*FlagFn)(__int64 flag);
typedef void (*ThroughFn)(PlainFn then, __int64 music, __int64 fast);

static wchar_t g_dir[MAX_PATH];
static int g_ready, g_named;
static int (*g_put)(void);      /* what is done before a save is opened: the files of a place are put under a number (eck_slots.c), and that is told */
static int g_which = 2;

int SavesStart(BYTE *image, const wchar_t *dir)
{
    if (g_ready)
        return 1;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "saves"))
        return 0;
    wcscpy_s(g_dir, MAX_PATH, dir);
    /* (with the game's own way out of the game the button leads to the main menu) */
    g_named = SiteMatches(image, &Menu[0]) == 1 && SiteMatches(image, &Menu[1]) == 1 && SiteMatches(image, &Menu[2]) == 1;
    return g_ready = 1;
}

static int Number(void)
{
    BYTE *saves = PTRAT(GAME(SAVES), 0);
    return saves ? *(int *)(saves + 0x34) : 0;
}

/* a level has begun: which save it is written into, and how long that had been played — 0 in a new game */
void SavesTell(void)
{
    if (g_ready)
        Log("saves level=%u number=%d played=%u", U32AT(GAME(LOCALE), 0), Number(), U32AT(GAME(PLAYED), 0));
}

int SavesNumber(void) { return Number(); }

static int ThereIs(int number)
{
    wchar_t path[MAX_PATH];
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\Exanima%03d.rcp", g_dir, number);
    return number > 0 && GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES;
}

static int Playing(BYTE *player)
{
    return g_ready && player && U32AT(GAME(MODE), 0) == 4 && Number() > 0;
}

/* The game writes what goes on into its own save, as it does when its menu opens; the checkpoint stays what it was. In the thread of the window; 1 — it is written */
int SavesWrite(BYTE *player)
{
    volatile LONG *pauses = (volatile LONG *)GAME(PAUSES);
    int ok = 0;
    if (!Playing(player) || U32AT(GAME(STATE), 0) != 3 || F32AT(player, 0xD5C) < 0.01f || *GAME(NOT_WRITTEN))
        return 0;
    InterlockedIncrement(pauses);
    Sleep(13);
    __try
    {
        ((PlainFn)GAME(0x1395D0))();
        ((FlagFn)GAME(0x17F7F0))(0);
        ok = 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("saves fault writing");
    }
    InterlockedDecrement(pauses);
    return ok;
}

/* In the thread of the window, as the game's own menu does it. 1 — it is saved; 0 — not now: he is dead, or this is not the story */
int SaveNow(BYTE *player)
{
    volatile LONG *pauses = (volatile LONG *)GAME(PAUSES);
    DWORD began = GetTickCount();
    int ok = 0;
    if (!Playing(player) || U32AT(GAME(STATE), 0) != 3 || F32AT(player, 0xD5C) < 0.01f)
        return 0;
    InterlockedIncrement(pauses);
    /* the step of the world that is being made ends (the game waits as long before it takes a character out of the world, FUN_100125270) */
    Sleep(13);
    __try
    {
        ((FlagFn)GAME(0x181DD0))(0);
        ok = ThereIs(Number());
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("saves fault writing");
    }
    InterlockedDecrement(pauses);
    Log("saves number=%d ok=%d ms=%lu", Number(), ok, GetTickCount() - began);
    return ok;
}

/* The screen is black: the game that was going on ends as on the way to the main menu, the story is entered anew, and its save opened. The world stands still meanwhile, as it does under the game's own
   menu (SEEN, 0.9.71: it made its steps with people who were being taken away — errors by the hundred, or the end of the game — when the level had just come and its people were still being dressed);
   CONTINUE leaves it so and lets it go when the level is there */
static void Opens(void)
{
    volatile LONG *pauses = (volatile LONG *)GAME(PAUSES);
    if (*pauses < 1)
        InterlockedIncrement(pauses);
    Sleep(13);
    ((PlainFn)GAME(0x1258D0))();
    ((FlagFn)GAME(0x126B40))(0);
    ((FlagFn)GAME(0x126B40))(4);
    U32AT(GAME(WHICH), 0) = 2;
    if (g_put)
    {
        /* (its file has been let go of) */
        int number = g_put();
        g_put = NULL;
        if (number > 0 && PTRAT(GAME(SAVES), 0))
        {
            *(int *)(PTRAT(GAME(SAVES), 0) + 0x34) = number;
            U32AT(GAME(WHICH), 0) = (DWORD)g_which;
        }
        else if (Number() < 1)
        {
            /* nothing to open at all: back to the first menu */
            Log("saves nothing to open");
            ((PlainFn)GAME(0x1243C0))();
            return;
        }
    }
    LevelAnew();
    ((PlainFn)GAME(0x1277F0))();
    /* (and once more: the scene of the same level may lie where the old one was, begun anew before the clock has gone back) */
    LevelAnew();
    Log("saves opened number=%d", Number());
}

/* each frame, in the thread that draws: the button of who has died, once for every time it is shown */
void SavesName(const char *words)
{
    BYTE *menu = PTRAT(GAME(DEATH_MENU), 0);
    if (!g_named || !words || !menu || U32AT(GAME(STATE), 0) != 5 || U32AT(GAME(MODE), 0) != 4 || U32AT(menu, 0x208) != 2 || PTRAT(menu, 0x178) == (BYTE *)words ||
        !ThereIs(Number()))
        return;
    ((void (*)(void *, const char *))GAME(0x80F0))(menu + 0x178, words);
    ((void (*)(BYTE *))GAME(0x128450))(menu);
}

/* A save is opened: from the game that goes on, from the menu of who has died, from the first menu. «put» is called when the screen is black and the game that went on has ended: it puts the files there and
   says by which number (0 — nothing: the checkpoint of what was played). 1 — the screen goes black */
int SavesOpen(int checkpoint, int (*put)(void))
{
    DWORD state = U32AT(GAME(STATE), 0);
    if (!g_ready || (state != 1 && state != 3 && state != 5) || (state != 1 && U32AT(GAME(MODE), 0) != 4))
        return 0;
    g_put = put;
    g_which = checkpoint ? 2 : 1;
    if (state != 1)
    {
        ((PlainFn)GAME(0x13D7E0))();
        ((FlagFn)GAME(0x139430))(1);
        ((PlainFn)GAME(0x1BFB60))();
    }
    U32AT(GAME(STATE), 0) = 0;
    ((ThroughFn)GAME(0x1246D0))(Opens, 1, 0);
    return 1;
}

/* 1 — back to the checkpoint; 0 — there is none, or this is not the moment */
int LoadSaved(BYTE *player)
{
    DWORD state = U32AT(GAME(STATE), 0);
    if (!Playing(player) || (state != 3 && state != 5) || !ThereIs(Number()))
        return 0;
    Log("saves back to number=%d", Number());
    /* what the way out of the game's menu does before the screen goes black (FUN_100124820), all but the writing */
    ((PlainFn)GAME(0x13D7E0))();
    ((FlagFn)GAME(0x139430))(1);
    ((PlainFn)GAME(0x1BFB60))();
    U32AT(GAME(STATE), 0) = 0;
    ((ThroughFn)GAME(0x1246D0))(Opens, 1, 0);
    return 1;
}
