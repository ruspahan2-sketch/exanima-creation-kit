/*
 * Who is awake in a game together (spec §16; the user's points 98 and 103).
 *
 * The game steps only the creatures of the zone its player is in and of the zones next to it. The mind of any other takes him out of the world (0xB4AD0 in FUN_1000b4570, FUN_1000aab60), and only a player
 * who comes near brings him back (FUN_1000aae00). In a game together that is not enough: the host counts the creatures, so those round a guest far from him stood like stones, and one who had walked out
 * of such a zone was not there at all in the guest's game (SEEN: 4 of 22 were stepped; one stood 15 metres from the player).
 *
 * So the game's question «is the player near?» is answered here. Near is who is near anybody who plays, and whoever has been woken once stays awake wherever he goes. Nobody is woken before that: with all of
 * them awake from the beginning the scenes of a level are over before anybody comes (SEEN: the patient of the first level was dead eight seconds later).
 *
 * What it costs is mostly the cloth of those nobody can see (half of the time of a step). It sleeps for as long as the game itself would have kept its owner out of the world — his part of the level is not
 * drawn then — and is brought after him when it wakes. A computer that does not keep the pace all the same lets the farthest rest.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <string.h>
#include "eck_net.h"

#define ASKED 0xB4AD0           /* rbx — the mind; 0x46 bytes that find dl */
#define ANSWERED 0xB4B16
#define EYE 0x49CDF0            /* where the player is; +0x2B3A20 — how far «near» is at most, squared */
#define CLOTH 0x30DB98          /* TVTCloth: +0x78 how many points, +0xD8, +0xE0, +0xE8 — where they are, were, were before (4 floats each) */
#define BODY 0x31B4C8           /* a character */
#define PART 0x31B688           /* a part of one, or what he holds: +0x580 — whose */
#define ASLEEP 0xC              /* +8 of a cloth: it is not stepped, and nobody wakes it */
#define ZONE 0x54
#define MOST_ZONES 8192
#define MOST_WOKEN 4096
#define MOST_CLOTHS 512
/* Centimetres, whatever the zones are: a little farther than a guest's own game looks (forty metres), or it has somebody in its world whom the host's has not - he would stand there like a post (till 0.9.85: 35 metres) */
#define CLOSE 4300.0f
#define LINKS 2                 /* so many zones on from that of a player are near him: one more than for the game, for the word has to get to another computer */
#define WHOLE_REACH 1e9f

static const Site Places[] = {
    {"MindAsks", ASKED, 70, "48 8B 43 60 48 8B 80 20 03 00 00 48 8B 50 20 48 63 43 20 48 6B C0 54 83 7C 02 2C 00 76 26 48 8B 43 28 48 8D 88 B4 0A 00 00 48 8D 15 F0 82 3E 00 E8 DB 4F F6 FF 0F 2F 05 14 EF 1F 00 7A 06 73 04 "
     "B2 01 EB 02 30 D2"},
    {"MindActs", ANSWERED, 24, "48 8B 43 28 8B 80 F8 0D 00 00 83 E0 10 0F 87 B3 00 00 00 83 BB 68 09 00"},
    {"ClothMoves", 0xE1600, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 8B 43 78 67 8D 78 FF 85"},
};

static int g_there;                     /* the question is led here */
static BYTE *g_woken[MOST_WOKEN];       /* the minds somebody has come near to */
static BYTE g_marks[MOST_ZONES];        /* zones near a player */
static float g_players[MAX_PLAYERS][3];
static int g_player_count;
static float g_reach = WHOLE_REACH;     /* farther than that from everybody they rest again: this computer cannot do more */
static struct { int asked, awake; } g_count;

/* ------------------------------------------------------------------ the question */

/* the game's own answer */
static int Near(const BYTE *mind)
{
    const BYTE *zones = PTRAT(PTRAT(PTRAT(mind, 0x60), 0x320), 0x20);
    const float *at = (const float *)(PTRAT(mind, 0x28) + 0xAB4), *eye = (const float *)GAME(EYE);
    float x = at[0] - eye[0], y = at[1] - eye[1], z = at[2] - eye[2];
    if (!U32AT(zones, (__int64)(int)U32AT(mind, 0x20) * ZONE + 0x2C))
        return 0;
    return x * x + y * y + z * z < *(const float *)GAME(0x2B3A20);
}

int AwakeNear(const BYTE *mind) { return Near(mind); }

static int Woken(BYTE *mind, int now)
{
    unsigned k = (unsigned)((ULONG_PTR)mind >> 4) * 2654435761u >> 20, n;
    for (n = 0; n < MOST_WOKEN && g_woken[k]; k = (k + 1) & (MOST_WOKEN - 1), n++)
        if (g_woken[k] == mind)
            return 1;
    if (now && n < MOST_WOKEN / 2)
        g_woken[k] = mind;
    return now;
}

/* to the nearest of those who play, along the ground */
static float Far(const BYTE *who)
{
    float best = 1e12f;
    int i;
    for (i = 0; i < g_player_count; i++)
    {
        float x = F32AT(who, 0xAB4) - g_players[i][0], z = F32AT(who, 0xABC) - g_players[i][2], d = x * x + z * z;
        if (d < best)
            best = d;
    }
    return sqrtf(best);
}

/* +0x50 of a mind: 1 — he is in the world, 2 — he is being taken out, 0 — he is out, 4 — he comes back */
int AwakeTurns(const BYTE *who)
{
    const BYTE *mind = who ? PTRAT(who, 0xD40) : NULL;
    return mind && (U32AT(mind, 0x50) == 2 || U32AT(mind, 0x50) == 4);
}

static __int64 Asked(BYTE *mind)
{
    int near_ = Near(mind), led = -1;
    BYTE *who = PTRAT(mind, 0x28);
    /* somebody who has been taken out of the level is stepped till the scene has let him go: it stays as it is with him (SEEN: brought back into the world meanwhile he was read out of memory that was no more) */
    if ((U32AT(who, 8) & 0x80000) || (g_player_count && (led = NetAwake(who, near_)) == -2))
        return U32AT(mind, 0x50) == 1;
    if (!g_player_count)
        return near_;
    if (led >= 0)
    {
        /* he comes into the world where the host has him, not where he was taken out of it */
        if (led && !U32AT(mind, 0x50) && !U32AT(mind, 0x968))
            NetPlace(who);
        return led;
    }
    if (NetGuest())
        return near_;
    if (!near_)
    {
        int zone = (int)U32AT(mind, 0x20);
        near_ = (zone >= 0 && zone < MOST_ZONES && g_marks[zone]) || Far(who) < CLOSE;
    }
    return Woken(mind, near_) && (near_ || Far(who) < g_reach);
}

/* ------------------------------------------------------------------ the zones round everybody */

static int ZoneAt(const BYTE *graph, const float at[3])
{
    int w = (int)U32AT(graph, 0x10), h = (int)U32AT(graph, 0x14), x = (int)floorf(at[0] / 600) + (w >> 1), z = (int)floorf(at[2] / 600) + (h >> 1);
    const int *table = (const int *)PTRAT(graph, 0x28);
    return x < 0 || z < 0 || x >= w || z >= h || !table ? -1 : table[z * w + x] - 1;
}

static void Mark(const BYTE *graph, int zone, int links)
{
    const BYTE *zones = PTRAT(graph, 0x20), *z;
    const int *table = (const int *)PTRAT(graph, 0x28);
    int cells = (int)U32AT(graph, 0x10) * (int)U32AT(graph, 0x14), n, i;
    if (zone < 0 || zone >= (int)U32AT(graph, 0x1C) || zone >= MOST_ZONES || g_marks[zone] > links)
        return;
    g_marks[zone] = (BYTE)(links + 1);
    if (!links)
        return;
    z = zones + (__int64)zone * ZONE;
    n = (int)U32AT(z, 0x18);
    for (i = 0; i < n && i < 4096; i++)
    {
        int cell = *(const int *)(PTRAT(z, 0x1C) + i * 8 + 4);
        if (cell >= 0 && cell < cells)
            Mark(graph, table[cell] - 1, links - 1);
    }
}

static void Players(BYTE *scene)
{
    const BYTE *graph = PTRAT(scene, 0x320);
    BYTE *who[MAX_PLAYERS];
    int n = 0, i;
    who[n++] = NetMine();
    for (i = 0; i < MAX_PLAYERS && n < MAX_PLAYERS; i++)
        if (i != WireMe() && (who[n] = NetBody(i, OF_PLAYER, 0)) != NULL)
            n++;
    memset(g_marks, 0, sizeof g_marks);
    for (i = 0; i < n; i++)
    {
        memcpy(g_players[i], who[i] + 0xAB4, 12);
        if (graph)
            Mark(graph, ZoneAt(graph, g_players[i]), LINKS);
    }
    g_player_count = n;
}

/* ------------------------------------------------------------------ the cloth of those nobody can see */

typedef struct { BYTE *cloth; float m[12], first[3]; } Slept;       /* how what it hangs on stood when it fell asleep; its first point */
static Slept g_slept[MOST_CLOTHS];
static int g_slept_count;

static BYTE *Wearer(const BYTE *cloth, BYTE **on)
{
    const BYTE *node = PTRAT(cloth, 0x18);
    BYTE *body = NULL, *who;
    int i;
    for (i = 0; i < 6 && node && !body; i++)
    {
        node = PTRAT(node, 0x128);
        body = node ? PTRAT(node, 0x160) : NULL;
    }
    if (!body)
        return NULL;
    who = PTRAT(body, 0) == GAME(BODY) ? body : PTRAT(body, 0) == GAME(PART) ? PTRAT(body, 0x580) : NULL;
    *on = body;
    return who && PTRAT(who, 0) == GAME(BODY) ? who : NULL;
}

static void Along(const float was[12], const float now[12], float *p)
{
    float v[3], in[3];
    int i;
    for (i = 0; i < 3; i++)
        v[i] = p[i] - was[9 + i];
    for (i = 0; i < 3; i++)
        in[i] = v[0] * was[i * 3] + v[1] * was[i * 3 + 1] + v[2] * was[i * 3 + 2];
    for (i = 0; i < 3; i++)
        p[i] = in[0] * now[i] + in[1] * now[3 + i] + in[2] * now[6 + i] + now[9 + i];
}

static void Wakes(const Slept *s, const BYTE *on)
{
    static const DWORD Where[] = {0xD8, 0xE0, 0xE8};
    BYTE *c = s->cloth, *node = PTRAT(c, 0x18);
    const float *now = (const float *)(on + 0x2A0);
    int n = (int)U32AT(c, 0x78), i, k;
    /* (when the game has put it on him anew meanwhile, it is where it should be) */
    if (n > 0 && n < 100000 && !memcmp(PTRAT(c, 0xD8), s->first, 12) && Sane(now, 12, 1e6f))
    {
        for (k = 0; k < 3; k++)
            for (i = 0; i < n; i++)
                Along(s->m, now, (float *)(PTRAT(c, Where[k]) + (size_t)i * 16));
        Along(s->m, now, (float *)(c + 0x58));
        Along(s->m, now, (float *)(node + 0x20));
        if (U32AT(node, 0xC) & 0x20)
            Along(s->m, now, (float *)(node + 0x10));
    }
    U32AT(c, 0x14) = 0x20;
    U32AT(c, 8) &= ~ASLEEP;
}

static void Cloths(BYTE *world, int all)
{
    int n = (int)U32AT(world, 0x80), i, k;
    BYTE *list = PTRAT(world, 0x88);
    if (n < 0 || n > 65536 || !list)
        return;
    for (i = 0; i < n; i++)
    {
        BYTE *c = PTRAT(list, (size_t)i * 8), *on = NULL, *who, *mind;
        if (!c || PTRAT(c, 0) != GAME(CLOTH) || (who = Wearer(c, &on)) == NULL || (mind = PTRAT(who, 0xD40)) == NULL)
            continue;
        for (k = 0; k < g_slept_count && g_slept[k].cloth != c; k++)
            ;
        if (k < g_slept_count)
        {
            /* (another one may have come to the place in memory of one that is gone) */
            int asleep = (U32AT(c, 8) & ASLEEP) == ASLEEP;
            if (asleep && !all && !Near(mind))
                continue;
            if (asleep)
                Wakes(&g_slept[k], on);
            g_slept[k] = g_slept[--g_slept_count];
        }
        else if (!all && g_slept_count < MOST_CLOTHS && !(U32AT(c, 8) & 0x15) && who != NetMine() && U32AT(mind, 0x50) == 1 && !Near(mind) && (int)U32AT(c, 0x78) > 0)
        {
            Slept *s = &g_slept[g_slept_count++];
            s->cloth = c;
            memcpy(s->m, on + 0x2A0, 48);
            memcpy(s->first, PTRAT(c, 0xD8), 12);
            U32AT(c, 8) |= ASLEEP;
            U32AT(c, 0x14) = 0;
        }
    }
}

/* ------------------------------------------------------------------ what this computer can do */

/* The thread of the world has 12 milliseconds for a step. When it is busy nearly all the time, those who are farthest from everybody rest, one after another; with time to spare they come back. The same when it is not
   busy and does not keep the pace all the same, for the processor does something else meanwhile: a world that is more than four steps late lets the time go (+0x8C, when it began, moves on; FUN_10008bce0) */
#define STEPPED 0x49B940        /* the world whose step this is */
#define LETS 0.05f
static void Burden(BYTE *scene, const BYTE *world)
{
    static BYTE *all[1000];
    static ULONGLONG spent;
    static const BYTE *of;
    static DWORD last, began, rested;
    static int late;
    DWORD now = GetTickCount();
    FILETIME made, ended, kernel, user;
    ULONGLONG t;
    float load = 0, far_ = 0, lets = 0;
    int n, i;
    if (now - last < 2000 || !GetThreadTimes(GetCurrentThread(), &made, &ended, &kernel, &user))
        return;
    t = ((ULONGLONG)kernel.dwHighDateTime << 32 | kernel.dwLowDateTime) + ((ULONGLONG)user.dwHighDateTime << 32 | user.dwLowDateTime);
    if (last && now - last < 4000 && world)
    {
        load = (float)(t - spent) / 10000 / (now - last);
        if (of == world)
            lets = (float)(int)(U32AT(world, 0x8C) - began) / (now - last);
    }
    late = lets > LETS ? late + 1 : 0;
    of = world;
    began = world ? U32AT(world, 0x8C) : 0;
    last = now;
    spent = t;
    g_count.awake = 0;
    for (i = 0, n = People(scene, all, 1000); i < n; i++)
    {
        BYTE *mind = PTRAT(all[i], 0xD40);
        if (!mind || U32AT(mind, 0x50) != 1)
            continue;
        g_count.awake++;
        if (Woken(mind, 0) && Far(all[i]) < g_reach)
            far_ = max(far_, Far(all[i]));
    }
    g_count.asked = n;
    if ((load > 0.92f || late > 1) && far_ > 4000)
    {
        g_reach = far_ * 0.9f;
        rested = now;
        Log("awake: the world takes %d %% of the time and lets %d %% of it go: beyond %d m they rest", (int)(load * 100), (int)(lets * 100), (int)(g_reach / 100));
    }
    else if (load < 0.6f && !late && now - rested > 20000 && g_reach < WHOLE_REACH)
        g_reach = g_reach > 50000 ? WHOLE_REACH : g_reach * 1.25f;
    if (NetTell())
        Log("awake %d of %d, the world takes %d %% of the time, lets go %d %%, %d cloths sleep, reach %d m", g_count.awake, n, (int)(load * 100), (int)(lets * 100), g_slept_count, g_reach < WHOLE_REACH ? (int)(g_reach / 100) : -1);
}

/* ------------------------------------------------------------------ */

/* before each step of the world; together — others are in the level */
void AwakeStep(BYTE *scene, int together)
{
    static int step;
    BYTE *me = NetMine(), *world = me ? PTRAT(me, 0x4D0) : NULL;
    if (!g_there || !world || !scene)
        return;
    __try
    {
        if (!together)
        {
            /* alone (again): the game's own way */
            if (g_slept_count)
                Cloths(world, 1);
            g_player_count = 0;
            return;
        }
        if (step++ % 8 == 0)
            Players(scene);
        /* (one who comes near has to have his clothes on before his part of the level is drawn: every step) */
        Cloths(world, 0);
        if (!NetGuest())
            Burden(scene, PTRAT(GAME(STEPPED), 0));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("awake fault step");
        g_player_count = 0;
        g_slept_count = 0;
    }
}

void AwakeLevel(void)
{
    memset(g_woken, 0, sizeof g_woken);
    memset(g_marks, 0, sizeof g_marks);
    g_player_count = g_slept_count = 0;
    g_reach = WHOLE_REACH;
}

int AwakeBegin(BYTE *image)
{
    BYTE *at = GAME(ASKED), *on = GAME(ANSWERED), *page, whole[8];
    void *ours = (void *)Asked;
    DWORD old;
    int way, n = 0;
    if (g_there)
        return 1;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "awake") || memcmp(at, "\x48\x8B\x43\x60\x48\x8B\x80\x20", 8) || (page = NearPage()) == NULL)
        return 0;
    /* mov rcx, rbx; mov rax, ours; call rax; mov dl, al; jmp [on]. (The stack stands as for the call the game itself makes there; what may be lost in a call is of no use after it) */
    memcpy(page + n, "\x48\x89\xD9\x48\xB8", 5);
    n += 5;
    memcpy(page + n, &ours, 8);
    n += 8;
    memcpy(page + n, "\xFF\xD0\x88\xC2\xFF\x25\x00\x00\x00\x00", 10);
    n += 10;
    memcpy(page + n, &on, 8);
    if (!VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old) || !VirtualProtect(at, 8, PAGE_EXECUTE_READWRITE, &old))
    {
        Log("awake off protect");
        return 0;
    }
    way = (int)(page - (at + 5));
    memset(whole, 0x90, sizeof whole);
    whole[0] = 0xE9;
    memcpy(whole + 1, &way, 4);
    InterlockedExchange64((volatile LONG64 *)at, *(LONG64 *)whole);
    VirtualProtect(at, 8, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 8);
    g_there = 1;
    Log("awake on");
    return 1;
}
