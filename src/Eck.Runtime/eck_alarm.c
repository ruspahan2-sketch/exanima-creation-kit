/*
 * The golems that guard, in a game together (0.9.83; spec §16).
 *
 * In some levels golems sleep beside the borders of what nobody may enter. Whoever crosses such a border without the pass for it sets off the alarm: those within eight metres wake and go for him (FUN_1000aa540,
 * FUN_1001a0560, FUN_1001a04e0). When he has lost his senses there, the golems that are awake within thirty metres carry him out: he lies before the border, and they stand at their places again and sleep
 * (FUN_1001a0970, FUN_1001a0870). The game does all of it for its own player alone.
 *
 * Every game goes on counting its own player: his steps over the borders, his passes, the alarm he has set off. The golems are the host's. A guest tells the host where he has set off the alarm, and the host wakes
 * them with him as the foe; one who is carried out tells which of them go home. Whether a golem sleeps, everybody sees by its snapshots (eck_net.c).
 *
 * In a game of one's own the carrying out is a part of the black screen after a defeat (FUN_100125270), and a game together has none of that (eck_fallen.c): here it comes when he would come to himself and no friend
 * has raised him. Golems that fight a friend of his stay where they are.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <string.h>
#include "eck_net.h"

#define GOLEM 0x1000            /* +0x54 of a record */
#define ASLEEP 0x59             /* of a mind: it waits for an alarm */
#define STATE 0xDF4
#define IS_DOWN 0x800
#define FOE 0xE38
#define COLD 0x100              /* +0x12A4: it has no stone, no alarm wakes it */
#define COLD_AT 0x12A4
#define HIPS 0xAB4
#define AT_REST 0x9

#define ALARM 0x4F2D20          /* 1 — this player has set one off; where */
#define ALARM_AT 0x2C7BA0
#define ALARMS 0x2B39F0         /* how often golems have been woken by one: the more, the sooner those that sleep wake to a living man they see (FUN_1000b3020) */
#define HEARS 800.0f
#define CARRIES 3000.0f

static const Site Places[] = {
    {"Alarm", 0x1A0560, 24, "53 56 48 8D 64 24 C8 48 89 D3 44 89 C6 48 8B 01 48 89 44 24 20 8B 41 08"},
    {"WokenByIt", 0x1A04E0, 24, "53 56 48 8D 64 24 D8 48 89 CB 40 30 F6 80 7B 59 00 74 58 90 48 89 D9 E8"},
    {"CarriesOut", 0x1A0870, 24, "53 57 56 48 8D 64 24 E0 30 DB 48 8B 71 28 8B 86 F4 0D 00 00 25 00 08 00"},
    {"GolemsNear", 0x1A02A0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 90 66 0F 7F 74 24 60 0F 28"},
    {"GolemSleeps", 0x1A0160, 24, "53 48 8D 64 24 E0 48 89 CB 48 8B 43 28 48 8B 90 A0 10 00 00 81 4A 54 00"},
    {"GolemWakes", 0x19FF90, 24, "53 48 8D 64 24 D0 48 89 CB 48 8B 43 28 8B 80 A4 12 00 00 25 00 01 00 00"},
    {"AlarmDoor", 0x1A0600, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 D0 49 89 D7 48 8B 01 48 89"},
};

typedef void (*AlarmFn)(const float *place, BYTE *scene, int pass);
typedef char (*GolemFn)(BYTE *mind);
static AlarmFn g_alarm;
static GolemFn g_woken, g_home;
static int g_able;

enum { ALARM_UP, ALARM_HOME };
typedef struct { DWORD id; float at[3]; BYTE what, rest[3]; } Word;

/* the thread of the world alone: whom they wake for; who is carried out */
static BYTE *g_for, *g_carried;
static int g_too;               /* so many that were up already go for him as well */

/* so many golems round a place for which the function answers 1 */
static int Golems(const float *place, float far_, BYTE *scene, void *each)
{
    return ((int (*)(const float *, float, BYTE *, void *))GAME(0x1A02A0))(place, far_, scene, each);
}

static void Tell(int what, DWORD id, const float *at)
{
    Word w;
    memset(&w, 0, sizeof w);
    w.what = (BYTE)what;
    w.id = id;
    if (at)
        memcpy(w.at, at, 12);
    WireSay(0, SAY_ALARM, &w, sizeof w);
}

/* ------------------------------------------------------------------ they wake */

/* What a mind remembers of others: +0x288 — of how many, twelve at the most, from +0x290 on; +8 — the mind of the other, +0x1C — how much he is a foe: from 1 on it goes for him */
#define KNOWN 0x288
#define ROWS 0x290
#define ROW 0x68
#define MOST_KNOWN 12
#define FOR_SURE 10.0f          /* as the game writes it for whoever has set off an alarm */

/* A golem that is up and after one of the players goes for him who has come in after that one as well. (In a game of one's own there is but one to go for. SEEN: two players went in together, the alarm of the second
   found nobody asleep, and the golems took no notice of him) */
static int GoesForHimToo(BYTE *mind, BYTE *his)
{
    int n = (int)U32AT(mind, KNOWN), i, hunts = 0, row = -1;
    DWORD id;
    for (i = 0; i < n && i < MOST_KNOWN; i++)
    {
        BYTE *other = PTRAT(mind, ROWS + i * ROW + 8), *body = other ? PTRAT(other, 0x28) : NULL;
        if (other == his)
            row = i;
        if (body && F32AT(mind, ROWS + i * ROW + 0x1C) >= 1 && (body == NetMine() || NetAny(body, &id) == OF_PLAYER))
            hunts = 1;
    }
    if (!hunts || (row < 0 && n >= MOST_KNOWN))
        return 0;
    if (row < 0)
    {
        row = n;
        memset(mind + ROWS + row * ROW, 0, ROW);
        PTRAT(mind, ROWS + row * ROW + 8) = his;
        U32AT(mind, KNOWN) = n + 1;
    }
    if (F32AT(mind, ROWS + row * ROW + 0x1C) < FOR_SURE)
        F32AT(mind, ROWS + row * ROW + 0x1C) = FOR_SURE;
    return 1;
}

/* in the game of a guest it wakes when the host says so, with the next snapshots */
static char OnWoken(BYTE *mind)
{
    BYTE *who = PTRAT(mind, 0x28), *me = NetMine();
    if (who && NetGuest() && NetLed(who))
        return mind[ASLEEP] != 0;
    if (who && !mind[ASLEEP] && NetOn() && me && PTRAT(me, 0xD40))
    {
        GoesForHimToo(mind, PTRAT(me, 0xD40));
        return 0;
    }
    return g_woken(mind);
}

static void OnAlarm(const float *place, BYTE *scene, int pass)
{
    float at[3];
    memcpy(at, place, 12);
    g_alarm(place, scene, pass);
    if (!NetGuest() || !Sane(at, 3, 1e6f))
        return;
    Tell(ALARM_UP, (DWORD)pass, at);
    Log("alarm at %.0f %.0f %.0f, the host is told", at[0], at[1], at[2]);
}

/* the host: what FUN_1001a04e0 does for the game's own player */
static char WakesFor(BYTE *mind)
{
    BYTE *row = mind + ROWS;
    if (!mind[ASLEEP])
    {
        g_too += GoesForHimToo(mind, g_for);
        return 0;
    }
    ((void (*)(BYTE *))GAME(0x19FF90))(mind);
    if (mind[ASLEEP])
        return 0;
    U32AT(mind, KNOWN) = 1;
    memset(row, 0, ROW);
    PTRAT(row, 8) = g_for;
    F32AT(row, 0x1C) = FOR_SURE;
    return 1;
}

/* ------------------------------------------------------------------ they go home */

/* it is after somebody else of the players, who stands */
static int Fights(const BYTE *who, const BYTE *not_)
{
    BYTE *foe = PTRAT(who, FOE);
    DWORD id;
    int i;
    for (i = 0; i < MAX_PLAYERS && foe; i++)
        if (foe != not_ && foe == (i == WireMe() ? NetMine() : NetBody(i, OF_PLAYER, (DWORD)i)))
            return !(U32AT(foe, STATE) & IS_DOWN) && NetAny(foe, &id) == OF_PLAYER;
    return 0;
}

static char OnHome(BYTE *mind)
{
    BYTE *who = PTRAT(mind, 0x28);
    DWORD id;
    if (!NetOn() || !who)
        return g_home(mind);
    if (mind[ASLEEP] || (U32AT(who, STATE) & IS_DOWN))
        return 0;
    if (NetLed(who))
    {
        if (NetAny(who, &id) != OF_CREATURE)
            return 0;
        Tell(ALARM_HOME, id, NULL);
        return 1;
    }
    return Fights(who, g_carried) ? 1 : g_home(mind);
}

/* He lies there as he has lain, in another place. (Put on his feet he falls, and is hurt once more. The game lays such a one down in a pose of its own that goes into the floor, and holds him still for a while behind
   the black screen: SEEN, without that he flies up a metre) */
#define MOST_PARTS 48
static void LaidDown(BYTE *me, const float at[3])
{
    static float was[MOST_PARTS + 3][12];
    static const DWORD held[3] = {0xE88, 0xE90, 0xBF8};
    BYTE *part[MOST_PARTS + 3];
    float by[3], low = 1e9f;
    int n = 0, i, k, count = (int)U32AT(me, 0x910);
    for (i = 0; i < count && i < MOST_PARTS; i++)
        part[n++] = PTRAT(PTRAT(me, 0x918), i * 8);
    for (i = 0; i < 3; i++)
    {
        BYTE *t = PTRAT(me, held[i]);
        if (t && PTRAT(t, 0x580) == me && (int)U32AT(t, 0x468) < 0 && !(i > 0 && t == PTRAT(me, held[0])) && !(i > 1 && t == PTRAT(me, held[1])))
            part[n++] = t;
    }
    for (i = 0; i < n; i++)
    {
        memcpy(was[i], part[i] + 0x120, 48);
        for (k = 1; k < 12; k += 3)
            low = min(low, was[i][k]);
    }
    by[0] = at[0] - F32AT(me, 0x2C4);
    by[1] = at[1] + 2 - low;
    by[2] = at[2] - F32AT(me, 0x2CC);
    /* (the rooms, the map and whoever stands near learn of it) */
    StandThere(me, at);
    if (count > MOST_PARTS || !Sane(by, 3, 1e6f))
        return;
    for (i = 0; i < n; i++)
    {
        for (k = 0; k < 12; k++)
            was[i][k] += by[k % 3];
        memcpy(part[i] + 0xF0, was[i], 48);
        memcpy(part[i] + 0x120, was[i], 48);
        memcpy(part[i] + 0x150, was[i], 48);
    }
    /* (a body that has long lain still is not counted any more: he would stand there as he was put) */
    if ((U32AT(me, 8) & AT_REST) && PTRAT(me, 0x420))
        ((void (*)(BYTE *, int))GAME(0x7E3A0))(me, *(int *)GAME(0x2AE6D0));
}

/* another player is there already: two may be carried out through one door */
static int SomebodyThere(const float at[3])
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        const BYTE *who = i == WireMe() ? NULL : NetBody(i, OF_PLAYER, (DWORD)i);
        if (who && fabsf(F32AT(who, 0x2C4) - at[0]) < 110 && fabsf(F32AT(who, 0x2CC) - at[2]) < 110)
            return 1;
    }
    return 0;
}

/* This player lies there without feeling and would come to himself now, with no friend beside him. 1 — the golems have carried him out: he lies before the border whose alarm he has set off */
int AlarmCarries(BYTE *me)
{
    BYTE *scene = PTRAT(me, 0x1000), *world = PTRAT(me, 0x10E8), *door;
    float at[3], far_;
    int n, i, k;
    if (!g_able || !GAME(ALARM)[0] || !scene || !world || !PTRAT(world, 0x48))
        return 0;
    g_carried = me;
    n = Golems((const float *)(me + HIPS), CARRIES, scene, GAME(0x1A0870));
    if (n < 1)
        return 0;
    door = ((BYTE *(*)(const float *, BYTE *))GAME(0x1A0600))((const float *)GAME(ALARM_AT), PTRAT(world, 0x48));
    if (!door)
        return 0;
    /* two metres before it: that way its third axis looks */
    far_ = 200 + F32AT(door, 0x38);
    for (k = 0; k < 5; k++)
    {
        /* (and to the side of whoever lies there) */
        static const float aside[5] = {0, 120, -120, 240, -240};
        for (i = 0; i < 3; i++)
            at[i] = F32AT(door, 0x20 + i * 4) + F32AT(door, 0x58 + i * 4) * far_ + F32AT(door, 0x40 + i * 4) * aside[k];
        if (RoomThere(scene, at) && !SomebodyThere(at))
            break;
    }
    Log("alarm carried out by %d of them to %.0f %.0f %.0f", n, at[0], at[1], at[2]);
    if (RoomThere(scene, at))
        LaidDown(me, at);
    else
        StandBeside(me, at, 150, WireMe() * 3);
    return 1;
}

/* ------------------------------------------------------------------ whether it sleeps */

int AlarmSleeps(const BYTE *who)
{
    const BYTE *record = PTRAT(who, 0x10A0), *mind = PTRAT(who, 0xD40);
    return record && mind && (U32AT(record, 0x54) & GOLEM) && mind[ASLEEP];
}

/* in the step of a led creature: it sleeps or is awake as in the host's game. 1 — that has changed, and the weights of its parts with it */
int AlarmShown(BYTE *who, int sleeps)
{
    BYTE *record = PTRAT(who, 0x10A0), *mind = PTRAT(who, 0xD40);
    if (!g_able || !record || !mind || !(U32AT(record, 0x54) & GOLEM) || !mind[ASLEEP] == !sleeps)
        return 0;
    if (sleeps)
        ((void (*)(BYTE *))GAME(0x1A0160))(mind);
    else
    {
        U32AT(who, COLD_AT) &= ~COLD;
        ((void (*)(BYTE *))GAME(0x19FF90))(mind);
    }
    Log("alarm golem %X %s", U32AT(record, 0x124), sleeps ? "sleeps" : "wakes");
    return 1;
}

/* ------------------------------------------------------------------ the host is told */

void AlarmHeard(int from, const BYTE *data, int size)
{
    BYTE *by = from > 0 ? NetBody(from, OF_PLAYER, (DWORD)from) : NULL, *who, *mind;
    Word w;
    if (!g_able || size != (int)sizeof w || WireMe() != 0 || !by || !PTRAT(by, 0xD40) || !PTRAT(by, 0x1000))
        return;
    memcpy(&w, data, sizeof w);
    if (w.what == ALARM_UP)
    {
        int n;
        if (!Sane(w.at, 3, 1e6f) || !NetInside(w.at))
            return;
        g_for = PTRAT(by, 0xD40);
        g_too = 0;
        n = Golems(w.at, HEARS, PTRAT(by, 0x1000), (void *)WakesFor);
        g_for = NULL;
        if (n > 0)
            U32AT(GAME(ALARMS), 0)++;
        Log("alarm of %d at %.0f %.0f %.0f: %d wake, %d more go for him", from, w.at[0], w.at[1], w.at[2], n, g_too);
    }
    else if (w.what == ALARM_HOME)
    {
        who = NetCounts(w.id);
        mind = who ? PTRAT(who, 0xD40) : NULL;
        if (!mind || !PTRAT(who, 0x10A0) || !(U32AT(PTRAT(who, 0x10A0), 0x54) & GOLEM) || mind[ASLEEP] || (U32AT(who, STATE) & IS_DOWN))
            return;
        if (Fights(who, by))
        {
            Log("alarm golem %X stays: it fights somebody else", w.id);
            return;
        }
        g_home(mind);
        Log("alarm golem %X has carried %d out", w.id, from);
    }
}

int AlarmBegin(BYTE *image)
{
    if (PlacesRight(image, Places, sizeof Places / sizeof Places[0], "alarm"))
    {
        g_alarm = (AlarmFn)Detour(0x1A0560, 7, (void *)OnAlarm);
        g_woken = (GolemFn)Detour(0x1A04E0, 7, (void *)OnWoken);
        g_home = (GolemFn)Detour(0x1A0870, 8, (void *)OnHome);
    }
    g_able = g_alarm && g_woken && g_home;
    return g_able;
}
