/*
 * What people are to each other in a game together (spec §16): their roles, who is whose companion or foe, and what is said.
 *
 * All of it is changed by talks, and a talk goes on in the game of the player who talks: his is the window with the lines to choose from. What comes of it is written into two records - of the one he talked
 * with and his own - and till 0.9.82 stayed there: a companion a guest had called went on standing where he was (points 98 to 103 of the user), and the host's copy of him talked with the guest's body by
 * himself, saying the guest's lines as well.
 *
 * - The record of a creature is the host's. The host tells everybody what is in it that matters here - the roles, and what the creature has to do with each of the players - as they come and whenever it
 *   changes; a guest tells the host what a talk of his has changed. Whatever the host takes over he tells everybody again, so in the end all have what he has.
 * - A player's own record is his own: he tells the others his roles.
 * - Numbers of people differ from copy to copy, so in a word everybody is named as in all other messages: a player by his place, a creature by the host's number. A player's body has the same number in every
 *   copy that has him as a guest of its own, made out of his name (Key): what the host's creatures have to do with him is written into the host's save under it, and holds the next time they play.
 * - A companion goes after the player whose he is, not after the host.
 * - What a creature does as it meets somebody - it begins to talk, it goes on with what he has heard from others - is done in the game of the one it meets.
 * - The words over heads are told, in the language of the game that shows them.
 * - A golem that lies cold gets up when somebody puts the stone of its kind into it, and is his from then on: a guest's stone wakes the host's golem.
 *
 * The engine: research/evidence/talk_report.md (roles, relations, talks), ai_report.md (minds, companions).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"

#define ACTORS 0x569E80         /* the characters of the story, by their numbers */
#define ROLES 0x569EA0          /* what each role is */
#define TALKS 0x56A050          /* how many talks go on, +0x10 — their list */
#define SHOWN 0x56A030          /* how many words stand over heads, +0x10 — their list */
#define FRAME_CLOCK 0x4997D0
#define PLAYED 0x4F0C80         /* seconds the story had been played when it was opened */

#define LEADER 0x1E             /* what a companion has to do with his leader, and the leader with him */
#define SUBORDINATE 0x1D
#define PARTED 0x28
#define EXPLORER 0x1F           /* the role both of them have: «wait here», «follow me» */

static const Site Places[] = {
    {"Meets", 0x1BD210, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 9D 60 FF FF FF 48 89 BD 68 FF"},
    {"Begins", 0xB2080, 24, "53 57 56 41 54 48 8D A4 24 78 FF FF FF 48 89 CB 49 89 D4 48 8D 4C 24 48"},
    {"GoesOn", 0x1C2990, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 A8 48 89 CB 48 89 5C 24 20 48 8B"},
    {"Says", 0x1BDC40, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 98 48 89 7D A0 48 89 75 A8"},
    {"Cuts", 0x1BFC10, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 44 88 C6 8B 05 28 A4 3A 00"},
    {"Thinks", 0xB0120, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 5D C8 48 89 4D F8 48 89 C8 C6 40 5A 00"},
    {"Follows", 0xB5A10, 80, "53 56 48 8D 64 24 88 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 66 44 0F 7F 4C 24 60 48 89 CB 48 83 3D 0A AE 43 00 00 74 09 48 8B 35 01 AE 43 00 EB 07 48 8B 35 E8 AD 43 00 48 85 "
                               "F6 75 5F 48 83 BB C8 09 00 00 00 74 40 F3 0F 10 83 7C 09 00 00 0F"},
    {"Fights", 0xB5750, 64, "53 57 56 48 8D 64 24 B0 66 0F 7F 74 24 40 48 89 CB 40 30 FF 48 83 3D D4 B0 43 00 00 74 09 48 8B 35 CB B0 43 00 EB 07 48 8B 35 B2 B0 43 00 48 85 F6 0F 84 75 02 00 00 90 48 8B 43 28 48 8D 90 B4"},
    {"Guards", 0xB26B0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 30 FF FF FF 66 0F 7F 74 24"},
    {"GuardsWhom", 0xB2B44, 16, "24 38 F3 0F 11 48 40 4C 3B 3D DE DC 43 00 75 24"},
    {"GuardsFrom", 0xB2F2E, 20, "02 00 00 48 8B 40 10 48 3B 05 F4 D8 43 00 75 07 F3 45 0F 59"},
    {"Tie", 0x1BC150, 24, "53 57 56 48 8D 64 24 B0 66 0F 7F 74 24 40 48 89 CB 48 89 D6 F3 0F 10 35"},
    {"TiesHere", 0x1BC050, 24, "53 48 8D 64 24 D0 48 89 CB 8B 83 68 01 00 00 83 E8 01 85 C0 7C 46 BA FF"},
    {"AddRelation", 0x1BC250, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 80 48 89 4C 24 58 89 D0 48"},
    {"AddRole", 0x1BAF60, 24, "55 48 89 E5 48 8D A4 24 20 FF FF FF 48 89 9D 48 FF FF FF 48 89 BD 50 FF"},
    {"RoleIndex", 0x26ECC0, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 4D F0 89 55 F8 90 C7 45 EC FF FF FF FF"},
    {"MapAdds", 0x26E8D0, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CF 89 D3 45 30 E4 41 C7 00 FF"},
    {"MapWrites", 0x26EB40, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 4C 89 C6 48 8B 43 08 21 D2 48 8D"},
    {"Takes", 0x17620, 24, "48 8D 64 24 F8 B8 01 00 00 00 87 01 85 C0 75 02 EB 0D F3 90 B8 01 00 00"},
    {"GivesBack", 0x17650, 24, "48 8D 64 24 F8 31 C0 87 01 48 8D 64 24 08 C3 00 F3 0F 2C C0 F3 0F 2A C8"},
    {"GetMem", 0xED70, 24, "53 48 8D 64 24 E0 48 89 CB 48 89 D1 FF 15 96 C7 29 00 48 89 03 90 48 8D"},
    {"FreeMem", 0xEDD0, 24, "48 8D 64 24 D8 FF 15 45 C7 29 00 90 48 8D 64 24 28 C3 00 00 00 00 00 00"},
    {"ActorIndex", 0x1BA3C0, 24, "53 57 56 B8 FF FF FF FF 45 31 DB 44 8B 41 08 41 83 E8 01 EB 4E 0F 1F 00"},
    {"ActorAdds", 0x1B9FA0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 89 55 F8 4C 89 45 F0 C6 45 E4 00"},
    {"ActorGone", 0x1BA430, 24, "53 56 48 8D 64 24 C8 48 89 CB E8 81 FF FF FF 89 C6 85 F6 0F 8C 81 00 00"},
    {"Assign", 0x80F0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 3B 33 74 25 66 90 48 85 F6 74"},
    {"SetLength", 0x8F40, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CE 48 89 D7 66 44 89 C3 48 85 FF 0F"},
    {"Unique", 0x90F0, 24, "53 48 8D 64 24 E0 48 8B 19 48 83 39 00 74 15 90 48 8B 01 48 83 78 F0 01"},
    {"Played", 0x17CF80, 24, "8B 0D 4A C8 31 00 8B 05 04 3D 37 00 48 29 C1 48 B8 CF F7 53 E3 A5 9B C4"},
    {"PutIn", 0x138760, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 72 20 8B 4E 10 E8 39 CF FC FF 89"},
    {"KindOfThing", 0x1056B0, 24, "83 F9 01 73 03 31 C0 C3 48 8B 15 81 A4 3E 00 4C 8B 42 10 21 C9 48 6B D1"},
    {"ListAdds", 0x116480, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 89 D6 44 89 C7 48 63 83 84 00 00 00 48"},
    {"Happens", 0x1C2B80, 24, "53 57 56 41 54 41 55 48 8D 64 24 80 48 89 CB 49 89 D4 4D 89 C5 48 8D 4C"},
};

typedef void (*MeetsFn)(BYTE *who, BYTE *whom);
typedef void (*BeginsFn)(BYTE *mind, BYTE *other);
typedef void (*GoesOnFn)(BYTE *who, BYTE *row);
typedef int (*SaysFn)(BYTE *who, BYTE *to, char *text);
typedef void (*CutsFn)(BYTE *who, __int64 nobody, BYTE noted);
typedef void (*MindFn)(BYTE *mind);
typedef char (*FightsFn)(BYTE *mind);
typedef __int64 (*GuardsFn)(BYTE *mind, BYTE *other, BYTE *row, __int64 rest);
typedef void (*PutInFn)(BYTE *window, BYTE *what);
static MeetsFn g_meets;
static BeginsFn g_begins;
static GoesOnFn g_goes_on;
static SaysFn g_says;
static CutsFn g_cuts;
static MindFn g_thinks, g_follows;
static FightsFn g_fights;
static GuardsFn g_guards;
static PutInFn g_put_in;

static int g_on;

/* ------------------------------------------------------------------ what a record says of others */

static void Lock(BYTE *record) { ((void (*)(BYTE *))GAME(0x17620))(record + 0x1C8); }
static void Unlock(BYTE *record) { ((void (*)(BYTE *))GAME(0x17650))(record + 0x1C8); }
static DWORD NumberOf(const BYTE *record) { return U32AT(record, 0x124); }
static DWORD Played(void) { return ((DWORD(*)(void))GAME(0x17CF80))(); }

/* The roles: +0x128 how many, +0x130 one after another: the number, its weight, marks (1 — given to him, not only a part of another), +0xA how many values, the values (the activity of a companion). MOST_PART —
   more than all of them, or than what there is to one other person, has ever been */
#define MOST_PART 0x2000
#define MOST_ROWS 64
static int RolesSize(const BYTE *record)
{
    const BYTE *rows = PTRAT(record, 0x130);
    int n = (int)U32AT(record, 0x128), at = 0;
    if (!rows || n < 0 || n > MOST_ROWS)
        return 0;
    while (n-- > 0)
        at += 12 + rows[at + 10] * 4;
    return at <= MOST_PART ? at : 0;
}

static int RoleThere(DWORD role)
{
    BYTE *all = PTRAT(GAME(ROLES), 0);
    return all && ((int (*)(BYTE *, DWORD))GAME(0x26ECC0))(all, role) >= 0;
}

/* how many roles a word has; -1 — it is not whole */
static int RolesWhole(const BYTE *rows, int size)
{
    int at = 0, n = 0;
    while (at < size)
    {
        if (size - at < 12 || size - at < 12 + rows[at + 10] * 4 || !RoleThere(U32AT(rows, at)) || ++n > MOST_ROWS)
            return -1;
        at += 12 + rows[at + 10] * 4;
    }
    return n;
}

static int HasRole(const BYTE *record, DWORD role)
{
    const BYTE *rows = PTRAT(record, 0x130);
    int n = RolesSize(record), at;
    for (at = 0; at < n; at += 12 + rows[at + 10] * 4)
        if (U32AT(rows, at) == role)
            return 1;
    return 0;
}

/* What he has to do with others lies in two maps by their numbers: +0x148 — those of the story, *(+0x178) + 8 — those of this level. A map: how many, +8 rows (the number without its marks, where), +0x10 the
   bytes, +0x18 how many. A tie: its size, marks (the highest bit — it has rows), how familiar, how he likes him, when they met last, +0x14 how many rows; a row: a role of the two (LEADER …), +0xC its size by fours,
   +0xE how many topics: the number, marks (0x10000 — it has values), how many values, the values (when it was spoken of; what the talk remembers) */
static BYTE *MapOf(BYTE *record, DWORD number, int make)
{
    if (!(number & 0x80000000))
        return record + 0x148;
    if (!PTRAT(record, 0x178) && make)
        ((void (*)(BYTE *))GAME(0x1BC050))(record);
    return PTRAT(record, 0x178) ? PTRAT(record, 0x178) + 8 : NULL;
}

static BYTE *TieAt(BYTE *map, int i)
{
    BYTE *row = PTRAT(map, 8) + (size_t)i * 8, *tie;
    DWORD at = U32AT(row, 4), room = U32AT(map, 0x18);
    if (at == 0xFFFFFFFF || at + 0x14 > room)
        return NULL;
    tie = PTRAT(map, 0x10) + at;
    return U32AT(tie, 0) >= 0x14 && U32AT(tie, 0) <= room - at ? tie : NULL;
}

/* NULL — he has not met him */
static BYTE *TieTo(BYTE *record, DWORD number)
{
    BYTE *map = number ? MapOf(record, number, 0) : NULL;
    int n = map && PTRAT(map, 8) ? (int)U32AT(map, 0) : 0, i;
    for (i = 0; i < n; i++)
        if (U32AT(PTRAT(map, 8), (size_t)i * 8) == (number & 0xFFFFFFF))
            return TieAt(map, i);
    return NULL;
}

static int HasRows(const BYTE *tie) { return tie && (U32AT(tie, 4) & 0x80000000) && U32AT(tie, 0) >= 0x18; }

static int Is(const BYTE *tie, DWORD role)
{
    int n = HasRows(tie) ? (int)U32AT(tie, 0x14) : 0, i;
    DWORD at = 0x18;
    for (i = 0; i < n && at + 0x10 <= U32AT(tie, 0); i++)
    {
        int size = *(const WORD *)(tie + at + 0xC) * 4;
        if (U32AT(tie, at) == role)
            return 1;
        if (size < 0x10)
            break;
        at += size;
    }
    return 0;
}

/* 1 — the game can walk along it */
static int TieWhole(const BYTE *tie, int size)
{
    DWORD at = 0x18, n;
    if (size < 0x18 || U32AT(tie, 0) != (DWORD)size || !(U32AT(tie, 4) & 0x80000000) || (n = U32AT(tie, 0x14)) > MOST_ROWS)
        return 0;
    while (n--)
    {
        DWORD end, topics, in = 0x10;
        if (at + 0x10 > (DWORD)size)
            return 0;
        end = *(const WORD *)(tie + at + 0xC) * 4;
        topics = *(const WORD *)(tie + at + 0xE);
        /* (0x10000 of a row: something before its topics, which this version of the game never writes) */
        if (end < 0x10 || end > size - at || !RoleThere(U32AT(tie, at)) || (U32AT(tie, at + 4) & 0x10000))
            return 0;
        while (topics--)
        {
            DWORD values = 0;
            if (in + 8 > end)
                return 0;
            if (U32AT(tie, at + in + 4) & 0x10000)
            {
                if (in + 12 > end || (values = U32AT(tie, at + in + 8)) > 1000)
                    return 0;
                values++;
            }
            in += 8 + values * 4;
        }
        if (in != end)
            return 0;
        at += end;
    }
    return at == (DWORD)size;
}

/* what is told of it, as a number: not how familiar they are and when they met, which changes all the time; 0 — nothing */
static DWORD TieSign(const BYTE *tie)
{
    return HasRows(tie) && U32AT(tie, 0) <= MOST_PART ? Hash(Hash(2166136261u, tie + 4, 4), tie + 0x14, U32AT(tie, 0) - 0x14) | 1 : 0;
}

static DWORD RolesSign(const BYTE *record)
{
    int size = RolesSize(record);
    return size ? Hash(2166136261u, PTRAT(record, 0x130), size) | 1 : 0;
}

/* tie: size bytes, 0 — there is to be nothing between them */
static void WriteTie(BYTE *record, DWORD number, const BYTE *tie, int size, int feelings)
{
    static BYTE all[MOST_PART];
    BYTE *was = TieTo(record, number), *map;
    int at = -1;
    if (!number || size > MOST_PART || (!size && !HasRows(was)))
        return;
    if (size)
        memcpy(all, tie, size);
    else
    {
        memcpy(all, was, 0x14);
        U32AT(all, 0) = 0x14;
        U32AT(all, 4) &= ~0x80000000;
    }
    /* (how he likes the other is counted here) */
    if (was && !feelings)
        memcpy(all + 8, was + 8, 12);
    map = MapOf(record, number, 1);
    if (!map)
        return;
    ((char (*)(BYTE *, DWORD, int *))GAME(0x26E8D0))(map, number & 0xFFFFFFF, &at);
    if (at >= 0)
        ((char (*)(BYTE *, int, BYTE *))GAME(0x26EB40))(map, at, all);
}

/* (whoever reads the old ones in the other thread just now goes on in them: they are given back later) */
static struct { void *rows; DWORD since; } g_old[32];
static int g_old_next;

static void OldGo(int all)
{
    int i;
    for (i = 0; i < 32; i++)
        if (g_old[i].rows && (all || GetTickCount() - g_old[i].since > 2000))
        {
            ((void (*)(void *))GAME(0xEDD0))(g_old[i].rows);
            g_old[i].rows = NULL;
        }
}

static void WriteRoles(BYTE *record, const BYTE *rows, int count, int size)
{
    void *fresh = NULL;
    int k = g_old_next++ & 31;
    if (size)
    {
        ((void (*)(void *, __int64))GAME(0xED70))(&fresh, size);
        if (!fresh)
            return;
        memcpy(fresh, rows, size);
    }
    if (g_old[k].rows)
        ((void (*)(void *))GAME(0xEDD0))(g_old[k].rows);
    g_old[k].rows = PTRAT(record, 0x130);
    g_old[k].since = GetTickCount();
    if ((int)U32AT(record, 0x128) > count)
        U32AT(record, 0x128) = count;
    PTRAT(record, 0x130) = (BYTE *)fresh;
    U32AT(record, 0x128) = count;
}

static void Relate(BYTE *record, DWORD number, DWORD role) { ((void (*)(BYTE *, DWORD, DWORD, DWORD))GAME(0x1BC250))(record, number, role, 0); }

/* one role of what is between them taken out: everything else of it stays */
static void Unrelate(BYTE *record, DWORD number, DWORD role)
{
    static BYTE all[MOST_PART];
    BYTE *tie = TieTo(record, number);
    DWORD at = 0x18, size, n, i;
    if (!Is(tie, role) || (size = U32AT(tie, 0)) > MOST_PART)
        return;
    memcpy(all, tie, size);
    n = U32AT(all, 0x14);
    for (i = 0; i < n && at + 0x10 <= size; i++)
    {
        DWORD its = *(WORD *)(all + at + 0xC) * 4;
        if (its < 0x10 || its > size - at)
            return;
        if (U32AT(all, at) == role)
        {
            memmove(all + at, all + at + its, size - at - its);
            U32AT(all, 0) = size - its;
            U32AT(all, 0x14) = n - 1;
            WriteTie(record, number, all, n > 1 ? (int)(size - its) : 0, 0);
            return;
        }
        at += its;
    }
}

/* ------------------------------------------------------------------ numbers */

/* The number a player's body has in the other copies: out of his name, far above those the game gives, which begin at one and are the lowest that is free */
#define KEYS 0x00800000
static DWORD Key(int place)
{
    static struct { char name[NAME]; DWORD key; } keys[MAX_PLAYERS];
    const char *name = WireName(place);
    int i;
    if (!keys[place].key || strcmp(keys[place].name, name))
    {
        DWORD key = Hash(2166136261u, name, strlen(name)) & 0x7FFFFF;
        /* (two of them may have one name) */
        for (i = 0; i < MAX_PLAYERS; i++)
            if (i != place && WireHere(i) && keys[i].key == (KEYS | key))
            {
                key = (key + 1) & 0x7FFFFF;
                i = -1;
            }
        strncpy_s(keys[place].name, NAME, name, _TRUNCATE);
        keys[place].key = KEYS | key;
    }
    return keys[place].key;
}
static int IsKey(DWORD number) { return (number & 0x8F800000) == KEYS; }

/* 0 — nobody has that place */
static DWORD PlayerNumber(int place)
{
    BYTE *me = NetMine();
    if (place == WireMe())
        return me && PTRAT(me, 0x10A0) ? NumberOf(PTRAT(me, 0x10A0)) : 0;
    return WireHere(place) ? Key(place) | 0x40000000 : 0;
}

/* The main thread, as a body for another copy's character is made: its number. The one before him - he is still here till this one takes his place - gets another. */
void RolesName(BYTE *record, int place)
{
    BYTE *all = PTRAT(GAME(ACTORS), 0);
    DWORD key = place >= 0 && g_on ? Key(place) : 0;
    if (key)
    {
        int i = ((int (*)(BYTE *, DWORD))GAME(0x1BA3C0))(all, key);
        BYTE *before = i >= 0 ? PTRAT(PTRAT(all, 0x18), (size_t)i * 8) : NULL;
        if (i >= 0)
            ((void (*)(BYTE *, DWORD))GAME(0x1BA430))(all, key);
        if (before && NetMade(before))
            ((char (*)(BYTE *, DWORD, BYTE *))GAME(0x1B9FA0))(all, 0, before);
        if (((char (*)(BYTE *, DWORD, BYTE *))GAME(0x1B9FA0))(all, key, record))
            return;
    }
    ((char (*)(BYTE *, DWORD, BYTE *))GAME(0x1B9FA0))(all, 0, record);
}

/* a record out of another copy: whom he knows is written there by the numbers of that copy, which are others here */
void RolesStrange(BYTE *record)
{
    U32AT(record, 0x148) = 0;
    U32AT(record, 0x148 + 0x18) = 0;
    U32AT(record, 0x168) = 0;
    PTRAT(record, 0x178) = NULL;
}

/* ------------------------------------------------------------------ who is known, and what of him */

#define LISTS (1 + MAX_PLAYERS)         /* the roles, and what he has to do with the player of each place */
#define MOST_PEOPLE 1024
typedef struct
{
    DWORD id;
    BYTE of, begun;                     /* begun — the others have been told of him; of one who is told of here: the first word has been written in */
    BYTE fresh, caller, inherits;       /* fresh — a bit for each part of a word that is still to be written in; caller — 1 + the place of whoever has called him last; inherits — the host has him while his leader is away */
    signed char leader;                 /* the host: the place of whom he goes after; -1 — nobody's word, or the host's own */
    DWORD told[LISTS], when;            /* the signs of what the others have; when he was told of last */
    DWORD alone;                        /* since when his leader is not here */
    DWORD met[MAX_PLAYERS], said;       /* said — when another player's game told of a talk with him last */
    BYTE *part[LISTS];                  /* what has been told of him last: its size in four bytes, then as it stands in a record */
    const BYTE *in;                     /* the record it was written into */
} Person;
static Person *g_people;
static int g_again;

static Person *Find(int of, DWORD id, int make)
{
    int i, k = (int)((id * 2654435761u + (DWORD)of * 7919) >> 22);
    if (!g_people && (g_people = (Person *)calloc(MOST_PEOPLE, sizeof *g_people)) == NULL)
        return NULL;
    for (i = 0; i < MOST_PEOPLE; i++, k = (k + 1) & (MOST_PEOPLE - 1))
    {
        Person *p = &g_people[k];
        if (p->of == of && p->id == id)
            return p;
        if (!p->of)
        {
            if (!make)
                return NULL;
            p->of = (BYTE)of;
            p->id = id;
            p->leader = -1;
            return p;
        }
    }
    return NULL;
}

/* what is to be written of him is this */
static void Keep(Person *p, int part, const BYTE *data, int size)
{
    BYTE *now = (BYTE *)malloc((size_t)size + 4);
    free(p->part[part]);
    p->part[part] = now;
    if (!now)
        return;
    memcpy(now, &size, 4);
    if (size)
        memcpy(now + 4, data, size);
}

/* an own player's talk with somebody is going on */
static int Talking(const BYTE *who)
{
    BYTE **all = (BYTE **)PTRAT(GAME(TALKS + 0x10), 0), *me = NetMine(), *body = PTRAT(GAME(PLAYER), 0);
    int n = (int)U32AT(GAME(TALKS), 0), i;
    for (i = 0; all && i < n; i++)
    {
        BYTE *t = all[i], **with = t ? (BYTE **)PTRAT(t, 0x40) : NULL;
        if (!with || U32AT(t, 0x70) == 4 || (int)U32AT(t, 0x38) < 2)
            continue;
        if ((with[0] == who && (with[1] == me || with[1] == body)) || (with[1] == who && (with[0] == me || with[0] == body)))
            return 1;
    }
    return 0;
}

/* ------------------------------------------------------------------ they are told, and what comes is written in */

#define CALLED 1                        /* a talk has asked something of him just now, be it the same as before */
typedef struct { BYTE of, parts, marks, rest; DWORD id, now; } Word_;       /* then for each part it has: its size, its bytes */
#define AT_ONCE 24                      /* so many people are looked at at a time, */
#define EACH 5                          /* once in so many steps */

static void Signs(BYTE *record, DWORD sign[LISTS])
{
    int i;
    sign[0] = RolesSign(record);
    for (i = 0; i < MAX_PLAYERS; i++)
        sign[1 + i] = TieSign(TieTo(record, PlayerNumber(i)));
}

/* he is told of to all, or to the host: the parts asked for. (The record is locked) */
static int Compose(const Person *p, BYTE *record, int parts, int marks, BYTE *out)
{
    Word_ w;
    BYTE *at = out + sizeof w;
    int i;
    w.of = p->of;
    w.parts = (BYTE)parts;
    w.marks = (BYTE)marks;
    w.rest = 0;
    w.id = p->id;
    w.now = Played();
    memcpy(out, &w, sizeof w);
    for (i = 0; i < LISTS; i++)
        if (parts >> i & 1)
        {
            const BYTE *data = i ? TieTo(record, PlayerNumber(i - 1)) : PTRAT(record, 0x130);
            int size = i ? (TieSign(data) ? (int)U32AT(data, 0) : 0) : RolesSize(record);
            memcpy(at, &size, 4);
            if (size)
                memcpy(at + 4, data, size);
            at += 4 + size;
        }
    return (int)(at - out);
}

/* the parts of a word that wait, into his record; 1 — something of it is another now */
static int WriteIn(Person *p, BYTE *who, BYTE *record, int counts)
{
    int i, changed = 0;
    for (i = 0; i < LISTS; i++)
    {
        const BYTE *part = p->part[i];
        int size, n;
        if (!(p->fresh >> i & 1))
            continue;
        p->fresh &= ~(1 << i);
        if (!part)
            continue;
        memcpy(&size, part, 4);
        part += 4;
        if (!i)
        {
            n = RolesWhole(part, size);
            if (n < 0 || (size == RolesSize(record) && !memcmp(part, PTRAT(record, 0x130), size)))
                continue;
            WriteRoles(record, part, n, size);
        }
        else
        {
            DWORD number = PlayerNumber(i - 1);
            BYTE *was = TieTo(record, number);
            if ((!size && !TieSign(was)) || (size && TieSign(part) == TieSign(was)) || !number)
                continue;
            WriteTie(record, number, part, size, !counts);
        }
        changed = 1;
    }
    if (changed && PTRAT(who, 0xD40))
        PTRAT(who, 0xD40)[0x5A] = 1;    /* he is to think anew of what he does */
    return changed;
}

/* The world's thread, before a step: one of those who are here. The minds of the world stand still just now, and the talks, which are in the main thread, lock a record they write in */
static BYTE g_out[sizeof(Word_) + LISTS * (MOST_PART + 4)];

static void Look(BYTE *who, DWORD now)
{
    BYTE *record = PTRAT(who, 0x10A0), *mind = PTRAT(who, 0xD40), *me = NetMine();
    DWORD id, sign[LISTS];
    int of, parts = 0, size = 0, counts, guest = WireMe() > 0, i, called = 0, talks;
    Person *p;
    if (!record || !me || !PTRAT(me, 0x10A0) || (of = NetAny(who, &id)) == 0 || (of == OF_PLAYER && NetBody((int)id, OF_PLAYER, id) != who && who != me) || (of == OF_CREATURE && !NetSure(who)) ||
        (p = Find(of, id, 1)) == NULL)
        return;
    /* whom this game counts: its own player, at the host the creatures */
    counts = who == me || (of == OF_CREATURE && !guest);
    if (p->in != record)
    {
        if (p->in && counts && of == OF_CREATURE)
            p->begun = 0;
        p->in = record;
        for (i = 0; i < LISTS && !counts; i++)
            if (p->part[i])
                p->fresh |= 1 << i;
    }
    talks = of == OF_CREATURE && Talking(who);
    /* (what a talk calls up it looks for among those the creature has in mind; here its mind stands still, and he may have spoken to it before it has met him) */
    if (talks && guest && mind && !U32AT(mind, 0x288) && PTRAT(me, 0xD40))
    {
        BYTE *row = mind + 0x290;
        memset(row, 0, 0x68);
        U32AT(row, 0) = 5;
        PTRAT(row, 8) = PTRAT(me, 0xD40);
        F32AT(row, 0x10) = 1;
        U32AT(mind, 0x288) = 1;
    }
    Lock(record);
    __try
    {
        if (p->fresh && !talks)
        {
            int all = p->fresh == (1 << LISTS) - 1, wrote = WriteIn(p, who, record, counts);
            Signs(record, sign);
            if (!counts)
            {
                memcpy(p->told, sign, sizeof sign);
                p->begun |= all || of == OF_PLAYER;
                if (mind)
                    mind[0x5A] = 0;
            }
            if (wrote && NetTell() > 1)
                Log("net ties of %d %X written in", of, id);
        }
        else
            Signs(record, sign);
        if (counts)
        {
            for (i = 0; i < LISTS; i++)
                if ((!p->begun || sign[i] != p->told[i]) && (!i || of == OF_CREATURE))
                    parts |= 1 << i;
        }
        else if (of == OF_CREATURE && p->begun)
        {
            /* what a talk of this player has changed: the roles, and what is between the two of them */
            if (sign[0] != p->told[0])
                parts |= 1;
            if (sign[1 + WireMe()] != p->told[1 + WireMe()])
                parts |= 2 << WireMe();
            if (mind && mind[0x5A])
            {
                parts |= 1;
                called = CALLED;
            }
        }
        if (mind && of == OF_CREATURE && !counts)
            mind[0x5A] = 0;
        if (parts && p->begun && !called && now - p->when < 300)
            parts = 0;
        if (parts)
        {
            size = Compose(p, record, parts, called, g_out);
            for (i = 0; i < LISTS; i++)
                if (parts >> i & 1)
                {
                    p->told[i] = sign[i];
                    p->fresh &= ~(1 << i);
                    if (!counts)
                    {
                        const BYTE *data = i ? TieTo(record, PlayerNumber(i - 1)) : PTRAT(record, 0x130);
                        Keep(p, i, data, i ? (sign[i] ? (int)U32AT(data, 0) : 0) : RolesSize(record));
                    }
                }
        }
        if (counts && of == OF_CREATURE)
        {
            /* The host: whose companion he is. One may be the companion of two: he goes after whoever has called him last, and when nobody knows who that was, not after the host, who may only have had him
               while the other was away */
            signed char leader = -1;
            for (i = 1; i < MAX_PLAYERS; i++)
                if (NetHere(i) && Is(TieTo(record, PlayerNumber(i)), LEADER) && (leader < 0 || p->caller == i + 1))
                    leader = (signed char)i;
            if (p->caller == 1 && Is(TieTo(record, PlayerNumber(0)), LEADER))
                leader = -1;
            /* (whom a power of the mind holds goes after whoever holds him) */
            i = PowersLeader(who);
            if (i > 0 && NetHere(i))
                leader = (signed char)i;
            if (leader != p->leader && (leader >= 0 || p->leader >= 0))
                Log("net %X goes after %d", id, leader < 0 ? 0 : leader);
            p->leader = leader;
        }
    }
    __finally
    {
        Unlock(record);
    }
    if (size)
    {
        p->begun = 1;
        p->when = now;
        WireSay(counts ? WIRE_ALL : 0, SAY_TIES, g_out, size);
        if (NetTell() > 1)
            Log("net ties of %d %X told: parts %X, %d bytes%s", of, id, parts, size, called ? ", he is called" : "");
    }
}

/* ------------------------------------------------------------------ whose companion he is */

/* A companion of this player is one for both of them: the player has the lines to call him and to make him wait only when his own record says so too. That record may be older than what the host's creature knows (a
   guest who has come back with a save from before), and the number of the one he called may be another in the next level */
static struct { DWORD id, number; } g_were[32];
static int g_were_next;

static void Mine_(BYTE *who, DWORD id)
{
    BYTE *record = PTRAT(who, 0x10A0), *me = NetMine(), *mine = PTRAT(me, 0x10A0);
    DWORD number = NumberOf(record);
    int i, his, explorer;
    if (Talking(who))
        return;
    Lock(record);
    __try
    {
        his = Is(TieTo(record, NumberOf(mine)), LEADER);
        explorer = HasRole(record, EXPLORER);
    }
    __finally
    {
        Unlock(record);
    }
    if (!(id & 0x80000000))
    {
        for (i = 0; i < 32 && g_were[i].id != id; i++)
            ;
        if (i == 32 && his)
        {
            i = g_were_next++ & 31;
            g_were[i].id = id;
            g_were[i].number = number;
        }
        if (i < 32 && g_were[i].number != number)
        {
            BYTE *tie;
            Lock(mine);
            __try
            {
                tie = TieTo(mine, g_were[i].number);
                if (HasRows(tie) && !HasRows(TieTo(mine, number)) && U32AT(tie, 0) <= MOST_PART)
                {
                    static BYTE all[MOST_PART];
                    int size = (int)U32AT(tie, 0);
                    memcpy(all, tie, size);
                    WriteTie(mine, number, all, size, 1);
                    WriteTie(mine, g_were[i].number, NULL, 0, 0);
                }
            }
            __finally
            {
                Unlock(mine);
            }
            g_were[i].number = number;
        }
    }
    if (!his && WireMe() > 0)
    {
        /* (his own story may have had him for a companion; the host's has not) */
        Lock(mine);
        __try
        {
            Unrelate(mine, number, SUBORDINATE);
        }
        __finally
        {
            Unlock(mine);
        }
    }
    if (!his || !explorer)
        return;
    Lock(mine);
    __try
    {
        if (!Is(TieTo(mine, number), SUBORDINATE) && RoleThere(SUBORDINATE))
        {
            Relate(mine, number, SUBORDINATE);
            Log("net %X is a companion of this player", id);
        }
        if (!HasRole(mine, EXPLORER))
            ((char (*)(BYTE *, DWORD))GAME(0x1BAF60))(mine, EXPLORER);
    }
    __finally
    {
        Unlock(mine);
    }
}

/* The host, or whoever plays on alone: a companion whose leader plays no more goes after him in any case (whose activity it is to follow follows the player of the copy), but could not be told to wait or to come. So he
   is the host's too till his leader is back; if the host sends him away meanwhile, he has left the other as well */
#define AWAY 10000
static void Inherits(BYTE *who, Person *p, DWORD now, int together)
{
    BYTE *record = PTRAT(who, 0x10A0), *mine = PTRAT(NetMine(), 0x10A0), *map = record + 0x148;
    DWORD away[8], own = NumberOf(mine);
    int n = PTRAT(map, 8) ? (int)U32AT(map, 0) : 0, i, k, count = 0, here = 0, his;
    if (n <= 0 || !Alive(who) || Talking(who))
        return;
    Lock(record);
    __try
    {
        his = Is(TieTo(record, own), LEADER);
        for (i = 0; i < n && count < 8; i++)
        {
            DWORD number = U32AT(PTRAT(map, 8), (size_t)i * 8);
            if (!IsKey(number) || !Is(TieAt(map, i), LEADER))
                continue;
            for (k = 0; k < MAX_PLAYERS && together; k++)
                if (k != WireMe() && WireHere(k) && (PlayerNumber(k) & 0xFFFFFFF) == number)
                    break;
            if (together && k < MAX_PLAYERS)
                here = 1;
            else
                away[count++] = number | 0x40000000;
        }
        if (!count || here)
            p->alone = p->inherits = 0;
        else if (his)
        {
            p->alone = 0;
            p->inherits = 1;
        }
        else if (p->inherits)
        {
            for (i = 0; i < count; i++)
            {
                Unrelate(record, away[i], LEADER);
                if (RoleThere(PARTED))
                    Relate(record, away[i], PARTED);
            }
            p->inherits = 0;
            Log("net %X has left whoever led him", p->id);
        }
        else if (!p->alone && together)
            p->alone = now | 1;
        else if ((!together || Elapsed(now, p->alone) > AWAY) && RoleThere(LEADER))
        {
            Relate(record, own, LEADER);
            p->inherits = 1;
            p->alone = 0;
            Log("net %X is this player's companion while his leader is away", p->id);
        }
    }
    __finally
    {
        Unlock(record);
    }
}

/* ------------------------------------------------------------------ before each step of the world */

void RolesAgain(void) { g_again = 1; }

void RolesLevel(void)
{
    int i, k;
    for (i = 0; g_people && i < MOST_PEOPLE; i++)
        for (k = 0; k < LISTS; k++)
            free(g_people[i].part[k]);
    if (g_people)
        memset(g_people, 0, MOST_PEOPLE * sizeof *g_people);
    g_again = 0;
}

/* everybody of the level by turns */
static int Some(BYTE *scene, BYTE **out)
{
    static BYTE *all[1000];
    static DWORD next;
    int n = People(scene, all, 1000), i;
    for (i = 0; i < n && i < AT_ONCE; i++)
        out[i] = all[next++ % (DWORD)n];
    return i;
}

void RolesStep(BYTE *scene, DWORD now)
{
    static DWORD step;
    BYTE *some[AT_ONCE];
    int n, i;
    if (!g_on || ++step % EACH)
        return;
    OldGo(0);
    if (g_again)
    {
        /* somebody has come: whoever counts anybody here tells of him anew */
        g_again = 0;
        for (i = 0; g_people && i < MOST_PEOPLE; i++)
            if (g_people[i].of == OF_PLAYER ? g_people[i].id == (DWORD)WireMe() : WireMe() == 0)
                g_people[i].begun = 0;
    }
    __try
    {
        n = Some(scene, some);
        for (i = 0; i < n; i++)
        {
            DWORD id;
            Look(some[i], now);
            if (NetAny(some[i], &id) == OF_CREATURE && NetSure(some[i]) && PTRAT(some[i], 0x10A0) && NetMine())
            {
                Person *p = Find(OF_CREATURE, id, 0);
                if (p && WireMe() == 0)
                    Inherits(some[i], p, now, 1);
                if (p && (WireMe() == 0 || p->begun))
                    Mine_(some[i], id);
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        static int faults;
        if (++faults <= 20 || !(faults % 1000))
            Log("net fault roles, no. %d", faults);
    }
}

/* The same for one who plays on alone what had been played together: a companion a friend had called is in his save */
static char Alone(void *data)
{
    static BYTE *all[1000];
    static DWORD last, level;
    static int faults;
    BYTE *me = PTRAT(GAME(PLAYER), 0);
    DWORD now = SIM_NOW();
    int n, i;
    (void)data;
    if (!NetOn() && now - last > 3000 && me && *(volatile DWORD *)GAME(IN_LEVEL) == 3)
    {
        last = now;
        __try
        {
            if (level != *(DWORD *)GAME(LOCALE))
                RolesLevel();
            level = *(DWORD *)GAME(LOCALE);
            n = PTRAT(NetMine(), 0x10A0) ? People(SceneOf(me), all, 1000) : 0;
            for (i = 0; i < n; i++)
            {
                BYTE *record = PTRAT(all[i], 0x10A0);
                Person *p;
                if (all[i] == NetMine() || !record || (p = Find(OF_CREATURE, NumberOf(record), 1)) == NULL)
                    continue;
                Inherits(all[i], p, now, 0);
                if (p->inherits)
                    Mine_(all[i], NumberOf(record));
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            if (++faults <= 20)
                Log("net fault roles of one alone");
        }
    }
    if (faults <= 20)
        ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Alone, NULL);
    return 0;
}

void RolesAlone(BYTE *image)
{
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "roles of one alone") || !QueuesReady())
        return;
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Alone, NULL);
}

/* Topics are spoken of once, or once in half a minute, by the clock of the story: how long it has been played. The host's holds for all */
static void Hours(DWORD his)
{
    int apart = (int)(his - Played());
    BYTE *me = NetMine();
    if (apart >= -2 && apart <= 2)
        return;
    U32AT(GAME(PLAYED), 0) += apart;
    /* (till when what he has drunk helps him is by the same clock) */
    if (me && U32AT(me, 0x12A0))
        U32AT(me, 0x12A0) += apart;
    Log("net the story is %u s old, as the host's: %+d", his, apart);
}

static void Ties(int from, const BYTE *data, int size)
{
    Word_ w;
    const BYTE *at = data + sizeof w, *end = data + size;
    Person *p;
    int i, host = WireMe() == 0;
    if (size < (int)sizeof w)
        return;
    memcpy(&w, data, sizeof w);
    if (w.of == OF_PLAYER ? w.id != (DWORD)from || from == WireMe() : w.of != OF_CREATURE || (host ? NetCounts(w.id) == NULL : from != 0))
        return;
    if (from == 0)
        Hours(w.now);
    p = Find(w.of, w.id, 1);
    for (i = 0; p && i < LISTS; i++)
        if (w.parts >> i & 1)
        {
            int its;
            if (end - at < 4 || (memcpy(&its, at, 4), its < 0) || its > MOST_PART || its > end - at - 4)
                return;
            at += 4;
            /* a guest speaks of the roles of a creature, and of what is between it and himself */
            if ((its && (i ? !TieWhole(at, its) : RolesWhole(at, its) < 0)) || (host && w.of == OF_CREATURE && i && i != 1 + from) || (w.of == OF_PLAYER && i))
            {
                Log("net ties of %d %X by %d are not right: part %d, %d bytes", w.of, w.id, from, i, its);
                return;
            }
            Keep(p, i, at, its);
            p->fresh |= 1 << i;
            if (host && i == 1 + from && its && Is(at, LEADER) && !p->caller)
                p->caller = (BYTE)(1 + from);
            at += its;
        }
    if (p && host && w.of == OF_CREATURE && (w.marks & CALLED))
        p->caller = (BYTE)(1 + from);
}

/* ------------------------------------------------------------------ whom a companion goes after */

/* The three functions of a companion's mind take the player of the copy. Now they look here: [0] — where the body he has left stood before (when the player is in another's), [1] — where only his own stood */
static BYTE **g_lead;

static void Leads(BYTE *mind)
{
    BYTE *own = PTRAT(GAME(PLAYER), 0), *left = PTRAT(GAME(POSSESSED), 0), *who = PTRAT(mind, 0x28), *body = NULL;
    if (NetOn() && WireMe() == 0 && who && PTRAT(who, 0x10A0) && g_people)
    {
        const Person *p = Find(OF_CREATURE, NumberOf(PTRAT(who, 0x10A0)), 0);
        if (p && p->leader > 0 && NetHere(p->leader))
            body = NetBody(p->leader, OF_PLAYER, (DWORD)p->leader);
        if (body && !PTRAT(body, 0xD40))
            body = NULL;
    }
    g_lead[0] = body ? body : left ? left : own;
    g_lead[1] = body ? body : own;
}

static void OnFollows(BYTE *mind)
{
    Leads(mind);
    g_follows(mind);
}

static char OnFights(BYTE *mind)
{
    Leads(mind);
    return g_fights(mind);
}

static __int64 OnGuards(BYTE *mind, BYTE *other, BYTE *row, __int64 rest)
{
    Leads(mind);
    return g_guards(mind, other, row, rest);
}

/* he thinks anew of what he does: the host has just told him to, in a talk */
static void OnThinks(BYTE *mind)
{
    BYTE *who = PTRAT(mind, 0x28);
    if (NetOn() && WireMe() == 0 && who && PTRAT(who, 0x10A0) && g_people)
    {
        Person *p = Find(OF_CREATURE, NumberOf(PTRAT(who, 0x10A0)), 0);
        if (p && Talking(who))
            p->caller = 1;
    }
    g_thinks(mind);
}

/* ------------------------------------------------------------------ meetings */

enum { MEET_SEES, MEET_BEGINS, MEET_GOES_ON, MEET_CUT, MEETS, MEET_WAKES = MEETS };     /* the last one — from a guest to the host */
typedef struct { DWORD id; BYTE what, rest[3]; float calm, near_; BYTE row[0x68]; } Meet;

/* the place of another player when this is his body, else -1 */
static int PlayerOf(const BYTE *who)
{
    DWORD id;
    return who && who != NetMine() && NetAny(who, &id) == OF_PLAYER && id != (DWORD)WireMe() && id < MAX_PLAYERS ? (int)id : -1;
}

/* what this one has in memory of the other */
static BYTE *RowOf(BYTE *mind, const BYTE *other)
{
    int n = (int)U32AT(mind, 0x288), i;
    for (i = 0; i < n && i < 12; i++)
        if (PTRAT(mind, 0x290 + i * 0x68 + 8) == other)
            return mind + 0x290 + i * 0x68;
    return NULL;
}

static void TellMeet(BYTE *who, int place, int what, BYTE *row)
{
    BYTE *mind = PTRAT(who, 0xD40);
    Meet m;
    memset(&m, 0, sizeof m);
    m.id = NumberOf(PTRAT(who, 0x10A0));
    m.what = (BYTE)what;
    if (mind)
    {
        m.calm = F32AT(mind, 0x74);
        m.near_ = F32AT(mind, 0x80);
    }
    if (row)
    {
        memcpy(m.row, row, sizeof m.row);
        PTRAT(m.row, 8) = NULL;
        PTRAT(m.row, 0x48) = NULL;
    }
    WireSay(place, SAY_MEET, &m, sizeof m);
}

static int Told(const BYTE *who) { return NetOn() && WireMe() == 0 && !NetLed(who) && PTRAT(who, 0x10A0); }

/* somebody has caught his eye */
static void OnMeets(BYTE *who, BYTE *whom)
{
    int place = Told(who) && PTRAT(whom, 0x10A0) ? PlayerOf(whom) : -1;
    if (place < 0)
    {
        g_meets(who, whom);
        return;
    }
    if (!TieTo(PTRAT(who, 0x10A0), NumberOf(PTRAT(whom, 0x10A0))))
        ((float (*)(BYTE *, BYTE *))GAME(0x1BC150))(PTRAT(who, 0x10A0), PTRAT(whom, 0x10A0));
    TellMeet(who, place, MEET_SEES, PTRAT(whom, 0xD40) ? RowOf(PTRAT(who, 0xD40), PTRAT(whom, 0xD40)) : NULL);
}

static void OnBegins(BYTE *mind, BYTE *other)
{
    BYTE *who = PTRAT(mind, 0x28);
    int place = who && Told(who) && U32AT(other, 8) == 1 ? PlayerOf(PTRAT(other, 0x10)) : -1;
    if (place < 0)
        g_begins(mind, other);
    else
        TellMeet(who, place, MEET_BEGINS, RowOf(mind, other));
}

/* the one of those he remembers whose turn it is, every time he looks round */
static void OnGoesOn(BYTE *who, BYTE *row)
{
    BYTE *other = PTRAT(row, 8);
    int place = other && Told(who) && U32AT(other, 8) == 1 ? PlayerOf(PTRAT(other, 0x10)) : -1;
    Person *p;
    if (place < 0)
    {
        g_goes_on(who, row);
        return;
    }
    p = Find(OF_CREATURE, NumberOf(PTRAT(who, 0x10A0)), 0);
    if (!p || (!U32AT(row, 0x50) && SIM_NOW() - p->met[place] < 1000))
        return;
    p->met[place] = SIM_NOW();
    TellMeet(who, place, MEET_GOES_ON, row);
    U32AT(row, 0x50) = 0;
}

/* he fights: whatever he talked of is over. (This is called at every look round of whoever fights) */
static void OnCuts(BYTE *who, __int64 nobody, BYTE noted)
{
    if (who != NetMine() && g_people && Told(who))
    {
        Person *p = Find(OF_CREATURE, NumberOf(PTRAT(who, 0x10A0)), 0);
        if (p && p->said)
        {
            p->said = 0;
            TellMeet(who, WIRE_ALL, MEET_CUT, NULL);
        }
    }
    g_cuts(who, nobody, noted);
}

/* the stone in the window of a golem that lies cold (+0x12A4: 0x100; FUN_100138760): the golem gets up, and what is written for that moment of its life happens, with him who has put it in */
#define COLD 0x100
#define COLD_AT 0x12A4
#define STONE 500

static void OnPutIn(BYTE *window, BYTE *what)
{
    BYTE *who = PTRAT(window, 0x160), *thing = PTRAT(what, 0x20);
    DWORD id;
    if (NetOn() && WireMe() > 0 && who && thing && (U32AT(who, COLD_AT) & COLD) && NetLed(who) && NetAny(who, &id) == OF_CREATURE && ((int (*)(DWORD))GAME(0x1056B0))(U32AT(thing, 0x10)) == STONE)
    {
        Meet m;
        memset(&m, 0, sizeof m);
        m.id = id;
        m.what = MEET_WAKES;
        U32AT(who, COLD_AT) &= ~COLD;
        ((void (*)(BYTE *, int, DWORD))GAME(0x116480))(PTRAT(window, 0x158), STONE, U32AT(thing, 0x14));
        WireSay(0, SAY_MEET, &m, sizeof m);
        Log("roles the stone is in %X, the host is told", id);
        return;
    }
    g_put_in(window, what);
}

typedef struct { int from; DWORD id; } Waking;

/* the host, in the main thread, as the game does it: the same with the guest's body */
static char Wakes(void *data)
{
    Waking *w = (Waking *)data;
    __try
    {
        BYTE *who = NetCounts(w->id), *by = NetBody(w->from, OF_PLAYER, (DWORD)w->from), *mind = who ? PTRAT(who, 0xD40) : NULL;
        if (mind && by && (U32AT(who, COLD_AT) & COLD))
        {
            U32AT(who, COLD_AT) &= ~COLD;
            U32AT(who, 0x1044) = 0;
            ((void (*)(BYTE *, BYTE *, const char *))GAME(0x1C2B80))(who, by, GameString("Activate", 8));
            mind[0x5A] = 1;
            Log("roles %X wakes by the stone of %d", w->id, w->from);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("roles fault stone");
    }
    free(w);
    return 0;
}

/* The game of the one who is met: what the creature would have done there it does here, with this player. Its mind stands still here, so what it thinks of him comes along */
static void Met(int from, const BYTE *data, int size)
{
    Meet m;
    BYTE *who, *mind, *me = NetMine(), *mine, *row;
    const Person *p;
    if (size != (int)sizeof m)
        return;
    memcpy(&m, data, sizeof m);
    if (WireMe() == 0 && from > 0 && m.what == MEET_WAKES)
    {
        Waking *w = (Waking *)malloc(sizeof *w);
        if (w)
        {
            w->from = from;
            w->id = m.id;
            Later(Wakes, w);
        }
        return;
    }
    if (from != 0 || WireMe() < 1)
        return;
    who = NetBody(0, OF_CREATURE, m.id);
    mind = who ? PTRAT(who, 0xD40) : NULL;
    mine = me ? PTRAT(me, 0xD40) : NULL;
    if (!mind || !mine || m.what >= MEETS || !NetSure(who) || !PTRAT(who, 0x10A0) || !PTRAT(me, 0x10A0))
        return;
    if (m.what == MEET_CUT)
    {
        g_cuts(who, 0, 1);
        return;
    }
    /* (what there is between the two is still to come) */
    p = Find(OF_CREATURE, m.id, 0);
    if (!p || !p->begun || !Sane(&m.calm, 2, 1e6f) || !Sane((float *)(m.row + 0x10), 8, 1e9f) || (int)U32AT(m.row, 0x58) < 0 || U32AT(m.row, 0x58) > 4 || !Alive(me))
        return;
    row = mind + 0x290;
    memcpy(row, m.row, sizeof m.row);
    PTRAT(row, 8) = mine;
    U32AT(mind, 0x288) = 1;
    F32AT(mind, 0x74) = m.calm;
    F32AT(mind, 0x80) = m.near_;
    if (m.what == MEET_SEES)
        g_meets(who, me);
    else if (m.what == MEET_BEGINS)
        g_begins(mind, mine);
    else
        g_goes_on(who, row);
}

/* ------------------------------------------------------------------ words over heads */

#define NEAR_ENOUGH 1800.0f             /* so far off they are read, cm */
#define MOST_WORDS 1500
typedef struct { BYTE of, to_of, russian, rest; DWORD id, to; WORD was, shown; char name[2][32]; char text[1]; } Words;  /* the game's own words with their {…}, then as they were shown there */
static __declspec(thread) int g_showing; /* those of another game are being shown: they are not told again */

/* a guest too tells of a creature: he talks with it */
static int OnSays(BYTE *who, BYTE *to, char *text)
{
    static __declspec(thread) int inside;
    DWORD id = 0, whom = 0;
    int of = 0, answer, first = ++inside == 1;      /* (a line of two parts calls itself for the second) */
    __try
    {
        if (first && who && text && !g_showing && NetOn() && WireMe() >= 0 && who != PTRAT(GAME(0x2E7E40), 0))
            of = NetAny(who, &id);
        if (of)
        {
            BYTE bytes[sizeof(Words) + 2 * MOST_WORDS];
            Words *w = (Words *)bytes;
            __int64 n = *(__int64 *)(text - 8);
            memset(w, 0, sizeof *w);
            if (n > 0 && n < MOST_WORDS)
            {
                w->of = (BYTE)of;
                w->id = id;
                w->to_of = to && to != PTRAT(GAME(0x2E7E40), 0) ? (BYTE)NetAny(to, &whom) : 0;
                w->to = whom;
                w->russian = (BYTE)WordsRussian();
                w->was = (WORD)WordsWere(text, (int)n, w->text, MOST_WORDS, w->name[0], w->name[1]);
                w->shown = (WORD)n;
                memcpy(w->text + w->was, text, (size_t)n);
                WireSay(WIRE_ALL, SAY_WORDS, bytes, (int)(w->text - (char *)bytes) + w->was + w->shown);
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault words");
    }
    answer = g_says(who, to, text);
    inside--;
    return answer;
}

static BYTE *BodyOf(int of, DWORD id)
{
    if (of == OF_PLAYER)
        return id == (DWORD)WireMe() ? NetMine() : id < MAX_PLAYERS ? NetBody((int)id, OF_PLAYER, id) : NULL;
    return of != OF_CREATURE ? NULL : WireMe() == 0 ? NetCounts(id) : NetBody(0, OF_CREATURE, id);
}

/* a name in the place of each «{Actor[0].Name}»; 0 — there is something else to be filled in */
static int Filled(char *out, int most, const char *s, int n, const char name[2][32])
{
    int i = 0, k = 0;
    while (i < n)
    {
        if (s[i] == '{')
        {
            int which = n - i >= 15 && !memcmp(s + i, "{Actor[", 7) && !memcmp(s + i + 8, "].Name}", 7) ? s[i + 7] - '0' : -1, length;
            if (which < 0 || which > 1 || !name[which][0])
                return 0;
            length = (int)strnlen(name[which], 32);
            if (k + length >= most)
                return 0;
            memcpy(out + k, name[which], length);
            k += length;
            i += 15;
            continue;
        }
        if (k + 1 >= most)
            return 0;
        out[k++] = s[i++];
    }
    return k;
}

/* the main thread */
static char ShowWords(void *data)
{
    Words *w = (Words *)data;
    __try
    {
        BYTE *who = BodyOf(w->of, w->id), *to = w->to_of ? BodyOf(w->to_of, w->to) : NULL, *me = NetMine();
        if (who && who != me && me && *(volatile DWORD *)GAME(IN_LEVEL) == 3)
        {
            float x = F32AT(who, 0xBE8) - F32AT(me, 0xBE8), y = F32AT(who, 0xBEC) - F32AT(me, 0xBEC), z = F32AT(who, 0xBF0) - F32AT(me, 0xBF0);
            if (x * x + y * y + z * z < NEAR_ENOUGH * NEAR_ENOUGH)
            {
                static char here[2 * MOST_WORDS], full[2 * MOST_WORDS + 64];
                const char *s = w->text + w->was;
                int n = w->shown, k = 0;
                char *text = NULL;
                if (w->russian != (BYTE)WordsRussian())
                {
                    /* (a copy without the kit's Russian does not keep the lines before they are filled in: most of them have nothing to be filled in) */
                    int length = w->was ? WordsHere(w->text, w->was, here, sizeof here) : w->russian ? 0 : WordsHere(s, n, here, sizeof here);
                    k = length ? Filled(full, sizeof full, here, length, (const char(*)[32])w->name) : 0;
                }
                if (k)
                {
                    s = full;
                    n = k;
                }
                WordsText(&text, s, n);
                if (text)
                {
                    g_showing = 1;
                    g_says(who, to, text);
                    g_showing = 0;
                    WordsText(&text, NULL, 0);
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault words of another");
    }
    free(w);
    return 0;
}

static void WordsCame(const BYTE *data, int size)
{
    const Words *w = (const Words *)data;
    int head = (int)(w->text - (const char *)data);
    BYTE *own;
    if (size <= head || size != head + w->was + w->shown || w->was >= MOST_WORDS || w->shown >= MOST_WORDS || !w->shown || w->name[0][31] || w->name[1][31])
        return;
    own = (BYTE *)malloc((size_t)size);
    if (!own)
        return;
    memcpy(own, data, size);
    if (WireMe() == 0)
    {
        Person *p = w->of == OF_CREATURE ? Find(OF_CREATURE, w->id, 0) : w->to_of == OF_CREATURE ? Find(OF_CREATURE, w->to, 0) : NULL;
        if (p)
            p->said = 1;
    }
    Later(ShowWords, own);
}

void RolesGone(BYTE *who)
{
    if (g_on)
        g_cuts(who, 0, 1);
}

/* The main thread: he goes. Nobody talks with him any more, and nothing he has said stands over the place where he was: the game keeps both by the address of his body */
void RolesUnseen(BYTE *who)
{
    BYTE *rows = PTRAT(GAME(SHOWN + 0x10), 0), *me = PTRAT(GAME(PLAYER), 0);
    int n = (int)U32AT(GAME(SHOWN), 0), i;
    if (!g_on)
        return;
    g_cuts(who, 0, 1);
    for (i = 0; rows && i < n; i++)
        if (PTRAT(rows, (size_t)i * 0x30) == who)
        {
            BYTE *row = rows + (size_t)i * 0x30;
            PTRAT(row, 0) = me;
            U32AT(row, 0x20) = U32AT(GAME(FRAME_CLOCK), 0) - 100000;
            U32AT(row, 0x24) = 1000;
            U32AT(row, 0x2C) = 2;
        }
}

/* ------------------------------------------------------------------ */

void RolesHeard(int from, int type, const BYTE *data, int size)
{
    if (!g_on || !NetHere(from))
        return;
    if (type == SAY_TIES)
        Ties(from, data, size);
    else if (type == SAY_MEET)
        Met(from, data, size);
    else
        WordsCame(data, size);
}

/* an instruction that takes the player of the copy takes him from ours: `operand` — where in it the distance to him is said */
static int TakesFrom(DWORD rva, int operand, BYTE *const *ours)
{
    BYTE *at = GAME(rva) + operand;
    __int64 way = (const BYTE *)ours - (at + 4);
    DWORD old;
    if (way != (int)way || !VirtualProtect(at, 4, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    InterlockedExchange((volatile LONG *)at, (LONG)way);
    VirtualProtect(at, 4, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 4);
    return 1;
}

int RolesBegin(BYTE *image)
{
    if (g_on)
        return 1;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "roles") || (g_lead = (BYTE **)NearBlock(sizeof(BYTE *) * 2)) == NULL)
        return 0;
    g_lead[0] = PTRAT(GAME(POSSESSED), 0) ? PTRAT(GAME(POSSESSED), 0) : PTRAT(GAME(PLAYER), 0);
    g_lead[1] = PTRAT(GAME(PLAYER), 0);
    g_meets = (MeetsFn)Detour(0x1BD210, 12, (void *)OnMeets);
    g_begins = (BeginsFn)Detour(0xB2080, 13, (void *)OnBegins);
    g_goes_on = (GoesOnFn)Detour(0x1C2990, 14, (void *)OnGoesOn);
    g_says = (SaysFn)Detour(0x1BDC40, 12, (void *)OnSays);
    g_cuts = (CutsFn)Detour(0x1BFC10, 12, (void *)OnCuts);
    g_thinks = (MindFn)Detour(0xB0120, 9, (void *)OnThinks);
    g_follows = (MindFn)Detour(0xB5A10, 7, (void *)OnFollows);
    g_fights = (FightsFn)Detour(0xB5750, 8, (void *)OnFights);
    g_guards = (GuardsFn)Detour(0xB26B0, 19, (void *)OnGuards);
    g_put_in = (PutInFn)Detour(0x138760, 8, (void *)OnPutIn);
    if (!g_put_in || !g_meets || !g_begins || !g_goes_on || !g_says || !g_cuts || !g_thinks || !g_follows || !g_fights || !g_guards || !TakesFrom(0xB5A38, 3, &g_lead[0]) || !TakesFrom(0xB5A41, 3, &g_lead[0]) ||
        !TakesFrom(0xB576E, 3, &g_lead[0]) || !TakesFrom(0xB5777, 3, &g_lead[0]) || !TakesFrom(0xB2B4B, 3, &g_lead[1]) || !TakesFrom(0xB2F35, 3, &g_lead[1]))
    {
        Log("net roles off");
        return 0;
    }
    g_on = 1;
    Log("net roles on");
    return 1;
}
