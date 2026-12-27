/*
 * Playing for anybody of the level, and bars of health by how much health one has (0.9.55): for whoever tries a level out.
 *
 * Nothing here happens without the file eck_play.txt next to the copy's exe (the kit writes it), and nothing on another build: every
 * function of the game this calls and every place it changes is compared with the bytes of V 0.9.5.2g first (Places).
 *
 * Another's body: the game has it itself — the power of the mind «Possession» (TPwrControlMind_C). This makes the same binding with no
 * price, no delay and no race that withstands it, and lets the game do the rest: who leads whom, the camera, the way back when the body dies
 * or the level is left. What the game takes from the player meanwhile (his powers, talk, the journal) is given back, the powers being those of
 * the body. His own body stands where it was: nobody sees it (the bit the game sets for its form of a spirit) and nothing kills it.
 *
 * Bars: the game draws one, the player's, always equally long. Its length goes by the health of whoever he leads now, a mark for every
 * hundred of it (a human's whole health), and everybody he sees has one of his own over the head, in the colour of what he thinks of the player.
 *
 * A double click on somebody begins a talk with him: the game does it only by the key T.
 *
 * Two keys save the game and go back to what was saved (0.9.68): eck_saves.c.
 *
 * A key goes round the views: the game's own, from behind the shoulder, out of the eyes (0.9.72): eck_camera.c.
 *
 * Slow motion (0.9.58): the game counts all its time — the steps of the world, the fires, everything that moves in the scene — from the computer's clock
 * less what it stood paused. Each frame of the slow one adds a part of itself to that: nothing knows of it, the bodies go between their steps as
 * smoothly as before. The cursor, the camera and the menus go by the real time.
 *
 * What it changes in the game's memory: the operands of four calls inside the function that draws the game's own bars (FUN_10013e0f0), of one inside
 * the double click (FUN_10011dcb0), of the four where the player uses a power (FUN_1001d8340; eck_abilities.c has them when it is on), and the
 * pointer to the function that hears the keys of the scene.
 *
 * The research: research/evidence/possession_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_camera.h"
#include "eck_ground.h"
#include "eck_trade.h"
#include "eck_slots.h"
#include "eck_skills.h"
#include "eck_mods.h"

static const Site Places[] = {
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"Feeling", 0xA9C80, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 8B 96 A0 10 00 00 48 8B 8B A0"},
    {"Create", 0xBE80, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D F0 48 89 55 F8 48 83 FA 01 75 15 48"},
    {"SetLength", 0xB8E0, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 98 48 89 7D A0 48 89 75 A8"},
    {"EnterBody", 0x1E1F00, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 48 8B 53 08 81 8A F8 0D 00"},
    {"Binding", 0x1E2190, 24, "53 56 48 8D 64 24 D8 48 89 CB 83 FA 02 75 21 83 7B 18 01 75 13 BE 02 00"},
    {"LeaveBody", 0x1E5AD0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 8B 83 A4 0D 00 00 67 8D 70 FF 85"},
    {"EndBinding", 0x1D3900, 24, "8B 81 A4 0D 00 00 83 E8 01 85 C0 7C 37 41 B8 FF FF FF FF 0F 1F 44 00 00"},
    {"TalkEnds", 0x1C0DE0, 24, "53 56 48 8D 64 24 D8 48 89 CB 41 88 D0 48 8B 43 40 48 8B 00 48 3B 05 45"},
    {"TalkShut", 0x1BFFD0, 24, "48 8D 64 24 D8 48 83 3D 53 08 33 00 00 74 15 48 8B 05 4A 08 33 00 48 C7"},
    {"TwiceCall", 0x11DE94, 16, "48 89 F9 E8 F4 FC FF FF 84 C0 74 10 48 89 D9 B2"},
    {"TwiceBag", 0x11DB90, 24, "55 48 89 E5 48 8D 64 24 90 48 89 4D F8 C6 45 F4 00 48 8B 45 F8 48 8B 80"},
    {"BagOf", 0x139A50, 24, "53 57 56 41 54 48 8D A4 24 68 FF FF FF 49 89 CC 40 88 D6 48 8D 4C 24 28"},
    {"Meets", 0x1BD210, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 9D 60 FF FF FF 48 89 BD 68 FF"},
    {"TalkList", 0x1C3530, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 89 D6 E8 4E BB EF FF 48 89 C7 48 85 C0"},
    {"NextRole", 0x111440, 24, "0F B6 41 0A C1 E0 02 21 C0 48 8D 51 0C 48 01 D0 C3 00 00 00 00 00 00 00"},
    {"ViewPoint", 0x18960, 24, "41 0F 10 18 F3 0F 7E 02 F3 0F 10 4A 08 0F 16 C1 F3 41 0F 7E 48 24 F3 41"},
    {"ToScreen", 0x4C5F0, 24, "48 8D 64 24 E8 48 89 C8 49 8B 08 48 89 0C 24 41 8B 48 08 89 4C 24 08 F3"},
    {"BagWindow", 0x132910, 24, "31 C0 4C 8B 15 67 6E 36 00 41 8B 92 A8 00 00 00 83 EA 01 85 D2 0F 8C 71"},
    {"OnKey", 0x120AA0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 40 88 D6 44 88 C7 66 89 F8 66 25 01 00"},
    {"Hud", 0x13E0F0, 24, "55 48 89 E5 48 8D 64 24 90 48 89 4D F8 C6 45 F4 01 80 3D 28 25 3B 00 00"},
    {"HudFade", 0x13E1A4, 10, "E8 D7 FB FF FF F3 0F 11 45 D8"},
    {"HudFrame", 0x13E237, 12, "8B 55 EC E8 91 E1 FF FF 8B 45 E4 67"},
    {"HudShadow", 0x13E2B1, 15, "F3 0F 2A 4D EC E8 B5 8B 0D 00 C6 44 24 20 02"},
    {"HudBar", 0x13E396, 15, "45 31 C9 E8 E2 E4 FF FF 48 8B 05 8B 24 3B 00"},
    {"Fade", 0x13DD80, 24, "F3 0F 10 05 38 B6 1D 00 48 8B 05 A1 2A 3B 00 F3 0F 10 05 29 29 3B 00 0F"},
    {"Frame", 0x13C3D0, 24, "48 8D 64 24 D8 8B 05 15 10 17 00 67 8D 04 85 FE FF FF FF C6 44 24 20 01"},
    {"Shadow", 0x216E70, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 9D 60 FF FF FF 48 89 B5 68 FF"},
    {"Bar", 0x13C880, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 5D 88 48 89 7D 90 48 89 75 98"},
    {"Alpha", 0x214260, 24, "48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 44 0F 28 C1 F3 0F"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Quad", 0x216C70, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 90 48 89 7D 98 48 89 75 A0"},
    {"Theme", 0x2141E0, 24, "48 8D 64 24 D8 48 89 C8 48 3B 05 71 DF 39 00 74 61 0F 1F 00 48 89 05 65"},
    {"Font", 0x27080, 24, "48 8D 64 24 D8 48 89 C8 48 89 05 E1 35 47 00 48 8B 40 30 48 3B 05 66 45"},
    {"Text", 0x27180, 24, "53 57 56 41 54 48 8D 64 24 98 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66"},
    {"Begins", 0x1F9840, 24, "C7 05 66 54 39 00 00 00 00 00 48 8B 05 FF 54 3B 00 48 89 05 08 55 3B 00"},
    {"PointAt", 0x1F98E0, 24, "F3 0F 58 05 78 54 3B 00 F3 0F 59 05 80 54 3B 00 8B 05 BA 53 39 00 48 6B"},
    {"Done", 0x1F9B50, 24, "53 48 8D 64 24 E0 8B 1D 54 51 39 00 C1 EB 02 83 FB 01 0F 8C 1C 01 00 00"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
};

/* where the player uses a power (FUN_1001d8340): four calls, by the domain. The project's own abilities have them already when there are any */
static const Site Powers[] = {
    {"UsePower", 0x1D8478, 62, "48 89 FA 44 89 E1 E8 0D D7 00 00 41 89 C5 EB 38 48 89 FA 44 89 E1 E8 7D 15 07 00 41 89 C5 EB 28 "
                               "48 89 FA 44 89 E1 E8 3D 75 0B 00 41 89 C5 EB 18 48 89 FA 44 89 E1 E8 5D FC 07 00 41 89 C5"},
    {"Mind", 0x1E5B90, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Force", 0x249A10, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Energy", 0x28F9E0, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Displace", 0x258110, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
};

/* the calls whose target becomes ours, the byte E8 is there: inside FUN_10013e0f0 (the Hud… places above), a double click on somebody
   (FUN_10011dcb0), then the four of Powers */
enum { CALL_FADE, CALL_FRAME, CALL_SHADOW, CALL_BAR, CALL_TWICE, CALL_MIND, CALL_FORCE, CALL_ENERGY, CALL_DISPLACE, CALLS };
static const DWORD Calls[CALLS] = {0x13E1A4, 0x13E23A, 0x13E2B6, 0x13E399, 0x11DE97, 0x1D847E, 0x1D848E, 0x1D849E, 0x1D84AE};

#define CONTROL_MIND 0x32E448 /* TPwrControlMind_C */
#define BINDINGS 0x31D080     /* the type of a character's list of bindings (+0xDA4 how many, +0xDA8 the list) */
/* the identity of our binding: the game's own way out of a body knows it (FUN_1001e5ad0 looks at & 0x10FFFF), what gives the wheel of powers to the
   player's own body meanwhile does not (it looks for 0x2010C) */
#define OUR_BINDING 0x0802010C
#define UNSEEN 0x20000        /* +0xDF8: no mind looks at him (FUN_1000ab060) */
#define VIEW 0x4EFC90         /* the view of the scene: +0x19C, +0x1A0 its size, +0x1C0 the camera, +0x248 who hears its keys */
#define CONTROLLER 0x4EFD70   /* what the player may do: +0xA8, its bits — things, his bag, powers, talk, jumps */
#define MOUSE 0x49A960        /* +0x18, +0x1C */
#define BUTTONS 0x49CDD0      /* the buttons of the mouse held over the scene: 1 — left */
#define UNIT 0x2AD3F0         /* the unit of the game's windows, pixels */
#define FONT 0x49A8E0         /* the font of the words over the heads */
#define THEME 0x4F05C0
#define HUD_SHOWN 0x2B9320
#define TALK_OPEN 0x569FE0    /* the window with what the player may say */
#define SKILLS 0x5B22B0       /* that of the skills while it is open (the key K) */
#define TALK_KEY 0x2B73E0     /* the key that opens it: T */
#define HUMAN 0.25f           /* +0x103C of a human: a hundred */

typedef struct { BYTE r, g, b, a; } Rgba;

typedef BYTE *(*CreateFn)(void *class_, __int64 make);
typedef void (*SetLengthFn)(void *list, void *type, __int64 dims, __int64 *length);
typedef void (*EnterFn)(BYTE *binding);
typedef void (*EndFn)(BYTE *who, DWORD identity);
typedef void (*ViewPointFn)(float out[3], const float in[3], const float *camera);
typedef void (*ToScreenFn)(BYTE *view, float out[3], const float in[3]);
typedef unsigned __int64 (*KeyFn)(BYTE *self, unsigned __int64 key, unsigned __int64 flags);
typedef float (*FadeFn)(void);
typedef void (*FrameFn)(int x, int y, int w);
typedef void (*ShadowFn)(float x0, float y0, float x1, float y1, BYTE size, BYTE alpha);
typedef void (*BarFn)(int x, int y, int w, int h, float now, float health);
typedef void (*AlphaFn)(float a, float b);
typedef void (*ModeFn)(int mode);
typedef void (*QuadFn)(float x0, float y0, float x1, float y1, const Rgba *top, const Rgba *above, const Rgba *below, const Rgba *bottom);
typedef void (*PointerFn)(BYTE *p);
typedef __int64 (*TextFn)(float x, float y, const char *text);
typedef void (*ColourFn)(BYTE r, BYTE g, BYTE b, BYTE a);

/* ------------------------------------------------------------------ the kit's wishes (eck_play.txt) */

static int g_key_body, g_key_bars, g_key_slower, g_key_usual, g_key_save, g_key_load, g_key_view, g_view_first, g_view_mod, g_hud, g_talk;
static volatile LONG g_bars;
static DWORD g_as, g_as_locale;     /* whose body is taken when the level begins */
static int g_told;                  /* the kit's own checks: more in the log */

enum { SAY_ENTER, SAY_LEAVE, SAY_HINT, SAY_NOBODY, SAY_YOU, SAY_SILENT, SAY_SAVED, SAY_NOT_NOW, SAY_NO_SAVE, SAY_TO_SAVE, SAY_PACE, SAY_VIEW = SAY_PACE + 5, SAY_MOVES = SAY_VIEW + VIEWS, SAY_ITEM, SAY_VIEWS = SAY_ITEM + VIEWS, SAYS };
static const char *const SayNames[SAYS] = {"enter", "leave", "hint", "nobody", "you", "silent", "saved", "notnow", "nosave", "tosave", "pace0", "pace1", "pace2", "pace3", "pace4", "view0", "view1", "view2", "moves", "item0", "item1", "item2", "views"};
static char *g_say[SAYS], *g_say_en[SAYS]; /* the second — for a player who has chosen English in the settings of the game */

static char *g_races[32], *g_races_en[32];
#define SAY(i) (WordsEnglish() && g_say_en[i] ? g_say_en[i] : g_say[i])
#define RACE(i) (WordsEnglish() && g_races_en[i] ? g_races_en[i] : g_races[i])

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    char line[1024];
    FILE *f;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_play.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-play 1", 10))
    {
        Log("play off file=%s", "not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        int n = (int)strcspn(line, "\r\n"), at = 0, i, english;
        line[n] = 0;
        if ((english = !strncmp(line, "en ", 3)) != 0)
            memmove(line, line + 3, n - 2);
        if (sscanf_s(line, "body %d", &g_key_body) == 1 || sscanf_s(line, "hud %d", &g_hud) == 1 || sscanf_s(line, "talk %d", &g_talk) == 1 || sscanf_s(line, "told %d", &g_told) == 1)
            continue;
        if (sscanf_s(line, "bars %ld %d", &g_bars, &g_key_bars) == 2 || sscanf_s(line, "as %x locale %u", &g_as, &g_as_locale) == 2)
            continue;
        if (sscanf_s(line, "time %d %d", &g_key_slower, &g_key_usual) == 2 || sscanf_s(line, "save %d %d", &g_key_save, &g_key_load) == 2 || sscanf_s(line, "view %d %d", &g_key_view, &g_view_first) == 2)
            continue;
        /* (a player's copy: while the mod of the views is on) */
        if (sscanf_s(line, "views %d %d", &g_key_view, &g_view_first) == 2)
        {
            g_view_mod = 1;
            continue;
        }
        if (sscanf_s(line, "race %d %n", &i, &at) == 1 && at > 0 && i > 0 && i < 32)
            (english ? g_races_en : g_races)[i] = GameString(line + at, (int)strlen(line + at));
        else if (!strncmp(line, "say ", 4))
        {
            for (i = 0; i < SAYS; i++)
            {
                int k = (int)strlen(SayNames[i]);
                if (!strncmp(line + 4, SayNames[i], k) && line[4 + k] == ' ')
                    (english ? g_say_en : g_say)[i] = GameString(line + 5 + k, (int)strlen(line + 5 + k));
            }
        }
    }
    fclose(f);
    return 1;
}

/* ------------------------------------------------------------------ another's body: the thread of the world's steps */

static BYTE *volatile g_wish;       /* whose body is wanted; the player's own — back into it */
static volatile LONG g_hushing;
static volatile LONG g_using;       /* a power is being used: the game does not know for this moment that the body is another's */
static BYTE *g_scene, *g_own, *g_body;
static DWORD g_began, g_looked;
static int g_as_done;
static DWORD g_own_flags, g_body_flags;
static BYTE g_own_kept;
static float g_own_health, g_own_vigour;
static volatile ULONGLONG g_ticked;
static volatile LONG g_on;

static int Down(BYTE *who)
{
    return !who || (U32AT(who, 0xDF4) & 0x800) || U32AT(who, 0xDF4) == 0xA00;
}

/* the main thread: somebody's talk ends. The game takes the talk of whoever is the player for the one in its window, and the window is not
   there when the talk began without the player */
static char Hush(void *data)
{
    __try
    {
        BYTE *who = (BYTE *)data;
        if (who && PTRAT(who, 0x1310))
            ((void (*)(BYTE *, BYTE))GAME(0x1C0DE0))(PTRAT(who, 0x1310), 1);
        if (*GAME(TALK_OPEN))
            ((void (*)(void))GAME(0x1BFFD0))();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("play fault talk");
    }
    InterlockedDecrement(&g_hushing);
    return 0;
}

/* 1 — neither talks; else their talks end first */
static int Quiet(BYTE *own, BYTE *who)
{
    if (!PTRAT(own, 0x1310) && !PTRAT(who, 0x1310) && !*GAME(TALK_OPEN))
        return 1;
    if (g_hushing == 0)
    {
        InterlockedAdd(&g_hushing, 2);
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hush, own);
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hush, who);
    }
    return 0;
}

static void Enter(BYTE *own, BYTE *who)
{
    BYTE *b;
    __int64 n = (__int64)U32AT(own, 0xDA4) + 1;
    if (Down(who) || Down(own) || who == own || !PTRAT(who, 0xD40) || !PTRAT(own, 0xD40) || n > 64)
        return;
    b = ((CreateFn)GAME(0xBE80))(GAME(CONTROL_MIND), 1);
    if (!b)
        return;
    PTRAT(b, 0x08) = own;
    U32AT(b, 0x10) = OUR_BINDING;
    U32AT(b, 0x18) = 0;             /* the two seconds of the game's power have passed */
    PTRAT(b, 0x28) = who;
    PTRAT(b, 0x30) = PTRAT(who, 0xD40);
    U32AT(b, 0x38) = SIM_NOW();
    F32AT(b, 0x3C) = 0;             /* no price */
    ((SetLengthFn)GAME(0xB8E0))(own + 0xDA8, GAME(BINDINGS), 1, &n);
    ((BYTE **)PTRAT(own, 0xDA8))[n - 1] = b;
    U32AT(own, 0xDA4) = (DWORD)n;

    g_own = own;
    g_body = who;
    g_own_flags = U32AT(own, 0xDF8);
    g_body_flags = U32AT(who, 0xDF8);
    g_own_kept = own[0x1318];
    g_own_health = F32AT(own, 0xD5C);
    g_own_vigour = F32AT(own, 0xD58);
    ((EnterFn)GAME(0x1E1F00))(b);
    /* nobody minds the body left behind, and a stray blow does not kill it (+0x1318: knocked out instead) */
    U32AT(own, 0xDF8) |= UNSEEN;
    own[0x1318] = 1;
    /* the wheel of powers and «use» are the body's own (0x400000 — his own body's, 0x200000 — the key only lets go) */
    U32AT(who, 0xDF8) &= ~0x600000u;
    if (PTRAT(GAME(CONTROLLER), 0))
        U32AT(PTRAT(GAME(CONTROLLER), 0), 0xA8) = 0x1F;
    Log("body entered %X race %d health %.3f of %.3f", U32AT(PTRAT(who, 0x10A0), 0x124), ((U32AT(PTRAT(who, 0x10A0), 0x54) >> 8) & 0xFF) + 1, F32AT(who, 0xD5C), F32AT(who, 0x103C));
}

/* he is in his own body again: by his wish, because the other died, or because the level is left */
static void Back(BYTE *scene)
{
    BYTE *own = g_own, *body = g_body, *all[1000];
    int n, i;
    g_own = g_body = NULL;
    U32AT(own, 0xDF8) = (U32AT(own, 0xDF8) & ~UNSEEN) | (g_own_flags & UNSEEN);
    own[0x1318] = g_own_kept;
    /* the game gives the body the bits of the own one; those that are only for one who is away are taken back, if the body is still there */
    n = People(scene, all, 1000);
    for (i = 0; i < n; i++)
        if (all[i] == body)
        {
            U32AT(body, 0xDF8) = (U32AT(body, 0xDF8) & ~(UNSEEN | 0x100000)) | (g_body_flags & (UNSEEN | 0x100000));
            if (PTRAT(body, 0x1310) || *GAME(TALK_OPEN))
            {
                InterlockedIncrement(&g_hushing);
                ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hush, body);
            }
        }
    Log("body left");
}

static BYTE *ById(BYTE *scene, DWORD id)
{
    BYTE *all[1000];
    int n = People(scene, all, 1000), i;
    for (i = 0; i < n; i++)
        if (PTRAT(all[i], 0x10A0) && U32AT(PTRAT(all[i], 0x10A0), 0x124) == id)
            return all[i];
    return NULL;
}

/* ------------------------------------------------------------------ whom he sees: for the bars, four times a second */

enum { MOOD_FOE, MOOD_NONE, MOOD_FRIEND, MOOD_OWN, MOOD_PLAYER };
#define MAX_SHOWN 48
typedef struct { BYTE *who; int mood, seen; float far_, top; } Shown;
static Shown g_shown[2][MAX_SHOWN];
static int g_shown_count[2];
static volatile LONG g_shown_now;
static struct { DWORD locale; BYTE *first; } g_shown_in[2];   /* the level they were seen in */

/* The scene of a new level may lie where that of the old one was, and its first pictures come before the first step of its world: those of the list are no more then (SEEN: a fault in Draw as a level changed) */
static BYTE *FirstOf(BYTE *scene) { return PTRAT(scene, 0x3C8) ? PTRAT(PTRAT(scene, 0x3C8), 0) : NULL; }

/* how high the highest part of his body is over the middle of it (+0xB34); nothing sensible — as a man's */
static float Top(BYTE *who)
{
    BYTE *parts = PTRAT(who, 0x9E0);
    int n = (int)U32AT(who, 0x9D8), i;
    float top = 0, middle = F32AT(who, 0xB38);
    for (i = 0; parts && i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(parts, i * 8), *node = part ? PTRAT(part, 0x340) : NULL;
        if (node && F32AT(node, 0x90) - middle > top)
            top = F32AT(node, 0x90) - middle;
    }
    return top > 20 && top < 400 ? top : 75;
}


static BYTE *volatile g_pointed;    /* who is under the cursor */

/* he is taken out of the level: no bar is drawn over him any more */
void PlayGone(const BYTE *who)
{
    int i, k;
    for (k = 0; k < 2; k++)
        for (i = 0; i < MAX_SHOWN; i++)
            if (g_shown[k][i].who == who)
                g_shown[k][i].who = NULL;
    if (g_pointed == who)
        g_pointed = NULL;
}

static void Look(BYTE *scene, BYTE *player, BYTE *own)
{
    typedef char (*SeesFn)(void *data, const float *from, const float *to);
    BYTE *all[1000], *mind = PTRAT(player, 0xD40), *eyes = mind ? PTRAT(mind, 0x60) : NULL;
    int n = People(scene, all, 1000), i, k = 0, next = 1 - g_shown_now;
    Shown *to = g_shown[next];
    for (i = 0; i < n; i++)
    {
        Shown s;
        float x, z;
        int at;
        /* (another player is shown where he lies as well) */
        if (all[i] == player || (Down(all[i]) && !NetNameOf(all[i])) || F32AT(all[i], 0x103C) <= 0)
            continue;
        x = F32AT(all[i], 0xB34) - F32AT(player, 0xB34);
        z = F32AT(all[i], 0xB3C) - F32AT(player, 0xB3C);
        s.far_ = x * x + z * z;
        if (s.far_ > 1800.0f * 1800.0f)
            continue;
        s.who = all[i];
        s.mood = s.seen = 0;
        s.top = 0;
        /* the nearest ones first */
        for (at = k < MAX_SHOWN ? k++ : MAX_SHOWN; at > 0 && to[at - 1].far_ > s.far_; at--)
            if (at < MAX_SHOWN)
                to[at] = to[at - 1];
        if (at < MAX_SHOWN)
            to[at] = s;
    }
    for (i = 0; i < k; i++)
    {
        BYTE *who = to[i].who;
        float thinks = ((FeelingFn)GAME(0xA9C80))(who, player), mine = ((FeelingFn)GAME(0xA9C80))(player, who);
        to[i].mood = who == own ? MOOD_OWN : thinks < -10 || PTRAT(who, 0xE38) == player ? MOOD_FOE : thinks > 25 && mine > -10 ? MOOD_FRIEND : MOOD_NONE;
        to[i].top = Top(who);
        to[i].seen = !eyes || !PTRAT(eyes, 0x350) || ((SeesFn)PTRAT(eyes, 0x350))(PTRAT(eyes, 0x358), (float *)(player + 0xB58), (float *)(who + 0xB58));
    }
    g_shown_count[next] = k;
    g_shown_in[next].locale = *(DWORD *)GAME(LOCALE);
    g_shown_in[next].first = FirstOf(scene);
    InterlockedExchange(&g_shown_now, next);
}

static char Tick(void *data)
{
    (void)data;
    g_ticked = GetTickCount64();
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *away = g_using ? g_own : PTRAT(GAME(POSSESSED), 0), *scene = player ? SceneOf(player) : NULL, *wish;
        DWORD now = SIM_NOW(), level = LevelNow(scene);
        static DWORD was;
        if (scene != g_scene || level != was)
        {
            was = level;
            if (player)
                SavesTell();
            g_scene = scene;
            g_began = now;
            g_as_done = 0;
            g_wish = NULL;
            g_shown_count[0] = g_shown_count[1] = 0;
            if (g_own && !away)
            {
                /* the game let go of the body on the way to another level; one who died with his level is not looked at */
                if (g_own == player)
                    Back(NULL);
                g_own = g_body = NULL;
            }
        }
        if (player && scene && *(volatile DWORD *)GAME(IN_LEVEL))
        {
            if (g_own && !away)
                Back(scene);
            if (g_own && away == g_own)
            {
                /* whatever struck the body left behind */
                if (F32AT(g_own, 0xD5C) < g_own_health)
                    F32AT(g_own, 0xD5C) = g_own_health;
                if (F32AT(g_own, 0xD58) < g_own_vigour)
                    F32AT(g_own, 0xD58) = g_own_vigour;
            }
            if (g_as && !g_as_done && now - g_began >= 300)
            {
                BYTE *who = *(int *)GAME(LOCALE) == (int)g_as_locale || !g_as_locale ? ById(scene, g_as) : NULL;
                g_as_done = 1;
                if (who && !away)
                    g_wish = who;
                else
                    Log("body %X not here", g_as);
            }
            wish = g_wish;
            if (wish)
            {
                if (!away)
                {
                    if (wish == player || Quiet(player, wish))
                        g_wish = NULL;
                    if (wish != player && !g_wish)
                        Enter(player, wish);
                }
                else if (wish == player)
                    g_wish = NULL;
                else if (g_own == away)
                {
                    /* out of this one first; the game does it with a blink, the wish waits */
                    ((EndFn)GAME(0x1D3900))(away, OUR_BINDING);
                    if (wish == away)
                        g_wish = NULL;
                }
                else
                    g_wish = NULL;      /* the game's own power holds it: that one ends it */
            }
            if (now - g_looked >= 200 || now < g_looked)
            {
                g_looked = now;
                Look(scene, player, away);
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("play fault tick");
        g_wish = NULL;
        g_shown_count[0] = g_shown_count[1] = 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    return 0;
}

/* ------------------------------------------------------------------ drawing: the thread that draws, inside the game's own bars */

static float g_alpha;
static DWORD g_said, g_said_what;   /* a word on the screen: when, which */
static char *volatile g_said_words;  /* one of another part of the module (0.9.72); else that of g_said_what */

static void Word(int what)
{
    g_said_what = what;
    g_said_words = NULL;
    g_said = GetTickCount() | 1;
}

void PlayTell(char *words)
{
    g_said_words = words;
    g_said = words ? GetTickCount() | 1 : 0;
}

/* a talk by a double click: whom with, and when he was told to begin it */
static BYTE *volatile g_talk_with;
static volatile LONG g_talk_told;

/* his race, a human by his name: a level is full of them, dead ones too, and the editor calls them so */
static const char *NameOf(BYTE *who)
{
    static char name[17];
    BYTE *record = PTRAT(who, 0x10A0);
    int race = record ? (int)((U32AT(record, 0x54) >> 8) & 0xFF) + 1 : 0, i;
    const char *title = race > 0 && race < 32 && g_races[race] ? RACE(race) : "";
    if (race != 1)
        return title;
    for (i = 0; i < 16 && record[0xC + i] >= 32; i++)
        name[i] = (char)record[0xC + i];
    name[i] = 0;
    return i > 0 ? name : title;
}

/* how long a bar is for so much health: a human's is 1; six times the health is not six times as long, or it would not fit the screen — how
   many hundreds there are is told by the marks */
static float Length(BYTE *who)
{
    float k = F32AT(who, 0x103C) / HUMAN;
    if (!(k > 0.02f))
        k = 0.02f;
    return powf(k, 0.6f);
}

/* a text in a buffer as the game's language keeps it */
typedef struct { WORD page, size; DWORD rest; __int64 owners, length; char text[320]; } Line;

static void Say(Line *l, const char *format, ...)
{
    va_list args;
    int n;
    va_start(args, format);
    n = _vsnprintf_s(l->text, sizeof l->text, _TRUNCATE, format, args);
    va_end(args);
    l->page = 0;
    l->size = 1;
    l->rest = 0;
    l->owners = -1;
    l->length = n >= 0 ? n : (int)strlen(l->text);
}

static int Wide(BYTE *font, const Line *l)
{
    int w = 0;
    __int64 i;
    for (i = 0; i < l->length; i++)
        w += *(short *)(font + 0x50 + (BYTE)l->text[i] * 2);
    return w;
}

static void Write(float x, float y, const Line *l, Rgba c, float alpha)
{
    BYTE *font = PTRAT(GAME(FONT), 0);
    if (!font || l->length <= 0 || alpha <= 0.02f)
        return;
    x = floorf(x);
    y = floorf(y);
    ((ModeFn)GAME(0x2143B0))(2);
    ((PointerFn)GAME(0x27080))(font);
    ((ColourFn)GAME(0x1F9AD0))(0, 0, 0, (BYTE)(220 * alpha));
    ((TextFn)GAME(0x27180))(x + 1, y + 1, l->text);
    ((TextFn)GAME(0x27180))(x - 1, y, l->text);
    ((ColourFn)GAME(0x1F9AD0))(c.r, c.g, c.b, (BYTE)(c.a * alpha));
    ((TextFn)GAME(0x27180))(x, y, l->text);
}

/* a line in the middle of the screen; one that is wider than the screen goes in two, between two of its words that stand four spaces apart (the keys of the first seconds) */
static void Centred(BYTE *view, BYTE *font, const char *text, float y, int unit, Rgba c, float alpha)
{
    int wide = (int)U32AT(view, 0x19C), n = (int)strlen(text), at = 0, i;
    Line l;
    Say(&l, "%s", text);
    if (Wide(font, &l) > wide - 8 * unit)
        for (i = 1; i + 4 < n; i++)
            if (!memcmp(text + i, "    ", 4) && (!at || abs(2 * i - n) < abs(2 * at - n)))
                at = i;
    if (at)
    {
        Say(&l, "%.*s", at, text);
        Write((wide - Wide(font, &l)) / 2.0f, y, &l, c, alpha);
        Say(&l, "%s", text + at + 4);
        y += (float)(unit * 5);
    }
    Write((wide - Wide(font, &l)) / 2.0f, y, &l, c, alpha);
}

static void Box(float x0, float y0, float x1, float y1, Rgba top, Rgba bottom)
{
    if (x1 > x0)
        ((QuadFn)GAME(0x216C70))(x0, y0, x1, y1, &top, &top, &bottom, &bottom);
}

/* a mark for every hundred of the health */
static void Marks(float x, float y0, float y1, float w, float hundreds, float clear)
{
    Rgba mark = {0, 0, 0, 200};
    int i, n = (int)ceilf(hundreds - 0.02f) - 1;
    mark.a = (BYTE)(mark.a * clear);
    if (n > 24)
        return;
    for (i = 1; i <= n; i++)
    {
        float at = floorf(x + w * i / hundreds);
        Box(at, y0, at + 1, y1, mark, mark);
    }
}

static int Points(float health)
{
    int p = (int)floorf(health / HUMAN * 100 + 0.5f);
    return p < 1 && health > 0 ? 1 : p < 0 ? 0 : p;
}

/* how much he has left, in the game's own numbers: those of whom it counts no health lose the other one */
static float Left(BYTE *who)
{
    return F32AT(who, U32AT(who, 0x12A4) & 8 ? 0xD58 : 0xD5C);
}

/* the player's own bar is by his health while the bars are shown; put away by their key, it is the game's own again (0.9.68: before, a bar was always
   over whoever the cursor touched, and the player's was never the game's) */
#define HUD_OURS (g_hud && g_bars)

/* the player's bar: its right end stays by the other one, it grows to the left */
static int HudWidth(int w)
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *view = PTRAT(GAME(VIEW), 0);
    int unit = *(int *)GAME(UNIT), most = view ? (int)(U32AT(view, 0x19C) / 2) - 2 * unit - 6 * unit : w, wide;
    if (!player || !HUD_OURS)
        return w;
    wide = (int)(w * Length(player));
    return wide < 8 * unit ? 8 * unit : wide > most ? most : wide;
}

static void Draw(BYTE *view);

/* the first thing of the bars' part of the function: under the bars go those over the heads */
static float OnFade(void)
{
    float a;
    Draw(PTRAT(GAME(VIEW), 0));
    a = ((FadeFn)GAME(0x13DD80))();
    if (PTRAT(GAME(POSSESSED), 0))
        a = 1;
    return g_alpha = a;
}

static void OnFrame(int x, int y, int w)
{
    int wide = HudWidth(w - 4) + 4;
    ((FrameFn)GAME(0x13C3D0))(x + w - wide, y, wide);
}

static void OnShadow(float x0, float y0, float x1, float y1, BYTE size, BYTE alpha)
{
    int w = (int)(x1 - x0) - 4, wide = HudWidth(w);
    ((ShadowFn)GAME(0x216E70))(x0 + w - wide, y0, x1, y1, size, alpha);
}

static void OnBar(int x, int y, int w, int h, float now, float health)
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *font = PTRAT(GAME(FONT), 0);
    int wide = HudWidth(w), unit = *(int *)GAME(UNIT), left = x + w - wide;
    ((BarFn)GAME(0x13C880))(left, y, wide, h, now, health);
    __try
    {
        static const Rgba pale = {236, 226, 200, 255}, grey = {170, 170, 170, 255};
        Line l;
        if (!player || (!HUD_OURS && !PTRAT(GAME(POSSESSED), 0)) || !font)
            __leave;
        ((ModeFn)GAME(0x2143B0))(1);
        if (HUD_OURS)
            Marks((float)left, (float)(y + 2), (float)(y + unit * 4 - 4), (float)wide, F32AT(player, 0x103C) / HUMAN, 1);
        if (PTRAT(GAME(POSSESSED), 0))
        {
            Say(&l, "%s  %d / %d", NameOf(player), Points(Left(player)), Points(F32AT(player, 0x103C)));
            Write((float)left, (float)(y - unit), &l, pale, g_alpha);
            if (g_say[SAY_LEAVE])
            {
                Line t;
                Say(&t, "%s", SAY(SAY_LEAVE));
                Write((float)(x + w + 4 * unit), (float)(y - unit), &t, grey, g_alpha);
            }
        }
        else
        {
            Say(&l, "%d / %d", Points(Left(player)), Points(F32AT(player, 0x103C)));
            Write((float)left, (float)(y - unit), &l, pale, g_alpha);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

/* a place of the level on the screen; 0 — behind the camera */
static int OnScreen(BYTE *view, const float at[3], float out[3])
{
    float eye[3];
    ((ViewPointFn)GAME(0x18960))(eye, at, (float *)(PTRAT(view, 0x1C0) + 0x40));
    if (eye[2] >= -1)
        return 0;
    ((ToScreenFn)GAME(0x4C5F0))(view, out, eye);
    return 1;
}

/* what was lost a moment ago is shown for a while: the end of the bar runs after the health. A bar is seen well while its owner is being hurt and
   HURT_SHOWN after; then it fades till it is a shade over his head (0.9.56) */
#define HURT_SHOWN 3000
#define SHADE 0.18f
typedef struct { BYTE *who; float late, last, clear; DWORD at, hurt; } Kept;

static Kept *KeptOf(BYTE *who, float now, int wanted)
{
    static Kept kept[64];
    DWORD t = GetTickCount();
    int i, old = 0;
    Kept *k;
    for (i = 0; i < 64; i++)
    {
        k = &kept[i];
        if (k->who == who && t - k->at < 1000)
        {
            float passed = (float)(t - k->at), to;
            k->late = now >= k->late ? now : k->late - passed * 0.0006f < now ? now : k->late - passed * 0.0006f;
            if (now < k->last - 0.0005f)
                k->hurt = t;
            k->last = now;
            to = wanted || (k->hurt && t - k->hurt < HURT_SHOWN) ? 1 : SHADE;
            k->clear = to > k->clear ? min(to, k->clear + passed * 0.008f) : max(to, k->clear - passed * 0.0012f);
            k->at = t;
            return k;
        }
        if (t - k->at > t - kept[old].at)
            old = i;
    }
    k = &kept[old];
    memset(k, 0, sizeof *k);
    k->who = who;
    k->late = k->last = now;
    k->clear = SHADE;
    k->at = t;
    return k;
}

/* a colour so much seen */
static Rgba Seen(Rgba c, float clear)
{
    c.a = (BYTE)(c.a * clear);
    return c;
}

static void Over(BYTE *view, Shown *s, int pointed)
{
    static const Rgba bright[] = {{235, 92, 70, 240}, {236, 206, 120, 240}, {146, 222, 118, 240}, {150, 196, 250, 240}, {120, 214, 240, 240}};
    static const Rgba dark[] = {{126, 24, 14, 240}, {128, 92, 26, 240}, {44, 112, 34, 240}, {44, 84, 142, 240}, {28, 104, 132, 240}};
    static const Rgba back0 = {18, 18, 20, 215}, back1 = {34, 32, 32, 215}, lost0 = {250, 240, 214, 220}, lost1 = {190, 176, 150, 220}, rim = {0, 0, 0, 235};
    static const Rgba white = {240, 236, 224, 255}, hint = {176, 200, 232, 255}, sells = {236, 206, 120, 255};
    BYTE *who = s->who, *font = PTRAT(GAME(FONT), 0);
    int unit = *(int *)GAME(UNIT);
    float at[3], p[3], most = F32AT(who, 0x103C), left = Left(who) / most, vigour = F32AT(who, 0xD58) / most, w, h, x, y, late, clear;
    Kept *kept;
    const char *friend_ = NetNameOf(who);
    int bar = g_bars != 0;
    if (Down(who) && !friend_)
        return;
    if (friend_)
        s->mood = MOOD_PLAYER;
    at[0] = F32AT(who, 0xB34);
    at[1] = F32AT(who, 0xB38) + s->top + 26 * max(0.8f, F32AT(who, 0x11E8));
    at[2] = F32AT(who, 0xB3C);
    if (!OnScreen(view, at, p))
        return;
    left = min(1, max(0, left));
    vigour = min(left, max(0, vigour));
    kept = KeptOf(who, left, pointed || friend_);
    late = kept->late;
    clear = kept->clear;
    w = floorf(11 * unit * Length(who));
    h = (float)max(4, unit + 1);
    if (w > U32AT(view, 0x19C) * 0.4f)
        w = floorf(U32AT(view, 0x19C) * 0.4f);
    x = floorf(p[0] - w / 2);
    y = floorf(p[1] - h);
    if (x + w < 0 || x > U32AT(view, 0x19C) || y < 0 || y > U32AT(view, 0x1A0))
        return;
    ((ModeFn)GAME(0x2143B0))(1);
    if (bar)
    {
        /* round the bar, not under it: through a shade of one it would be seen */
        Rgba r = Seen(rim, clear);
        Box(x - 1, y - 1, x + w + 1, y, r, r);
        Box(x - 1, y + h, x + w + 1, y + h + 1, r, r);
        Box(x - 1, y, x, y + h, r, r);
        Box(x + w, y, x + w + 1, y + h, r, r);
    }
    if (bar)
    {
        Box(x, y, x + w, y + h, Seen(back0, clear), Seen(back1, clear));
        Box(x + w * left, y, x + w * late, y + h, Seen(lost0, clear), Seen(lost1, clear));
    }
    if (bar)
    {
        /* what he has at hand is bright, the rest of his health — he is tired or stunned — is dim, as in the game's own bar */
        Rgba c = Seen(bright[s->mood], clear), d = Seen(dark[s->mood], clear), c2, d2;
        c2.r = c.r / 2, c2.g = c.g / 2, c2.b = c.b / 2, c2.a = c.a;
        d2.r = d.r / 2, d2.g = d.g / 2, d2.b = d.b / 2, d2.a = d.a;
        Box(x, y, x + w * left, y + h, c2, d2);
        Box(x, y, x + w * vigour, y + h, c, d);
    }
    if (bar)
        Marks(x, y, y + h, w, most / HUMAN, clear);
    /* (one who speaks has his words there) */
    if (font && !PTRAT(who, 0x1310) && clear > SHADE + 0.05f)
    {
        float words = (clear - SHADE) / (1 - SHADE);
        Line l;
        char *his = NULL, *trade = TradeWords(who, &his);
        const char *name = friend_ ? friend_ : s->mood == MOOD_OWN ? SAY(SAY_YOU) : his ? his : NameOf(who);
        if (bar)
            Say(&l, "%s  %d / %d", name ? name : "", Points(Left(who)), Points(most));
        else
            Say(&l, "%s", name ? name : "");
        Write(p[0] - Wide(font, &l) / 2.0f, y - 3, &l, white, words);
        if (friend_ && Down(who))
        {
            char lies[96];
            if (FallenWords(who, lies, sizeof lies))
            {
                Say(&l, "%s", lies);
                Write(p[0] - Wide(font, &l) / 2.0f, y - 3 - (int)U32AT(font, 0xC) - 1, &l, sells, 1);
                y -= (int)U32AT(font, 0xC) + 1;
            }
        }
        if (friend_)
        {
            char still[64];
            if (NetSilentWords(who, still, sizeof still))
            {
                Say(&l, "%s", still);
                Write(p[0] - Wide(font, &l) / 2.0f, y - 3 - (int)U32AT(font, 0xC) - 1, &l, sells, 1);
                y -= (int)U32AT(font, 0xC) + 1;
            }
        }
        if (pointed && s->mood != MOOD_OWN && !friend_ && !NetGuest() && g_key_body && g_say[SAY_ENTER])
        {
            Say(&l, "%s", SAY(SAY_ENTER));
            Write(p[0] - Wide(font, &l) / 2.0f, y - 3 - (int)U32AT(font, 0xC) - 1, &l, hint, words);
            y -= (int)U32AT(font, 0xC) + 1;
        }
        if (pointed && trade)
        {
            Say(&l, "%s", trade);
            Write(p[0] - Wide(font, &l) / 2.0f, y - 3 - (int)U32AT(font, 0xC) - 1, &l, sells, words);
        }
    }
}

/* whether he has a talk of the kit's own (OwnTalk: 40000…56999): then what he does when he sees the player may be asked for at any moment. The
   scripts of the game's own roles do more than talk — one of them wakes a skeleton */
static int HasOwnTalk(BYTE *who)
{
    BYTE *record = PTRAT(who, 0x10A0), *role = record ? PTRAT(record, 0x130) : NULL;
    int n = record ? (int)U32AT(record, 0x128) : 0, i;
    for (i = 0; role && i < n && i < 256; i++)
    {
        if (U32AT(role, 0) >= 40000 && U32AT(role, 0) < 57000)
            return 1;
        role = ((BYTE * (*)(BYTE *)) GAME(0x111440))(role);
    }
    return 0;
}

/* the world's thread, where the game runs the scripts of a meeting: he says what he says when he sees the player (FUN_1000b37e0 asks for it only
   while he is calm) */
static char Greets(void *data)
{
    __try
    {
        BYTE *who = (BYTE *)data, *player = PTRAT(GAME(PLAYER), 0);
        if (who == g_talk_with && player && !Down(who) && !Down(player) && !PTRAT(player, 0x1310) && !PTRAT(who, 0x1310) && HasOwnTalk(who))
            ((void (*)(BYTE *, BYTE *))GAME(0x1BD210))(who, player);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("play fault greets");
    }
    InterlockedExchange(&g_talk_told, (LONG)(GetTickCount() | 1));
    return 0;
}

/* another player (0.9.81): his figure and his bag, as the game opens those of a companion. What is put there is his: eck_stores.c tells him */
static int IsFriend(BYTE *who) { return who && NetNameOf(who) && !Down(who); }

static void AskTalk(BYTE *who)
{
    if (IsFriend(who))
    {
        ((void (*)(BYTE *, int, void *, __int64))GAME(0x139A50))(who, 1, NULL, 0);
        return;
    }
    if (who && TradeWith(who) == 1)
    {
        TradeAsk(who);
        return;
    }
    if (!who || !g_talk || *GAME(TALK_OPEN) || (g_talk_with && !(g_talk_told && Elapsed(GetTickCount(), (DWORD)g_talk_told) > 1000)))
        return;
    g_talk_told = 0;
    g_talk_with = who;
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Greets, who);
}

/* the game's own double click works only while Ctrl is held (mind+0x96E): in the place of the question whether it opens his bag — a companion's
   does — anybody else is talked to */
static BYTE OnTwice(BYTE *object)
{
    BYTE bag = ((BYTE(*)(BYTE *))GAME(0x11DB90))(object);
    if (!bag && IsFriend(PTRAT(object, 0x160)))
        return 1;
    if (!bag)
        AskTalk(PTRAT(object, 0x160));
    return bag;
}

/* without Ctrl, and not in a fight: two presses of the left button on the same place, somebody under the cursor (the game's own word for the button,
   0x49CDD0: only over the scene) */
static void Clicks(BYTE *player, BYTE *mouse)
{
    static DWORD first;
    static int was, x0, y0;
    int now = (int)U32AT(GAME(BUTTONS), 0) & 1, x = (int)U32AT(mouse, 0x18), y = (int)U32AT(mouse, 0x1C);
    if (now && !was)
    {
        DWORD t = GetTickCount();
        BYTE *mind = PTRAT(player, 0xD40);
        if (t - first < 450 && abs(x - x0) < 10 && abs(y - y0) < 10 && g_pointed && !player[0x12FE] && mind && !mind[0x96E])
        {
            AskTalk(g_pointed);
            first = 0;
        }
        else
            first = t;
        x0 = x;
        y0 = y;
    }
    was = now;
}

int PlayTalks(void)
{
    BYTE *who = g_pointed, *player = PTRAT(GAME(PLAYER), 0);
    float x, z;
    if (!who || !player || !g_talk || Down(who) || (!TradeWith(who) && !HasOwnTalk(who)))
        return 0;
    x = F32AT(who, 0xAB4) - F32AT(player, 0xAB4), z = F32AT(who, 0xABC) - F32AT(player, 0xABC);
    return x * x + z * z < 400 * 400.0f;
}

/* he has not begun it himself: what the player may say to him, as by the key T (whoever is nearest to the cursor) */
static void Talks(BYTE *player)
{
    if (!g_talk_with || !g_talk_told || Elapsed(GetTickCount(), (DWORD)g_talk_told) < 200)
        return;
    if (!PTRAT(player, 0x1310) && !*GAME(TALK_OPEN) && PTRAT(GAME(CONTROLLER), 0))
    {
        ((void (*)(BYTE *, int))GAME(0x1C3530))(PTRAT(PTRAT(GAME(CONTROLLER), 0), 0x60), 0);
        if (!*GAME(TALK_OPEN))
            Word(SAY_SILENT);
    }
    Log("talk %s", PTRAT(player, 0x1310) ? "begun" : *GAME(TALK_OPEN) ? "list" : "none");
    g_talk_with = NULL;
}

/* ------------------------------------------------------------------ the pace of time: the keys (eck_time.c does it) */

static const int Paces[5] = {1000, 500, 250, 100, 0};
static volatile LONG g_pace;            /* the number in Paces */

static void SetPace(int pace)
{
    InterlockedExchange(&g_pace, pace);
    TimeKeys(Paces[pace]);
}

void PaceTold(int thousandths)
{
    int i;
    for (i = 0; i < 5; i++)
        if (Paces[i] == thousandths)
            InterlockedExchange(&g_pace, i);
}

/* ------------------------------------------------------------------ the views: the key, the item of the game's menu, the mod they are (the user's points 64, 85) */

static wchar_t g_view_kept[MAX_PATH];   /* where a player's copy keeps the one he had last */

static int ViewsThere(void) { return g_key_view && (!g_view_mod || ModsFeature("views") == 1); }

static int KeptView(void)
{
    FILE *f;
    int view = VIEW_GAME;
    if (!_wfopen_s(&f, g_view_kept, L"rb") && f)
    {
        if (fscanf_s(f, "eck-view %d", &view) != 1 || view < VIEW_GAME || view >= VIEWS)
            view = VIEW_GAME;
        fclose(f);
    }
    return view;
}

/* the item of the menu says which view it is: always the same two texts for the game, their letters are written over */
static char *g_item[2];
static void ItemSays(int view)
{
    int i;
    for (i = 0; i < 2; i++)
    {
        const char *say = i && g_say_en[SAY_ITEM + view] ? g_say_en[SAY_ITEM + view] : g_say[SAY_ITEM + view];
        if (!g_item[i] || !say)
            continue;
        strcpy_s(g_item[i], 40, say);
        *(__int64 *)(g_item[i] - 8) = (__int64)strlen(g_item[i]);
    }
    MenuAnew();
}

static int NextView(void)
{
    int view = CameraNext();
    FILE *f;
    if (view < 0)
        return view;
    ItemSays(view);
    if (g_view_mod && !_wfopen_s(&f, g_view_kept, L"wb") && f)
    {
        fprintf(f, "eck-view %d\n", view);
        fclose(f);
    }
    return view;
}

static void OnViewItem(BYTE *menu)
{
    (void)menu;
    NextView();
}

/* the mod is switched, in the first menu of the game */
static void OnViewsMod(int on)
{
    int view = on ? KeptView() : VIEW_GAME;
    CameraSet(view);
    ItemSays(view);
}

/* before the menus of the game are looked at (SlotsStart) */
static void ViewItem(void)
{
    MenuItem item = {NULL, NULL, 2, 1, ViewsThere, NULL, OnViewItem, 1};
    static const char room[40] = {0};
    if (!g_say[SAY_ITEM])
        return;
    item.russian = g_item[0] = GameString(room, sizeof room - 1);
    item.english = g_item[1] = GameString(room, sizeof room - 1);
    if (!g_item[0] || !g_item[1])
        return;
    ItemSays(CameraView());
    MenuAdd(&item);
}

static unsigned __int64 OnKey(BYTE *self, unsigned __int64 key, unsigned __int64 flags)
{
    BYTE k = (BYTE)key;
    if (!(flags & 3) && k && !self[0xAC] && !self[0xAF] && PTRAT(GAME(PLAYER), 0))
    {
        if (k == *GAME(TALK_KEY) && !*GAME(TALK_OPEN) && TradeOn())
        {
            BYTE *who = g_pointed && TradeWith(g_pointed) ? g_pointed : TradeNearest();
            if (who && TradeWith(who) == 1 && !HasOwnTalk(who))
            {
                TradeAsk(who);
                return 0;
            }
        }
        if (k == g_key_slower)
            SetPace(min(g_pace + 1, 4));
        if (k == g_key_usual)
            SetPace(0);
        if (k == g_key_view && ViewsThere())
        {
            int view = NextView();
            if (view >= 0)
                Word(SAY_VIEW + view);
        }
        /* (a key that is held repeats: flag 1) */
        if (k == g_key_save)
        {
            int saved = SaveNow(PTRAT(GAME(PLAYER), 0));
            Word(saved ? SAY_SAVED : SAY_NOT_NOW);
            if (saved)
                SlotsQuick();
        }
        if (k == g_key_load)
        {
            if (LoadSaved(PTRAT(GAME(PLAYER), 0)))
                return 0;
            Word(SAY_NO_SAVE);
        }
        if (k == g_key_bars)
        {
            InterlockedXor(&g_bars, 1);
            Log("bars %ld", g_bars);
        }
        if (k == g_key_body)
        {
            BYTE *who = g_pointed, *away = PTRAT(GAME(POSSESSED), 0);
            if (!who && away)
                who = away;
            /* another player is nobody's body; the creatures of a game together are led by its host */
            if (who && (NetNameOf(who) || NetGuest()))
                who = NULL;
            if (who)
                g_wish = who;
            else
                Word(SAY_NOBODY);
        }
    }
    return ((KeyFn)GAME(0x120AA0))(self, key, flags);
}

static void Draw(BYTE *view)
{
    static DWORD first;
    __try
    {
        SlotsScene();
        if (g_key_load)
            SavesName(SAY(SAY_TO_SAVE));
        /* the light of the level is not ready: the picture stays dark, the words of the keys may be read meanwhile */
        if (GroundDark() > 0.004f && view && PTRAT(GAME(THEME), 0))
        {
            /* (as the game's own black picture between two levels is made: FUN_100129760) */
            void (*point)(float, float) = (void (*)(float, float))GAME(0x1F98E0);
            float w = (float)U32AT(view, 0x19C), h = (float)U32AT(view, 0x1A0);
            ((ModeFn)GAME(0x2143B0))(0);
            ((ModeFn)GAME(0x2143B0))(1);
            ((void (*)(void))GAME(0x1F9840))();
            ((ColourFn)GAME(0x1F9AD0))(0, 0, 0, (BYTE)(255 * GroundDark()));
            point(0, 0);
            point(0, h);
            point(w, h);
            point(w, 0);
            ((void (*)(void))GAME(0x1F9B50))();
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("play fault menu");
    }
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *mouse = PTRAT(GAME(MOUSE), 0), *font = PTRAT(GAME(FONT), 0), *best = NULL;
        int now = g_shown_now, n = g_shown_count[now], i, unit = *(int *)GAME(UNIT);
        float near_ = 1;
        /* the game puts its own ear there with every level */
        if (view && PTRAT(view, 0x248) == GAME(0x120AA0) && (g_key_body || g_key_bars || g_key_slower || g_key_save || g_key_view || TradeOn()))
            PTRAT(view, 0x248) = (BYTE *)OnKey;
        if (view && player && *GAME(HUD_SHOWN) && *(volatile DWORD *)GAME(IN_LEVEL) && g_scene && SceneOf(player) == g_scene && PTRAT(view, 0x1C0))
        {
            if (g_shown_in[now].locale != *(DWORD *)GAME(LOCALE) || g_shown_in[now].first != FirstOf(g_scene))
                n = 0;
            Talks(player);
            ((PointerFn)GAME(0x2141E0))(PTRAT(GAME(THEME), 0));
            ((AlphaFn)GAME(0x214260))(1, 1);
            for (i = 0; i < n && (g_key_body || g_talk || NetOn()) && mouse; i++)
            {
                /* the one whose body the cursor touches: the way from his head to his feet, a little wider than he is */
                float head[3], feet[3], a[3], b[3], mx = (float)(int)U32AT(mouse, 0x18), my = (float)(int)U32AT(mouse, 0x1C), dx, dy, t, far_, wide;
                BYTE *who = g_shown[now][i].who;
                if (!who)
                    continue;
                memcpy(head, who + 0xB34, 12);
                memcpy(feet, who + 0xADC, 12);
                if (!g_shown[now][i].seen || Down(who) || !OnScreen(view, head, a) || !OnScreen(view, feet, b))
                    continue;
                dx = b[0] - a[0], dy = b[1] - a[1];
                t = dx * dx + dy * dy > 1 ? ((mx - a[0]) * dx + (my - a[1]) * dy) / (dx * dx + dy * dy) : 0;
                t = min(1, max(0, t));
                dx = a[0] + dx * t - mx, dy = a[1] + dy * t - my;
                far_ = sqrtf(dx * dx + dy * dy);
                /* so many centimetres round him, on the screen */
                wide = (int)U32AT(view, 0x1A0) * F32AT(PTRAT(view, 0x1A8), 0xB4) * 0.5f * (32 * max(0.8f, F32AT(who, 0x11E8))) / max(50, a[2]);
                if (far_ < wide && far_ / wide < near_)
                    near_ = far_ / wide, best = who;
            }
            g_pointed = best;
            if ((g_talk || NetOn()) && mouse)
                Clicks(player, mouse);
            /* the name of the one under the cursor without a bar — only for whoever can take his body */
            /* (the window of the trade is dark glass: what is written under it is seen through it) */
            for (i = n - 1; i >= 0 && !TradeIsOpen(); i--)
            {
                Shown s = g_shown[now][i];
                if (s.who && ((best == s.who && (g_bars || g_key_body || TradeWith(best))) || (g_bars && s.seen) || NetNameOf(s.who)))
                    Over(view, &s, best == s.who);
            }
            if (!first)
                first = GetTickCount() | 1;
            /* (the window of the places for the saves would let the words through, and that of the skills, the key K) */
            if (font && !SlotsShown() && !PTRAT(GAME(SKILLS), 0))
            {
                static const Rgba pale = {214, 220, 230, 255};
                DWORD t = Elapsed(GetTickCount(), first);
                Line l;
                char *text = NULL, waits[160];
                float a = 1;
                if (NetWaits(waits, sizeof waits))
                    text = waits;
                else if (g_said && Elapsed(GetTickCount(), g_said) < 2500)
                    text = g_said_words ? g_said_words : SAY(g_said_what), a = min(1, (2500 - (int)Elapsed(GetTickCount(), g_said)) / 500.0f);
                /* (the open bag would lie over it) */
                else if (t < 18000 && !TradeIsOpen() && !(PTRAT(GAME(PLAYER), 0) && ((BYTE * (*)(BYTE *)) GAME(0x132910))(PTRAT(GAME(PLAYER), 0))))
                {
                    /* (in a mod there are no keys of the kit's to tell of, only that the movements are waiting to be learned and that there are other views: one after the other) */
                    int second = t >= 9000;
                    char *moves = SkillsIdle(player) ? SAY(SAY_MOVES) : NULL, *views = g_view_mod && ViewsThere() ? SAY(SAY_VIEWS) : NULL;
                    text = second ? NULL : SAY(SAY_HINT), a = min(1, ((second ? 18000 : 9000) - t) / 1500.0f);
                    if (!SAY(SAY_HINT))
                        text = second ? (moves ? views : NULL) : moves ? moves : views;
                }
                if (text)
                    Centred(view, font, text, (float)(unit * 27), unit, pale, a);
                if (g_pace && g_say[SAY_PACE + g_pace])
                {
                    static const Rgba slow = {150, 200, 255, 255};
                    Say(&l, "%s", SAY(SAY_PACE + g_pace));
                    Write(((int)U32AT(view, 0x19C) - Wide(font, &l)) / 2.0f, (float)(unit * 4), &l, slow, 1);
                }
            }
        }
        else
            g_pointed = g_talk_with = NULL;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_pointed = g_talk_with = NULL;
    }
}

int InAnyBody(DispatchFn use, DWORD key, BYTE *who)
{
    BYTE *own = PTRAT(GAME(POSSESSED), 0);
    int done;
    if (!own || own != g_own || who != PTRAT(GAME(PLAYER), 0))
        return use(key, who);
    InterlockedIncrement(&g_using);
    PTRAT(GAME(POSSESSED), 0) = NULL;
    done = use(key, who);
    PTRAT(GAME(POSSESSED), 0) = own;
    InterlockedDecrement(&g_using);
    return done;
}

static int UseMind(DWORD key, BYTE *who) { return InAnyBody((DispatchFn)GAME(0x1E5B90), key, who); }
static int UseForce(DWORD key, BYTE *who) { return InAnyBody((DispatchFn)GAME(0x249A10), key, who); }
static int UseEnergy(DWORD key, BYTE *who) { return InAnyBody((DispatchFn)GAME(0x28F9E0), key, who); }
static int UseDisplace(DWORD key, BYTE *who) { return InAnyBody((DispatchFn)GAME(0x258110), key, who); }

/* ------------------------------------------------------------------ the way in */

static int g_calls = CALLS;

/* in the main thread, which is the one that draws: nobody runs the changed instructions meanwhile */
static char Hook(void *data)
{
    void *const ours[CALLS] = {(void *)OnFade, (void *)OnFrame, (void *)OnShadow, (void *)OnBar, (void *)OnTwice,
                               (void *)UseMind, (void *)UseForce, (void *)UseEnergy, (void *)UseDisplace};
    BYTE *page = (BYTE *)data;
    DWORD old;
    int i;
    for (i = 0; i < CALLS; i++)
    {
        /* mov rax, ours; jmp rax */
        BYTE *p = page + i * 16;
        p[0] = 0x48;
        p[1] = 0xB8;
        memcpy(p + 2, &ours[i], 8);
        p[10] = 0xFF;
        p[11] = 0xE0;
    }
    VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old);
    for (i = 0; i < g_calls; i++)
    {
        BYTE *at = GAME(Calls[i]);
        if (at[0] != 0xE8 || !VirtualProtect(at, 5, PAGE_EXECUTE_READWRITE, &old))
        {
            Log("play off call=%lX", Calls[i]);
            return 0;
        }
        *(int *)(at + 1) = (int)(page + i * 16 - (at + 5));
        VirtualProtect(at, 5, old, &old);
        FlushInstructionCache(GetCurrentProcess(), at, 5);
    }
    if (g_key_view)
        CameraHook();
    InterlockedExchange(&g_on, 1);
    Log("play on body=%d bars=%ld hud=%d as=%X save=%d", g_key_body, g_bars, g_hud, g_as, g_key_save);
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    return 0;
}

/* powers — the calls of «use a power» are the abilities' already */
void PlayStart(BYTE *image, const wchar_t *dir, int powers)
{
    BYTE *page;
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "play"))
        return;
    if (g_key_slower && !TimeReady())
        g_key_slower = g_key_usual = 0;
    if (g_key_save && !SavesStart(image, dir))
        g_key_save = g_key_load = 0;
    if (g_view_mod)
    {
        _snwprintf_s(g_view_kept, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_view.txt", dir);
        g_view_first = ModsFeature("views") == 1 ? KeptView() : VIEW_GAME;
        ModsWatch("views", OnViewsMod);
    }
    if (g_key_view && !CameraStart(image, g_view_first, g_told))
        g_key_view = 0;
    if (g_key_view)
        ViewItem();
    if (powers)
        g_calls = CALL_MIND;
    else if (!PlacesRight(image, Powers, sizeof Powers / sizeof Powers[0], "play"))
        return;
    if (!QueuesReady() || (page = NearPage()) == NULL)
    {
        Log("play off queues-or-page=none");
        return;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hook, page);
}

/* from the module's loop: the tick is put in again when a full queue lost it */
void PlayWatch(void)
{
    static DWORD clock;
    static ULONGLONG moved;
    DWORD now;
    if (!g_on)
        return;
    now = SIM_NOW();
    if (now == clock)
    {
        moved = 0;
        return;
    }
    clock = now;
    if (!moved)
        moved = GetTickCount64();
    if (GetTickCount64() - g_ticked > 3000 && GetTickCount64() - moved > 3000)
    {
        g_ticked = GetTickCount64();
        Log("play tick again");
        ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    }
}
