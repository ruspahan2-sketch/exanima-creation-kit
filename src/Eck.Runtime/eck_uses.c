/*
 * What somebody uses, in a game together (0.9.85; spec §16): a salve or an elixir on another, a brick in a wall that opens a secret door, the stone hand of exanima67.
 *
 * The game does such a thing at the click of its own player and in his world alone. In a game together that was one world of several:
 *  - a salve on a friend healed his body in the game of the one who gave it, and the next snapshot took it back; he himself felt nothing of it, and the salve was gone;
 *  - the brick of exanima03 opened the door in the game of the one who had pressed it, and there the host, who leads the door, shut it again: a guest could not open it at all;
 *  - the hand of exanima67 calls those who see it (its script: WitnessRole), and the creatures are the host's.
 *  - a jar can be used where it stands, and a shirt cleaned or mended where it lies: in the other games the jar was full and the shirt torn as before.
 * So the one who clicks tells the others. What is meant for a body is done to it by the game that counts him; what a thing of the level does it does in every copy: the brick goes in, the hand glows and sounds, and
 * the door opens where it is led, and with it everywhere.
 *
 * What else a click sets off is the clicker's own: a book that teaches him a power, the compass, the cards; a teleporter takes him to another level, and that goes the way of all levels (eck_net.c, OnTravel).
 * The buttons are plates (eck_things.c). The places: FUN_10011d720, FUN_1001a7d40, FUN_10011c310, FUN_10011cb70; the evidence: research/evidence/net_report.md, §13.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"

#define CONTROLLER 0x4EFD70     /* what the player may do; the first of the two functions of a click is given it */
#define MIXER 0x4EEBD0
#define CHILDREN 0x118          /* of an object: so many hang on it, less one; +0x120 — their list */
#define ITS_NAME 0x140
#define PLACE 0x64
#define RECORD 0x180            /* the number of what is written of it, */
#define NOW 0x184               /* and the word that changes: 0xFF0000 — it is used up */
#define KIND 0x7000             /* +8 of an object: a thing of the level is 0x4000 */
#define A_LEVEL_THING 0x4000
#define SECTORS 0x3C4           /* of a scene: so many, less one; +0x3C8 — their list */

#define STATE 0xDF4
#define POOL 0xDC4              /* the health that is still to come of a salve: a little of it at every step */
#define MARKS 0xDF8
#define BRISK 0x800000          /* an elixir: his breath comes back quicker, till +0x12A0 */
#define BRISK_TILL 0x12A0
#define BRISK_FOR 1800
#define HIPS 0xAB4

/* what the player has taken to use: +0x18 — the window of the level, +0x28 — where the thing has been taken from: the same window, when it lies in the level, +0x30 — then the thing itself; +0x108 — so many things are
   being cleaned and mended, +0x110 — their list, 0x20 each: +0x18 — which one, when it lies in the level */
#define H_WINDOW 0x18
#define H_FROM 0x28
#define H_THING 0x30
#define H_WORKS 0x108
#define H_LIST 0x110
#define WORK_LASTS 2400         /* milliseconds: the game takes two seconds over it (0x3125B8) */

static const Site Places[] = {
    {"Used", 0x11D720, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 D8 48 89 CB 48 89 D6 45 30 E4 8B"},
    {"UsedAlso", 0x1A7D40, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D C8 48 89 7D D0 48 89 75 D8 4C 89 65"},
    {"Uses", 0x11CB70, 24, "53 57 56 41 54 48 8D 64 24 98 48 89 CB 48 8B 0D DC DD 37 00 E8 B7 29 F1"},
    {"UsedOn", 0x11C310, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CE 48 89 D7 8B 4E 20 BA 00 00"},
    {"PartOf", 0x1041B0, 24, "53 56 48 8D 64 24 C8 89 D3 48 8D 54 24 20 E8 ED FB FF FF 84 C0 75 05 31"},
    {"Played", 0x17CF80, 24, "8B 0D 4A C8 31 00 8B 05 04 3D 37 00 48 29 C1 48 B8 CF F7 53 E3 A5 9B C4"},
    {"SoundOf", 0xCC810, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D F8 C7 45 F4 00 00 00 00 48 8D 45 D0"},
    {"Sound", 0xCD130, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"SceneLock", 0x1A410, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 4F 6F FE FF 90 48 8D 64 24"},
    {"SceneUnlock", 0x1A430, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 3F 6F FE FF 90 48 8D 64 24"},
};

typedef char (*UsedFn)(BYTE *controller, BYTE *node);
typedef char (*AlsoFn)(BYTE *node, DWORD record, BYTE *what);
typedef void (*OnFn)(BYTE *hand, BYTE *who);
typedef DWORD64 (*UsesFn)(BYTE *hand, DWORD64 more);
static UsedFn g_used;
static AlsoFn g_also;
static OnFn g_on_him;
static UsesFn g_uses;
static int g_able;
static BYTE *volatile g_scene;

enum { USED_BRICK = 1, USED_HAND, USED_ON };

#pragma pack(push, 1)
typedef struct
{
    BYTE what, of, brisk, rest;     /* of, id — on whom: OF_PLAYER and his place, OF_CREATURE and its number; brisk — an elixir */
    DWORD id;
    float much;                     /* what a salve adds */
    float place[3];                 /* of the thing that has been used, and its name: the numbers of a level's records need not be the same in two saves */
    char name[16];
} Use;
#pragma pack(pop)

/* what is written of a mechanism: +0 — its class, +1 — its kind */
static BYTE *Mechanism(const BYTE *node)
{
    DWORD record = U32AT(node, RECORD);
    BYTE *part = record ? ((BYTE *(*)(DWORD, DWORD))GAME(0x1041B0))(record, 0x10000) : NULL;
    return part ? part + 8 : NULL;
}

static int IsThe(const BYTE *node, int what)
{
    const BYTE *m = Mechanism(node);
    return m && (what == USED_BRICK ? m[0] == 0 && m[1] == 1 : m[0] == 2 && m[1] == 3);
}

static int Others(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        if (i != WireMe() && NetHere(i))
            return 1;
    return 0;
}

/* ------------------------------------------------------------------ a thing of the level */

static void TellThing(int what, const BYTE *node)
{
    Use u;
    if (WireMe() < 0 || !Others())
        return;
    memset(&u, 0, sizeof u);
    u.what = (BYTE)what;
    memcpy(u.place, node + PLACE, 12);
    memcpy(u.name, node + ITS_NAME, 16);
    WireSay(WIRE_ALL, SAY_USED, &u, sizeof u);
    Log("uses %.16s, told", u.name);
}

/* the main thread: a click of this player */
static char OnUsed(BYTE *controller, BYTE *node)
{
    int brick = 0;
    char done;
    __try
    {
        brick = g_able && node && !(U32AT(node, NOW) & 0xFF0000) && IsThe(node, USED_BRICK);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault look");
    }
    done = g_used(controller, node);
    __try
    {
        ThingsPressed(node);
        if (brick)
            TellThing(USED_BRICK, node);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault used");
    }
    return done;
}

static char OnAlso(BYTE *node, DWORD record, BYTE *what)
{
    char done = g_also(node, record, what);
    __try
    {
        if (done && g_able && node && what && what[0] == 2 && what[1] == 3)
            TellThing(USED_HAND, node);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault also");
    }
    return done;
}

/* the thing of this copy another speaks of: the nearest one of that name, not farther than a metre */
static BYTE *TheThing(BYTE *scene, const Use *u)
{
    BYTE *lock = PTRAT(GAME(0x49C1F0), 0), *best = NULL;
    float nearest = 100;
    int i, j;
    if (!lock)
        return NULL;
    ((void (*)(BYTE *))GAME(0x1A410))(lock);
    __try
    {
        for (i = 0; i <= (int)U32AT(scene, SECTORS) && i < 10000; i++)
        {
            BYTE *sector = PTRAT(PTRAT(scene, SECTORS + 4), i * 8);
            for (j = 0; sector && j <= (int)U32AT(sector, CHILDREN) && j < 100000; j++)
            {
                BYTE *node = PTRAT(PTRAT(sector, CHILDREN + 8), j * 8);
                float d;
                if (!node || (U32AT(node, 8) & KIND) != A_LEVEL_THING || memcmp(node + ITS_NAME, u->name, 16) || !IsThe(node, u->what))
                    continue;
                d = fabsf(F32AT(node, PLACE) - u->place[0]) + fabsf(F32AT(node, PLACE + 4) - u->place[1]) + fabsf(F32AT(node, PLACE + 8) - u->place[2]);
                if (d < nearest)
                {
                    nearest = d;
                    best = node;
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault walk");
        best = NULL;
    }
    ((void (*)(BYTE *))GAME(0x1A430))(lock);
    return best;
}

/* the main thread: the same as at the click of the other */
static char Does(void *data)
{
    Use *u = (Use *)data;
    __try
    {
        BYTE *scene = g_scene, *controller = PTRAT(GAME(CONTROLLER), 0), *node = scene && *(volatile DWORD *)GAME(IN_LEVEL) ? TheThing(scene, u) : NULL;
        if (node && u->what == USED_BRICK && controller)
            g_used(controller, node);
        else if (node && u->what == USED_HAND)
            g_also(node, U32AT(node, RECORD), Mechanism(node));
        Log("uses %.16s here: %s", u->name, node ? "done" : "there is none");
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault here");
    }
    free(data);
    return 0;
}

/* ------------------------------------------------------------------ on somebody */

/* the main thread: this player has a salve or an elixir in his hand and has clicked somebody with it. (Whoever lies without feeling the game does not take for one who can be treated: he is to be raised first) */
static void OnHim(BYTE *hand, BYTE *who)
{
    float pool = 0;
    DWORD marks = 0, till = 0, id = 0;
    int of = 0;
    __try
    {
        of = g_able && who && NetLed(who) ? NetAny(who, &id) : 0;
        if (of)
        {
            /* (what the game of the one he belongs to makes of it comes with his snapshots) */
            pool = F32AT(who, POOL);
            marks = U32AT(who, MARKS);
            till = U32AT(who, BRISK_TILL);
            F32AT(who, POOL) = 0;
            U32AT(who, MARKS) = marks & ~BRISK;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault whom");
        of = 0;
    }
    g_on_him(hand, who);
    if (!of)
        return;
    __try
    {
        Use u;
        memset(&u, 0, sizeof u);
        u.what = USED_ON;
        u.of = (BYTE)of;
        u.id = id;
        u.much = F32AT(who, POOL);
        u.brisk = (U32AT(who, MARKS) & BRISK) != 0;
        F32AT(who, POOL) = pool;
        U32AT(who, MARKS) = (U32AT(who, MARKS) & ~BRISK) | (marks & BRISK);
        U32AT(who, BRISK_TILL) = till;
        if (u.much > 0 || u.brisk)
        {
            WireSay(of == OF_CREATURE ? 0 : (int)id, SAY_USED, &u, sizeof u);
            Log("uses on %s %X: %.2f%s, told", of == OF_CREATURE ? "creature" : "player", id, u.much, u.brisk ? " elixir" : "");
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault on him");
    }
}

/* the world's thread: somebody this game counts has been treated by another player */
static void Treated(int from, const Use *u)
{
    BYTE *who = u->of == OF_PLAYER ? (u->id == (DWORD)WireMe() ? NetMine() : NULL) : u->of == OF_CREATURE && WireMe() == 0 ? NetCounts(u->id) : NULL;
    if (!who || !(u->much >= 0 && u->much <= 4))
        return;
    F32AT(who, POOL) = min(4.0f, max(0.0f, F32AT(who, POOL)) + u->much);
    if (u->brisk)
    {
        static int sound;
        if (!sound)
            sound = ((int (*)(const char *))GAME(0xCC810))(GameString("LqdA_Pour_01", 12));
        U32AT(who, MARKS) |= BRISK;
        U32AT(who, BRISK_TILL) = (DWORD)((__int64 (*)(void))GAME(0x17CF80))() + BRISK_FOR;
        if (sound > 0 && PTRAT(GAME(MIXER), 0))
            ((void (*)(void *, int, const float *, float, float, DWORD))GAME(0xCD130))(PTRAT(GAME(MIXER), 0), sound, (const float *)(who + HIPS), 0.5f, 1, 0);
    }
    if (who == NetMine())
        NetSay(u->brisk ? "elixir" : "salve", WireName(from));
    Log("uses of %d on %s %X: %.2f%s", from, u->of == OF_CREATURE ? "creature" : "player", u->id, u->much, u->brisk ? " elixir" : "");
}

/* ------------------------------------------------------------------ what lies in the level */

int UsesSpent(const BYTE *node)
{
    const BYTE *m;
    if (!g_able || !(U32AT(node, NOW) & 0xFF0000) || !U32AT(node, RECORD))
        return 0;
    m = Mechanism(node);
    return m && m[0] == 1;
}

typedef struct { BYTE *scene; DWORD id, when; } Work;

/* the main thread: what was being cleaned or mended is ready */
static char Ready(void *data)
{
    Work *w = (Work *)data;
    if (w->scene == g_scene && (int)(GetTickCount() - w->when) < 0)
    {
        Later(Ready, w);
        return 0;
    }
    __try
    {
        BYTE *body = w->scene == g_scene ? ThingsBody(w->id) : NULL;
        if (body)
            ThingsAnew(PTRAT(body, 0x18));
        Log("uses thing %X: mended or cleaned%s", w->id, body ? ", told" : ", gone");
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault ready");
    }
    free(w);
    return 0;
}

/* the main thread: this player clicks something, or somebody, with what he has taken to use */
static DWORD64 OnUses(BYTE *hand, DWORD64 more)
{
    BYTE *lies = NULL;
    DWORD now = 0;
    int works = 0;
    DWORD64 done;
    __try
    {
        if (g_able && Others())
        {
            lies = PTRAT(hand, H_FROM) == PTRAT(hand, H_WINDOW) ? PTRAT(hand, H_THING) : NULL;
            now = lies ? U32AT(lies, NOW) : 0;
            works = (int)U32AT(hand, H_WORKS);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        lies = NULL;
        Log("uses fault with");
    }
    done = g_uses(hand, more);
    __try
    {
        if (lies && U32AT(lies, NOW) != now)
            ThingsAnew(lies);
        if (g_able && Others() && (int)U32AT(hand, H_WORKS) == works + 1)
        {
            BYTE *node = PTRAT(PTRAT(hand, H_LIST) + works * 0x20, 0x18), *body = node ? PTRAT(node, 0x160) : NULL;
            Work *w = body ? (Work *)malloc(sizeof *w) : NULL;
            if (w && ThingsNumber(body, &w->id))
            {
                w->scene = g_scene;
                w->when = GetTickCount() + WORK_LASTS;
                Later(Ready, w);
            }
            else
                free(w);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("uses fault after");
    }
    return done;
}

/* ------------------------------------------------------------------ from the wire */

void UsesHeard(int from, const BYTE *data, int size)
{
    Use u, *copy;
    if (!g_able || size != (int)sizeof u || from < 0 || from >= MAX_PLAYERS || !NetHere(from))
        return;
    memcpy(&u, data, sizeof u);
    if (u.what == USED_ON)
    {
        __try
        {
            Treated(from, &u);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("uses fault treated");
        }
        return;
    }
    if ((u.what != USED_BRICK && u.what != USED_HAND) || !Sane(u.place, 3, 1e6f) || !NetInside(u.place))
        return;
    copy = (Use *)malloc(sizeof *copy);
    if (!copy)
        return;
    *copy = u;
    Later(Does, copy);
}

void UsesLevel(BYTE *scene) { g_scene = scene; }

int UsesBegin(BYTE *image)
{
    if (PlacesRight(image, Places, sizeof Places / sizeof Places[0], "uses"))
    {
        g_used = (UsedFn)Detour(0x11D720, 5, (void *)OnUsed);
        g_also = (AlsoFn)Detour(0x1A7D40, 9, (void *)OnAlso);
        g_on_him = (OnFn)Detour(0x11C310, 5, (void *)OnHim);
        g_uses = (UsesFn)Detour(0x11CB70, 5, (void *)OnUses);
    }
    g_able = g_used && g_also && g_on_him && g_uses;
    return g_able;
}
