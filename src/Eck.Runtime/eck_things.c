/*
 * The things of a level in a game together (spec §16): doors, levers, furniture, what lies about and what is dropped.
 *
 * Every copy of the game counts every thing by itself, and no two of them count the same. So a thing is led by one of them: by the one whose player holds it with the mouse or
 * touches it (the creatures of the host count as his), else by the last who did; what nobody has touched is the host's. The others put it where the one who leads it has it, step by
 * step, as they do with the bodies of the players (eck_net.c). What a player pushes answers him at once this way, and a door pushed by one swings for everybody.
 *
 * The number of a thing is its place in the walk along the level's objects: the order is the same in every copy (SEEN: two runs of exanima01, 6150 things, the same paths and names).
 * The host's list is the one that counts: whoever comes is told of it whole, with where everything is by now.
 *
 * A door goes on working by itself in every copy: its own step reads where it is. What a lever, a plate in the floor, a button in the wall set going is set going in every copy too, but it is he who leads the
 * thing that says when (SAY_TURNS, «what a lever sets going»).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_turns.h"

#define MOST_THINGS 16384
#define MOST_NEW 4096
#define FIND 65536
#define TRACKS 384
#define TRACK 8
#define MOST_TOLD 1024
#define FAR_JUMP 150.0f         /* centimetres: so far a thing does not fly, it is put there */
#define HELD_ON 250             /* so many milliseconds after the last touch a thing is still his who touched it */
#define NO_TOUCH 0x900          /* +8 of a body: no other body (0x800), none of what is built (0x100) */
#define FORGOTTEN 0x400         /* +8 of a body: its touches are to be forgotten (FUN_1000877e0) */
#define HAND 0x4EFDD0           /* what the player's mouse holds: +8 — how, +0x10 — which object */
#define THROWN_BY 0x4D8         /* of a body: who has thrown it, and up to when what it hits is his doing */
#define THROWN_TILL 0x4E0

enum { A_THING = 1, A_DOOR, A_LEVER, A_PLATE, A_PART };

/* how he who leads a thing holds it */
enum { LEFT, MOVES, TOUCHED, IN_HAND };

/* the marks that go with every word of a thing; the two lowest bits — how it is held */
enum { M_THIN = 4, M_FIXED = 8, M_LOCKED = 16, M_GONE = 32 };

static const Site Places[] = {
    {"SceneRemove", 0x5BED0, 24, "53 56 48 8D 64 24 D8 48 89 D3 44 89 C6 44 8B 81 D4 03 00 00 49 63 C0 48"},
    {"SceneAdd", 0x5A420, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 5D C8 48 89 75 D0 48 89 4D E8 48 89 55"},
    {"LetGo", 0x155A20, 24, "53 57 56 48 8D 64 24 C0 48 89 CB 48 89 D6 44 89 C7 48 83 BB 68 12 00 00"},
    {"ShieldOff", 0x155BB0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 C7 83 90 0E 00 00 00 00 00 00 48 C7 83"},
    {"SecondOff", 0x156090, 24, "53 48 8D 64 24 E0 48 89 C8 48 C7 80 90 0E 00 00 00 00 00 00 48 C7 80 00"},
    {"HandsOff", 0x1368F0, 24, "55 48 89 E5 48 8D 64 24 80 48 89 5D B0 48 89 75 B8 48 89 4D F8 48 C7 45"},
    {"ForgetTouches", 0x877E0, 24, "57 56 31 D2 4C 8B 81 E8 00 00 00 E9 74 00 00 00 49 8B 88 A0 01 00 00 48"},
    {"Wake", 0x8ADE0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 80 BB 40 04 00 00 00 74 14"},
    {"Tires", 0x8AF20, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 29 73 14 83 7B 14 02 7D 08"},
    {"ThingStep", 0x88D30, 24, "53 57 56 48 8D A4 24 30 FF FF FF 66 0F 7F B4 24 B0 00 00 00 66 44 0F 7F"},
    {"DoorStep", 0x14D680, 24, "53 57 56 48 8D 64 24 80 66 0F 7F 74 24 50 66 44 0F 7F 44 24 60 66 44 0F"},
    {"LeverStep", 0x14B630, 24, "53 56 48 8D 64 24 98 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CE E8"},
    {"PlateStep", 0x14A870, 24, "53 57 56 48 8D 64 24 A0 66 0F 7F 74 24 30 66 44 0F 7F 44 24 40 66 44 0F"},
    {"LevelThing", 0x11CEE0, 24, "53 57 56 48 8D 64 24 E0 89 C8 4C 89 C3 31 F6 48 8B 8B 20 02 00 00 48 8B"},
    {"ThingAt", 0x11D0E0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 83 28 01 00 00 8B 40 08 83 E0 10"},
    {"BodyInto", 0x80160, 24, "53 57 56 41 54 41 55 48 8D 64 24 C0 48 89 CB 48 89 D6 48 8B BB 60 01 00"},
    {"Fixed", 0x116E50, 24, "48 8D 64 24 D8 48 89 C8 48 8B 88 60 01 00 00 81 61 08 FA F7 FF FF 48 8B"},
    {"Loose", 0x116EB0, 24, "48 8D 64 24 D8 48 89 C8 48 8B 90 60 01 00 00 8B 8A B8 04 00 00 89 4A 54"},
    {"SceneLock", 0x1A410, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 4F 6F FE FF 90 48 8D 64 24"},
    {"ObjectGoes", 0x8AAF0, 24, "53 57 56 41 54 48 8D A4 24 78 FF FF FF 48 89 CB 0F 28 C1 4C 8B 63 18 4C"},
    {"PoseOfCorners", 0x7ECD0, 24, "53 B8 FF FF FF FF 66 90 83 C0 01 41 BA FF FF FF FF 0F 1F 80 00 00 00 00"},
    {"SomebodyGoes", 0x17A100, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 4D F0 F3 0F 11 4D F8 90 F3 0F 10 45 F8"},
    {"SceneUnlock", 0x1A430, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 3F 6F FE FF 90 48 8D 64 24"},
    {"Signal", 0x14A3E0, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 B8 48 89 CB 89 D6 44 89 C7 45 89"},
    {"LeverClock", 0x14B520, 24, "53 56 48 8D 64 24 D8 48 89 C8 89 D6 C6 80 44 05 00 00 00 48 8B 90 D0 04"},
    {"SoundEnds", 0xCD690, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E8 48 89 4D F8 48 89 CA 48 8D 05 55"},
    {"Shines", 0x1023C0, 24, "53 57 56 41 54 48 8D 64 24 C8 66 0F 7F 74 24 20 48 89 CB 8B 83 84 01 00"},
};

/* where every kind of thing is moved from: the place in its table, the game's own function */
static const struct { DWORD at, was; } Steps[] = {{0x301D00, 0x88D30}, {0x31AC10, 0x14D680}, {0x31ADD0, 0x14B630}, {0x31AF90, 0x14A870}};
typedef void (*StepFn)(BYTE *body, int step);

typedef struct
{
    BYTE *volatile body;            /* NULL — it is gone, or is not made here yet */
    DWORD key;                      /* what it is: its name, its number in the game's lists, its kind */
    WORD id, up;                    /* up — of the level's own: so many places before it stands the one it is a part of (0 — of none) */
    BYTE kind, by, turn;            /* A_…; who leads it; how many times the lead has changed hands */
    BYTE grip, marks;               /* how he holds it; the marks last told */
    BYTE mine, told, still, blend, lock, puts;      /* puts — how often it has been put in vain where another has it */
    BYTE clicked, rested;           /* a button: this player has just pressed it; a lever, a plate of another's: for so many steps it has been where it has not told of */
    short track;
    DWORD touched, firm, heard;     /* when it was last held here, and when the way it is held now was (mine); when it was last told of */
    float place[3], turned[4];      /* the last word: where it is — told by this copy, or to it */
    float edge[3];                  /* one of its corners in that pose: a turn is seen by it */
    float from[3], from_turn[4];    /* where it was here when another began to lead it */
} Thing;

typedef struct
{
    int thing;                      /* whose; -1 — free */
    unsigned count;
    DWORD time[TRACK];
    float place[TRACK][3], turned[TRACK][4];
} Track;

#pragma pack(push, 1)
typedef struct { WORD id; BYTE turn, marks; float place[3]; BYTE turned[6]; } Word_;
typedef struct { DWORD time; Word_ w; } Rest;
typedef struct { DWORD time; WORD id; BYTE end, rest; } End;    /* a lever has got to that end, a plate is down (1) or up */
typedef struct { DWORD key, look, number; WORD up; BYTE by; Word_ w; } Entry;     /* look — what is written of it, when the game has made it up: another copy has made up another; up — as in Thing; number — of its record */
typedef struct
{
    Word_ w;
    BYTE by, of, hand, rest;        /* of — OF_…: it has fallen out of the hand of that one; 0 — it has not */
    DWORD who, tag, number, amount, flags, size;    /* tag, number — its name (StoreName) */
    BYTE data[1];
} New;
#pragma pack(pop)

static Thing *g_things;             /* the host's list: [0 … g_level) by number, then what has come since */
static int g_count, g_level, g_next;
static unsigned short *g_find;      /* a body's thing, by its address: the number + 1 */
static Track g_tracks[TRACKS];
static short g_told[MOST_TOLD];     /* what this copy tells of now */
static int g_told_count;
static BYTE *g_scene;
static volatile LONG g_ready;       /* the list is there: the things are led */
static volatile LONG g_stirred;     /* so often something has left the scene, or has come into it */
static int g_on, g_me;
static struct { double play; DWORD newest; int heard, playing; } g_clock[MAX_PLAYERS];
static int g_asked[MAX_PLAYERS];
static __declspec(thread) int g_quiet;      /* this thread does what another copy has told: it is not to be told back */
static __declspec(thread) int g_making;     /* the number of the thing it is making */

typedef struct { BYTE *body; DWORD key; int up; float place[3]; } Found;     /* up — so many places before it stands the one it is a part of; 0 — it is by itself */
static Found *g_found;
static int g_found_count, g_leavers;        /* and so many the walk has met that were on their way out */

typedef void (*RemoveFn)(BYTE *scene, BYTE *node, int free_);
typedef void (*AddFn)(BYTE *scene, BYTE **list, int last);
typedef void (*LetGoFn)(BYTE *who, BYTE *thing, DWORD hand);
typedef void (*OffFn)(BYTE *who, BYTE *thing);
static RemoveFn g_remove;
static AddFn g_add;
static LetGoFn g_let_go;
static OffFn g_shield_off, g_second_off;

/* ------------------------------------------------------------------ what a body is */

static int KindOf(const BYTE *body)
{
    const BYTE *table = PTRAT(body, 0);
    return table == GAME(0x301C28) ? A_THING : table == GAME(0x31AB38) ? A_DOOR : table == GAME(0x31ACF8) ? A_LEVER : table == GAME(0x31AEB8) ? A_PLATE :
           table == GAME(0x31B688) || table == GAME(0x31B4C8) ? A_PART : 0;
}

/* a character this copy counts, or what he holds */
static int Ours(BYTE *body)
{
    BYTE *who;
    if (KindOf(body) != A_PART)
        return 0;
    who = PTRAT(body, 0x580);
    return who && PTRAT(who, 0) == GAME(0x31B4C8) && !NetLed(who) && (g_me == 0 || who == NetMine());
}

static Thing *ThingOf(const BYTE *body);

int ThingsOurs(BYTE *body)
{
    BYTE *root = PTRAT(body, 0x420);
    const Thing *t;
    if (KindOf(body) != A_PART && root && KindOf(root) == A_PART)
        body = root;
    if (KindOf(body) == A_PART)
        return Ours(body);
    t = g_ready ? ThingOf(body) : NULL;
    return t && t->by == g_me && t->mine && SIM_NOW() - t->touched <= 3000;
}

/* the host's list is about to be made anew, and its numbers will be others: everybody who is here gets it. (Till 0.9.85 nobody did, and one number meant two things) */
static void ToAll(void)
{
    int i;
    for (i = 1; i < MAX_PLAYERS && g_me == 0; i++)
        if (NetHere(i))
            g_asked[i] = 1;
}

static unsigned Slot(const BYTE *body) { return (unsigned)((ULONG_PTR)body >> 4) * 2654435761u >> 16; }

static Thing *ThingOf(const BYTE *body)
{
    unsigned k = Slot(body), n;
    for (n = 0; n < 512 && g_find[k]; k = (k + 1) & (FIND - 1), n++)
        if (g_things[g_find[k] - 1].body == body)
            return &g_things[g_find[k] - 1];
    return NULL;
}

static void Known(Thing *t)
{
    unsigned k = Slot(t->body);
    while (g_find[k] && g_things[g_find[k] - 1].body)
        k = (k + 1) & (FIND - 1);
    g_find[k] = (unsigned short)(t - g_things + 1);
}

static Thing *Numbered(WORD id)
{
    int i;
    if (id < g_level)
        return &g_things[id];
    for (i = g_level; i < g_count; i++)
        if (g_things[i].id == id)
            return &g_things[i];
    return NULL;
}

/* the game makes up what lies about while it loads a level: of which parts a hammer is, how worn a shirt. 0 — a thing every copy has the same, or one that stays as it is (a chest: eck_stores.c) */
static DWORD LooksOf(const BYTE *body)
{
    DWORD number = U32AT(PTRAT(body, 0x18), 0x180), size, flags, at = 0, part[2];
    const BYTE *data;
    if (!(number & 0xC0000000) || !ItemRead(number, &data, &size, &flags))
        return 0;
    while (at + 8 <= size)
    {
        memcpy(part, data + at, 8);
        if (part[1] < 8 || part[1] > size - at)
            return 0;
        /* (something to wear, to strike with, to hold before oneself) */
        if (part[0] == 0x1000 || part[0] == 0x4000 || part[0] == 0x8000)
            return Hash(2166136261u, data, size) | 1;
        at += part[1];
    }
    return 0;
}

/* Boards and rubble that are a part of the building, a chest that stands in it for good: such a body is in no world, and what it says of its place is nought or left over from the save (SEEN: 351 of the 6936 of
   exanima02, the same ones in every story). The object says where it is */
static const BYTE *PlaceOf(const BYTE *body) { return PTRAT(body, 0x4D0) ? body + 0x2C4 : PTRAT(body, 0x18) + 0x64; }

static void PoseOf(const BYTE *body, float place[3], float turned[4])
{
    memcpy(place, PlaceOf(body), 12);
    OfRows((const float *)(body + 0x2A0), turned);
}

/* the pieces of a wall that has not fallen yet, a coffin nobody has touched: the game gives such a body its place with its first step, till then it is nought (SEEN), and the object is where the level has it */
static int Nowhere(const float place[3]) { return place[0] == 0 && place[1] == 0 && place[2] == 0; }

/* the pose it has now is the one that is known of it */
static void Here(Thing *t)
{
    PoseOf(t->body, t->place, t->turned);
    memcpy(t->edge, t->body + 0xF0, 12);
}

static int Moved(const Thing *t)
{
    const float *p = (const float *)(t->body + 0x2C4), *e = (const float *)(t->body + 0xF0);
    int i;
    for (i = 0; i < 3; i++)
        if (fabsf(p[i] - t->place[i]) > 0.25f || fabsf(e[i] - t->edge[i]) > 0.35f)
            return 1;
    return 0;
}

static void Wake(BYTE *body, int steps)
{
    BYTE *root = PTRAT(body, 0x420);
    ((void (*)(BYTE *, int))GAME(0x8ADE0))(root ? root : body, steps);
}

static void Marked(BYTE *body, DWORD bits, int on, int depth)
{
    int n = (int)U32AT(body, 0x430), i;
    U32AT(body, 8) = on ? U32AT(body, 8) | bits : U32AT(body, 8) & ~bits;
    for (i = 0; i < n && depth < 8; i++)
        Marked(PTRAT(PTRAT(body, 0x438), i * 8), bits, on, depth + 1);
}

/* ------------------------------------------------------------------ the walk along the level */

/* What the scene has let go of hangs in it till the next picture, or for as long as the physics has it, and is destroyed then (FUN_10005bed0 puts this mark on it and on all that hangs on it, FUN_10005b170 destroys).
   Till 0.9.85 such a thing got into a list that was made in those moments, and nobody told the list that it was no more. SEEN on the way to exanima06: the list went to the guest, what was no more was read, and the
   list had to be made anew */
#define LEAVING 0x80000000      /* of an object, +8 */

static void Walk(BYTE *node, int depth, int of)
{
    BYTE *body = PTRAT(node, 0x160);
    int n = (int)U32AT(node, 0x118), i, kind = body ? KindOf(body) : 0;
    if (kind == A_PART)
        return;
    if (U32AT(node, 8) & LEAVING)
    {
        g_leavers++;
        return;
    }
    if (kind && g_found_count < MOST_THINGS - MOST_NEW)
    {
        Found *f = &g_found[g_found_count];
        DWORD number = U32AT(node, 0x180);
        f->body = body;
        f->up = of >= 0 ? g_found_count - of : 0;
        of = g_found_count++;
        /* (a number of the save's own is another in every copy) */
        number = number & 0xC0000000 ? 0x80000000 : number;
        f->key = Hash(Hash(Hash(2166136261u, node + 0x140, 16), &number, 4), &kind, 4);
        memcpy(f->place, PlaceOf(body), 12);
    }
    for (i = 0; i <= n && n < 100000 && depth < 10; i++)
    {
        BYTE *next = PTRAT(PTRAT(node, 0x120), i * 8);
        if (next)
            Walk(next, depth + 1, of);
    }
}

static void Look(BYTE *scene)
{
    BYTE *lock = PTRAT(GAME(0x49C1F0), 0);
    g_found_count = g_leavers = 0;
    if (!lock || !g_found)
        return;
    ((void (*)(BYTE *))GAME(0x1A410))(lock);
    __try
    {
        /* (the first of the scene's sectors holds the others) */
        Walk(PTRAT(PTRAT(scene, 0x3C8), 0), 0, -1);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault walk");
    }
    ((void (*)(BYTE *))GAME(0x1A430))(lock);
}

/* ------------------------------------------------------------------ the poses that come from others */

static void Free(Thing *t)
{
    if (t->track >= 0)
        g_tracks[t->track].thing = -1;
    t->track = -1;
}

static void Push(Track *k, DWORD time, const float place[3], const float turned[4])
{
    unsigned i = k->count++ & (TRACK - 1);
    k->time[i] = time;
    memcpy(k->place[i], place, 12);
    memcpy(k->turned[i], turned, 16);
}

/* where it is at the moment of the other's world that is shown now */
static void Shown(const Thing *t, float place[3], float turned[4])
{
    const Track *k = t->track >= 0 ? &g_tracks[t->track] : NULL;
    unsigned have, i, a, b;
    double play = g_clock[t->by].play;
    float u;
    int j;
    memcpy(place, t->place, 12);
    memcpy(turned, t->turned, 16);
    if (!k || !k->count || play >= k->time[(k->count - 1) & (TRACK - 1)])
        return;
    have = k->count < TRACK ? k->count : TRACK;
    for (i = 1; i < have && (double)k->time[(k->count - 1 - i) & (TRACK - 1)] > play; i++)
        ;
    a = (k->count - (i < have ? i + 1 : have)) & (TRACK - 1);
    b = i < have ? (k->count - i) & (TRACK - 1) : a;
    u = k->time[b] != k->time[a] ? (float)((play - k->time[a]) / (double)(k->time[b] - k->time[a])) : 1;
    u = u < 0 ? 0 : u > 1 ? 1 : u;
    for (j = 0; j < 3; j++)
        place[j] = k->place[a][j] + (k->place[b][j] - k->place[a][j]) * u;
    Between(k->turned[a], k->turned[b], u, turned);
}

/* after the game has moved a thing: one that another leads stands where he has it */
void ThingMoved(BYTE *body)
{
    Thing *t = g_ready ? ThingOf(body) : NULL;
    float place[3], turned[4], rows[9], points[4][3], far_ = 0;
    int i;
    if (!t || t->by == g_me)
        return;
    __try
    {
        Shown(t, place, turned);
        if (t->blend)
        {
            float u = t->blend-- / 13.0f, q[4];
            for (i = 0; i < 3; i++)
                place[i] += (t->from[i] - place[i]) * u;
            memcpy(q, turned, 16);
            Between(q, t->from_turn, u, turned);
        }
        for (i = 0; i < 3; i++)
            far_ = max(far_, fabsf(place[i] - F32AT(body, 0x2C4 + i * 4)));
        Rows(turned, rows);
        Points(body, rows, place, points);
        memcpy(body + 0xF0, points, 48);
        if (far_ > FAR_JUMP)
        {
            memcpy(body + 0x120, points, 48);
            memcpy(body + 0x150, points, 48);
        }
        /* whom it hits it hits from him: the game knows that for two seconds after it was in the hand (FUN_10011b400) */
        if (t->grip == IN_HAND)
        {
            BYTE *who = NetBody(t->by, OF_PLAYER, t->by);
            if (who)
            {
                PTRAT(body, THROWN_BY) = who;
                U32AT(body, THROWN_TILL) = SIM_NOW() + 2000;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault moved");
        InterlockedExchange(&g_ready, 0);
        ToAll();
    }
}

/* ------------------------------------------------------------------ what a lever sets going */

/* A lever that has got to one of its ends, a plate that has gone down or come up, sends a signal: a grate goes up, a fire flares out of a wall, a lock of nine buttons counts. Till 0.9.85 every copy found that out by
   itself, from where the thing stood in it. That is not the same: a lever with a spring sends it only while a hand holds it, and a hand holds it in one game alone. SEEN (the user's point 114): the host pulled the lever
   that makes a grate breathe fire, the lever went down in the guest's game as well, and there was no fire. A button another copy leads could not be pressed at all: it never went in.
   So he who leads it tells the others that it has told, and to which end; there it does what the game does, and does not tell by itself. Only what rests at an end nobody has spoken of for a second - the levels of two
   stories, one who has come in later - is told of by where it is. The places: FUN_10014b630, FUN_10014a870 */
#define L_REST 0x524            /* of a lever: one end, the way to the other, where it is, where the hand draws it, the end it has told of last */
#define L_WAY 0x528
#define L_NOW 0x530
#define L_HAND 0x534
#define L_TOLD 0x53C
#define L_TO 0x540              /* it goes to this end by itself: +0x544 */
#define L_MARKS 0x580           /* 1 - the ends are turned round, 2 - a spring brings it back, 8 and 2 - what it sets going changes over, 0x10 - it tells two */
#define P_DOWN 0x4F4            /* of a plate: it has told that it is down; how far down it is (its ties), its marks (the same) */
#define P_DEEP 0x52C
#define P_MARKS 0x500
#define P_PRESSED 0x51C
#define RESTED 84               /* steps of the world */
#define CHANGES 0xFFFFFFFF

typedef BYTE (*SignalFn)(BYTE *scene, DWORD whom, DWORD own, DWORD how);

static BYTE *FrameOf(const BYTE *body) { return PTRAT(PTRAT(body, 0x18), 0x128); }

static void Signals(BYTE *body, DWORD first, DWORD second, DWORD own, DWORD marks, DWORD how)
{
    BYTE *scene = PTRAT(PTRAT(PTRAT(body, 0x18), 0x130), 0x220);
    if (first)
        ((SignalFn)GAME(0x14A3E0))(scene, first, own, how);
    if ((marks & 0x10) && second)
        ((SignalFn)GAME(0x14A3E0))(scene, second, own, how);
}

/* which end it has told of last; where it is now, -1 - on the way */
static int EndTold(const Thing *t) { return t->kind == A_LEVER ? fabsf(F32AT(t->body, L_TOLD) - F32AT(t->body, L_REST)) > 0.1f : U32AT(t->body, P_DOWN) != 0; }

static int EndNow(const Thing *t)
{
    float at;
    if (t->kind != A_LEVER)
        return F32AT(t->body, P_DEEP) > 0.7f ? 1 : F32AT(t->body, P_DEEP) < 0.5f ? 0 : -1;
    at = F32AT(t->body, L_NOW) - F32AT(t->body, L_REST);
    return fabsf(at) < 0.05f ? 0 : fabsf(at - F32AT(t->body, L_WAY)) < 0.05f ? 1 : -1;
}

/* what the game does when it gets there */
static void Turns(Thing *t, int end)
{
    BYTE *body = t->body;
    DWORD marks = U32AT(body, t->kind == A_LEVER ? L_MARKS : P_MARKS);
    if (NetTell())
        Log("things %X %.16s tells of %d", t->id, PTRAT(body, 0x18) + 0x140, end);
    if (t->kind == A_LEVER)
    {
        BYTE *lamp = PTRAT(body, 0x5C0);
        int on = end ^ (int)(marks & 1);
        F32AT(body, L_TOLD) = F32AT(body, L_REST) + (end ? F32AT(body, L_WAY) : 0);
        if (lamp)
        {
            U32AT(lamp, 0x20C) |= 0x10000;
            F32AT(lamp, 0x2DC) = on ? -1.0f : 1.0f;
        }
        if (on)
        {
            Signals(body, U32AT(body, 0x574), U32AT(body, 0x578), U32AT(body, 0x570), marks, (marks & 10) == 10 ? CHANGES : 1);
            if (U32AT(body, 0x548))
                ((void (*)(BYTE *, DWORD))GAME(0x14B520))(body, U32AT(body, 0x548));
            return;
        }
        if (!lamp && !(marks & 8))
            Signals(body, U32AT(body, 0x574), U32AT(body, 0x578), U32AT(body, 0x570), marks, 0);
        body[0x544] = 0;
        if (PTRAT(body, 0x5B0))
            ((void (*)(BYTE *))GAME(0xCD690))(body + 0x5B0);
        return;
    }
    U32AT(body, P_DOWN) = (DWORD)end;
    U32AT(FrameOf(body), 0x184) = (U32AT(FrameOf(body), 0x184) & 0xFFFFFF00) | (DWORD)end;
    /* (one without a spring stays as it is till another signal lets it go) */
    if (!(marks & 2))
        body[P_PRESSED] = (BYTE)end;
    if (end)
        ((void (*)(void *, void *, const float *, float, float, void *))GAME(0xCD390))(PTRAT(GAME(0x4EEBD0), 0), PTRAT(body, 0x510), (const float *)(body + 0x2C4), 0.3f, 0.9f + 0.2f * rand() / RAND_MAX, NULL);
    if (end || !(marks & 8))
        Signals(body, U32AT(body, 0x4F8), U32AT(body, 0x4FC), U32AT(body, 0x4F0), marks, end ? marks & 8 ? CHANGES : 1 : 0);
}

static int g_together;              /* somebody else is in the level */

/* one of his own has told: the others hear of it */
static void Tells(const Thing *t)
{
    End e;
    if (!g_together)
        return;
    e.time = SIM_NOW();
    e.id = t->id;
    e.end = (BYTE)EndTold(t);
    e.rest = 0;
    WireSay(WIRE_ALL, SAY_TURNS, &e, sizeof e);
    if (NetTell())
        Log("things %X %.16s has told of %d", t->id, PTRAT(t->body, 0x18) + 0x140, e.end);
}

/* The words of others, till the moment they speak of is shown here: the handle is to be down when the fire comes */
#define MOST_ENDS 64
static struct { End e; int from; DWORD came; } g_ends[MOST_ENDS];
static int g_end_count;

static Thing *Numbered(WORD id);

static void Ends(int all)
{
    int i, n = 0;
    for (i = 0; i < g_end_count; i++)
    {
        const End *e = &g_ends[i].e;
        int from = g_ends[i].from;
        Thing *t = Numbered(e->id);
        if (!all && t && t->body && t->by != g_me && g_clock[from].playing && g_clock[from].play < (double)e->time && GetTickCount() - g_ends[i].came < 1000)
        {
            g_ends[n++] = g_ends[i];
            continue;
        }
        if (t && t->body && (t->kind == A_LEVER || t->kind == A_PLATE) && EndTold(t) != e->end)
            Turns(t, e->end);
        if (t)
            t->rested = 0;
    }
    g_end_count = n;
}

/* the step of a lever or a plate. Of one another copy leads: for the game it has told already of whatever it would tell of */
static void Works(BYTE *body, int step, StepFn game)
{
    Thing *t = g_ready ? ThingOf(body) : NULL;
    int told, now;
    if (!t || (t->kind != A_LEVER && t->kind != A_PLATE))
    {
        game(body, step);
        return;
    }
    told = EndTold(t);
    if (t->by == g_me)
    {
        t->rested = 0;
        game(body, step);
        if (EndTold(t) != told)
            Tells(t);
        return;
    }
    if (t->kind == A_LEVER)
    {
        /* (where the game is going to draw it: it tells of nothing else) */
        float was = F32AT(body, L_TOLD), rest = F32AT(body, L_REST), way = F32AT(body, L_WAY),
              to = body[0x5C8] ? F32AT(body, L_HAND) : U32AT(body, L_MARKS) & 2 ? (U32AT(body, L_MARKS) & 1 ? rest + way : rest) :
                   rest + way * (body[0x544] ? (float)(int)U32AT(body, L_TO) : floorf((F32AT(body, L_NOW) - rest) / way + 0.5f));
        F32AT(body, L_TOLD) = to;
        game(body, step);
        /* (put from one end to the other in that very step it has told all the same) */
        if (F32AT(body, L_TOLD) == to)
            F32AT(body, L_TOLD) = was;
        told = EndTold(t);
    }
    else
    {
        DWORD was = U32AT(body, P_DOWN);
        U32AT(body, P_DOWN) = 2;
        game(body, step);
        U32AT(body, P_DOWN) = was;
    }
    now = EndNow(t);
    t->rested = now < 0 || now == told ? 0 : (BYTE)(t->rested + 1);
    if (t->rested > RESTED)
    {
        t->rested = 0;
        Turns(t, now);
    }
}

/* A click of this player on a button in the wall (the class 5 of FUN_10011d720; eck_uses.c tells of it): from now on the button is his */
void ThingsPressed(BYTE *node)
{
    __try
    {
        BYTE *first = g_ready && node && (int)U32AT(node, 0x118) >= 0 ? PTRAT(PTRAT(node, 0x120), 0) : NULL, *body = first ? PTRAT(first, 0x160) : NULL;
        Thing *t = body && KindOf(body) == A_PLATE && body[P_PRESSED] ? ThingOf(body) : NULL;
        if (t)
            t->clicked = 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault used");
    }
}

static void Touched(BYTE *body, int how, DWORD now);

/* A grate that slides into the wall (+0x5F8): once it is shut (+0x5FE) the game draws it to that end at every step till a signal opens it. The one who comes into a level where it has been opened hears no signal any more:
   till 0.9.85 such a grate stopped a third of the way in his game and stood there, the host went through where he could not (SEEN: five of them in the user's story, «does not go» in the log). Now it is not shut any
   longer as soon as he who leads it has it elsewhere; shut it gets by itself, at its end */
static void Unshut(BYTE *body)
{
    Thing *t = g_ready && body[0x5F8] && body[0x5FE] ? ThingOf(body) : NULL;
    float place[3], turned[4], far_ = 0;
    int i;
    if (!t || t->by == g_me || Nowhere(t->place))
        return;
    Shown(t, place, turned);
    for (i = 0; i < 3; i++)
        far_ = max(far_, fabsf(place[i] - F32AT(body, 0x2C4 + i * 4)));
    if (far_ < 3)
        return;
    body[0x5FE] = 0;
    U32AT(body, 0x4F0) = 0;
}

static void OnThing(BYTE *body, int step) { ((StepFn)GAME(0x88D30))(body, step); ThingMoved(body); }
static void OnDoor(BYTE *body, int step) { Unshut(body); ((StepFn)GAME(0x14D680))(body, step); ThingMoved(body); }
static void OnLever(BYTE *body, int step) { Works(body, step, (StepFn)GAME(0x14B630)); ThingMoved(body); }
static void OnPlate(BYTE *body, int step)
{
    Thing *t = g_ready ? ThingOf(body) : NULL;
    if (t && t->clicked)
    {
        t->clicked = 0;
        Touched(body, IN_HAND, SIM_NOW());
    }
    Works(body, step, (StepFn)GAME(0x14A870));
    ThingMoved(body);
}

static Track *TrackOf(Thing *t)
{
    int i;
    if (t->track >= 0)
        return &g_tracks[t->track];
    for (i = 0; i < TRACKS; i++)
        if (g_tracks[i].thing < 0)
        {
            g_tracks[i].thing = (int)(t - g_things);
            g_tracks[i].count = 0;
            t->track = (short)i;
            return &g_tracks[i];
        }
    return NULL;
}

/* it goes through everything while somebody holds it in the air; a torch in its holder does not fall */
static void Marks(Thing *t, BYTE marks)
{
    BYTE *node = PTRAT(t->body, 0x18);
    if ((marks ^ t->marks) & M_THIN)
        Marked(t->body, NO_TOUCH, marks & M_THIN, 0);
    if (!!(marks & M_FIXED) != !!(U32AT(node, 8) & 0x800000))
        ((void (*)(BYTE *))GAME(marks & M_FIXED ? 0x116E50 : 0x116EB0))(node);
    t->marks = marks & ~3;
}

/* a word of a thing from the one who leads it. 0 — an older one, or of nobody known here */
static int Told(int from, const Word_ *w, DWORD time, int last)
{
    Thing *t = Numbered(w->id);
    signed char newer;
    float turned[4];
    Track *k;
    if (!t || from == g_me || !NetInside(w->place))
        return 0;
    newer = (signed char)(w->turn - t->turn);
    if (newer < 0 || (newer == 0 && from > t->by))
        return 0;
    if (from != t->by)
    {
        /* he has taken it: from here on it goes his way, from where it is now */
        if (t->body)
        {
            PoseOf(t->body, t->from, t->from_turn);
            t->blend = 12;
        }
        t->by = (BYTE)from;
        t->told = 0;
        Free(t);
    }
    t->turn = w->turn;
    t->grip = w->marks & 3;
    t->puts = 0;
    t->heard = GetTickCount();
    GetTurn(w->turned, turned);
    k = TrackOf(t);
    if (k && k->count && (int)(time - k->time[(k->count - 1) & (TRACK - 1)]) <= 0)
    {
        if (!last)
            return 1;
        k = NULL;
    }
    if (k)
    {
        /* it has lain still till now */
        if (!k->count)
            Push(k, time - (DWORD)NetEvery() * 12, t->place, t->turned);
        Push(k, time, w->place, turned);
    }
    memcpy(t->place, w->place, 12);
    memcpy(t->turned, turned, 16);
    if (t->body)
    {
        Marks(t, w->marks);
        if (!(U32AT(t->body, 8) & 4))
            Wake(t->body, 16 + NetLag(from) / 12);
    }
    return 1;
}

int ThingsShot(int from, DWORD time, const BYTE *data, int size)
{
    int n = size > 0 ? data[0] : 0, i;
    Word_ w;
    if (n < 1 || size < 1 + n * (int)sizeof w)
        return 0;
    if (from < 0 || from >= MAX_PLAYERS || !NetHere(from))
        return 1 + n * (int)sizeof w;
    if (!g_clock[from].heard || (int)(time - g_clock[from].newest) > 0 || (int)(g_clock[from].newest - time) > 2000)
        g_clock[from].newest = time;
    g_clock[from].heard = 1;
    for (i = 0; i < n && g_ready; i++)
    {
        memcpy(&w, data + 1 + i * sizeof w, sizeof w);
        Told(from, &w, time, 0);
    }
    return 1 + n * (int)sizeof w;
}

/* the moment of every other's world that is shown now: that of his body, or by the words of his things alone */
static void Clocks(DWORD now)
{
    static DWORD last;
    DWORD passed = now - last;
    int i;
    last = now;
    if (passed > 100)
        passed = 12;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        double want = (double)g_clock[i].newest - NetLag(i), lack;
        if (NetPlay(i, &g_clock[i].play))
        {
            g_clock[i].playing = 1;
            continue;
        }
        if (!g_clock[i].heard)
            continue;
        if (!g_clock[i].playing)
            g_clock[i].play = want;
        g_clock[i].playing = 1;
        g_clock[i].play += passed;
        lack = want - g_clock[i].play;
        g_clock[i].play = lack > 400 || lack < -2000 ? want : g_clock[i].play + lack * 0.03;
    }
}

/* ------------------------------------------------------------------ whose a thing is */

/* it is held here: it and everything that hangs on it */
static void Touch(BYTE *body, int how, DWORD now, int depth)
{
    Thing *t = ThingOf(body);
    int n = (int)U32AT(body, 0x430), i;
    if (t)
    {
        /* (every way of holding it lasts no longer than its own last touch: what has been thrown and rolls on among other things is not in the hand any more) */
        if (how >= t->mine || now - t->firm > HELD_ON)
        {
            t->mine = (BYTE)how;
            t->firm = now;
        }
        t->touched = now;
        if (t->by != g_me && how > (GetTickCount() - t->heard > 1500 ? LEFT : t->grip))
        {
            t->by = (BYTE)g_me;
            t->turn++;
            t->blend = 0;
            Free(t);
            if (t->marks & M_THIN)
                Marked(t->body, NO_TOUCH, 0, 0);
            t->marks &= ~M_THIN;
            Here(t);
        }
    }
    for (i = 0; i < n && depth < 8; i++)
        Touch(PTRAT(PTRAT(body, 0x438), i * 8), how, now, depth + 1);
}

static void Touched(BYTE *body, int how, DWORD now)
{
    BYTE *root = PTRAT(body, 0x420);
    Touch(root && KindOf(root) && KindOf(root) != A_PART ? root : body, how, now, 0);
}

static int Goes(const BYTE *body)
{
    int i;
    for (i = 0; i < 3; i++)
        if (fabsf(F32AT(body, 0xF0 + i * 4) - F32AT(body, 0x150 + i * 4)) > 0.05f)
            return 1;
    return 0;
}

/* what the mouse of this player holds; NULL — nothing */
static BYTE *InHand(void)
{
    BYTE *hand = PTRAT(GAME(HAND), 0), *node = hand && (U32AT(hand, 8) & 0x1E000) ? PTRAT(hand, 0x10) : NULL, *body = node ? PTRAT(node, 0x160) : NULL;
    return body && KindOf(body) && KindOf(body) != A_PART ? body : NULL;
}

/* the touches of the last step: a list of pairs of bodies, 0xD4 bytes each */
static void Touches(BYTE *world, DWORD now)
{
    BYTE *solver = PTRAT(world, 0xE8), *list = PTRAT(solver, 0x1A0), *held = InHand(), *forced = PowersHold(NULL, NULL, NULL);
    int n = (int)U32AT(solver, 0x194), i;
    if (held)
        Touched(held, IN_HAND, now);
    /* (what floats by his Kinesis, or is thrown by force, is as good as in his hand) */
    if (forced && KindOf(forced) && KindOf(forced) != A_PART)
        Touched(forced, IN_HAND, now);
    for (i = 0; i < n && i < 8192; i++)
    {
        BYTE *a = PTRAT(list, (size_t)i * 0xD4), *b = PTRAT(list, (size_t)i * 0xD4 + 8);
        Thing *ta = ThingOf(a), *tb = ThingOf(b);
        if (!ta == !tb)
        {
            if (!ta)
                continue;
            /* what one of his pushes is his too, as long as nobody holds it */
            if (ta->by == g_me && now - ta->touched <= HELD_ON && ta->mine && Goes(a))
                Touched(b, MOVES, now);
            else if (tb->by == g_me && now - tb->touched <= HELD_ON && tb->mine && Goes(b))
                Touched(a, MOVES, now);
        }
        else if (Ours(ta ? b : a) && (Goes(a) || Goes(b)))
            Touched(ta ? a : b, TOUCHED, now);
    }
}

/* ------------------------------------------------------------------ the word goes out */

static BYTE MarksOf(const Thing *t, DWORD now)
{
    const BYTE *body = t->body, *node = PTRAT(body, 0x18);
    BYTE m = now - t->touched <= HELD_ON ? t->mine : LEFT;
    /* (0x805 — the mouse holds it above everything) */
    if ((U32AT(body, 8) & 0x805) == 0x805)
        m |= M_THIN;
    if (U32AT(node, 8) & 0x800000)
        m |= M_FIXED;
    if (t->kind == A_DOOR && body[0x604])
        m |= M_LOCKED;
    return m;
}

static void WordOf(Thing *t, Word_ *w, DWORD now)
{
    w->id = t->id;
    w->turn = t->turn;
    w->marks = MarksOf(t, now);
    if (t->body && t->by == g_me)
        Here(t);
    memcpy(w->place, t->place, 12);
    PutTurn(w->turned, t->turned);
}

static struct { int words, rests, news; } g_stat;

static void Tell(BYTE *world, DWORD now)
{
    static int step, first;
    static BYTE packet[SHOT_PACKET];
    BYTE *solver = PTRAT(world, 0xE8), *list = PTRAT(solver, 0xB8);
    int n = (int)U32AT(solver, 0xAC), i, room = (SHOT_PACKET - 6) / (int)sizeof(Word_), have = 0, from;
    /* what has begun to move */
    for (i = 0; i <= n && i < 8192; i++)
    {
        BYTE *body = i < n ? PTRAT(list, (size_t)i * 8) : InHand();
        Thing *t = body ? ThingOf(body) : NULL;
        if (!t || t->told || t->by != g_me || g_told_count >= MOST_TOLD || !Moved(t))
            continue;
        t->told = 1;
        t->still = 0;
        g_told[g_told_count++] = (short)(t - g_things);
    }
    if (++step % NetEvery() || !g_told_count)
        return;
    /* (when there is no room for all of them, the next time it begins with those who were left out) */
    from = first < g_told_count ? first : 0;
    packet[0] = OF_THING;
    memcpy(packet + 1, &now, 4);
    for (i = 0; i < g_told_count; i++)
    {
        int at = (from + i) % g_told_count;
        Thing *t = &g_things[g_told[at]];
        Word_ w;
        if (!t->told || !t->body || t->by != g_me)
        {
            t->told = 0;
            g_told[at] = -1;
            continue;
        }
        if (Moved(t))
            t->still = 0;
        else if (t->still < 255)
            t->still++;
        if (t->still >= 8 && now - t->touched > HELD_ON)
        {
            /* it has come to rest: that is told so that nobody misses it */
            Rest r;
            r.time = now;
            WordOf(t, &r.w, now);
            WireSay(WIRE_ALL, SAY_REST, &r, sizeof r);
            g_stat.rests++;
            t->told = 0;
            g_told[at] = -1;
            continue;
        }
        /* one that is held still: now and then */
        if (t->still && t->still % 8 != 1)
            continue;
        if (have == room)
            continue;
        WordOf(t, &w, now);
        memcpy(packet + 6 + have++ * sizeof w, &w, sizeof w);
        g_stat.words++;
        if (have == room)
            first = at + 1;
    }
    if (have)
    {
        packet[5] = (BYTE)have;
        WireShot(packet, 6 + have * (int)sizeof(Word_));
    }
    for (i = n = 0; i < g_told_count; i++)
        if (g_told[i] >= 0)
            g_told[n++] = g_told[i];
    g_told_count = n;
}

/* a door that a key, a signal or its own latch has locked or opened here is so for everybody */
static void Locks(void)
{
    static int step;
    int i;
    if (++step % 20)
        return;
    for (i = 0; i < g_count; i++)
    {
        Thing *t = &g_things[i];
        BYTE *body = t->kind == A_DOOR ? t->body : NULL;
        if (!body || body[0x604] == t->lock)
            continue;
        t->lock = body[0x604];
        {
            BYTE m[3];
            memcpy(m, &t->id, 2);
            m[2] = t->lock;
            WireSay(WIRE_ALL, SAY_LOCK, m, 3);
            if (NetTell())
                Log("things door %d %s", t->id, t->lock ? "locked" : "open");
        }
    }
}

static void Locked(Thing *t, int on)
{
    BYTE *frame = PTRAT(PTRAT(t->body, 0x18), 0x128);
    t->body[0x604] = (BYTE)on;
    if (!on)
        t->body[0x603] = 0;
    if (frame)
        U32AT(frame, 0x184) = on ? U32AT(frame, 0x184) | 1 : U32AT(frame, 0x184) & ~1u;
    t->lock = (BYTE)on;
}

/* ------------------------------------------------------------------ things come and go */

enum { NOTHING, HAS_COME, HAS_GONE, LET_GO };
typedef struct { int what, hand, id; BYTE *node, *body, *who; } Event;
static Event g_events[256];
static int g_event_count;
static CRITICAL_SECTION g_event_lock;

static void Add(int what, BYTE *node, BYTE *body, BYTE *who, int hand, int id)
{
    EnterCriticalSection(&g_event_lock);
    if (g_event_count < 256)
    {
        Event *e = &g_events[g_event_count++];
        e->what = what;
        e->node = node;
        e->body = body;
        e->who = who;
        e->hand = hand;
        e->id = id;
    }
    LeaveCriticalSection(&g_event_lock);
}

static void Leaves(BYTE *node, int depth, int tell)
{
    BYTE *body = PTRAT(node, 0x160);
    Thing *t = body ? ThingOf(body) : NULL;
    int n = (int)U32AT(node, 0x118), i;
    if (t)
    {
        t->body = NULL;
        if (tell)
            Add(HAS_GONE, node, body, NULL, 0, t->id);
        /* (the mouse has put it into a bag) */
        if (tell && t->mine == IN_HAND && SIM_NOW() - t->touched <= HELD_ON)
            StoresTook(0, t->id, U32AT(node, 0x180), U32AT(node, 0x184));
        tell = 0;
    }
    for (i = 0; i <= n && n < 1000 && depth < 6; i++)
        if (PTRAT(PTRAT(node, 0x120), i * 8))
            Leaves(PTRAT(PTRAT(node, 0x120), i * 8), depth + 1, tell);
}

/* the scene takes an object away: the mouse has put it into a bag, or it is spent */
static BYTE *g_leaving[MOST_THINGS];     /* objects that are to be taken away when the worker has nothing to do */
static int g_leaving_count;
static volatile LONG g_sweeping;

static void StruckOut(BYTE *node)
{
    __try
    {
        int i;
        EnterCriticalSection(&g_event_lock);
        for (i = 0; i < g_leaving_count; i++)
            if (g_leaving[i] == node)
                g_leaving[i] = g_leaving[--g_leaving_count];
        for (i = 0; i < g_event_count; i++)
            if (g_events[i].node == node && g_events[i].what != HAS_GONE)
                g_events[i].what = NOTHING;
        LeaveCriticalSection(&g_event_lock);
        /* (while the level itself goes away nothing of it is told) */
        Leaves(node, 0, !g_quiet && *(volatile DWORD *)GAME(IN_LEVEL));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault remove");
    }
}

/* The list is made by the thread of the steps, and this is another. Whoever makes it looks at g_stirred before he walks along the level and again when the list is there, and makes it anew when the two are not the
   same; what leaves only after that finds the list there, here in the second place. So nothing slips through, and nobody waits for anybody */
static void OnRemove(BYTE *scene, BYTE *node, int free_)
{
    int mine = scene == g_scene && node;
    /* What is on its way out cannot leave once more: the game would destroy it twice, and what was given its place in the memory with it. (2 - its own end asks for that, with the mark on already: FUN_100050a60) */
    if (mine && free_ == 1 && (U32AT(node, 8) & LEAVING))
    {
        static int said;
        if (said++ < 20)
            Log("things %.16s was to leave twice", node + 0x140);
        return;
    }
    if (mine && g_ready)
        StruckOut(node);
    g_remove(scene, node, free_);
    if (!mine)
        return;
    InterlockedIncrement(&g_stirred);
    if (g_ready)
        StruckOut(node);
}

static void OnAdd(BYTE *scene, BYTE **list, int last)
{
    BYTE *nodes[16];
    int i, n = last >= 0 && last < 16 && scene == g_scene ? last + 1 : 0;
    for (i = 0; i < n; i++)
        nodes[i] = list[i];
    g_add(scene, list, last);
    if (scene == g_scene)
        InterlockedIncrement(&g_stirred);
    if (!g_ready)
        return;
    __try
    {
        for (i = 0; i < n; i++)
        {
            BYTE *node = nodes[i], *body = node ? PTRAT(node, 0x160) : NULL;
            if (body && KindOf(body) && KindOf(body) != A_PART && U32AT(node, 0x180))
                Add(HAS_COME, node, body, NULL, 0, g_quiet ? g_making : -1);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault add");
    }
}

/* a weapon has left the hand: it lies in the level from now on, or goes into the bag at once (then the scene takes it away before anybody asks) */
static void Freed(BYTE *who, BYTE *thing, int hand)
{
    if (g_ready && !g_quiet && PTRAT(thing, 0x18))
        Add(LET_GO, PTRAT(thing, 0x18), thing, who, hand, -1);
}

static void OnLetGo(BYTE *who, BYTE *thing, DWORD hand) { g_let_go(who, thing, hand); Freed(who, thing, (int)(hand & 1)); }
static void OnShieldOff(BYTE *who, BYTE *thing) { g_shield_off(who, thing); Freed(who, thing, 2); }
static void OnSecondOff(BYTE *who, BYTE *thing) { g_second_off(who, thing); Freed(who, thing, 3); }

typedef struct { WORD id; int to; BYTE of, hand; DWORD who; } ToTell;

/* the main thread: what has come is told with its record, when only this save knows it */
static char TellNew(void *data)
{
    ToTell *a = (ToTell *)data;
    __try
    {
        Thing *t = g_ready ? Numbered(a->id) : NULL;
        BYTE *body = t ? t->body : NULL, *node = body ? PTRAT(body, 0x18) : NULL;
        if (NetTell() > 2)
            Log("things to tell %X %s %X", a->id, node ? "here" : "gone", node ? U32AT(node, 0x180) : 0);
        if (node && U32AT(node, 0x180))
        {
            const BYTE *record = NULL;
            DWORD number = U32AT(node, 0x180), size = 0, flags = 0, name[2];
            New *m;
            if ((number & 0xC0000000) && !ItemRead(number, &record, &size, &flags))
                number = size = 0;
            m = number ? (New *)calloc(1, sizeof *m + size) : NULL;
            if (m)
            {
                WordOf(t, &m->w, SIM_NOW());
                m->by = t->by;
                m->of = a->of;
                m->hand = a->hand;
                m->who = a->who;
                StoreName(number, &name[0], &name[1]);
                m->tag = name[0];
                m->number = name[1];
                m->amount = U32AT(node, 0x184);
                m->flags = flags;
                m->size = size;
                if (size)
                    memcpy(m->data, record, size);
                WireSay(a->to, SAY_NEW, m, (int)(m->data - (BYTE *)m) + (int)size);
                g_stat.news++;
                free(m);
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault tell");
    }
    free(a);
    return 0;
}

static void ToTellOf(const Thing *t, int to, int of, DWORD who, int hand)
{
    ToTell *a = (ToTell *)calloc(1, sizeof *a);
    if (!a)
        return;
    a->id = t->id;
    a->to = to;
    a->of = (BYTE)of;
    a->who = who;
    a->hand = (BYTE)hand;
    Later(TellNew, a);
}

void ThingsAnew(const BYTE *node)
{
    Thing *t = g_ready && node && PTRAT(node, 0x160) ? ThingOf(PTRAT(node, 0x160)) : NULL;
    if (t)
        ToTellOf(t, WIRE_ALL, 0, 0, 0);
}

/* one more: with a number of this copy's, or with that another has given it */
static Thing *Comes(BYTE *body, int id)
{
    Thing *t = id >= 0 ? Numbered((WORD)id) : NULL;
    if (!t)
    {
        if (g_count == MOST_THINGS)
            return NULL;
        t = &g_things[g_count];
        memset(t, 0, sizeof *t);
        t->track = -1;
        t->id = (WORD)(id >= 0 ? id : 0x8000 | g_me << 13 | (g_next++ & 0x1FFF));
        t->by = (BYTE)g_me;
        t->turn = 1;
        g_count++;
    }
    if (body)
    {
        t->body = body;
        t->kind = (BYTE)KindOf(body);
        Known(t);
    }
    return t;
}

static void Events(void)
{
    Event all[256];
    int n, i;
    EnterCriticalSection(&g_event_lock);
    n = g_event_count;
    memcpy(all, g_events, n * sizeof all[0]);
    g_event_count = 0;
    LeaveCriticalSection(&g_event_lock);
    for (i = 0; i < n; i++)
    {
        Event *e = &all[i];
        Thing *t;
        if (e->what == HAS_GONE)
        {
            WORD id = (WORD)e->id;
            WireSay(WIRE_ALL, SAY_GONE, &id, 2);
            if (NetTell())
                Log("things %X gone", id);
        }
        else if (e->what == HAS_COME && e->id >= 0)
        {
            /* made here because another has it */
            BYTE marks;
            t = Comes(e->body, e->id);
            if (!t)
                continue;
            marks = t->marks;
            t->marks = 0;
            Marks(t, marks);
            Wake(e->body, 60);
        }
        else if (e->what == HAS_COME)
        {
            /* (a list made meanwhile has found it) */
            if (ThingOf(e->body))
                continue;
            t = Comes(e->body, -1);
            if (!t)
                continue;
            Here(t);
            ToTellOf(t, WIRE_ALL, 0, 0, 0);
            if (NetTell())
                Log("things %X has come: %X", t->id, U32AT(e->node, 0x180));
        }
        else if (e->what == LET_GO)
        {
            DWORD who = 0;
            int of = NetNumber(e->who, &who);
            if (!of || KindOf(e->body) != A_PART || PTRAT(e->body, 0x580) == e->who)
                continue;
            t = Comes(e->body, -1);
            if (!t)
                continue;
            Here(t);
            ToTellOf(t, WIRE_ALL, of, who, e->hand);
            if (NetTell())
                Log("things %X fell out of a hand %d of %X", t->id, e->hand, who);
        }
    }
}

/* the main thread: the scene lets them go, as it does with what the mouse has put into a bag. The worker may be making something of the same models: then a little later */
static char Sweep(void *data)
{
    LARGE_INTEGER a, b, second;
    BYTE *node;
    int left = 0, taken = 0;
    (void)data;
    QueryPerformanceFrequency(&second);
    QueryPerformanceCounter(&a);
    __try
    {
        while (g_ready)
        {
            node = NULL;
            EnterCriticalSection(&g_event_lock);
            left = g_leaving_count;
            if (left && LeavesNow())
                node = g_leaving[--g_leaving_count];
            LeaveCriticalSection(&g_event_lock);
            if (!node)
                break;
            g_quiet = 1;
            ((RemoveFn)GAME(0x5BED0))(g_scene, node, 1);
            g_quiet = 0;
            QueryPerformanceCounter(&b);
            /* (the scene has a list of 256 for a frame) */
            if (++taken == 60 || (b.QuadPart - a.QuadPart) * 1000 > second.QuadPart * 4)
                break;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault sweep");
        g_quiet = 0;
    }
    if (left && g_ready)
        Later(Sweep, NULL);
    else
        InterlockedExchange(&g_sweeping, 0);
    return 0;
}

/* out of the level: from now on nobody touches it and the world does not count it (0x805, as what the mouse holds); then the scene lets it go. What somebody has in his hands goes only with him, and a link of
   a chain or the handle of a bucket with the whole of it: the game takes no part out of its parent's list (+0x438). SEEN: such a list went on pointing at what was no more, and whoever read it fell */
static void Away(Thing *t)
{
    BYTE *body = t->body, *node = body ? PTRAT(body, 0x18) : NULL, *hand = PTRAT(GAME(HAND), 0), *world = body ? PTRAT(body, 0x4D0) : NULL;
    if (!node || (KindOf(body) == A_PART && PTRAT(body, 0x580) != body) || (PTRAT(body, 0x420) && PTRAT(body, 0x420) != body))
        return;
    if (hand && PTRAT(hand, 0x10) == node)
    {
        PTRAT(hand, 0x10) = NULL;
        U32AT(hand, 8) = 0;
    }
    Marked(body, FORGOTTEN | NO_TOUCH | 5, 1, 0);
    if (world)
        ((void (*)(BYTE *))GAME(0x877E0))(world);
    Marked(body, FORGOTTEN, 0, 0);
    t->body = NULL;
    Free(t);
    EnterCriticalSection(&g_event_lock);
    /* (the mark is looked for under the lock: the scene puts it on, and only then the node is looked for among these: StruckOut) */
    if (g_leaving_count < MOST_THINGS && !(U32AT(node, 8) & LEAVING))
        g_leaving[g_leaving_count++] = node;
    LeaveCriticalSection(&g_event_lock);
    if (!InterlockedExchange(&g_sweeping, 1))
        Later(Sweep, NULL);
}

typedef struct { int size; New m; } ToMake;

/* the main thread: a thing another copy has, made here (as an ability's «put a thing» does it: eck_abilities.c, OP_ITEM) */
static char Make(void *data)
{
    static LARGE_INTEGER began, a_second;
    static DWORD frame;
    ToMake *a = (ToMake *)data;
    New *m = &a->m;
    LARGE_INTEGER t0;
    int a_frame = 1;
    QueryPerformanceCounter(&t0);
    if (!a_second.QuadPart)
        QueryPerformanceFrequency(&a_second);
    /* many at once: a few in a frame (0x499840 — the clock of the frames) */
    if (frame != *(DWORD *)GAME(0x499840))
    {
        frame = *(DWORD *)GAME(0x499840);
        began = t0;
    }
    else if ((t0.QuadPart - began.QuadPart) * 1000 > a_second.QuadPart * 5 && g_ready)
        a_frame = 0;
    if (g_ready && (!a_frame || !WorkerIdle()))
    {
        Later(Make, a);
        return 0;
    }
    __try
    {
        BYTE *me = NetMine(), *object, *model, *list[1];
        DWORD number = m->number;
        Thing *t = g_ready ? Numbered(m->w.id) : NULL;
        float turned[4];
        if (g_ready && me && t && !t->body)
        {
            if (m->size)
                number = StoreNumber(m->tag, m->number, m->data, m->size, m->flags);
            object = number ? ((BYTE * (*)(DWORD, DWORD, BYTE *)) GAME(0x11CEE0))(number, m->amount, PTRAT(PTRAT(me, 0x18), 0x130)) : NULL;
            model = object ? PTRAT(object, 0x138) : NULL;
            if (!model || !PTRAT(model, 0x160) || (U32AT(PTRAT(model, 0x160), 0xC) & 0x10000000) == 0)
            {
                Log("things %X not made: %X", m->w.id, m->number);
                if (object)
                    ((RemoveFn)GAME(0x5BED0))(g_scene, object, 1);
            }
            else
            {
                GetTurn(m->w.turned, turned);
                Rows(turned, (float *)(object + 0x70));
                memcpy(object + 0x94, m->w.place, 12);
                ((void (*)(BYTE *))GAME(0x11D0E0))(object);
                if (PTRAT(object, 0x160))
                    ((void (*)(BYTE *, BYTE *))GAME(0x80160))(object, PTRAT(g_scene, 0x1C28));
                list[0] = object;
                g_making = m->w.id;
                g_quiet = 1;
                ((AddFn)GAME(0x5A420))(g_scene, list, 0);
                g_quiet = 0;
                U32AT(object, 0x184) = m->amount;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault make");
        g_quiet = 0;
    }
    free(a);
    return 0;
}

/* the main thread: how much of it is used up, and with it how it shines */
static void Spent(BYTE *node, DWORD now)
{
    int other = (U32AT(node, 0x184) ^ now) & 0xFF0000;
    U32AT(node, 0x184) = now;
    if (other)
        ((void (*)(BYTE *))GAME(0x1023C0))(node);
}

static char AsNew(void *data)
{
    __try
    {
        Thing *t = g_ready ? Numbered((WORD)(ULONG_PTR)data) : NULL;
        BYTE *node = t && t->body ? PTRAT(t->body, 0x18) : NULL;
        if (node)
            Spent(node, U32AT(node, 0x184) & ~0xFF0000u);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault new");
    }
    return 0;
}

/* the main thread: what has fallen out of a hand here too is the very thing the other copy has, with its record */
static char Renumber(void *data)
{
    ToMake *a = (ToMake *)data;
    if (g_ready && !WorkerIdle())
    {
        Later(Renumber, a);
        return 0;
    }
    __try
    {
        Thing *t = g_ready ? Numbered(a->m.w.id) : NULL;
        BYTE *node = t && t->body ? PTRAT(t->body, 0x18) : NULL;
        DWORD number = node && a->m.size ? StoreNumber(a->m.tag, a->m.number, a->m.data, a->m.size, a->m.flags) : a->m.number;
        if (NetTell() > 2)
            Log("things %X is %X, here %X -> %X", a->m.w.id, a->m.number, node ? U32AT(node, 0x180) : 0, number);
        /* (one without a record of its own stays what it is) */
        if (node && number && (a->m.size || U32AT(node, 0x180) == number))
        {
            U32AT(node, 0x180) = number;
            Spent(node, a->m.amount);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault number");
    }
    free(a);
    return 0;
}

/* the main thread: the record of one who has lost a thing out of his hand forgets it, as after a fall (FUN_100156480), or it would be found on him once more. (He may have gone since) */
typedef struct { int from, of; DWORD id; } Loser;
static char Loses(void *data)
{
    Loser *l = (Loser *)data;
    __try
    {
        BYTE *who = g_ready ? NetBody(l->from, l->of, l->id) : NULL;
        if (who)
            ((JobFn)GAME(0x1368F0))(who);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault loses");
    }
    free(l);
    return 0;
}

static void HeardNew(int from, const BYTE *data, int size)
{
    const New *m = (const New *)data;
    int head = (int)(m->data - data), i;
    ToMake *a;
    Thing *t;
    BYTE *who, *held = NULL;
    static const DWORD Hands[] = {0xE88, 0xE90, 0xBF8, 0xC00};
    if (NetTell() > 2)
        Log("things new %X size %d of %d", m->w.id, size, size >= head ? (int)m->size : -1);
    if (size < head || m->size > 0x4000 || (int)m->size != size - head || (m->size && !ItemWhole(m->data, m->size)) || m->by >= MAX_PLAYERS || !NetInside(m->w.place))
        return;
    t = Numbered(m->w.id);
    if (t && t->body)
    {
        /* it is here, but the game has made up another: from now on the host's. Or it has been used, cleaned, mended where it lies */
        if (!m->of && (a = (ToMake *)malloc(sizeof *a + m->size)) != NULL)
        {
            memcpy(&a->m, m, size);
            Later(Renumber, a);
        }
        return;
    }
    t = Comes(NULL, m->w.id);
    if (!t || (a = (ToMake *)malloc(sizeof *a + m->size)) == NULL)
        return;
    memcpy(&a->m, m, size);
    t->by = m->by;
    t->turn = m->w.turn;
    t->marks = m->w.marks & ~3;
    t->grip = m->w.marks & 3;
    t->heard = GetTickCount();
    memcpy(t->place, m->w.place, 12);
    GetTurn(m->w.turned, t->turned);
    Free(t);
    who = m->of ? NetBody(from, m->of, m->who) : NULL;
    if (who)
        for (i = 0; i < 4 && !held; i++)
        {
            /* the same hand first, then any: what he had there is what has fallen */
            int hand = i ? i - 1 : m->hand & 3;
            held = PTRAT(who, Hands[hand]);
            if (held && KindOf(held) == A_PART && PTRAT(held, 0x580) == who && (int)U32AT(held, 0x468) < 0)
            {
                g_quiet = 1;
                if (hand < 2 && held != PTRAT(who, 0xBF8) && held != PTRAT(who, 0xC00))
                    ((LetGoFn)GAME(0x155A20))(who, held, (DWORD)hand);
                else
                    ((OffFn)GAME(held == PTRAT(who, 0xBF8) ? 0x155BB0 : 0x156090))(who, held);
                g_quiet = 0;
            }
            else
                held = NULL;
        }
    if (held)
    {
        Loser *l = (Loser *)malloc(sizeof *l);
        if (l)
        {
            l->from = from;
            l->of = m->of;
            l->id = m->who;
            Later(Loses, l);
        }
        Comes(held, m->w.id);
        /* (whoever held it may just have been one who touches nothing) */
        if (!(t->marks & M_THIN))
            Marked(held, NO_TOUCH, 0, 0);
        PoseOf(held, t->from, t->from_turn);
        t->blend = 12;
        Wake(held, 60);
    }
    Later(held ? Renumber : Make, a);
    if (NetTell())
        Log("things %X of %d %s", m->w.id, from, held ? "falls out of a hand" : "is made");
}

/* ------------------------------------------------------------------ a guest: where the host has them */

/* The two levels may come out of two stories: hundreds of things stand elsewhere. Woken all at once they are more than the world can step (SEEN: 1600 of them, and the clock of the guest's world went at a tenth of
   its pace from then on). So they are put there a hundred at a time, touch nothing on the way, and sleep as soon as they are there */
#define PUT_AT_ONCE 120
static WORD g_put[MOST_THINGS], g_putting[PUT_AT_ONCE];
static int g_put_count, g_put_next, g_putting_count, g_put_age;
/* (What is put where this player stands would throw him down. It is as air to him till he has gone out of it) */
#define ROUND_HIM 16
static WORD g_round[ROUND_HIM];
static int g_round_count;

static int RoundHim(const Thing *t)
{
    const BYTE *me = NetMine();
    return me && BodyAt(t->body, (const float *)(me + 0xADC));
}

static void Puts(void)
{
    int i;
    for (i = g_round_count - 1; i >= 0; i--)
    {
        Thing *t = &g_things[g_round[i]];
        if (t->body && !(t->marks & M_THIN) && RoundHim(t))
            continue;
        if (t->body && !(t->marks & M_THIN))
            Marked(t->body, NO_TOUCH, 0, 0);
        g_round[i] = g_round[--g_round_count];
    }
    if (g_putting_count)
    {
        if (++g_put_age < 4)
            return;
        for (i = 0; i < g_putting_count; i++)
        {
            Thing *t = &g_things[g_putting[i]];
            BYTE *root = t->body ? PTRAT(t->body, 0x420) : NULL;
            if (!t->body)
                continue;
            if (!(t->marks & M_THIN) && g_round_count < ROUND_HIM && RoundHim(t))
            {
                g_round[g_round_count++] = g_putting[i];
                if (NetTell())
                    Log("things %X is put where he stands", t->id);
            }
            else if (!(t->marks & M_THIN))
                Marked(t->body, NO_TOUCH, 0, 0);
            if (t->by != g_me && t->grip == LEFT)
                ((void (*)(BYTE *, int))GAME(0x8AF20))(root ? root : t->body, 1000);
        }
        g_putting_count = 0;
    }
    for (; g_put_next < g_put_count && g_putting_count < PUT_AT_ONCE; g_put_next++)
    {
        Thing *t = &g_things[g_put[g_put_next]];
        if (!t->body || t->by == g_me)
            continue;
        Marked(t->body, NO_TOUCH, 1, 0);
        Wake(t->body, 8);
        g_putting[g_putting_count++] = g_put[g_put_next];
    }
    g_put_age = 0;
    if (g_put_next == g_put_count)
        g_put_count = g_put_next = 0;
}

/* a guest: nobody says any more where they are, or everything is told anew. What somebody held in the air comes down, and what was just being put where it is to stand touches the others again. (Till 0.9.84 it was left as it
   was: a crate that the host had in his hand as his game fell went through the floor of a guest's level) */
static void Solid(void)
{
    int i;
    for (i = 0; i < g_putting_count; i++)
    {
        Thing *t = &g_things[g_putting[i]];
        if (t->body && !(t->marks & M_THIN))
            Marked(t->body, NO_TOUCH, 0, 0);
    }
    for (i = 0; i < g_round_count; i++)
        if (g_things[g_round[i]].body)
            Marked(g_things[g_round[i]].body, NO_TOUCH, 0, 0);
    g_put_count = g_put_next = g_putting_count = g_round_count = 0;
    for (i = 0; i < g_count; i++)
    {
        Thing *t = &g_things[i];
        if (!t->body || t->by == g_me || (t->grip == LEFT && !(t->marks & M_THIN)))
            continue;
        if (t->marks & M_THIN)
            Marked(t->body, NO_TOUCH, 0, 0);
        t->marks &= ~M_THIN;
        t->grip = LEFT;
        Wake(t->body, 60);
    }
}

/* What is seen of a thing takes the pose of its body once a picture, and only for so long as the body is awake (FUN_10008b850 calls FUN_10008aaf0 for it). One that was put somewhere and went to rest again between two
   pictures is there for whoever touches it, and is seen where it was before, for good. SEEN: three played together, the first pictures of the level were long ones, and 105 and 150 things of two guests stood where the
   host had them and were seen elsewhere; the same waits for whoever has a slow computer or has left the window for a while. Nobody looked till 0.9.84. So the main thread goes through what is at rest, some at each
   picture, and has the game draw such a one anew */
#define SEEN_AT_ONCE 100

static int Apart(const BYTE *a, const BYTE *b)
{
    int i;
    for (i = 0; i < 12; i++)
        if (!(fabsf(F32AT(a, i * 4) - F32AT(b, i * 4)) < (i < 9 ? 0.01f : 0.5f)))
            return 1;
    return 0;
}

/* its own object first, then those of the bodies that hang on it: an object keeps its place by the one it hangs on. (0x17A100 — the same for one who is somebody, and the place of his eyes) */
static int Draws(BYTE *body, int depth)
{
    int n = (int)U32AT(body, 0x430), i, drawn = 0;
    BYTE *draw = PTRAT(PTRAT(body, 0), 0x110);
    if ((draw == GAME(0x8AAF0) || draw == GAME(0x17A100)) && PTRAT(body, 0x18) && PTRAT(body, 0x4D0) && (U32AT(body, 8) & 5) == 1 && !Nowhere((const float *)(body + 0x2C4)))
    {
        /* (it is drawn by its corners of a step ago: those have to say the same as its pose) */
        float pose[12];
        ((void (*)(float *, const BYTE *, const BYTE *))GAME(0x7ECD0))(pose, body + 0x120, body + 0xB0);
        if (!Apart((const BYTE *)pose, body + 0x2A0))
        {
            ((void (*)(BYTE *, float))draw)(body, 1.0f);
            drawn = 1;
        }
    }
    for (i = 0; i < n && depth < 8; i++)
        drawn += Draws(PTRAT(PTRAT(body, 0x438), i * 8), depth + 1);
    return drawn;
}

/* The next one of those who are here: the parts of whoever lies go to rest one by one. SEEN: a dead man was put where the host has him, eighteen metres off, and one of his feet stayed behind for the eye */
static int LiesSeen(void)
{
    static int at;
    BYTE *me = NetMine(), *level = me ? PTRAT(me, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL, *who, **parts;
    int n = all ? (int)U32AT(level, 0x10C) : 0, i, count;
    if (n <= 0 || n > 4096)
        return 0;
    if (++at >= n)
        at = 0;
    who = all[at];
    if (!who || PTRAT(who, 0) != GAME(0x31B4C8) || (U32AT(who, 8) & 0x80000) || !PTRAT(who, 0x4D0))
        return 0;
    count = (int)U32AT(who, 0x910);
    parts = (BYTE **)PTRAT(who, 0x918);
    for (i = 0; parts && i < count && i < 64; i++)
        if (parts[i] && (U32AT(parts[i], 8) & 5) == 1 && PTRAT(parts[i], 0x18) && !Nowhere((const float *)(parts[i] + 0x2C4)) && Apart(PTRAT(parts[i], 0x18) + 0x40, parts[i] + 0x2A0))
            return Draws(who, 0);
    return 0;
}

/* the main thread, each picture while they are together in a level */
void ThingsSeen(void)
{
    static int at, drawn;
    BYTE *lock = PTRAT(GAME(0x49C1F0), 0);
    int n;
    if (!g_ready || !lock)
        return;
    ((void (*)(BYTE *))GAME(0x1A410))(lock);
    __try
    {
        for (n = 0; n < SEEN_AT_ONCE && n < g_count; n++)
        {
            BYTE *body, *root;
            int kind;
            if (++at >= g_count)
            {
                if (drawn && NetTell())
                    Log("things %d were seen where they are not", drawn);
                at = drawn = 0;
            }
            body = g_things[at].body;
            kind = body ? KindOf(body) : 0;
            if (!kind || kind == A_PART || (U32AT(body, 8) & 5) != 1 || !PTRAT(body, 0x18) || !PTRAT(body, 0x4D0) || Nowhere((const float *)(body + 0x2C4)) || !Apart(PTRAT(body, 0x18) + 0x40, body + 0x2A0))
                continue;
            root = PTRAT(body, 0x420);
            drawn += Draws(root ? root : body, 0);
        }
        drawn += LiesSeen();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault seen");
    }
    ((void (*)(BYTE *))GAME(0x1A430))(lock);
}

/* What lies still and is another's has to lie where he has it, whatever has become of a word on its way: all of them are looked through, a few at a step, and what does not is put there again */
static void Audit(void)
{
    static int at, off;
    int n;
    if (g_put_count || g_putting_count)
        return;
    for (n = 0; n < 24 && g_count; n++)
    {
        Thing *t;
        float place[3], turned[4], dot = 0, far_ = 0;
        int k;
        if (++at >= g_count)
        {
            if (off && NetTell())
                Log("things %d were not where they are to be", off);
            at = off = 0;
        }
        t = &g_things[at];
        if (!t->body || t->by == g_me || t->grip != LEFT || t->track >= 0 || t->blend || t->puts > 4 || KindOf(t->body) == A_PART || (t->marks & M_THIN) || Nowhere(t->place))
            continue;
        /* (rubble and boards that are a part of the building: such a body is in no world, what it says of its place means nothing) */
        if (!PTRAT(t->body, 0x4D0))
            continue;
        PoseOf(t->body, place, turned);
        for (k = 0; k < 4; k++)
            dot += turned[k] * t->turned[k];
        for (k = 0; k < 3; k++)
            far_ = max(far_, fabsf(place[k] - t->place[k]));
        if (far_ < 1 && fabsf(dot) > 0.9999f)
        {
            t->puts = 0;
            /* (a lever pulled before this player came: it sleeps, no step of its own tells of the end it lies at. Seen so twice, some seconds apart, it tells) */
            if ((t->kind == A_LEVER || t->kind == A_PLATE) && (U32AT(t->body, 8) & 1))
            {
                k = EndNow(t);
                t->rested = k < 0 || k == EndTold(t) ? 0 : (BYTE)(t->rested + 1);
                if (t->rested > 1)
                {
                    t->rested = 0;
                    Turns(t, k);
                }
            }
            continue;
        }
        /* (among others that lie as close as here it is pushed off its place a little however often it is put there: once is enough. Till 0.9.84 it was put there again every thirteen seconds, and twitched) */
        if (t->puts && far_ < 4 && fabsf(dot) > 0.999f)
            continue;
        if (++t->puts == 5)
        {
            BYTE *b = t->body, *root = PTRAT(b, 0x420), *up = PTRAT(b, 0x428);
            Log("things %X %.16s does not go: %.0f %.0f %.0f, to be %.0f %.0f %.0f, turn %.4f kind %d marks %X %X root %d up %d hangs %d ties %d", t->id, PTRAT(b, 0x18) + 0x140, place[0], place[1], place[2], t->place[0], t->place[1],
                t->place[2], dot, t->kind, U32AT(b, 8), U32AT(b, 0xC), root == b, up && up != b, U32AT(b, 0x430), U32AT(b, 0x31C));
        }
        off++;
        g_put[g_put_count++] = (WORD)at;
    }
}

/* ------------------------------------------------------------------ the list goes to whoever comes */

static void TellAll(int to)
{
    BYTE *all = (BYTE *)malloc(8 + (size_t)g_level * sizeof(Entry));
    Entry *e = (Entry *)(all + 8);
    DWORD now = SIM_NOW(), tag = StoreTag();
    int i;
    if (!all)
        return;
    memcpy(all, &g_level, 4);
    memcpy(all + 4, &tag, 4);
    for (i = 0; i < g_level; i++, e++)
    {
        Thing *t = &g_things[i];
        memset(e, 0, sizeof *e);
        e->key = t->key;
        e->up = t->up;
        e->by = t->by;
        if (t->body)
        {
            WordOf(t, &e->w, now);
            e->look = LooksOf(t->body);
            e->number = U32AT(PTRAT(t->body, 0x18), 0x180);
        }
        else
        {
            e->w.id = t->id;
            e->w.turn = t->turn;
            e->w.marks = M_GONE;
        }
    }
    WireSay(to, SAY_ALL, all, 8 + g_level * (int)sizeof(Entry));
    free(all);
    /* (how much of a salve is used up does not stand in the list) */
    for (i = 0; i < g_level; i++)
        if (g_things[i].body && g_things[i].kind == A_THING && UsesSpent(PTRAT(g_things[i].body, 0x18)))
            ToTellOf(&g_things[i], to, 0, 0, 0);
    for (i = g_level; i < g_count; i++)
        if (g_things[i].body)
            ToTellOf(&g_things[i], to, 0, 0, 0);
    if (NetTell())
        Log("things list of %d and %d more to %d", g_level, g_count - g_level, to);
}

static void Clear(void)
{
    int i;
    InterlockedExchange(&g_ready, 0);
    g_count = g_level = g_told_count = 0;
    g_next = 0;
    memset(g_find, 0, FIND * sizeof *g_find);
    for (i = 0; i < TRACKS; i++)
        g_tracks[i].thing = -1;
    memset(g_clock, 0, sizeof g_clock);
    g_put_count = g_put_next = g_putting_count = g_round_count = 0;
    g_end_count = g_together = 0;
    EnterCriticalSection(&g_event_lock);
    g_event_count = g_leaving_count = 0;
    LeaveCriticalSection(&g_event_lock);
}

/* for the log: what the list was made beside */
static const char *Meanwhile(int tries)
{
    static char text[80];
    text[0] = 0;
    if (g_leavers || tries > 1)
        sprintf_s(text, sizeof text, ", %d on their way out, made %d times", g_leavers, tries);
    return text;
}

static void Entered(int i, const Found *f)
{
    Thing *t = &g_things[i];
    t->body = f->body;
    t->key = f->key;
    t->kind = (BYTE)KindOf(f->body);
    if (t->kind == A_DOOR)
        t->lock = f->body[0x604];
    Known(t);
}

#define TRIES 8     /* the level is not left alone: so often the list is made anew at once */

/* the list is there; 0 - something has left or come since "before", and it has to be made anew */
static int Listed(LONG before, int tries)
{
    if (g_stirred != before && tries < TRIES)
        return 0;
    InterlockedExchange(&g_ready, 1);
    if (g_stirred == before || tries >= TRIES)
        return 1;
    InterlockedExchange(&g_ready, 0);
    return 0;
}

/* the host: the list is his own walk along the level */
static void Begin(void)
{
    int i, tries = 0;
    LONG before;
    do
    {
        before = InterlockedCompareExchange(&g_stirred, 0, 0);
        Clear();
        Look(g_scene);
        memset(g_things, 0, (size_t)g_found_count * sizeof *g_things);
        for (i = 0; i < g_found_count; i++)
        {
            Thing *t = &g_things[i];
            t->id = (WORD)i;
            t->track = -1;
            t->up = (WORD)g_found[i].up;
            Entered(i, &g_found[i]);
            Here(t);
        }
        g_count = g_level = g_found_count;
    } while (!Listed(before, tries++));
    Log("things %d%s", g_count, Meanwhile(tries));
}

typedef struct { float off; WORD of, here; } Match;

static float Off(const Entry *e, const Found *f)
{
    float x = f->place[0] - e->w.place[0], y = f->place[1] - e->w.place[1], z = f->place[2] - e->w.place[2];
    return x * x + y * y + z * z;
}

static int __cdecl Nearer(const void *a, const void *b)
{
    float x = ((const Match *)a)->off, y = ((const Match *)b)->off;
    return x < y ? -1 : x > y;
}

/* Which thing of this copy is which of the host's: the same kind of thing at the same place first, and of what is left the nearest two of a kind, then the next nearest. The places in the two walks say nothing: in
   levels of two stories one thing more or less shifts all that come after it (SEEN: one door was taken for another, and no door leaves its hinges to stand in another's doorway: 320 things stood elsewhere for good).
   What is a part of a thing (the three lumps of a sack) goes with it, and is not looked for by itself (SEEN: a heap of sacks that never lay still, a lump of one held to be a lump of its neighbour) */
static const Entry *g_of;
static int g_of_count, g_to[MOST_THINGS];       /* the host's list; the thing here of every one of it, −1 — there is none */
static BYTE *g_used;

static void Same(int i, int k)
{
    int j, c;
    g_used[k] = 1;
    g_to[i] = k;
    for (j = i + 1; j < g_of_count && g_of[j].up && j - g_of[j].up >= i; j++)
    {
        int of = g_to[j - g_of[j].up];
        if (g_to[j] >= 0 || of < 0)
            continue;
        for (c = of + 1; c < g_found_count && g_found[c].up && c - g_found[c].up >= of; c++)
            if (!g_used[c] && c - g_found[c].up == of && g_found[c].key == g_of[j].key)
            {
                g_used[c] = 1;
                g_to[j] = c;
                break;
            }
    }
}

/* the nearest two of a kind, then the next nearest; parts — also of what is a part of something */
static void Nearest(const int *first, const int *next, int parts)
{
    Match *all = NULL;
    int count = 0, room = 0, i, k;
    for (i = 0; i < g_of_count; i++)
        if (g_to[i] < 0 && !(g_of[i].w.marks & M_GONE) && (parts || !g_of[i].up))
            for (k = first[g_of[i].key & 0xFFFF]; k >= 0; k = next[k])
                if (!g_used[k] && g_found[k].key == g_of[i].key && (parts || !g_found[k].up))
                {
                    if (count == room)
                    {
                        Match *more = (Match *)realloc(all, (size_t)(room = room ? room * 2 : 4096) * sizeof *all);
                        if (!more)
                            break;
                        all = more;
                    }
                    all[count].off = Off(&g_of[i], &g_found[k]);
                    all[count].of = (WORD)i;
                    all[count++].here = (WORD)k;
                }
    if (all)
        qsort(all, count, sizeof *all, Nearer);
    for (i = 0; i < count; i++)
        if (g_to[all[i].of] < 0 && !g_used[all[i].here])
            Same(all[i].of, all[i].here);
    free(all);
}

static void Pairs(const Entry *e, int n, BYTE *used)
{
    int *next = (int *)malloc(((size_t)g_found_count + 1) * sizeof *next), *first = (int *)malloc(65536 * sizeof *first), i, k;
    g_of = e;
    g_of_count = n;
    g_used = used;
    for (i = 0; i < n; i++)
        g_to[i] = -1;
    if (next && first)
    {
        memset(first, -1, 65536 * sizeof *first);
        for (k = g_found_count - 1; k >= 0; k--)
        {
            next[k] = first[g_found[k].key & 0xFFFF];
            first[g_found[k].key & 0xFFFF] = k;
        }
        for (i = 0; i < n; i++)
            if (!e[i].up && !(e[i].w.marks & M_GONE))
                for (k = first[e[i].key & 0xFFFF]; k >= 0; k = next[k])
                    if (!used[k] && !g_found[k].up && g_found[k].key == e[i].key && Off(&e[i], &g_found[k]) < 1)
                    {
                        Same(i, k);
                        break;
                    }
        Nearest(first, next, 0);
        Nearest(first, next, 1);
        /* (one the host had and has no more is among what is left, if it is here at all) */
        for (i = 0; i < n; i++)
            if (e[i].w.marks & M_GONE)
                for (k = first[e[i].key & 0xFFFF]; k >= 0 && g_to[i] < 0; k = next[k])
                    if (!used[k] && g_found[k].key == e[i].key)
                        Same(i, k);
    }
    free(next);
    free(first);
}

/* a guest: the host's list; every thing of it is looked for among those of this copy, by what it is and where */
static void All(const BYTE *data, int size)
{
    int n, i, k, moved = 0, lost, extra = 0, others = 0, tries = 0;
    const Entry *e = (const Entry *)(data + 8);
    BYTE *used = NULL;
    DWORD tag;
    LONG before;
    static WORD want[MOST_THINGS];
    memcpy(&n, data, 4);
    memcpy(&tag, data + 4, 4);
    if (n < 0 || n > MOST_THINGS - MOST_NEW || size != 8 + n * (int)sizeof *e)
        return;
    Solid();
    do
    {
        before = InterlockedCompareExchange(&g_stirred, 0, 0);
        Clear();
        Look(g_scene);
        free(used);
        used = (BYTE *)calloc(1, g_found_count + 1);
        if (!used)
            return;
        memset(g_things, 0, (size_t)n * sizeof *g_things);
        g_count = g_level = n;
        for (i = 0; i < n; i++)
        {
            Thing *t = &g_things[i];
            t->id = (WORD)i;
            t->track = -1;
            t->key = e[i].key;
            t->up = e[i].up;
            t->by = e[i].by < MAX_PLAYERS ? e[i].by : 0;
            t->turn = e[i].w.turn;
            memcpy(t->place, e[i].w.place, 12);
            GetTurn(e[i].w.turned, t->turned);
        }
        Pairs(e, n, used);
        for (i = lost = 0; i < n; i++)
            if (g_to[i] >= 0)
                Entered(i, &g_found[g_to[i]]);
            else if (!(e[i].w.marks & M_GONE))
                want[lost++] = (WORD)i;
    } while (!Listed(before, tries++));
    for (i = 0; i < n; i++)
    {
        Thing *t = &g_things[i];
        float place[3], turned[4], dot = 0;
        if (!t->body)
            continue;
        if (e[i].w.marks & M_GONE)
        {
            Away(t);
            continue;
        }
        if (e[i].look && LooksOf(t->body) != e[i].look)
        {
            /* a hammer all the same, but another: what is written of it is asked for */
            want[lost++] = (WORD)i;
            others++;
        }
        else
            /* (a chest, a sword: the two stories have given its record two numbers) */
            StoreSame(tag, e[i].number, U32AT(PTRAT(t->body, 0x18), 0x180));
        if (t->kind == A_DOOR && t->lock != !!(e[i].w.marks & M_LOCKED))
            Locked(t, !!(e[i].w.marks & M_LOCKED));
        /* (used up in this story only; of what is so in the host's he tells next) */
        if (t->kind == A_THING && UsesSpent(PTRAT(t->body, 0x18)))
            Later(AsNew, (void *)(ULONG_PTR)t->id);
        PoseOf(t->body, place, turned);
        for (k = 0; k < 4; k++)
            dot += turned[k] * t->turned[k];
        if (e[i].w.marks & (M_THIN | M_FIXED))
            Marks(t, e[i].w.marks);
        if (Nowhere(t->place) || !PTRAT(t->body, 0x4D0))
            continue;
        if (fabsf(place[0] - t->place[0]) > 0.3f || fabsf(place[1] - t->place[1]) > 0.3f || fabsf(place[2] - t->place[2]) > 0.3f || fabsf(dot) < 0.99999f)
        {
            g_put[g_put_count++] = (WORD)i;
            moved++;
        }
    }
    /* what the host has no more */
    for (k = 0; k < g_found_count; k++)
        if (!used[k] && U32AT(PTRAT(g_found[k].body, 0x18), 0x180) && PTRAT(g_found[k].body, 0x420) == g_found[k].body && !(U32AT(PTRAT(g_found[k].body, 0x18), 8) & LEAVING))
        {
            Thing *t = Comes(g_found[k].body, -1);
            if (t)
                Away(t);
            extra++;
        }
    if (lost)
        WireSay(0, SAY_WANT, want, lost * 2);
    free(used);
    Log("things %d of the host's: %d stand elsewhere, %d not here, %d more here, %d were others%s", n, moved, lost - others, extra, others, Meanwhile(tries));
}

/* ------------------------------------------------------------------ from the wire, and before each step */

void ThingsHeard(int from, int type, const BYTE *data, int size)
{
    Thing *t;
    WORD id;
    int i;
    if (!g_on || !g_scene || from < 0 || from >= MAX_PLAYERS)
        return;
    if (type == SAY_ASK)
    {
        if (g_me == 0)
            g_asked[from] = 1;
        return;
    }
    if (type == SAY_ALL)
    {
        if (g_me > 0 && from == 0 && size >= 8 && NetHere(0))
            __try
            {
                All(data, size);
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
                Log("things fault list");
                Clear();
            }
        return;
    }
    if (type == SAY_HOLDS)
    {
        if (NetHere(from))
            StoresHeard(from, data, size);
        return;
    }
    if (!g_ready || !NetHere(from))
        return;
    switch (type)
    {
    case SAY_REST:
        if (size == sizeof(Rest))
        {
            Rest r;
            memcpy(&r, data, sizeof r);
            if (Told(from, &r.w, r.time, 1) && (t = Numbered(r.w.id)) != NULL)
                t->grip = LEFT;
        }
        break;
    case SAY_NEW:
        HeardNew(from, data, size);
        break;
    case SAY_GONE:
        if (size == 2)
        {
            memcpy(&id, data, 2);
            t = Numbered(id);
            if (t && t->body)
                Away(t);
            else if (t)
                StoresBoth(from, id);
            if (NetTell())
                Log("things %X of %d gone", id, from);
        }
        break;
    case SAY_LOCK:
        if (size == 3)
        {
            memcpy(&id, data, 2);
            t = Numbered(id);
            if (t && t->body && t->kind == A_DOOR)
                Locked(t, data[2] != 0);
        }
        break;
    case SAY_TURNS:
        if (size == sizeof(End))
        {
            if (g_end_count == MOST_ENDS)
                Ends(1);
            memcpy(&g_ends[g_end_count].e, data, sizeof(End));
            g_ends[g_end_count].from = from;
            g_ends[g_end_count].came = GetTickCount();
            g_ends[g_end_count].e.end = data[6] != 0;
            /* (whoever lies asleep has nothing to show first) */
            t = Numbered(g_ends[g_end_count++].e.id);
            if (t && t->body && t->by != g_me)
                Wake(t->body, 16 + NetLag(from) / 12);
        }
        break;
    case SAY_WANT:
        for (i = 0; g_me == 0 && i + 2 <= size; i += 2)
        {
            memcpy(&id, data + i, 2);
            t = Numbered(id);
            if (t && t->body)
                ToTellOf(t, from, 0, 0, 0);
        }
        break;
    }
}

void ThingsGone(int place)
{
    int i;
    if (!g_on || place < 0 || place >= MAX_PLAYERS)
        return;
    memset(&g_clock[place], 0, sizeof g_clock[place]);
    g_asked[place] = 0;
    if (place == 0 && g_me > 0)
    {
        /* the host has gone: everybody's things are his own */
        if (g_ready)
            Solid();
        InterlockedExchange(&g_ready, 0);
    }
    for (i = 0; i < g_count && place != g_me; i++)
        if (g_things[i].by == place && place)
        {
            /* what he led is the host's again, and lies as it lies */
            Thing *t = &g_things[i];
            t->by = 0;
            t->turn++;
            t->grip = LEFT;
            Free(t);
            if (t->body && (t->marks & M_THIN))
                Marks(t, t->marks & ~M_THIN);
            if (t->body && g_me == 0)
                Here(t);
        }
}

int ThingsNumber(const BYTE *body, DWORD *id)
{
    Thing *t = g_ready ? ThingOf(body) : NULL;
    if (!t)
        return 0;
    *id = t->id;
    return 1;
}

BYTE *ThingsBody(DWORD id)
{
    Thing *t = g_ready && id < 0x10000 ? Numbered((WORD)id) : NULL;
    return t ? t->body : NULL;
}

void ThingsForget(const BYTE *who)
{
    int i;
    for (i = 0; g_things && i < g_count; i++)
    {
        BYTE *body = g_things[i].body;
        if (body && PTRAT(body, THROWN_BY) == who)
        {
            U32AT(body, THROWN_TILL) = 0;
            PTRAT(body, THROWN_BY) = NULL;
        }
    }
}

void ThingsLevel(BYTE *scene)
{
    if (!g_on)
        return;
    Clear();
    memset(g_asked, 0, sizeof g_asked);
    g_scene = scene;
    StoresLevel(scene);
}

/* for the kit's own checks («tell 2» and more): the whole list, when somebody has put the question there */
static void Dump(void)
{
    static DWORD last;
    FILE *f;
    int i;
    if (GetTickCount() - last < 500)
        return;
    last = GetTickCount();
    if (GetFileAttributesW(L"Userdata\\eck_things.ask") == INVALID_FILE_ATTRIBUTES || fopen_s(&f, "Userdata\\eck_things.new", "wb") || !f)
        return;
    for (i = 0; i < g_count; i++)
    {
        Thing *t = &g_things[i];
        BYTE *b = t->body;
        fprintf(f, "%d\t%X\t%.16s\t%d\t%d\t%d\t%d\t%.1f\t%.1f\t%.1f", i, t->id, b ? (char *)PTRAT(b, 0x18) + 0x140 : "-", t->kind, t->by, t->turn, t->grip, t->place[0], t->place[1], t->place[2]);
        if (b)
            fprintf(f, "\t%.1f\t%.1f\t%.1f\t%.1f\t%.1f\t%.1f\t%X\t%X\t%X\t%d\t%llX\t%d\t%.1f\t%.1f\t%.1f", F32AT(b, 0x2C4), F32AT(b, 0x2C8), F32AT(b, 0x2CC), F32AT(b, 0xF0), F32AT(b, 0xF4), F32AT(b, 0xF8), U32AT(b, 8), U32AT(b, 0xC),
                U32AT(PTRAT(b, 0x18), 0x180), U32AT(b, 0x14), (unsigned long long)(ULONG_PTR)b, PTRAT(b, 0x4D0) != NULL, F32AT(PTRAT(b, 0x18), 0x64), F32AT(PTRAT(b, 0x18), 0x68), F32AT(PTRAT(b, 0x18), 0x6C));
        fprintf(f, "\n");
    }
    fclose(f);
    DeleteFileW(L"Userdata\\eck_things.ask");
    MoveFileExW(L"Userdata\\eck_things.new", L"Userdata\\eck_things.tsv", MOVEFILE_REPLACE_EXISTING);
}

void ThingsStep(DWORD now)
{
    static DWORD asked, told;
    static int began;
    BYTE *me = NetMine(), *world = me ? PTRAT(me, 0x4D0) : NULL;
    int i;
    if (!g_on || !g_scene || !world)
        return;
    g_me = WireMe();
    if (!g_ready)
    {
        if (g_me == 0)
            __try
            {
                Begin();
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
                Log("things fault list");
                Clear();
            }
        else if (g_me > 0 && NetHere(0) && GetTickCount() - asked > 3000)
        {
            asked = GetTickCount();
            WireSay(0, SAY_ASK, &i, 0);
        }
        if (!g_ready)
            return;
    }
    __try
    {
        for (i = 1; i < MAX_PLAYERS && g_me == 0; i++)
            if (g_asked[i] && NetHere(i))
            {
                g_asked[i] = 0;
                NetTellPeople(i);
                TellAll(i);
                StoresTell(i, g_scene, 0);
            }
        Events();
        Clocks(now);
        Puts();
        if (g_me > 0)
            Audit();
        if (NetTell() > 1)
            Dump();
        Touches(world, now);
        for (i = began = 0; i < MAX_PLAYERS; i++)
            began |= i != g_me && NetHere(i);
        g_together = began;
        Ends(0);
        /* alone in the level: nobody to tell */
        if (began)
        {
            Tell(world, now);
            Locks();
        }
        for (i = 0; i < TRACKS; i++)
            if (g_tracks[i].thing >= 0)
            {
                Thing *t = &g_things[g_tracks[i].thing];
                Track *k = &g_tracks[i];
                if (t->grip == LEFT && k->count && g_clock[t->by].play > k->time[(k->count - 1) & (TRACK - 1)] + 200)
                    Free(t);
            }
        if (NetTell() && now - told >= 2000)
        {
            int led = 0, others = 0, here = 0;
            told = now;
            for (i = 0; i < g_count; i++)
                if (g_things[i].body)
                {
                    here++;
                    led += g_things[i].by == g_me;
                    others += g_things[i].by != g_me && g_things[i].grip != LEFT;
                }
            Log("things %d here, %d led by me, %d told of now, %d in others' hands, words %d rests %d new %d, active %d touches %d, worker %s, %d leave", here, led, g_told_count, others,
                g_stat.words, g_stat.rests, g_stat.news, U32AT(PTRAT(world, 0xE8), 0xAC), U32AT(PTRAT(world, 0xE8), 0x194), WorkerIdle() ? "idle" : "busy", g_leaving_count);
            memset(&g_stat, 0, sizeof g_stat);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("things fault step");
        Clear();
        ToAll();
    }
}

/* 1 — the things and what the chests hold go round; else the log says why not, and there is no game together (0.9.79 and 0.9.80 played on without them) */
int ThingsBegin(BYTE *image)
{
    static void *const ours[] = {(void *)OnThing, (void *)OnDoor, (void *)OnLever, (void *)OnPlate};
    int i;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "things"))
        return 0;
    for (i = 0; i < (int)(sizeof Steps / sizeof Steps[0]); i++)
        if (PTRAT(GAME(Steps[i].at), 0) != GAME(Steps[i].was))
        {
            Log("things off pointer=%lX", Steps[i].at);
            return 0;
        }
    g_things = (Thing *)calloc(MOST_THINGS, sizeof *g_things);
    g_find = (unsigned short *)calloc(FIND, sizeof *g_find);
    g_found = (Found *)calloc(MOST_THINGS, sizeof *g_found);
    if (!g_things || !g_find || !g_found)
        return 0;
    InitializeCriticalSection(&g_event_lock);
    g_remove = (RemoveFn)Detour(0x5BED0, 7, (void *)OnRemove);
    g_add = (AddFn)Detour(0x5A420, 9, (void *)OnAdd);
    g_let_go = (LetGoFn)Detour(0x155A20, 8, (void *)OnLetGo);
    g_shield_off = (OffFn)Detour(0x155BB0, 7, (void *)OnShieldOff);
    g_second_off = (OffFn)Detour(0x156090, 6, (void *)OnSecondOff);
    if (!g_remove || !g_add || !g_let_go || !g_shield_off || !g_second_off)
    {
        Log("things off places");
        return 0;
    }
    for (i = 0; i < (int)(sizeof Steps / sizeof Steps[0]); i++)
    {
        BYTE *at = GAME(Steps[i].at);
        DWORD old;
        if (!VirtualProtect(at, 8, PAGE_READWRITE, &old))
        {
            Log("things off protect=%lX", Steps[i].at);
            return 0;
        }
        InterlockedExchangePointer((void *volatile *)at, ours[i]);
        VirtualProtect(at, 8, old, &old);
    }
    Clear();
    g_on = 1;
    Log("things on");
    return StoresBegin(image);
}
