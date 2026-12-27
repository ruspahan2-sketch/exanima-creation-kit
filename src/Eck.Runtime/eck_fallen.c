/*
 * Who lies there, in a game together (0.9.81; spec §16).
 *
 * Nobody dies for good. Whoever is struck down for the last time keeps a little of his health, whatever he is hit with, and lies without feeling, as one whose vigour is gone. A friend who stands beside him for some
 * seconds raises him with a quarter of his health; the same friend may search him as the game has it (Ctrl and a double click) and drag him, and while he does the other does not rise. Nobody comes - he comes to
 * himself after a while, with a tenth.
 *
 * The game has a way of its own with a player who has lost his senses: five seconds later the screen goes black, everybody in the level is set down anew and forgets what he was about, and he wakes (FUN_100125440,
 * FUN_1001253c0, FUN_100125270). Among others that would be done to them as well, so he wakes here as the game's own people do (FUN_1000aa900: +0x1044 is the moment). Alone in a level he has the game's way.
 *
 * One's own game counts one's body, so it asks where the others stand. How far he has come is in his snapshots (the place of the sequence he plays, which one who lies has not): the others see it over him.
 *
 * To drag one who lies, the game ties the part under the mouse to a place in the world and moves that place (FUN_10011a690, FUN_10011a180). A body another game counts is put where its snapshots have it: here the tie
 * does nothing to it, and what it says - which part, where on it, to what place - goes to the one who counts the body with every snapshot of one's own. There the part is tied in the same way. What is not told
 * any more is let go.
 *
 * Whoever falls down a chasm - deeper than any stairs lead from where he has stood last - stands beside a friend again, and the host pays for it with some of his health, never with the last of it.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "eck_net.h"

#define LIES 10000              /* so long he lies when nobody is there who could raise him */
#define WAITS 40000             /* and when somebody is */
#define HELPS 4000              /* so long a friend stands beside him */
#define BESIDE 250.0f
#define BOTTOM 0.05f            /* of his health */

#define STATE 0xDF4
#define IS_DOWN 0x800
#define SENSELESS 0xA00
#define COMES_ROUND 0x1044      /* the moment he comes to himself */
#define QUICK 5500              /* one a friend has raised is so much farther on the way to his strength: the game gives it eight seconds */
#define FEET 0xADC
#define HIPS 0x2C4
#define FLESH 0x1A000000        /* +0xC of an object: a character */

#define HAND 0x4EFDD0           /* what the player's mouse holds: +8 — how, +0x10 — the object of the picture */
#define PULLS 0x8000
#define WORLD 0x49B2E0          /* what a tie to a place of the world is tied to */
#define TIES 0x31C              /* of a body: how many, +0x320 — the list; of a tie: where on the body, +0x10 — where to, +0x30 — the other, +0x38 — marks, +0x3C — how hard */
#define TIE 0x68
#define HARD 0.5f

#define DEEP 900.0f             /* so far under the place he stood at he has fallen down a chasm; if he lies there already, half of it is enough */
#define FALLS 0x11A4            /* how far the game is with one who falls (FUN_100168bc0): 1 - more than five centimetres a step, 2 - there is no floor under him at all, 3 - it goes dark; +0x11A0 - since when he is in the second */
#define FALLS_FOR 700           /* the game gives him a second */
#define PRICE 0.15f             /* of the whole of the host's health */
#define DARK 0x4F0690           /* 1 - the picture and the sounds go away with him, 2 - it is black, silent, and the world stands: since the third of these stages, within three seconds (0x13D7C0, 0x13D810) */
#define LOUDNESS 0x2B3CC0       /* of everything */

static const Site Places[] = {
    {"TieTo", 0x8AC10, 24, "55 48 89 E5 48 8D A4 24 10 FF FF FF 48 89 9D 30 FF FF FF 48 89 BD 38 FF"},
    {"Pulling", 0x11A180, 24, "53 57 56 41 54 48 8D 64 24 88 48 89 CB 48 89 D6 44 89 C7 48 83 7B 10 00"},
    {"Senseless", 0x125440, 24, "48 8D 64 24 D8 89 C8 E8 54 83 01 00 E8 FF 3C FF FF B1 01 E8 D8 3F 01 00"},
    {"WakesUp", 0x7E3A0, 24, "48 8D 64 24 D8 48 89 C8 3B 50 14 7E 13 0F 1F 00 48 8B 80 20 04 00 00 48"},
    {"DarkEnds", 0x13D7E0, 24, "48 8D 64 24 D8 83 3D A4 2E 3B 00 02 75 0A 83 2D 6B C0 35 00 01 0F 1F 00"},
};

typedef void (*TieFn)(BYTE *body, BYTE *to, const float *on, const float *place, float length, float hard);
typedef void (*WakeFn)(BYTE *body, int steps);

typedef struct { BYTE of, part; DWORD id; float at[3], to[3]; } Pull;
#define PULL_SIZE 26
#define SEARCHES 255            /* the part of one who is searched */

static int g_able;              /* the code is where it is expected */

/* what each of the others does to one who lies: told with his snapshots */
static struct { Pull pull; DWORD came; BYTE *who, *part; } g_does[MAX_PLAYERS];

static float g_raised;          /* how far a friend has raised this player, 0…1 */
#define SAFE 3                  /* so many places he has stood at are kept, a metre and more from one another: the last may be a step from the edge he falls over */
static float g_safe[SAFE][3];   /* the last one first */
static float g_height;          /* and how high he stood */
static int g_stood;
static DWORD g_down[MAX_PLAYERS];

static volatile LONG g_among;   /* the clock of the last step with somebody else in the level, | 1 */

/* the main thread, every picture while the player lies without feeling and the game has not begun its own way with him */
typedef void (*SenselessFn)(int);
static SenselessFn g_senseless;
static void Senseless(int how)
{
    static DWORD shut;
    if (!NetOn() || !g_among || Elapsed(GetTickCount(), (DWORD)g_among) > 2000)
    {
        g_senseless(how);
        return;
    }
    if (GetTickCount() - shut > 1000)
    {
        /* he holds nothing with the mouse, and his bags are shut */
        ((void (*)(void))GAME(0x119150))();
        ((void (*)(int))GAME(0x139430))(1);
    }
    shut = GetTickCount();
}

int FallenBegin(BYTE *image)
{
    if (PlacesRight(image, Places, sizeof Places / sizeof Places[0], "fallen"))
        g_senseless = (SenselessFn)Detour(0x125440, 5, (void *)Senseless);
    g_able = g_senseless != NULL;
    return g_able;
}

void FallenLevel(void)
{
    memset(g_does, 0, sizeof g_does);
    memset(g_down, 0, sizeof g_down);
    g_stood = 0;
    g_raised = 0;
}

float FallenRaised(void) { return g_raised; }

/* ------------------------------------------------------------------ to drag him */

static int PartAt(BYTE *who, const BYTE *part)
{
    int n = (int)U32AT(who, 0x910), i;
    for (i = 0; i < n && i < 64; i++)
        if (PTRAT(PTRAT(who, 0x918), i * 8) == part)
            return i;
    return -1;
}

/* whom this player's mouse pulls: one another game counts */
static int Pulls(Pull *p)
{
    BYTE *hand = PTRAT(GAME(HAND), 0), *node = hand && U32AT(hand, 8) == PULLS ? PTRAT(hand, 0x10) : NULL, *part = node ? PTRAT(node, 0x160) : NULL, *who, *tie;
    int n, k;
    if (!part || !(who = PTRAT(part, 0x420)) || (U32AT(who, 0xC) & 0xFF000000) != FLESH || !NetLed(who))
        return 0;
    n = (int)U32AT(part, TIES);
    k = PartAt(who, part);
    if (n < 1 || k < 0)
        return 0;
    tie = PTRAT(part, TIES + 4) + (n - 1) * TIE;
    if (PTRAT(tie, 0x30) != PTRAT(GAME(WORLD), 0))
        return 0;
    p->of = (BYTE)NetAny(who, &p->id);
    p->part = (BYTE)k;
    memcpy(p->at, tie, 12);
    memcpy(p->to, tie + 0x10, 12);
    F32AT(tie, 0x3C) = 0;       /* (he is where his own game has him) */
    return p->of != 0;
}

/* goes with every snapshot of this player: the bytes it took */
int FallenShot(BYTE *out)
{
    Pull p;
    int place = StoresSearches();
    if (!g_able)
        return 0;
    memset(&p, 0, sizeof p);
    if (!Pulls(&p))
    {
        if (place < 0)
            return 0;
        p.of = OF_PLAYER;
        p.id = (DWORD)place;
        p.part = SEARCHES;
    }
    out[0] = OF_HAND;
    memcpy(out + 1, &p.id, 4);
    out[5] = p.of;
    out[6] = p.part;
    memcpy(out + 7, p.at, 12);
    memcpy(out + 19, p.to, 12);
    return 5 + PULL_SIZE;
}

int FallenHeard(int from, DWORD id, const BYTE *p, int size)
{
    Pull *pull;
    if (size < PULL_SIZE)
        return 0;
    if (from < 0 || from >= MAX_PLAYERS)
        return PULL_SIZE;
    pull = &g_does[from].pull;
    pull->id = id;
    pull->of = p[0];
    pull->part = p[1];
    memcpy(pull->at, p + 2, 12);
    memcpy(pull->to, p + 14, 12);
    g_does[from].came = Sane(pull->at, 3, 1e4f) && Sane(pull->to, 3, 1e6f) ? SIM_NOW() | 1 : 0;
    return PULL_SIZE;
}

/* the tie by which another player pulls this part: known by how hard it is */
static float Hard(int from) { return HARD + 0.0005f * (from + 1); }

static int TieOf(BYTE *part, int from)
{
    BYTE *ties = PTRAT(part, TIES + 4);
    int n = (int)U32AT(part, TIES), i;
    for (i = 0; ties && i < n && i < 256; i++)
        if (PTRAT(ties, i * TIE + 0x30) == PTRAT(GAME(WORLD), 0) && F32AT(ties, i * TIE + 0x3C) == Hard(from))
            return i;
    return -1;
}

static void LetGo(int from)
{
    BYTE *part = g_does[from].part, *ties = PTRAT(part, TIES + 4);
    int i = TieOf(part, from), n = (int)U32AT(part, TIES);
    if (i >= 0)
    {
        /* (the list keeps its room: the game takes the length from the number beside it) */
        memmove(ties + i * TIE, ties + (i + 1) * TIE, (size_t)(n - 1 - i) * TIE);
        U32AT(part, TIES) = (DWORD)(n - 1);
    }
    g_does[from].part = NULL;
}

/* he is in the level still */
static int Stands(const BYTE *who)
{
    BYTE *me = NetMine(), *level = me ? PTRAT(me, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
    int n = all ? (int)U32AT(level, 0x10C) : 0, i;
    for (i = 0; i < n; i++)
        if (all[i] == who)
            return 1;
    return 0;
}

/* before each step of the world: whom this copy counts and another pulls */
static void Pulled(DWORD now)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        const Pull *p = &g_does[i].pull;
        BYTE *who = NULL, *part = NULL;
        if (g_does[i].came && Elapsed(now, g_does[i].came) < 400 && p->part != SEARCHES)
            who = p->of == OF_PLAYER ? (p->id == (DWORD)WireMe() ? NetMine() : NULL) : NetCounts(p->id);
        if (who && U32AT(who, STATE) == SENSELESS && p->part < U32AT(who, 0x910))
            part = PTRAT(PTRAT(who, 0x918), p->part * 8);
        if (g_does[i].part && g_does[i].part != part)
        {
            /* (one who is no more has taken his ties with him) */
            if (Stands(g_does[i].who))
                LetGo(i);
            g_does[i].part = NULL;
        }
        if (part)
        {
            int at = TieOf(part, i);
            BYTE *tie;
            float far_ = 0, d;
            int k;
            for (k = 0; k < 3; k++)
            {
                d = p->to[k] - F32AT(part, 0x2C4 + k * 4);
                far_ += d * d;
            }
            if (far_ > 600.0f * 600)
                continue;
            if (at < 0)
            {
                ((TieFn)GAME(0x8AC10))(part, PTRAT(GAME(WORLD), 0), p->at, p->to, 0, Hard(i));
                at = (int)U32AT(part, TIES) - 1;
                U32AT(PTRAT(part, TIES + 4), at * TIE + 0x38) |= 0x200;
                Log("fallen %d pulls %X at %d", i, p->id, p->part);
            }
            tie = PTRAT(part, TIES + 4) + at * TIE;
            memcpy(tie, p->at, 12);
            memcpy(tie + 0x10, p->to, 12);
            ((WakeFn)GAME(0x7E3A0))(PTRAT(part, 0x420), *(int *)GAME(0x2AE6D0));
            g_does[i].who = who;
            g_does[i].part = part;
        }
    }
}

/* ------------------------------------------------------------------ to raise him */

static float FarFrom(const BYTE *a, const BYTE *b)
{
    float x = F32AT(a, 0x2C4) - F32AT(b, 0x2C4), y = F32AT(a, 0x2C8) - F32AT(b, 0x2C8), z = F32AT(a, 0x2CC) - F32AT(b, 0x2CC);
    return sqrtf(x * x + y * y + z * z);
}

static void Falls(BYTE *me, DWORD now)
{
    static DWORD fell, last;
    static int down, saved, helped, said;
    float most = F32AT(me, 0x103C);
    int i, able = 0, beside = -1, busy = 0;
    if (!(U32AT(me, STATE) & IS_DOWN))
    {
        if (down && (saved || helped >= HELPS) && F32AT(me, 0xD5C) < most * 0.3f)
        {
            float to = most * (helped >= HELPS ? 0.25f : 0.1f);
            if (F32AT(me, 0xD5C) < to)
                F32AT(me, 0xD5C) = to;
            if (F32AT(me, 0xD58) < to)
                F32AT(me, 0xD58) = to;
            Log("net rises %s", helped >= HELPS ? "with a friend" : "alone");
        }
        if (down && helped >= HELPS && U32AT(me, STATE) == 0x200 && now - U32AT(me, COMES_ROUND) < QUICK)
            U32AT(me, COMES_ROUND) = now - QUICK;
        down = saved = helped = said = 0;
        g_raised = 0;
        return;
    }
    if (!down)
    {
        down = 1;
        fell = last = now;
    }
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        BYTE *who = i == WireMe() ? NULL : NetBody(i, OF_PLAYER, (DWORD)i);
        if (g_does[i].came && Elapsed(now, g_does[i].came) < 400 && g_does[i].pull.of == OF_PLAYER && g_does[i].pull.id == (DWORD)WireMe())
            busy = 1;
        if (!who || (U32AT(who, STATE) & IS_DOWN))
            continue;
        able = 1;
        if (FarFrom(who, me) < BESIDE)
            beside = i;
    }
    if (F32AT(me, 0xD5C) < max(most * BOTTOM, 0.02f))
    {
        /* (less than a hundredth is dead for the game) */
        F32AT(me, 0xD5C) = max(most * BOTTOM, 0.02f);
        if (!saved)
        {
            Log("net fell, somebody can raise him: %d", able);
            NetSay(able ? "fell" : "alone", "");
        }
        saved = 1;
    }
    if (beside >= 0 && !busy)
        helped += (int)min(now - last, 100);
    else
        helped = max(0, helped - (int)min(now - last, 100));
    last = now;
    if (helped > 500 && !said)
    {
        said = 1;
        NetSay("helps", WireName(beside));
    }
    g_raised = min(1.0f, (float)helped / HELPS);
    if (U32AT(me, STATE) == SENSELESS)
    {
        int rises = helped >= HELPS || (!busy && now - fell >= (DWORD)(!saved ? LIES : able ? WAITS : LIES));
        /* (+0x12A4: 0x10 - he comes to himself at that moment; without it he is dead for the game) */
        U32AT(me, 0x12A4) |= 0x10;
        /* (far ahead: a second in which the world stands still must not wake him) */
        U32AT(me, COMES_ROUND) = !rises ? now + WAITS : now ? now - 1 : 0;
    }
}

/* ------------------------------------------------------------------ the chasm */

void FallenPrice(int whose)
{
    BYTE *me = NetMine();
    float most = me ? F32AT(me, 0x103C) : 0, to;
    if (!me || (U32AT(me, STATE) & IS_DOWN))
        return;
    to = max(max(most * BOTTOM, 0.02f), F32AT(me, 0xD5C) - most * PRICE);
    if (to < F32AT(me, 0xD5C))
    {
        F32AT(me, 0xD5C) = to;
        F32AT(me, 0xD58) = min(F32AT(me, 0xD58), to);
    }
    Log("fallen %d is saved from the depth, health %.3f of %.3f", whose, F32AT(me, 0xD5C), most);
    if (whose != WireMe())
        NetSay("price", WireName(whose));
}

/* (the main thread) he has been taken out of a depth the game had begun to let him vanish in: he sees and hears again. SEEN: one who had come to a level where there was no floor, before the host was there, stood beside
   him afterwards before a black picture */
static char Sees(void *data)
{
    (void)data;
    __try
    {
        if (U32AT(GAME(DARK), 0))
        {
            Log("fallen sees again, it was dark=%u", U32AT(GAME(DARK), 0));
            ((void (*)(void))GAME(0x13D7E0))();
            F32AT(GAME(LOUDNESS), 0) = 1;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("fallen fault in the dark");
    }
    return 0;
}

static void Depths(BYTE *me, BYTE *scene, DWORD now)
{
    static DWORD looked, back;
    /* (at an edge, and while he falls, the game takes the bottom of the chasm for the place of his feet: only his body tells where he is) */
    const float *feet = (const float *)(me + FEET), *hips = (const float *)(me + HIPS);
    float at[3], deep;
    int i, k, best = -1, endless;
    if (now - looked < 100 && now >= looked)
        return;
    looked = now;
    memcpy(at, feet, 12);
    if (!(U32AT(me, STATE) & 0xF00) && !U32AT(me, FALLS) && hips[1] - feet[1] > 40 && hips[1] - feet[1] < 160 && FloorThere(scene, at) && fabsf(at[1] - feet[1]) < 40)
    {
        float x = at[0] - g_safe[0][0], y = at[1] - g_safe[0][1], z = at[2] - g_safe[0][2];
        if (g_stood)
            g_height = at[1];
        if ((!g_stood || x * x + y * y + z * z > 100.0f * 100) && (RoomThere(scene, at) || !g_stood))
        {
            memmove(g_safe[1], g_safe[0], sizeof g_safe - sizeof g_safe[0]);
            memcpy(g_safe[0], at, 12);
            g_height = at[1];
            g_stood = min(g_stood + 1, SAFE);
        }
        return;
    }
    deep = g_stood ? g_height - (hips[1] - 90) : 0;
    endless = (U32AT(me, FALLS) == 2 || U32AT(me, FALLS) == 3) && now - U32AT(me, 0x11A0) > FALLS_FOR;
    /* (one who climbs down a ladder does not fall) */
    if (now - back < 2000 || !(endless || (deep >= DEEP && (U32AT(me, FALLS) || deep >= DEEP * 4)) || (deep >= DEEP / 2 && U32AT(me, STATE) == SENSELESS)))
        return;
    /* the nearest who stands; without one, the nearest who lies there: he can be raised then */
    for (k = 0; k < 2 && best < 0; k++)
        for (i = 0; i < MAX_PLAYERS; i++)
        {
            BYTE *who = i == WireMe() ? NULL : NetBody(i, OF_PLAYER, (DWORD)i);
            float up = who ? F32AT(who, HIPS + 4) - (g_stood ? g_height : hips[1]) : 0;
            /* (who has arrived where there is no floor and has stood nowhere yet: to whoever is higher than he is) */
            if (who && (k || !(U32AT(who, STATE) & IS_DOWN)) && (g_stood ? fabsf(up) < DEEP : up > DEEP) && (best < 0 || FarFrom(who, me) < FarFrom(NetBody(best, OF_PLAYER, (DWORD)best), me)))
                best = i;
        }
    if (best < 0 && !g_stood)
        return;
    back = now;
    Log("fallen down a chasm: %.0f under where he stood, stage %u, back to %d", deep, U32AT(me, FALLS), best);
    /* (0x80000: he is on his way out of the level) */
    if (U32AT(me, FALLS))
        U32AT(me, 8) &= ~0x80000u;
    U32AT(me, FALLS) = 0;
    if (best >= 0)
    {
        BYTE *who = NetBody(best, OF_PLAYER, (DWORD)best);
        memcpy(at, who + FEET, 12);
        if (F32AT(who, HIPS + 4) - at[1] > 160)
        {
            /* (he stands at an edge himself) */
            memcpy(at, who + HIPS, 12);
            at[1] -= 95;
        }
    }
    if (best < 0 || !StandBeside(me, at, 150))
        StandThere(me, g_stood ? g_safe[g_stood - 1] : at);
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Sees, NULL);
    NetSay("chasm", "");
    NetPrice();
}

/* before each step of the world, in a game with somebody else */
void FallenStep(BYTE *me, BYTE *scene, DWORD now)
{
    int i;
    if (!g_able || !me)
        return;
    for (i = 0; i < MAX_PLAYERS; i++)
        if (i != WireMe() && NetBody(i, OF_PLAYER, (DWORD)i))
            InterlockedExchange(&g_among, (LONG)(GetTickCount() | 1));
    Falls(me, now);
    Pulled(now);
    Depths(me, scene, now);
    /* a friend is down: a word of it, once */
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        BYTE *who = i == WireMe() ? NULL : NetBody(i, OF_PLAYER, (DWORD)i);
        if (!who || U32AT(who, STATE) != SENSELESS)
            g_down[i] = who ? 0 : g_down[i];
        else if (!g_down[i])
        {
            g_down[i] = 1;
            NetSay("down", WireName(i));
        }
    }
}

/* the main thread: what stands over a player who lies there; 0 — nothing */
int FallenWords(BYTE *who, char *out, int size)
{
    float raised;
    const char *t, *at;
    if (!(U32AT(who, STATE) & IS_DOWN))
        return 0;
    raised = NetRaised(who);
    t = NetText(raised > 0.03f ? "rises" : "lies");
    at = strchr(t, '%');
    if (at)
        _snprintf_s(out, size, _TRUNCATE, "%.*s%d%s", (int)(at - t), t, max(1, (int)ceilf((1 - raised) * HELPS / 1000)), at + 1);
    else
        _snprintf_s(out, size, _TRUNCATE, "%s", t);
    return out[0] != 0;
}
