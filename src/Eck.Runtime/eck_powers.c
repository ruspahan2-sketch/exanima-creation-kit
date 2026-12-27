/*
 * The game's powers in a game together (0.9.83; spec §16): of the mind, of force, of energy, of displacement.
 *
 * The game keeps what a power does with whoever uses it: an effect in the scene that knows its caster, or a tie in his list of what runs (+0xDA4, +0xDA8), and both are stepped by the step of the character
 * himself. A body another game counts has no such step, so till 0.9.82 a guest's powers were nobody's but his: the zombie he threw away stood where it was in every other game, the dead man he raised lay.
 *
 * Every game shows a power as the game itself makes one, from the body of whoever uses it. What it does it does there, and each game does it to those it counts itself: a blow of force throws the host's
 * creatures in the host's game, the guest in the guest's. How it goes:
 *   - what has a wind-up or is held (Blast, Bolt, Wave, Torrent, Barrier, Shock, Vanish, Long Door) is told as it begins; it begins elsewhere when the body there comes to that moment. Its aim goes with the
 *     snapshots of the body (eck_net.c). Its end is told as well, for one who has been struck out of it never lets it go;
 *   - a power of the mind changes a mind, and that is one's who counts it: it is told to the host alone, and is done there again with the guest's body in the place of the guest;
 *   - what lasts (Shell, Bubble, Barricade, Strikes, Loyalty, Command Dead …) goes round as a list, whenever it changes and to whoever comes: what is in it and not here begins here, what is here and not in it
 *     ends;
 *   - what is held or thrown by force (Kinesis, Throw) follows the mouse of whoever does it: his game leads the thing, as it does one in his hand (eck_things.c), and a dead man another game counts is pulled
 *     there the way he pulls him (eck_fallen.c). The list says about what the light of it is to be seen.
 * Not in a game together: a guest does not take another's body (the one he would lead is the host's), and nobody does anything to another player's mind.
 *
 * The research: research/evidence/pwr_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"

#define FOCUS 0xD74             /* what he has of it now; +0xD80 — what is still to be taken from it */
#define OWES 0xD80
#define RUN_COUNT 0xDA4         /* what runs of his: how many, the list */
#define RUN_LIST 0xDA8
#define DOES 0x1240             /* the power he winds up or holds */
#define ENDS 0x1230             /* whom to tell when it is cut short: a function and its object */
#define ENDS_OF 0x1238
#define ASKED_TO_END 0x12E8
#define MARKS 0xDF8

/* of a tie: its caster, what it is, how it is with it (1 — it begins, 0 — it goes on, 2 — it ends), the other one or the effect */
#define TIE_KEY 0x10
#define TIE_STATE 0x18
#define TIE_OF 0x28

#define KEY(k) ((k) & 0xE0FFFFF)
#define LASTING 0x20000

/* how a power goes round */
enum { WINDS = 1, DOOR = 2, LASTS = 4, MIND = 8, PLACED = 16, HOLDS = 32 };
typedef struct { DWORD key; BYTE how, motion; DWORD makes; } Kind;
static const Kind Kinds[] = {
    {0x201, WINDS, 0, 0x234470},        /* Blast */
    {0x202, WINDS, 0, 0x234550},        /* Bolt */
    {0x204, WINDS, 0, 0x2347C0},        /* Wave */
    {0x10203, WINDS, 0, 0x239E50},      /* Torrent */
    {0x10205, WINDS, 0, 0x23B900},      /* Barrier */
    {0x401, WINDS, 1, 0x28F270},        /* Shock */
    {0x10601, WINDS, 1, 0x255E90},      /* Vanish */
    {0x602, WINDS | DOOR, 1, 0x2567C0}, /* Long Door */
    {0x20206, LASTS | PLACED, 0, 0x23F8A0},     /* Barricade */
    {0x20207, LASTS, 0, 0x23F600},      /* Bubble */
    {0x20208, LASTS, 0, 0x245B10},      /* Shell */
    {0x2020B, LASTS, 1, 0x248F00},      /* Strikes */
    {0x2040B, LASTS, 0, 0x28F770},      /* Shock Weapons */
    {0x20603, LASTS, 0, 0x2571B0},      /* the displacement that lasts */
    {0x10209, LASTS | HOLDS, 0, 0},     /* Kinesis */
    {0x20A, LASTS | HOLDS, 0, 0},       /* Throw */
    {0x2010A, LASTS | MIND, 0, 0},      /* Loyalty */
    {0x2010D, LASTS | MIND, 0, 0},      /* Command Dead */
    {0x103, MIND, 0, 0},                /* Calm */
    {0x104, MIND, 0, 0},                /* Enrage */
    {0x105, MIND, 0, 0},                /* Confusion */
    {0x107, MIND, 0, 0},                /* Fear */
    {0x108, MIND, 0, 0},                /* Embolden */
    {0x109, MIND, 0, 0},                /* Trust */
    {0x10B, MIND, 0, 0},                /* Suspicion */
    {0x10F, MIND, 0, 0},                /* Raise Dead */
};
#define POSSESSION 0x2010C
#define DEMON 0x604
#define KINESIS 0x10209
#define THROW 0x20A
#define TIE_HOLDS 0x30          /* of these two: the body; +0x28 — the light about it */

static const Site Places[] = {
    {"Mind", 0x1E5B90, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Force", 0x249A10, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Energy", 0x28F9E0, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Displace", 0x258110, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Target", 0x1DEF00, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 80 66 0F 7F 74 24 50 66 44"},
    {"Place", 0x23A800, 24, "53 56 48 8D 64 24 98 48 89 CB 40 30 F6 48 8D 05 DC FF FF FF 48 89 44 24"},
    {"Motion", 0x179E40, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 44 89 C7 48 83 BB 30 12 00"},
    {"Costs", 0x17A620, 24, "48 89 C8 0F 28 C1 F3 0F 10 88 80 0D 00 00 F3 0F 58 C8 F3 0F 11 88 80 0D"},
    {"CostsOn", 0x17A640, 24, "53 48 8D 64 24 E0 48 89 CB 0F 28 C1 F3 0F 10 8B 80 0D 00 00 F3 0F 58 C8"},
    {"SetDown", 0x254660, 24, "53 56 48 8D 64 24 C8 48 89 CB 4C 89 C6 48 8B 02 48 89 44 24 20 8B 42 08"},
    {"Rises", 0x1568E0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 81 BB F4 0D 00 00 00 0A 00 00 0F"},
    {"Undead", 0x1E29C0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 8B B3 A0 10 00 00 C7 86 28 01 00 00 00"},
    {"Heard", 0xCD130, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"HowMany", 0x1D3A80, 24, "45 31 C9 48 8B 81 A0 10 00 00 4C 8D 80 E8 00 00 00 41 0F B7 10 B8 59 17"},
    {"Runs", 0x156330, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 89 D6 31 FF E9 EB 00 00 00"},
    {"LightOn", 0x246CA0, 24, "53 48 8D 64 24 D0 48 89 CB BA 01 00 00 00 48 8D 0D EB 67 0F 00 E8 C6 D0"},
    {"LightOff", 0x244040, 24, "53 48 8D 64 24 D0 48 89 CB 83 BB 68 02 00 00 02 73 0A C7 83 68 02 00 00"},
    {"SoundNamed", 0xCCB60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 4D F8 48 8D 05 28 72 1E 00"},
    {"SoundAt", 0xCD390, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
};

/* the game's own rows of its powers: what each is, what it costs (+8), what is asked first and then does it (+0x10) */
static const struct { DWORD rows; int count; } Tables[] = {{0x2E89D0, 16}, {0x2EC220, 11}, {0x2F1030, 2}, {0x2ED010, 4}};

static const Kind *KindOf(DWORD key)
{
    int i;
    for (i = 0; i < sizeof Kinds / sizeof Kinds[0]; i++)
        if (Kinds[i].key == key)
            return &Kinds[i];
    return NULL;
}

static BYTE *RowOf(DWORD key)
{
    int i, k;
    for (i = 0; i < 4; i++)
        for (k = 0; k < Tables[i].count; k++)
            if (U32AT(GAME(Tables[i].rows), k * 32) == key)
                return GAME(Tables[i].rows) + k * 32;
    return NULL;
}

/* ------------------------------------------------------------------ what is told */

typedef struct { DWORD id, key, no, time, target; BYTE of, on, rest[2]; float place[3], way[3]; } Cast;
/* steps — so many of the world it has been wound up or held; of a power that lasts, from the host to him who thinks he has it: it is over (steps -1, id — the creature) */
typedef struct { DWORD id, key, no; int steps; BYTE of, rest[3]; } End;
typedef struct { DWORD key, target; BYTE on, rest[3]; float place[3]; } Row;
#define ROWS 12
typedef struct { DWORD id; BYTE of, count, rest[2]; Row rows[ROWS]; } Runs;
#define RUNS_HEAD 8

static int g_on;
static SRWLOCK g_lock = SRWLOCK_INIT;
static BYTE *g_mine;                    /* this player's own body, as it was at the last step of the world */
static volatile LONG g_no;              /* the casts of this copy are counted */
static volatile LONG g_again;           /* somebody has come who has not been told what lasts */
static volatile LONG g_risen;           /* the host: a dead man has been raised, he looks otherwise from now on */

typedef int (*CastFn)(void *row, BYTE *who);
typedef BYTE *(*TargetFn)(char lying);
typedef char (*PlaceFn)(float *out);
typedef char (*MotionFn)(BYTE *who, int motion, DWORD key);
typedef void (*CostsFn)(BYTE *who, float cost);
typedef void (*SetDownFn)(BYTE *who, float *at, float *way);
typedef void (*BodyFn)(BYTE *who);
typedef void *(*HeardFn)(void *mixer, void *sound, const float *at, float loud, float pitch, DWORD marks);
typedef int (*HowManyFn)(BYTE *who);
static DispatchFn g_mind, g_force, g_energy, g_displace;
static TargetFn g_target;
static PlaceFn g_place;
static MotionFn g_motion;
static CostsFn g_costs, g_costs_on;
static SetDownFn g_set_down;
static BodyFn g_rises;
static HeardFn g_heard;
static HowManyFn g_how_many;

/* a power of another game is being done here: for whom, at what place (the main thread) */
static __declspec(thread) int g_shown;
static BYTE *g_shown_target;
static float g_shown_place[3];
static BYTE *g_last_target;             /* whom this player's power of the mind has found */
static __declspec(thread) int g_silent; /* what sounds in the player's head alone is not for this one */

/* who that is, for the others: a player's place, a creature's number; 0 — not counted here */
static int OfWhom(BYTE *who, DWORD *id)
{
    if (who == g_mine)
    {
        *id = (DWORD)WireMe();
        return OF_PLAYER;
    }
    if (WireMe() != 0 || NetLed(who) || !PTRAT(who, 0x10A0))
        return 0;
    *id = U32AT(PTRAT(who, 0x10A0), 0x124);
    return OF_CREATURE;
}

static int Plays(void) { return NetOn() && WireMe() >= 0; }

/* ------------------------------------------------------------------ what is begun here */

/* a power that is wound up or held: when he does it no more, that is told */
typedef struct { BYTE *who; DWORD key, no, id; BYTE of; int told, seen, steps, waited; } Doing;
#define DOINGS 24
static Doing g_doing[DOINGS];

static void SayEnd(const Doing *d)
{
    End e;
    memset(&e, 0, sizeof e);
    e.id = d->id;
    e.of = d->of;
    e.key = d->key;
    e.no = d->no;
    e.steps = d->steps;
    WireSay(WIRE_ALL, SAY_ENDS, &e, sizeof e);
}

static void SayCast(const Doing *d, const float *place, const float *way)
{
    Cast c;
    memset(&c, 0, sizeof c);
    c.id = d->id;
    c.of = d->of;
    c.key = d->key;
    c.no = d->no;
    c.time = SIM_NOW();
    if (place)
        memcpy(c.place, place, 12);
    if (way)
        memcpy(c.way, way, 12);
    WireSay(WIRE_ALL, SAY_CAST, &c, sizeof c);
    if (NetTell() > 0)
        Log("net power %X no. %u of %d %X is told", d->key, d->no, d->of, d->id);
}

/* somebody who is counted here has begun it */
static void Began(BYTE *who, const Kind *k)
{
    Doing *d = NULL, fresh;
    int i;
    memset(&fresh, 0, sizeof fresh);
    fresh.who = who;
    fresh.key = k->key;
    fresh.of = (BYTE)OfWhom(who, &fresh.id);
    fresh.no = (DWORD)InterlockedIncrement(&g_no);
    if (!fresh.of)
        return;
    if (k->how & DOOR)
        ;       /* (where to — his own step finds that: it is told then) */
    else
    {
        SayCast(&fresh, NULL, NULL);
        fresh.told = 1;
    }
    AcquireSRWLockExclusive(&g_lock);
    for (i = 0; i < DOINGS; i++)
        if (g_doing[i].who == who)
        {
            if (g_doing[i].told)
                SayEnd(&g_doing[i]);
            d = &g_doing[i];
            break;
        }
    for (i = 0; i < DOINGS && !d; i++)
        if (!g_doing[i].who)
            d = &g_doing[i];
    if (d)
        *d = fresh;
    ReleaseSRWLockExclusive(&g_lock);
}

/* what runs of his, by what it is */
static BYTE *TieOf(BYTE *who, DWORD key, const BYTE *of)
{
    int n = (int)U32AT(who, RUN_COUNT), i;
    BYTE *list = PTRAT(who, RUN_LIST);
    for (i = 0; list && i < n; i++)
    {
        BYTE *tie = PTRAT(list, i * 8);
        if (tie && U32AT(tie, TIE_KEY) == key && (!of || PTRAT(tie, TIE_OF) == of))
            return tie;
    }
    return NULL;
}

/* before each step of the world */
static void Watch(void)
{
    int i;
    AcquireSRWLockExclusive(&g_lock);
    for (i = 0; i < DOINGS; i++)
    {
        Doing *d = &g_doing[i];
        if (!d->who)
            continue;
        if (!d->told)
        {
            /* (Long Door: he looks for a place first; since +0x40 is 1 it stands at +0xA8, the way he is to look at +0xB4) */
            BYTE *tie = TieOf(d->who, d->key, NULL);
            if (tie && U32AT(tie, 0x40) != 0x10 && U32AT(tie, 0x40) != 0)
            {
                SayCast(d, (float *)(tie + 0xA8), (float *)(tie + 0xB4));
                d->told = 1;
            }
        }
        if (U32AT(d->who, DOES) == d->key)
        {
            d->seen = 1;
            d->steps++;
        }
        else if (d->seen || ++d->waited > 20)
        {
            if (d->told)
                SayEnd(d);
            memset(d, 0, sizeof *d);
        }
    }
    ReleaseSRWLockExclusive(&g_lock);
}

/* in the place of the game's four that do a power. -1 — he cannot */
static int Uses(DispatchFn game, DWORD key, BYTE *who)
{
    const Kind *k = KindOf(KEY(key));
    int done, begins;
    if (!g_on || !Plays() || g_shown)
        return game(key, who);
    if (NetLed(who))
        return -1;
    if (WireMe() > 0)
    {
        /* what a guest cannot have: another's body, and one more creature of his own */
        if (KEY(key) == POSSESSION && !TieOf(who, POSSESSION, NULL))
        {
            NetSay("nobody", "");
            return -1;
        }
        if (KEY(key) == DEMON)
            return -1;
    }
    g_last_target = NULL;
    begins = !k || !(k->how & WINDS) || U32AT(who, DOES) != k->key;
    done = game(key, who);
    if (done != 1 || !k)
        return done;
    if ((k->how & WINDS) && begins)
        Began(who, k);
    else if ((k->how & (MIND | LASTS)) == MIND && WireMe() > 0 && g_last_target)
    {
        Cast c;
        memset(&c, 0, sizeof c);
        c.of = (BYTE)OfWhom(who, &c.id);
        c.on = (BYTE)NetAny(g_last_target, &c.target);
        c.key = k->key;
        c.no = (DWORD)InterlockedIncrement(&g_no);
        c.time = SIM_NOW();
        if (c.of == OF_PLAYER && c.on == OF_CREATURE && NetSure(g_last_target))
        {
            WireSay(0, SAY_CAST, &c, sizeof c);
            if (NetTell() > 0)
                Log("net power %X no. %u on %X is told", c.key, c.no, c.target);
        }
    }
    if (WireMe() == 0 && (k->key == 0x10F || k->key == 0x2010D))
        InterlockedExchange(&g_risen, 1);
    return done;
}

static int OnMind(DWORD key, BYTE *who) { return Uses(g_mind, key, who); }
static int OnForce(DWORD key, BYTE *who) { return Uses(g_force, key, who); }
static int OnEnergy(DWORD key, BYTE *who) { return Uses(g_energy, key, who); }
static int OnDisplace(DWORD key, BYTE *who) { return Uses(g_displace, key, who); }

/* ------------------------------------------------------------------ what the game asks while a power is done */

/* whose mind it is for: the one under the mouse. Another player has a mind of his own */
static BYTE *OnTarget(char lying)
{
    BYTE *him;
    DWORD id;
    if (g_shown)
        return g_shown_target;
    him = g_target(lying);
    if (him && Plays() && NetLed(him) && NetAny(him, &id) != OF_CREATURE)
        him = NULL;
    g_last_target = him;
    return him;
}

/* where the mouse points in the level */
static char OnPlace(float *out)
{
    if (!g_shown)
        return g_place(out);
    memcpy(out, g_shown_place, 12);
    return 1;
}

/* Cut short, or let go: the effect is told by the function it has left with him. (0x10 — he does not want it any more. What lasts does not mind) */
static void Stops(BYTE *who)
{
    BYTE *fn = PTRAT(who, ENDS), *of = PTRAT(who, ENDS_OF);
    if (fn)
        ((int (*)(BYTE *, int))fn)(of, 0x10);
    PTRAT(who, ENDS) = NULL;
    PTRAT(who, ENDS_OF) = NULL;
    U32AT(who, DOES) = 0;
}

/* he takes the pose for it: a body that is led has its poses from its own game */
static char OnMotion(BYTE *who, int motion, DWORD key)
{
    if (!NetLed(who))
        return g_motion(who, motion, key);
    if (PTRAT(who, ENDS))
        Stops(who);
    U32AT(who, DOES) = key;
    who[ASKED_TO_END] = 0;
    return 1;
}

/* and pays there as well */
static void OnCosts(BYTE *who, float cost)
{
    if (!NetLed(who))
        g_costs(who, cost);
}

static void OnCostsOn(BYTE *who, float cost)
{
    if (!NetLed(who))
        g_costs_on(who, cost);
}

static void OnSetDown(BYTE *who, float *at, float *way)
{
    if (!NetLed(who))
        g_set_down(who, at, way);
}

/* the dead man gets up in the game of whoever counts him, and here with it */
static void OnRises(BYTE *who)
{
    if (!NetLed(who))
        g_rises(who);
}

static void *OnHeard(void *mixer, void *sound, const float *at, float loud, float pitch, DWORD marks)
{
    return g_shown || g_silent ? NULL : g_heard(mixer, sound, at, loud, pitch, marks);
}

/* how many powers that last he may have at a time: that has been asked where he plays */
static int OnHowMany(BYTE *who) { return g_shown ? 99 : g_how_many(who); }

/* ------------------------------------------------------------------ a power of another game is shown */

/* what is known here of a body another game counts */
typedef struct { BYTE *who; DWORD key, no; int begun, steps, end, poses; DWORD last; } Led;
#define LEDS 48
static Led g_leds[LEDS];

static Led *LedOf(BYTE *who, int make)
{
    Led *old = NULL;
    int i;
    for (i = 0; i < LEDS; i++)
        if (g_leds[i].who == who)
            return &g_leds[i];
    if (!make)
        return NULL;
    for (i = 0; i < LEDS; i++)
        if (!g_leds[i].who || !old || (old->who && (int)(g_leds[i].last - old->last) < 0))
            old = &g_leds[i];
    memset(old, 0, sizeof *old);
    old->who = who;
    old->last = SIM_NOW();
    return old;
}

typedef struct { int from; BYTE of; DWORD id, key, target; BYTE on; float place[3], way[3]; } Wish;

/* the main thread, where the game does it too. 1 — it is done */
static int Does(BYTE *who, const Wish *w)
{
    const Kind *k = KindOf(w->key);
    BYTE *row = RowOf(w->key), *him = NULL;
    float focus = F32AT(who, FOCUS), cost, place[3], way[3];
    int done = 0;
    if (!k || !row)
        return 0;
    if (k->how & MIND)
    {
        him = w->on == OF_CREATURE ? NetCounts(w->target) : NULL;
        if (!him)
            return 0;
    }
    cost = F32AT(row, 8);
    memcpy(place, w->place, 12);
    memcpy(way, w->way, 12);
    memcpy(g_shown_place, w->place, 12);
    g_shown_target = him;
    g_shown = 1;
    __try
    {
        if (k->how & MIND)
        {
            /* (his focus has been asked where he plays) */
            F32AT(who, FOCUS) = 100;
            done = ((CastFn)PTRAT(row, 0x10))(row, who) == 1;
        }
        else
        {
            done = 1;
            if (k->motion)
                OnMotion(who, 0, k->key);
            if (k->how & DOOR)
                ((void (*)(BYTE *, float, float *, float *, char))GAME(k->makes))(who, cost, place, way, 0);
            else
                ((void (*)(BYTE *, float))GAME(k->makes))(who, cost);
        }
    }
    __finally
    {
        F32AT(who, FOCUS) = focus;
        g_shown = 0;
        g_shown_target = NULL;
    }
    return done;
}

static void SayOver(int to, DWORD key, DWORD creature)
{
    End e;
    memset(&e, 0, sizeof e);
    e.id = creature;
    e.of = OF_CREATURE;
    e.key = key;
    e.steps = -1;
    WireSay(to, SAY_ENDS, &e, sizeof e);
}

static char Shows(void *data)
{
    Wish *w = (Wish *)data;
    int done = 0;
    __try
    {
        BYTE *who = NetBody(w->from, w->of, w->id);
        const Kind *k = KindOf(w->key);
        if (who)
            done = Does(who, w);
        if (NetTell() > 0)
            Log("net power %X of %d %X %s", w->key, w->of, w->id, done ? "is shown" : who ? "does nothing here" : "has nobody here");
        if (k && (k->how & MIND) && (k->how & LASTS) && !done)
            SayOver(w->from, w->key, w->target);
        if (done && (w->key == 0x10F || w->key == 0x2010D))
            InterlockedExchange(&g_risen, 1);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault power %X", w->key);
    }
    free(w);
    return 0;
}

static void Show(int from, BYTE of, DWORD id, DWORD key, BYTE on, DWORD target, const float *place, const float *way)
{
    Wish *w = (Wish *)calloc(1, sizeof *w);
    if (!w)
        return;
    w->from = from;
    w->of = of;
    w->id = id;
    w->key = key;
    w->on = on;
    w->target = target;
    memcpy(w->place, place, 12);
    memcpy(w->way, way, 12);
    Later(Shows, w);
}

/* what has been told and is still to come here: the body of whoever does it is some hundredths of a second behind */
typedef struct { int from, end; Cast cast; DWORD came; } Wait_;
#define WAITS 32
static Wait_ g_waits[WAITS];
static int g_waiting;
#define TOO_LATE 1500

static void Due(DWORD now)
{
    int i, kept = 0;
    for (i = 0; i < g_waiting; i++)
    {
        Wait_ *w = &g_waits[i];
        BYTE *who = NetBody(w->from, w->cast.of, w->cast.id);
        double shown = 0;
        int there = who && NetShown(who, &shown);
        const Kind *k = KindOf(w->cast.key);
        if (now - w->came < TOO_LATE && (!there || (int)(w->cast.time - (DWORD)(__int64)shown) > 0))
        {
            g_waits[kept++] = *w;
            continue;
        }
        if (!there || !k)
            continue;
        if (k->how & WINDS)
        {
            Led *led = LedOf(who, 1);
            led->key = w->cast.key;
            led->no = w->cast.no;
            led->begun = led->steps = 0;
            led->end = w->end;
            led->last = now;
        }
        Show(w->from, w->cast.of, w->cast.id, w->cast.key, w->cast.on, w->cast.target, w->cast.place, w->cast.way);
    }
    g_waiting = kept;
}

/* in the step of a body another game counts (the thread of the world): what runs of his goes on, and what he winds up is cut short when it is in his own game */
void PowersLed(BYTE *who)
{
    Led *led;
    DWORD does;
    if (!g_on)
        return;
    F32AT(who, OWES) = 0;
    does = U32AT(who, DOES);
    if (!does && !U32AT(who, RUN_COUNT))
        return;
    led = LedOf(who, 1);
    led->last = SIM_NOW();
    if ((int)U32AT(who, RUN_COUNT) > 0)
    {
        g_silent = 1;
        __try
        {
            ((void (*)(BYTE *, int))GAME(0x156330))(who, 0);
        }
        __finally
        {
            g_silent = 0;
        }
    }
    if (does && does == led->key)
    {
        led->begun = 1;
        /* (three steps are left to what is let go in both games at the same moment) */
        if (++led->steps > led->end + 3 && led->end >= 0)
        {
            Stops(who);
            led->key = 0;
        }
    }
    else if (led->begun)
        led->key = led->begun = 0;
    /* (what lasts is wound up as well, for a second or so; the game's own step of him would have let that go with the movement) */
    led->poses = does & LASTING ? led->poses + 1 : 0;
    if (led->poses > 150)
        Stops(who);
}

/* 1 — an effect that is still under way knows him by his address */
int PowersKeep(const BYTE *who)
{
    Led *led = g_on ? LedOf((BYTE *)who, 0) : NULL;
    return led && (int)(SIM_NOW() - led->last) < 6000;
}

/* he goes, or his game counts him no more: nothing of his is held or lasts any longer */
void PowersGone(BYTE *who)
{
    int i;
    if (!g_on)
        return;
    if (U32AT(who, DOES))
        Stops(who);
    if ((int)U32AT(who, RUN_COUNT) > 0)
    {
        LedOf(who, 1)->last = SIM_NOW();
        g_silent = 1;
        __try
        {
            ((void (*)(BYTE *, int))GAME(0x156330))(who, 2);
        }
        __finally
        {
            g_silent = 0;
        }
    }
    AcquireSRWLockExclusive(&g_lock);
    for (i = 0; i < DOINGS; i++)
        if (g_doing[i].who == who)
            memset(&g_doing[i], 0, sizeof g_doing[i]);
    ReleaseSRWLockExclusive(&g_lock);
}

/* he is freed */
void PowersForget(const BYTE *who)
{
    Led *led = LedOf((BYTE *)who, 0);
    if (led)
        memset(led, 0, sizeof *led);
}

/* ------------------------------------------------------------------ what lasts */

/* what lasts of his, as the others are to know it. (Sense Minds and Mask Mind are his own affair: how others see him goes with his snapshots) */
static int RowsOf(BYTE *who, Row *rows)
{
    int n = (int)U32AT(who, RUN_COUNT), i, k = 0;
    BYTE *list = PTRAT(who, RUN_LIST);
    for (i = 0; list && i < n && i < 64 && k < ROWS; i++)
    {
        BYTE *tie = PTRAT(list, i * 8), *of;
        const Kind *kind = tie && PTRAT(tie, 8) == who && U32AT(tie, TIE_STATE) != 2 ? KindOf(U32AT(tie, TIE_KEY)) : NULL;
        DWORD target = 0;
        int on = 0;
        if (!kind || !(kind->how & LASTS))
            continue;
        of = PTRAT(tie, TIE_OF);
        if (kind->how & HOLDS)
        {
            /* (a light is about it till it flies. Thrown out of Kinesis it is the same light) */
            BYTE *body = PTRAT(tie, TIE_HOLDS), *whose = body ? PTRAT(body, 0x420) : NULL;
            int part = 0, last;
            if (!of || !body)
                continue;
            if (ThingsNumber(body, &target))
                on = OF_THING;
            else if (whose && (U32AT(whose, 0xC) & 0xFF000000) == 0x1A000000 && NetSure(whose))
            {
                for (last = (int)U32AT(whose, 0x910); part < last && part < 64 && PTRAT(PTRAT(whose, 0x918), part * 8) != body; part++)
                    ;
                on = part < last ? NetAny(whose, &target) : 0;
            }
            if (!on)
                continue;
            memset(&rows[k], 0, sizeof rows[k]);
            rows[k].key = KINESIS;
            rows[k].on = (BYTE)on;
            rows[k].target = target;
            rows[k].place[0] = (float)part;
            rows[k].place[1] = kind->key == THROW ? 1.0f : 0.0f;
            k++;
            continue;
        }
        if (kind->how & MIND)
        {
            /* (one a save has brought still has to find whom it is for: +0x28 is his number till then) */
            if (U32AT(tie, TIE_STATE) == 1 || !of || (on = NetAny(of, &target)) != OF_CREATURE || !NetSure(of))
                continue;
        }
        memset(&rows[k], 0, sizeof rows[k]);
        rows[k].key = kind->key;
        rows[k].on = (BYTE)on;
        rows[k].target = target;
        if (kind->how & PLACED)
        {
            /* (the game puts it ten centimetres over the place, then a metre over the floor under that: told so it comes to the same place again) */
            memcpy(rows[k].place, of + 0xC0, 12);
            rows[k].place[1] -= 10;
        }
        k++;
    }
    return k;
}

typedef struct { BYTE of; DWORD id, sign; } Told_;
#define TOLDS 64
static Told_ g_told[TOLDS];
static int g_told_count;

static void Tells(BYTE *who, int again)
{
    Runs m;
    DWORD id, sign;
    int of = OfWhom(who, &id), i, size;
    Told_ *t = NULL;
    if (!of)
        return;
    for (i = 0; i < g_told_count && !t; i++)
        if (g_told[i].of == of && g_told[i].id == id)
            t = &g_told[i];
    if (!t && !U32AT(who, RUN_COUNT))
        return;
    memset(&m, 0, sizeof m);
    m.id = id;
    m.of = (BYTE)of;
    m.count = (BYTE)RowsOf(who, m.rows);
    if (!t && !m.count)
        return;
    size = RUNS_HEAD + m.count * (int)sizeof(Row);
    sign = m.count ? Hash(2166136261u, &m, size) : 0;
    if (!t)
    {
        if (g_told_count == TOLDS)
            return;
        t = &g_told[g_told_count++];
        t->of = (BYTE)of;
        t->id = id;
        t->sign = 0;
    }
    if (t->sign == sign && !(again && m.count))
        return;
    t->sign = sign;
    WireSay(WIRE_ALL, SAY_RUNS, &m, size);
    if (NetTell() > 0)
        Log("net powers of %d %X that last: %d", of, id, m.count);
}

/* ------------------------------------------------------------------ what is held by force */

/* the body this player holds or throws, and how the game pulls it now (FUN_100246760 — Kinesis; FUN_1002473c0 — Throw: for 0.8 s it lifts it, for 0.2 s it throws) */
BYTE *PowersHold(float *to, float *hard, int *slowed)
{
    BYTE *me = NetMine(), *list = me ? PTRAT(me, RUN_LIST) : NULL;
    int n = list && g_on ? (int)U32AT(me, RUN_COUNT) : 0, i, k;
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *tie = PTRAT(list, i * 8), *body;
        DWORD key = tie ? U32AT(tie, TIE_KEY) : 0;
        float light;
        int stage;
        if ((key != KINESIS && key != THROW) || U32AT(tie, TIE_STATE) != 0 || !(body = PTRAT(tie, TIE_HOLDS)))
            continue;
        stage = key == THROW ? (int)U32AT(tie, 0x68) : 0;
        if (stage > 2)
            continue;
        if (!to)
            return body;
        light = F32AT(body, 0x54);
        light = light / (0.1f + light);
        *slowed = stage != 2;
        *hard = !stage ? (int)U32AT(body, 0x430) * 0.5f + 1 : stage == 1 ? light : light * 6;
        if (stage == 2)
            for (k = 0; k < 3; k++)
                to[k] = F32AT(body, 0x250 + k * 4) + F32AT(tie, 0x5C + k * 4) * 1000;
        else
            memcpy(to, tie + (stage ? 0x50 : 0x58), 12);
        return body;
    }
    return NULL;
}

/* the light about what somebody of another game holds by force: made and put out by the main thread */
typedef struct { int from; DWORD target; BYTE on, part, thrown; } Shine;
typedef struct { Shine of; LONG level; BYTE *node, *light; } Lit;
typedef struct { Shine of; LONG level; int on, light; } Word_;
#define SHINES 16
static struct { Shine of; int used, seen; } g_shines[SHINES];     /* the world's thread */
static Lit g_lit[SHINES];       /* the main thread */
static volatile LONG g_level;   /* the levels are counted: the lights of the one before are gone with it */

static BYTE *NodeOf(const Shine *s)
{
    BYTE *who, *body = NULL;
    if (s->on == OF_THING)
        body = ThingsBody(s->target);
    else
    {
        who = s->on == OF_PLAYER ? s->target >= MAX_PLAYERS ? NULL : (int)s->target == WireMe() ? NetMine() : NetBody((int)s->target, OF_PLAYER, s->target) :
              WireMe() == 0 ? NetCounts(s->target) : NetBody(0, OF_CREATURE, s->target);
        if (who && s->part < U32AT(who, 0x910))
            body = PTRAT(PTRAT(who, 0x918), s->part * 8);
    }
    return body ? PTRAT(body, 0x18) : NULL;
}

/* the game's sounds of force, by their names */
static void Sounds(const char *name, const BYTE *node, float loud, float pitch)
{
    BYTE *set = ((BYTE *(*)(const char *))GAME(0xCCB60))(GameString(name, (int)strlen(name)));
    if (set)
        ((void *(*)(void *, void *, const float *, float, float, DWORD))GAME(0xCD390))(PTRAT(GAME(0x4EEC90), 0), set, (const float *)(node + 0x20), loud, pitch, 0);
}

static char Shines(void *data)
{
    Word_ *w = (Word_ *)data;
    int i;
    __try
    {
        Lit *l = NULL;
        BYTE *node = w->level == g_level ? NodeOf(&w->of) : NULL;
        for (i = 0; i < SHINES; i++)
        {
            if (g_lit[i].light && g_lit[i].level != g_level)
                memset(&g_lit[i], 0, sizeof g_lit[i]);
            if (g_lit[i].light && !memcmp(&g_lit[i].of, &w->of, sizeof w->of))
                l = &g_lit[i];
        }
        if (w->on && node)
        {
            if (w->light && !l)
            {
                for (i = 0; i < SHINES && g_lit[i].light; i++)
                    ;
                if (i < SHINES)
                {
                    g_lit[i].of = w->of;
                    g_lit[i].level = w->level;
                    g_lit[i].node = node;
                    g_lit[i].light = ((BYTE *(*)(BYTE *))GAME(0x246CA0))(node);
                }
                Sounds("thmfrc_knsst", node, 0.3f, 1);
            }
            if (!w->light)
                Sounds("thmfrc_throw", node, 0.6f, 1.1f);
        }
        else if (!w->on && l)
        {
            /* (a thing that has left the scene has taken its light with it) */
            BYTE **all = node && node == l->node ? (BYTE **)PTRAT(node, 0x120) : NULL;
            int n = all ? (int)U32AT(node, 0x118) : -1;
            for (i = 0; i <= n && i < 4096; i++)
                if (all[i] == l->light)
                {
                    ((void (*)(BYTE *))GAME(0x244040))(l->light);
                    break;
                }
            memset(l, 0, sizeof *l);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault light of force");
    }
    free(w);
    return 0;
}

static void ShineSay(const Shine *of, int on, int light)
{
    Word_ *w = (Word_ *)calloc(1, sizeof *w);
    if (!w)
        return;
    w->of = *of;
    w->of.thrown = 0;
    w->level = g_level;
    w->on = on;
    w->light = light;
    Later(Shines, w);
}

/* a row of somebody's list says it is held */
static void Held(int from, const Row *r)
{
    BYTE part = r->place[0] > 0 && r->place[0] < 64 ? (BYTE)r->place[0] : 0;
    int i, free_ = -1;
    for (i = 0; i < SHINES; i++)
        if (!g_shines[i].used)
            free_ = i;
        else if (g_shines[i].of.from == from && g_shines[i].of.on == r->on && g_shines[i].of.target == r->target && g_shines[i].of.part == part)
            break;
    if (i == SHINES)
    {
        if (free_ < 0)
            return;
        i = free_;
        memset(&g_shines[i], 0, sizeof g_shines[i]);
        g_shines[i].used = 1;
        g_shines[i].of.from = from;
        g_shines[i].of.on = r->on;
        g_shines[i].of.target = r->target;
        g_shines[i].of.part = part;
        ShineSay(&g_shines[i].of, 1, 1);
        if (NetTell() > 0)
            Log("net force of %d holds %X of %d", from, r->target, r->on);
    }
    g_shines[i].seen = 1;
    if (r->place[1] > 0 && !g_shines[i].of.thrown)
    {
        g_shines[i].of.thrown = 1;
        ShineSay(&g_shines[i].of, 1, 0);
    }
}

/* what no list has any longer; all — every one of them */
static void HeldNoMore(int all)
{
    int i;
    for (i = 0; i < SHINES; i++)
    {
        if (g_shines[i].used && (all || !g_shines[i].seen))
        {
            ShineSay(&g_shines[i].of, 0, 0);
            g_shines[i].used = 0;
        }
        g_shines[i].seen = 0;
    }
}

/* ------------------------------------------------------------------ what lasts of those other games count */

typedef struct { int from; Runs runs; BYTE *who; BYTE done[ROWS]; DWORD when[ROWS], since; } Lasts;
#define LASTINGS 48
static Lasts g_lasts[LASTINGS];

static Row *RowFor(Lasts *l, DWORD key, const BYTE *of, int *at)
{
    const Kind *k = KindOf(key);
    DWORD target = 0;
    int i, on = k && (k->how & MIND) && of ? NetAny(of, &target) : 0;
    for (i = 0; i < l->runs.count; i++)
        if (l->runs.rows[i].key == key && l->runs.rows[i].on == on && l->runs.rows[i].target == target)
        {
            *at = i;
            return &l->runs.rows[i];
        }
    return NULL;
}

static void Lasting(DWORD now)
{
    int i, k;
    for (i = 0; i < LASTINGS; i++)
    {
        Lasts *l = &g_lasts[i];
        BYTE *who, *list;
        double shown;
        int n;
        if (!l->runs.of)
            continue;
        who = NetBody(l->from, l->runs.of, l->runs.id);
        if (!who || !NetShown(who, &shown))
        {
            l->who = NULL;
            continue;
        }
        if (who != l->who)
        {
            /* (his body has been made, or made anew) */
            l->who = who;
            memset(l->done, 0, sizeof l->done);
        }
        n = (int)U32AT(who, RUN_COUNT);
        list = PTRAT(who, RUN_LIST);
        for (k = 0; list && k < n && k < 64; k++)
        {
            BYTE *tie = PTRAT(list, k * 8);
            const Kind *kind = tie && PTRAT(tie, 8) == who ? KindOf(U32AT(tie, TIE_KEY)) : NULL;
            int at = 0;
            if (kind && (kind->how & LASTS) && U32AT(tie, TIE_STATE) != 2 && !RowFor(l, kind->key, PTRAT(tie, TIE_OF), &at))
            {
                U32AT(tie, TIE_STATE) = 2;
                if (NetTell() > 0)
                    Log("net power %X of %d %X is over", kind->key, l->runs.of, l->runs.id);
            }
        }
        for (k = 0; k < l->runs.count; k++)
        {
            const Row *r = &l->runs.rows[k];
            const Kind *kind = KindOf(r->key);
            if (!kind || ((kind->how & MIND) && WireMe() != 0))
                continue;
            if (kind->how & HOLDS)
            {
                Held(l->from, r);
                continue;
            }
            if (!l->done[k])
            {
                static const float none[3] = {0};
                /* (what has just left the list ends at its next step: whoever is let go and taken again would be let go twice) */
                if (now - l->since < 60)
                    continue;
                l->done[k] = 1;
                l->when[k] = now;
                Show(l->from, l->runs.of, l->runs.id, r->key, r->on, r->target, r->place, none);
            }
            else if (l->done[k] == 1 && (kind->how & MIND) && now - l->when[k] > 1000)
            {
                /* the host: whoever it was for has died, or has gone out of the level: his game does not know */
                BYTE *him = NetCounts(r->target);
                if (!him || !TieOf(who, r->key, him))
                {
                    l->done[k] = 2;
                    SayOver(l->from, r->key, r->target);
                }
            }
        }
        if (!l->runs.count)
            memset(l, 0, sizeof *l);
    }
    HeldNoMore(0);
}

/* whom a creature follows by a power of the mind; -1 — nobody of the others */
int PowersLeader(BYTE *who)
{
    static const DWORD holds[] = {0x10010A, 0x10010D};
    DWORD id;
    int i;
    if (!g_on || (int)U32AT(who, RUN_COUNT) <= 0)
        return -1;
    for (i = 0; i < 2; i++)
    {
        BYTE *tie = TieOf(who, holds[i], NULL), *by = tie && U32AT(tie, TIE_STATE) != 2 ? PTRAT(tie, TIE_OF) : NULL;
        if (by && NetLed(by) && NetAny(by, &id) == OF_PLAYER)
            return (int)id;
    }
    return -1;
}

/* ------------------------------------------------------------------ */

static void CastCame(int from, const BYTE *data, int size)
{
    const Kind *k;
    Cast c;
    if (size != sizeof c)
        return;
    memcpy(&c, data, sizeof c);
    k = KindOf(c.key);
    if (!k || (k->how & LASTS) || !Sane(c.place, 6, 1e6f))
        return;
    if (c.of == OF_PLAYER ? c.id != (DWORD)from : c.of != OF_CREATURE || from != 0)
        return;
    if ((k->how & MIND) && (WireMe() != 0 || c.of != OF_PLAYER || c.on != OF_CREATURE))
        return;
    if (g_waiting == WAITS)
        return;
    g_waits[g_waiting].from = from;
    g_waits[g_waiting].cast = c;
    g_waits[g_waiting].end = -1;
    g_waits[g_waiting++].came = SIM_NOW();
}

static void EndCame(int from, const BYTE *data, int size)
{
    const Kind *k;
    End e;
    int i;
    if (size != sizeof e)
        return;
    memcpy(&e, data, sizeof e);
    k = KindOf(e.key);
    if (!k)
        return;
    if (e.steps == -1)
    {
        /* the host: this player's Loyalty over that creature is over */
        BYTE *me = g_mine, *list = me ? PTRAT(me, RUN_LIST) : NULL;
        int n = me ? (int)U32AT(me, RUN_COUNT) : 0;
        DWORD id;
        if (from != 0 || (k->how & (LASTS | MIND)) != (LASTS | MIND))
            return;
        for (i = 0; list && i < n && i < 64; i++)
        {
            BYTE *tie = PTRAT(list, i * 8);
            if (tie && U32AT(tie, TIE_KEY) == e.key && U32AT(tie, TIE_STATE) == 0 && PTRAT(tie, TIE_OF) && NetAny(PTRAT(tie, TIE_OF), &id) == OF_CREATURE && id == e.id)
            {
                U32AT(tie, TIE_STATE) = 2;
                Log("net power %X on %X is over, the host says", e.key, e.id);
            }
        }
        return;
    }
    if (e.steps < 0 || (e.of == OF_PLAYER ? e.id != (DWORD)from : e.of != OF_CREATURE || from != 0))
        return;
    for (i = 0; i < g_waiting; i++)
        if (g_waits[i].from == from && g_waits[i].cast.no == e.no)
            g_waits[i].end = e.steps;
    {
        BYTE *who = NetBody(from, e.of, e.id);
        Led *led = who ? LedOf(who, 0) : NULL;
        if (led && led->no == e.no && led->key == e.key)
            led->end = e.steps;
    }
}

static void RunsCame(int from, const BYTE *data, int size)
{
    Lasts *l = NULL;
    Runs m;
    int i, k;
    if (size < RUNS_HEAD || size > (int)sizeof m)
        return;
    memset(&m, 0, sizeof m);
    memcpy(&m, data, size);
    if (m.count > ROWS || size != RUNS_HEAD + m.count * (int)sizeof(Row) || (m.of == OF_PLAYER ? m.id != (DWORD)from : m.of != OF_CREATURE || from != 0))
        return;
    for (i = 0; i < m.count; i++)
    {
        const Kind *kind = KindOf(m.rows[i].key);
        if (!kind || !(kind->how & LASTS) || !Sane(m.rows[i].place, 3, 1e6f))
            return;
    }
    for (i = 0; i < LASTINGS; i++)
        if (g_lasts[i].runs.of == m.of && g_lasts[i].from == from && g_lasts[i].runs.id == m.id)
            l = &g_lasts[i];
    for (i = 0; i < LASTINGS && !l && m.count; i++)
        if (!g_lasts[i].runs.of)
            l = &g_lasts[i];
    if (!l)
        return;
    if (l->runs.of)
    {
        /* what was in the list before has been done */
        BYTE done[ROWS] = {0};
        DWORD when[ROWS] = {0};
        for (i = 0; i < m.count; i++)
            for (k = 0; k < l->runs.count; k++)
                if (m.rows[i].key == l->runs.rows[k].key && m.rows[i].on == l->runs.rows[k].on && m.rows[i].target == l->runs.rows[k].target && !memcmp(m.rows[i].place, l->runs.rows[k].place, 12))
                {
                    done[i] = l->done[k];
                    when[i] = l->when[k];
                }
        memcpy(l->done, done, sizeof done);
        memcpy(l->when, when, sizeof when);
    }
    else
        memset(l, 0, sizeof *l);
    l->from = from;
    l->runs = m;
    l->since = SIM_NOW();
}

void PowersHeard(int from, int type, const BYTE *data, int size)
{
    if (!g_on)
        return;
    if (type == SAY_CAST)
        CastCame(from, data, size);
    else if (type == SAY_ENDS)
        EndCame(from, data, size);
    else
        RunsCame(from, data, size);
}

void PowersAgain(void) { InterlockedExchange(&g_again, 1); }

/* he has gone, or is in another level: nothing of his lasts here, and it is not to be there again when he comes */
void PowersLeft(int place)
{
    int i, kept = 0;
    for (i = 0; i < LASTINGS; i++)
        if (g_lasts[i].runs.of && g_lasts[i].from == place)
            memset(&g_lasts[i], 0, sizeof g_lasts[i]);
    for (i = 0; i < g_waiting; i++)
        if (g_waits[i].from != place)
            g_waits[kept++] = g_waits[i];
    g_waiting = kept;
}

/* the game together is over, the level goes on */
void PowersAlone(void)
{
    if (g_on)
        HeldNoMore(1);
    AcquireSRWLockExclusive(&g_lock);
    memset(g_doing, 0, sizeof g_doing);
    ReleaseSRWLockExclusive(&g_lock);
    memset(g_lasts, 0, sizeof g_lasts);
    memset(g_told, 0, sizeof g_told);
    g_told_count = 0;
    g_waiting = 0;
}

void PowersLevel(void)
{
    InterlockedIncrement(&g_level);
    memset(g_shines, 0, sizeof g_shines);
    PowersAlone();
    memset(g_leds, 0, sizeof g_leds);
    g_mine = NULL;
}

/* before each step of the world */
void PowersStep(DWORD now)
{
    static int step;
    int again;
    if (!g_on)
        return;
    g_mine = NetMine();
    Watch();
    Due(now);
    Lasting(now);
    if (InterlockedExchange(&g_risen, 0) && WireMe() == 0)
        NetTellPeople(WIRE_ALL);
    again = InterlockedExchange(&g_again, 0);
    if (g_mine)
        Tells(g_mine, again);
    if (WireMe() == 0 && (++step % 8 == 0 || again))
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *level = player ? PTRAT(player, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
        int n = all ? (int)U32AT(level, 0x10C) : 0, i;
        for (i = 0; i < n && n <= 4096; i++)
            if (all[i] && all[i] != g_mine && (g_told_count || U32AT(all[i], RUN_COUNT)) && !NetLed(all[i]))
                Tells(all[i], again);
    }
}

int PowersBegin(BYTE *image)
{
    if (g_on)
        return 1;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "powers"))
        return 0;
    g_target = (TargetFn)Detour(0x1DEF00, 11, (void *)OnTarget);
    g_place = (PlaceFn)Detour(0x23A800, 7, (void *)OnPlace);
    g_motion = (MotionFn)Detour(0x179E40, 10, (void *)OnMotion);
    g_costs = (CostsFn)Detour(0x17A620, 6, (void *)OnCosts);
    g_costs_on = (CostsFn)Detour(0x17A640, 6, (void *)OnCostsOn);
    g_set_down = (SetDownFn)Detour(0x254660, 7, (void *)OnSetDown);
    g_rises = (BodyFn)Detour(0x1568E0, 10, (void *)OnRises);
    g_heard = (HeardFn)Detour(0xCD130, 9, (void *)OnHeard);
    g_how_many = (HowManyFn)Detour(0x1D3A80, 10, (void *)OnHowMany);
    g_mind = (DispatchFn)Detour(0x1E5B90, 10, (void *)OnMind);
    g_force = (DispatchFn)Detour(0x249A10, 10, (void *)OnForce);
    g_energy = (DispatchFn)Detour(0x28F9E0, 10, (void *)OnEnergy);
    g_displace = (DispatchFn)Detour(0x258110, 10, (void *)OnDisplace);
    if (!g_target || !g_place || !g_motion || !g_costs || !g_costs_on || !g_set_down || !g_rises || !g_heard || !g_how_many || !g_mind || !g_force || !g_energy || !g_displace)
    {
        Log("net powers off");
        return 0;
    }
    g_on = 1;
    Log("net powers on");
    return 1;
}
